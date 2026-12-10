using System;
using System.Globalization;

namespace BSProfiler
{
    // Immutable, low-frequency records. Strings are captured on the producer;
    // formatting never reads Unity state or mutable producer fields.
    internal abstract class DiagnosticRecord
    {
        public abstract string Serialize();
    }

    internal sealed class EventRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs;
        private readonly string _kind, _detail;

        public EventRecord(double elapsedMs, string kind, string detail)
        {
            _elapsedMs = elapsedMs;
            _kind = kind;
            _detail = detail;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            CaptureWriter.Csv(_kind), CaptureWriter.Csv(_detail));
    }

    internal sealed class IncidentRecord : DiagnosticRecord
    {
        private readonly double _startMs, _endMs, _peakMs, _cpuMs, _gpuMs, _thresholdMs;
        private readonly string _scene;
        private readonly int _slowFrames, _peakFrame;
        private readonly long _gcBytes;

        public IncidentRecord(double startMs, double endMs, string scene, int slowFrames,
            int peakFrame, double peakMs, double cpuMs, double gpuMs, long gcBytes, double thresholdMs)
        {
            _startMs = startMs; _endMs = endMs; _scene = scene; _slowFrames = slowFrames;
            _peakFrame = peakFrame; _peakMs = peakMs; _cpuMs = cpuMs; _gpuMs = gpuMs;
            _gcBytes = gcBytes; _thresholdMs = thresholdMs;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_startMs),
            CaptureWriter.Number(_endMs), CaptureWriter.Csv(_scene),
            _slowFrames.ToString(CultureInfo.InvariantCulture), _peakFrame.ToString(CultureInfo.InvariantCulture),
            CaptureWriter.Number(_peakMs), CaptureWriter.Number(_cpuMs), CaptureWriter.Number(_gpuMs),
            _gcBytes < 0 ? "" : _gcBytes.ToString(CultureInfo.InvariantCulture), CaptureWriter.Number(_thresholdMs));
    }

    internal sealed class MemoryTrendRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _processAgeMs;
        private readonly DateTime _utc;
        private readonly string _scene, _reason, _processStatus;
        private readonly int _frame, _sceneVisit, _gc0, _gc1, _gc2, _gcDelta0, _gcDelta1, _gcDelta2;
        private readonly long _monoUsed, _monoReserved, _unityAllocated, _unityReserved;
        private readonly long _workingSet, _privateBytes, _peakWorkingSet;
        private readonly long? _monoDelta, _monoGrowth, _privateDelta, _privateGrowth, _menuMonoDelta, _menuPrivateDelta;

        public MemoryTrendRecord(double elapsedMs, DateTime utc, int frame, string scene, int sceneVisit,
            string reason, long monoUsed, long monoReserved, long unityAllocated, long unityReserved,
            long workingSet, long privateBytes, long peakWorkingSet, double processAgeMs, string processStatus,
            long? monoDelta, long? monoGrowth, long? privateDelta, long? privateGrowth,
            long? menuMonoDelta, long? menuPrivateDelta, int gc0, int gc1, int gc2,
            int gcDelta0, int gcDelta1, int gcDelta2)
        {
            _elapsedMs = elapsedMs; _utc = utc; _frame = frame; _scene = scene;
            _sceneVisit = sceneVisit; _reason = reason; _monoUsed = monoUsed; _monoReserved = monoReserved;
            _unityAllocated = unityAllocated; _unityReserved = unityReserved; _workingSet = workingSet;
            _privateBytes = privateBytes; _peakWorkingSet = peakWorkingSet; _processAgeMs = processAgeMs;
            _processStatus = processStatus; _monoDelta = monoDelta; _monoGrowth = monoGrowth;
            _privateDelta = privateDelta; _privateGrowth = privateGrowth;
            _menuMonoDelta = menuMonoDelta; _menuPrivateDelta = menuPrivateDelta;
            _gc0 = gc0; _gc1 = gc1; _gc2 = gc2; _gcDelta0 = gcDelta0; _gcDelta1 = gcDelta1; _gcDelta2 = gcDelta2;
        }

        private static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);
        private static string AbsoluteOrEmpty(long value) => value < 0 ? "" : Integer(value);
        // Negative deltas are real decreases; only a missing baseline is null.
        private static string DeltaOrEmpty(long? value) => value.HasValue ? Integer(value.Value) : "";

        public override string Serialize() => string.Join(",",
            CaptureWriter.Number(_elapsedMs), CaptureWriter.Csv(_utc.ToString("O", CultureInfo.InvariantCulture)),
            Integer(_frame), CaptureWriter.Csv(_scene), Integer(_sceneVisit), CaptureWriter.Csv(_reason),
            Integer(_monoUsed), Integer(_monoReserved), Integer(_unityAllocated), Integer(_unityReserved),
            AbsoluteOrEmpty(_workingSet), AbsoluteOrEmpty(_privateBytes), AbsoluteOrEmpty(_peakWorkingSet),
            CaptureWriter.Number(_processAgeMs), CaptureWriter.Csv(_processStatus),
            DeltaOrEmpty(_monoDelta), DeltaOrEmpty(_monoGrowth), DeltaOrEmpty(_privateDelta), DeltaOrEmpty(_privateGrowth),
            DeltaOrEmpty(_menuMonoDelta), DeltaOrEmpty(_menuPrivateDelta), Integer(_gc0), Integer(_gc1), Integer(_gc2),
            Integer(_gcDelta0), Integer(_gcDelta1), Integer(_gcDelta2));
    }

    internal sealed class MemoryOperationRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _durationMs, _startMs;
        private readonly int _frame, _threadId, _gc0, _gc1, _gc2, _startFrame;
        private readonly string? _scene, _operation, _exception, _stack, _startScene, _kind;

        public MemoryOperationRecord(double elapsedMs, int frame, string scene, int threadId,
            string operation, double durationMs, int gc0, int gc1, int gc2, string? exception,
            string? stack, double startMs, int startFrame, string? startScene, string kind)
        {
            _elapsedMs = elapsedMs; _frame = frame; _scene = scene; _threadId = threadId;
            _operation = operation; _durationMs = durationMs; _gc0 = gc0; _gc1 = gc1; _gc2 = gc2;
            _exception = exception; _stack = stack; _startMs = startMs; _startFrame = startFrame;
            _startScene = startScene; _kind = kind;
        }

        private static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);
        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            Integer(_frame), CaptureWriter.Csv(_scene), Integer(_threadId), CaptureWriter.Csv(_operation),
            CaptureWriter.Number(_durationMs), Integer(_gc0), Integer(_gc1), Integer(_gc2),
            CaptureWriter.Csv(_exception), CaptureWriter.Csv(_stack), CaptureWriter.Number(_startMs),
            Integer(_startFrame), CaptureWriter.Csv(_startScene), CaptureWriter.Csv(_kind));
    }

    internal sealed class SnapshotRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _durationMs;
        private readonly int _frame;
        private readonly string? _scene, _path, _status, _detail;
        private readonly long? _bytes;

        public SnapshotRecord(double elapsedMs, int frame, string scene, string? path,
            string status, double durationMs = double.NaN, long? bytes = null, string? detail = null)
        {
            _elapsedMs = elapsedMs; _frame = frame; _scene = scene; _path = path;
            _status = status; _durationMs = durationMs; _bytes = bytes; _detail = detail;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            _frame.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_scene), CaptureWriter.Csv(_path),
            CaptureWriter.Csv(_status), CaptureWriter.Number(_durationMs),
            _bytes.HasValue ? _bytes.Value.ToString(CultureInfo.InvariantCulture) : "", CaptureWriter.Csv(_detail));
    }
}
