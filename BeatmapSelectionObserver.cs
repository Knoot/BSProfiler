using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BSProfiler
{
    // Read-only menu observer. Capture the game's notifications, not inferred clicks.
    // The list notification can precede the final characteristic/difficulty.
    internal sealed class BeatmapSelectionObserver : IDisposable
    {
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
        private readonly CaptureWriter _writer;
        private readonly long _startTicks;
        private readonly Type _listType, _detailType;
        private readonly EventInfo _listEvent, _difficultyEvent, _contentEvent;
        private readonly Delegate _onList, _onDifficulty, _onContent;
        private readonly PropertyInfo _level, _key, _characteristicName;
        private readonly FieldInfo _levelId, _songName, _keyLevelId, _difficulty, _characteristic;
        private readonly List<Subscription> _subscriptions = new List<Subscription>();
        private double _nextLookupMs;
        private int _lookups, _listCount, _detailCount;
        private long _sequence;
        private bool _inMenu, _disposed, _failed;
        public string Status { get; private set; } = "waiting for MainMenu";

        private BeatmapSelectionObserver(CaptureWriter writer, long startTicks, Assembly main, Assembly models)
        {
            _writer = writer;
            _startTicks = startTicks;
            _listType = main.GetType("LevelCollectionViewController", true)!;
            _detailType = main.GetType("StandardLevelDetailViewController", true)!;
            Type content = main.GetType("StandardLevelDetailViewController+ContentType", true)!;
            Type level = models.GetType("BeatmapLevel", true)!;
            Type key = models.GetType("BeatmapKey", true)!;
            Type characteristic = models.GetType("BeatmapCharacteristicSO", true)!;
            _listEvent = RequireEvent(_listType, "didSelectLevelEvent", typeof(Action<,>).MakeGenericType(_listType, level));
            _difficultyEvent = RequireEvent(_detailType, "didChangeDifficultyBeatmapEvent", typeof(Action<>).MakeGenericType(_detailType));
            _contentEvent = RequireEvent(_detailType, "didChangeContentEvent", typeof(Action<,>).MakeGenericType(_detailType, content));
            _level = RequireProperty(_detailType, "beatmapLevel", level);
            _key = RequireProperty(_detailType, "beatmapKey", key);
            _characteristicName = RequireProperty(characteristic, "serializedName", typeof(string));
            _levelId = RequireField(level, "levelID", typeof(string));
            _songName = RequireField(level, "songName", typeof(string));
            _keyLevelId = RequireField(key, "levelId", typeof(string));
            _characteristic = RequireField(key, "beatmapCharacteristic", characteristic);
            _difficulty = key.GetField("difficulty", PublicInstance) ?? throw new MissingFieldException(key.Name, "difficulty");
            if (!_difficulty.FieldType.IsEnum || !content.IsEnum) throw new InvalidOperationException("Unexpected menu enum types");
            const BindingFlags handlerFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            _onList = Delegate.CreateDelegate(_listEvent.EventHandlerType!, this, GetType().GetMethod(nameof(OnList), handlerFlags)!);
            _onDifficulty = Delegate.CreateDelegate(_difficultyEvent.EventHandlerType!, this, GetType().GetMethod(nameof(OnDifficulty), handlerFlags)!);
            _onContent = Delegate.CreateDelegate(_contentEvent.EventHandlerType!, this,
                GetType().GetMethod(nameof(OnContent), handlerFlags)!.MakeGenericMethod(content));
        }

        public static BeatmapSelectionObserver? Create(CaptureWriter writer, long startTicks)
        {
            try
            {
                Assembly main = Loaded("Main"), models = Loaded("DataModels"), beatmap = Loaded("BeatmapCore");
                bool v1408 = Mvid(main, "3ace1df4-b4db-4a17-8cbb-e245b3cb2bd5") &&
                    Mvid(models, "cc87092e-551a-4a63-8da0-701ba7a2d080") && Mvid(beatmap, "26e5c282-93e2-4b32-ad9a-7bfb525ed789");
                bool v1441 = Mvid(main, "e87bc217-74e4-4b9c-ac2f-7be831f50823") &&
                    Mvid(models, "d60bab9d-5ff1-4804-9425-fc466aaa2c8b") && Mvid(beatmap, "4a31df13-d739-4107-8df0-0da85d3277eb");
                if (!v1408 && !v1441) throw new NotSupportedException("Unverified selection assembly MVIDs");
                return new BeatmapSelectionObserver(writer, startTicks, main, models);
            }
            catch (Exception ex)
            {
                writer.Event((Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency,
                    "selection-observer-unavailable", ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        private static Assembly Loaded(string name)
        {
            Assembly? found = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name != name) continue;
                if (found != null) throw new InvalidOperationException("Ambiguous assembly: " + name);
                found = a;
            }
            return found ?? throw new InvalidOperationException("Assembly not loaded: " + name);
        }
        private static bool Mvid(Assembly a, string id) => a.ManifestModule.ModuleVersionId == new Guid(id);
        private static EventInfo RequireEvent(Type t, string name, Type handler)
        {
            EventInfo ev = t.GetEvent(name, PublicInstance) ?? throw new MissingMemberException(t.Name, name);
            if (ev.EventHandlerType != handler || ev.GetAddMethod() == null || ev.GetRemoveMethod() == null)
                throw new InvalidOperationException("Unexpected event: " + t.Name + "." + name);
            return ev;
        }
        private static PropertyInfo RequireProperty(Type t, string name, Type expected)
        {
            PropertyInfo p = t.GetProperty(name, PublicInstance) ?? throw new MissingMemberException(t.Name, name);
            if (p.PropertyType != expected || p.GetGetMethod() == null || p.GetIndexParameters().Length != 0)
                throw new InvalidOperationException("Unexpected property: " + t.Name + "." + name);
            return p;
        }
        private static FieldInfo RequireField(Type t, string name, Type expected)
        {
            FieldInfo f = t.GetField(name, PublicInstance) ?? throw new MissingFieldException(t.Name, name);
            if (f.FieldType != expected) throw new InvalidOperationException("Unexpected field: " + t.Name + "." + name);
            return f;
        }

        // Discovery is bounded and menu-only. Include inactive scene controllers so
        // opening a menu does not necessarily race initial subscription. No prefab assets.
        public void Tick(double elapsedMs, string scene)
        {
            if (_disposed || _failed || scene != "MainMenu") return;
            if (!_inMenu)
            {
                _inMenu = true;
                _lookups = 0;
                _nextLookupMs = elapsedMs;
                Status = "discovering menu controllers";
            }
            if (_lookups >= 30 || elapsedMs < _nextLookupMs || (_listCount > 0 && _detailCount > 0)) return;
            _nextLookupMs = elapsedMs + 1000;
            ++_lookups;
            try
            {
                FindAndAttach(_listType, _listEvent, _onList, ref _listCount, false);
                FindAndAttach(_detailType, _difficultyEvent, _onDifficulty, ref _detailCount, true);
                if ((_listCount > 0 && _detailCount > 0) || _lookups == 30)
                {
                    Status = "list=" + _listCount + "; detail=" + _detailCount + "; discovery=" +
                        (_listCount > 0 && _detailCount > 0 ? "attached" : "partial");
                    _writer.Event(Now(), "selection-observer-status", Status);
                }
            }
            catch (Exception ex) { Fail(ex); }
        }
        private void FindAndAttach(Type type, EventInfo ev, Delegate handler, ref int count, bool detail)
        {
            foreach (Object obj in Resources.FindObjectsOfTypeAll(type))
            {
                if (!(obj is Component c) || c == null || !c.gameObject.scene.IsValid() || !c.gameObject.scene.isLoaded) continue;
                bool attached = false;
                foreach (Subscription s in _subscriptions)
                    if (ReferenceEquals(s.Target.Target, obj) && s.Event == ev) { attached = true; break; }
                if (attached) continue;
                if (_subscriptions.Count + (detail ? 2 : 1) > 96) throw new InvalidOperationException("Selection subscription limit reached");
                Attach(obj, ev, handler);
                if (detail) Attach(obj, _contentEvent, _onContent);
                ++count;
            }
        }
        private void Attach(Object target, EventInfo ev, Delegate handler)
        {
            ev.AddEventHandler(target, handler);
            _subscriptions.Add(new Subscription(target, ev, handler));
        }

        private void OnList(object sender, object level) => Observe("list", sender, level, null);
        private void OnDifficulty(object sender) => Observe("difficulty-notification", sender, null, null);
        // Value-type ContentType requires a closed generic method, not object boxing in the delegate signature.
        private void OnContent<T>(object sender, T content) => Observe("content-notification", sender, null, content);

        private void Observe(string source, object sender, object? listLevel, object? content)
        {
            if (_disposed || _failed || !_inMenu) return;
            double observed = Now();
            try
            {
                bool list = source == "list";
                int frame = Time.frameCount;
                long sequence = ++_sequence;
                int? controllerId = null;
                string? id = null, name = null, keyId = null, characteristic = null, difficulty = null;
                string stage = "controllerId";
                string? readError = null;
                try
                {
                    if (sender is Object controller && controller != null) controllerId = controller.GetInstanceID();
                    stage = "beatmapLevel";
                    object? level = list ? listLevel : _level.GetValue(sender);
                    if (level != null)
                    {
                        stage = "levelID";
                        id = _levelId.GetValue(level) as string;
                        stage = "songName";
                        name = _songName.GetValue(level) as string;
                    }
                    if (!list && level != null)
                    {
                        stage = "beatmapKey";
                        object? key = _key.GetValue(sender);
                        if (key != null)
                        {
                            stage = "keyLevelId";
                            keyId = _keyLevelId.GetValue(key) as string;
                            // A previous key can still be visible while the new level is loading.
                            if (!string.IsNullOrEmpty(id) && string.Equals(id, keyId, StringComparison.OrdinalIgnoreCase))
                            {
                                stage = "beatmapCharacteristic";
                                object? characteristicObject = _characteristic.GetValue(key);
                                if (characteristicObject is Object unity && unity != null)
                                {
                                    stage = "serializedName";
                                    characteristic = _characteristicName.GetValue(characteristicObject) as string;
                                }
                                if (!string.IsNullOrEmpty(characteristic))
                                {
                                    stage = "difficulty";
                                    difficulty = Convert.ToString(_difficulty.GetValue(key), CultureInfo.InvariantCulture);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Content changes can arrive before the detail view has a valid key.
                    // Preserve the notification and all successfully read fields, never borrow an old key.
                    Exception cause = ex;
                    while (cause is TargetInvocationException invocation && invocation.InnerException != null)
                        cause = invocation.InnerException;
                    readError = cause.GetType().Name + ": " + cause.Message;
                    if (readError.Length > 1024) readError = readError.Substring(0, 1024);
                }
                string? hash = null;
                if (id != null && id.Length == 53 && id.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = id.Substring(13);
                    bool valid = true;
                    foreach (char c in candidate) if (!Uri.IsHexDigit(c)) { valid = false; break; }
                    if (valid) hash = candidate;
                }
                var detail = new Detail().Add("schema", 1).Add("selectionId", sequence).Add("frame", frame)
                    .Add("source", source).Add("controllerId", controllerId)
                    .Add("levelId", id).Add("hash", hash).Add("songName", name).Add("keyLevelId", keyId)
                    .Add("characteristic", characteristic).Add("difficulty", difficulty).Add("contentType", content)
                    .Add("readStatus", readError == null ? "ok" : "partial")
                    .Add("readStage", readError == null ? null : stage).Add("readError", readError);
                _writer.Event(observed, "beatmap-selection", detail.Finish());
                if (readError != null)
                    _writer.Event(observed, "selection-observer-read-error", source + "; selectionId=" + sequence + "; stage=" + stage + "; " + readError);
            }
            catch (Exception ex)
            {
                // Never allow a diagnostic exception to escape into a game event.
                _writer.Event(observed, "selection-observer-read-error", source + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        private double Now() => (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency;
        public void LeaveMenu()
        {
            if (!_inMenu) return;
            _inMenu = false;
            Detach();
        }
        private void Detach()
        {
            foreach (Subscription s in _subscriptions)
            {
                try
                {
                    if (s.Target.Target is Object target) s.Event.RemoveEventHandler(target, s.Handler);
                }
                catch (Exception ex) { _writer.Event(Now(), "selection-observer-detach-error", ex.GetType().Name + ": " + ex.Message); }
            }
            _subscriptions.Clear();
            _listCount = _detailCount = 0;
        }
        private void Fail(Exception ex)
        {
            _failed = true;
            Status = "failed: " + ex.GetType().Name + ": " + ex.Message;
            _writer.Event(Now(), "selection-observer-failed", Status);
            LeaveMenu();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LeaveMenu();
        }
        private sealed class Subscription
        {
            public readonly WeakReference Target;
            public readonly EventInfo Event;
            public readonly Delegate Handler;
            public Subscription(Object target, EventInfo ev, Delegate handler) { Target = new WeakReference(target); Event = ev; Handler = handler; }
        }
        private sealed class Detail
        {
            private readonly StringBuilder _text = new StringBuilder("{");
            public Detail Add(string key, object? value)
            {
                if (_text.Length > 1) _text.Append(',');
                Quote(key); _text.Append(':');
                if (value == null) _text.Append("null");
                else Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                return this;
            }
            private void Quote(string value)
            {
                _text.Append('"');
                foreach (char c in value)
                {
                    if (c == '"' || c == '\\') _text.Append('\\').Append(c);
                    else if (c < 32 || char.IsSurrogate(c)) _text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else _text.Append(c);
                }
                _text.Append('"');
            }
            public string Finish() => _text.Append('}').ToString();
        }
    }
}
