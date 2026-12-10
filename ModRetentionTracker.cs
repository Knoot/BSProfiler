using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine.Profiling;

namespace BSProfiler
{
    // Weak observations and direct fields are evidence of retention, not a heap walk or ownership total.
    internal sealed class ModRetentionTracker : IDisposable
    {
        private const int InstanceLimit = 8192, FieldLimit = 32;
        private const int PerTypeInstanceLimit = 256, TypeLimit = 512;
        // Budgets include pending and scanned weak observations. They never hold receivers.
        private readonly ConcurrentDictionary<Type, TypeBudget> _budgets = new ConcurrentDictionary<Type, TypeBudget>();
        private readonly ConditionalWeakTable<object, Instance> _known = new ConditionalWeakTable<object, Instance>();
        private readonly ConcurrentQueue<Instance> _pending = new ConcurrentQueue<Instance>();
        private readonly List<Instance> _instances = new List<Instance>();
        private readonly Dictionary<Type, TypeSample> _types = new Dictionary<Type, TypeSample>();
        private readonly object _observeLock = new object();
        private readonly CaptureWriter _writer;
        private readonly long _startTicks;
        private int _instanceCount, _nextId, _index, _sampleId, _sampleGc;
        private long _globalLimitDropped, _perTypeLimitDropped, _typeLimitDropped;
        private double _nextScan = 30000, _scanStart;
        private bool _scanning;
        private volatile bool _disposed;

        public ModRetentionTracker(CaptureWriter writer, long startTicks) { _writer = writer; _startTicks = startTicks; }

        public void Observe(object? instance, Assembly ownerAssembly)
        {
            if (_disposed || instance == null || _known.TryGetValue(instance, out _)) return;
            Type type = instance.GetType();
            if (type.IsValueType || type.Assembly != ownerAssembly) return;
            // Reject saturated types before the admission lock on the common path.
            if (_budgets.TryGetValue(type, out TypeBudget budget) &&
                Volatile.Read(ref budget.Count) >= PerTypeInstanceLimit)
            {
                RejectTypeInstance(budget);
                return;
            }
            if (Volatile.Read(ref _instanceCount) >= InstanceLimit)
            {
                Interlocked.Increment(ref _globalLimitDropped);
                return;
            }
            lock (_observeLock)
            {
                if (_disposed || _known.TryGetValue(instance, out _)) return;
                if (Volatile.Read(ref _instanceCount) >= InstanceLimit)
                {
                    Interlocked.Increment(ref _globalLimitDropped);
                    return;
                }
                if (!_budgets.TryGetValue(type, out budget))
                {
                    // Type metadata is retained for this session, even after all its instances die.
                    // Only admission creates budgets, so the limit is serialized by _observeLock.
                    if (_budgets.Count >= TypeLimit)
                    {
                        Interlocked.Increment(ref _typeLimitDropped);
                        return;
                    }
                    budget = new TypeBudget();
                    _budgets.TryAdd(type, budget);
                }
                if (Volatile.Read(ref budget.Count) >= PerTypeInstanceLimit)
                {
                    RejectTypeInstance(budget);
                    return;
                }
                var tracked = new Instance(++_nextId, instance,
                    (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency, GC.CollectionCount(2), budget);
                _known.Add(instance, tracked);
                Interlocked.Increment(ref budget.Count);
                Interlocked.Increment(ref _instanceCount);
                _pending.Enqueue(tracked);
            }
        }

        private void RejectTypeInstance(TypeBudget budget)
        {
            Interlocked.Increment(ref budget.Rejected);
            Interlocked.Increment(ref _perTypeLimitDropped);
        }

        public void Tick(double elapsedMs, int frame, string scene)
        {
            if (_disposed) return;
            if (!_scanning)
            {
                if (elapsedMs < _nextScan) return;
                while (_pending.TryDequeue(out Instance instance)) _instances.Add(instance);
                foreach (TypeSample sample in _types.Values) sample.Reset();
                _index = 0; _sampleId++; _sampleGc = GC.CollectionCount(2); _scanStart = elapsedMs; _scanning = true;
                _writer.Event(elapsedMs, "retention-scan-start", "sample=" + _sampleId);
            }
            long start = Stopwatch.GetTimestamp();
            int processed = 0;
            // Work is spread across frames; a single reflection/native query can exceed this soft budget.
            while (_index < _instances.Count && processed++ < 4)
            {
                Instance tracked = _instances[_index];
                object? target = tracked.Reference.Target;
                if (target == null)
                {
                    int last = _instances.Count - 1;
                    _instances[_index] = _instances[last]; _instances.RemoveAt(last);
                    Interlocked.Decrement(ref tracked.Budget.Count);
                    Interlocked.Decrement(ref _instanceCount);
                }
                else
                {
                    Inspect(tracked, target, elapsedMs, frame, scene);
                    _index++;
                }
                if ((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency >= 0.5) break;
            }
            if (_index < _instances.Count) return;
            // Capture one cumulative snapshot for all rows from this scan.
            long globalDrops = Interlocked.Read(ref _globalLimitDropped);
            long perTypeDrops = Interlocked.Read(ref _perTypeLimitDropped);
            long typeDrops = Interlocked.Read(ref _typeLimitDropped);
            long dropped = globalDrops + perTypeDrops + typeDrops;
            foreach (TypeSample sample in _types.Values)
            {
                _writer.ModMemory(new ModMemoryRecord(_sampleId, _scanStart, elapsedMs, frame, scene,
                    sample.Assembly, sample.Type.FullName, sample.Alive, sample.AfterGc, sample.Destroyed,
                    sample.PreviousAlive < 0 ? (int?)null : sample.Alive - sample.PreviousAlive,
                    sample.Fields.Length, sample.OmittedFields, sample.FieldFailures, dropped));
                sample.PreviousAlive = sample.Alive;
            }
            foreach (var pair in _budgets)
            {
                long rejected = Interlocked.Read(ref pair.Value.Rejected);
                if (rejected == pair.Value.ReportedRejected) continue;
                _writer.Event(elapsedMs, "retention-type-limit",
                    "sample=" + _sampleId + "; assembly=" + pair.Key.Assembly.GetName().Name +
                    "; type=" + pair.Key.FullName + "; rejected_attempts=" + rejected +
                    "; new_rejected_attempts=" + (rejected - pair.Value.ReportedRejected));
                pair.Value.ReportedRejected = rejected;
            }
            _writer.Event(elapsedMs, "retention-scan-complete",
                "sample=" + _sampleId + "; observed_instances=" + _instances.Count + "; dropped_observation_attempts=" + dropped +
                "; global_limit_dropped=" + globalDrops + "; per_type_limit_dropped=" + perTypeDrops +
                "; type_limit_dropped=" + typeDrops + "; tracked_types=" + _budgets.Count +
                "; global_limit=" + InstanceLimit + "; per_type_limit=" + PerTypeInstanceLimit + "; type_limit=" + TypeLimit);
            _scanning = false; _nextScan = elapsedMs + 30000;
        }

        private void Inspect(Instance tracked, object target, double elapsedMs, int frame, string scene)
        {
            Type type = target.GetType();
            if (!_types.TryGetValue(type, out TypeSample sample))
            {
                sample = new TypeSample(type); _types.Add(type, sample);
            }
            sample.Alive++;
            if (_sampleGc > tracked.FirstGc) sample.AfterGc++;
            if (target is UnityEngine.Object unity && !unity) sample.Destroyed++;
            if (tracked.PreviousCounts == null)
            {
                tracked.PreviousCounts = new long[sample.Fields.Length];
                for (int i = 0; i < tracked.PreviousCounts.Length; i++) tracked.PreviousCounts[i] = -1;
            }
            for (int i = 0; i < sample.Fields.Length; i++)
            {
                FieldInfo field = sample.Fields[i];
                try
                {
                    object? value = field.GetValue(target);
                    long count = -1, payload = -1, native = -1;
                    string kind;
                    if (value == null)
                    {
                        if (tracked.PreviousCounts[i] == -1) continue;
                        kind = "null"; count = 0; payload = 0;
                    }
                    else if (value is string text) { kind = "string"; count = text.Length; payload = count * 2; }
                    else if (value is Array array)
                    {
                        kind = "array"; count = array.LongLength;
                        if (array.GetType().GetElementType()!.IsPrimitive)
                            try { payload = Buffer.ByteLength(array); } catch (ArgumentException) { }
                    }
                    else if (value is UnityEngine.Object asset)
                    {
                        kind = asset ? "unity-object" : "destroyed-unity-shell";
                        if (asset) { long bytes = Profiler.GetRuntimeMemorySizeLong(asset); if (bytes > 0) native = bytes; }
                    }
                    else
                    {
                        Type valueType = value.GetType();
                        // Inspect BCL containers only; do not invoke arbitrary mod properties/enumerators.
                        if (valueType.Assembly != typeof(List<>).Assembly && valueType.Assembly != typeof(HashSet<>).Assembly) continue;
                        if (valueType.Namespace == "System.Collections.Concurrent") continue;
                        if (value is ICollection collection) { kind = "collection"; count = collection.Count; }
                        else if (valueType.IsGenericType && valueType.GetGenericTypeDefinition() == typeof(HashSet<>))
                        { kind = "collection"; count = (int)valueType.GetProperty("Count")!.GetValue(value, null)!; }
                        else continue;
                    }
                    long previous = tracked.PreviousCounts[i];
                    _writer.ModField(new ModFieldRecord(_sampleId, elapsedMs, frame, scene, sample.Assembly,
                        type.FullName, tracked.Id, tracked.FirstObserved, _sampleGc > tracked.FirstGc,
                        field.DeclaringType?.FullName + "." + field.Name, value?.GetType().FullName, kind,
                        count, count < 0 || previous < 0 ? (long?)null : count - previous, payload, native));
                    tracked.PreviousCounts[i] = count < 0 ? -2 : count;
                }
                catch { sample.FieldFailures++; } // A field/object may change concurrently; keep coverage visible.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // StopCapture disposes this tracker on the main thread before closing the writer.
            // Field rows may already exist; only retention-scan-complete marks a complete scan.
            if (!_scanning) return;
            _scanning = false;
            double elapsedMs = (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency;
            _writer.Event(elapsedMs, "retention-scan-aborted",
                "sample=" + _sampleId + "; remaining_instances=" + (_instances.Count - _index) +
                "; reason=capture-stopped; field rows are partial");
        }

        private sealed class TypeBudget
        {
            public int Count;
            public long Rejected;
            public long ReportedRejected; // Only the scan thread reads/writes this baseline.
        }

        private sealed class Instance
        {
            public readonly int Id, FirstGc;
            public readonly double FirstObserved;
            public readonly WeakReference Reference;
            public readonly TypeBudget Budget;
            public long[]? PreviousCounts;
            public Instance(int id, object target, double firstObserved, int gc, TypeBudget budget)
            { Id = id; Reference = new WeakReference(target); FirstObserved = firstObserved; FirstGc = gc; Budget = budget; }
        }

        private sealed class TypeSample
        {
            public readonly Type Type;
            public readonly string Assembly;
            public readonly FieldInfo[] Fields;
            public readonly int OmittedFields;
            public int Alive, AfterGc, Destroyed, FieldFailures, PreviousAlive = -1;
            public TypeSample(Type type)
            {
                Type = type; Assembly = type.Assembly.GetName().Name ?? "";
                var fields = new List<FieldInfo>();
                for (Type? current = type; current != null && current.Assembly == type.Assembly; current = current.BaseType)
                    foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (field.FieldType.IsValueType) continue;
                        if (fields.Count < FieldLimit) fields.Add(field); else OmittedFields++;
                    }
                Fields = fields.ToArray();
            }
            public void Reset() { Alive = AfterGc = Destroyed = FieldFailures = 0; }
        }
    }
}
