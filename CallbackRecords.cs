using System.Globalization;

namespace BSProfiler
{
    // Copy all sample values before the producer resets its frame/window counters.
    // No Sample, Unity object, or mutable producer state is retained by the writer.
    internal sealed class CallbackSpikeRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _frameMs, _totalMs, _maxMs, _selfMs, _noGcMs, _gcMs;
        private readonly int _frame, _calls, _crossings;
        private readonly long? _bytes, _maxBytes;
        private readonly string _scene, _scope, _assembly, _callback;
        private readonly string? _signature;

        public CallbackSpikeRecord(double elapsedMs, int frame, string scene, double frameMs, string scope,
            string assembly, string callback, int calls, double totalMs, double maxMs, long? bytes, long? maxBytes,
            int crossings, double selfMs, double noGcMs, double gcMs, string? signature)
        {
            _elapsedMs = elapsedMs; _frame = frame; _scene = scene; _frameMs = frameMs; _scope = scope;
            _assembly = assembly; _callback = callback; _calls = calls; _totalMs = totalMs; _maxMs = maxMs;
            _bytes = bytes; _maxBytes = maxBytes; _crossings = crossings; _selfMs = selfMs;
            _noGcMs = noGcMs; _gcMs = gcMs; _signature = signature;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            _frame.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_scene), CaptureWriter.Number(_frameMs), _scope,
            CaptureWriter.Csv(_assembly), CaptureWriter.Csv(_callback), _calls.ToString(CultureInfo.InvariantCulture),
            CaptureWriter.Number(_totalMs), CaptureWriter.Number(_maxMs),
            _bytes?.ToString(CultureInfo.InvariantCulture) ?? "", _maxBytes?.ToString(CultureInfo.InvariantCulture) ?? "",
            _crossings.ToString(CultureInfo.InvariantCulture), CaptureWriter.Number(_selfMs),
            CaptureWriter.Number(_noGcMs), CaptureWriter.Number(_gcMs), CaptureWriter.Csv(_signature));
    }

    internal sealed class CallbackAllocationRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _intervalMs, _totalMs;
        private readonly int _frame, _calls, _crossings;
        private readonly long _bytes, _maxBytes;
        private readonly string _scene, _scope, _assembly, _callback;

        public CallbackAllocationRecord(double elapsedMs, double intervalMs, int frame, string scene, string scope,
            string assembly, string callback, int calls, long bytes, long maxBytes, double totalMs, int crossings)
        {
            _elapsedMs = elapsedMs; _intervalMs = intervalMs; _frame = frame; _scene = scene; _scope = scope;
            _assembly = assembly; _callback = callback; _calls = calls; _bytes = bytes; _maxBytes = maxBytes;
            _totalMs = totalMs; _crossings = crossings;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs), CaptureWriter.Number(_intervalMs),
            _frame.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_scene), _scope,
            CaptureWriter.Csv(_assembly), CaptureWriter.Csv(_callback), _calls.ToString(CultureInfo.InvariantCulture),
            _bytes.ToString(CultureInfo.InvariantCulture), _maxBytes.ToString(CultureInfo.InvariantCulture),
            CaptureWriter.Number(_totalMs), _crossings.ToString(CultureInfo.InvariantCulture));
    }

    internal sealed class FrameEvidenceRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _frameMs, _rootMs, _hookMs, _gcMarkerMs;
        private readonly int _frame;
        private readonly long _crossings, _depthDropped;
        private readonly bool _observedGc;
        private readonly string _scene;

        public FrameEvidenceRecord(double elapsedMs, int frame, string scene, double frameMs, double rootMs,
            double hookMs, long crossings, bool observedGc, double gcMarkerMs, long depthDropped)
        {
            _elapsedMs = elapsedMs; _frame = frame; _scene = scene; _frameMs = frameMs; _rootMs = rootMs;
            _hookMs = hookMs; _crossings = crossings; _observedGc = observedGc; _gcMarkerMs = gcMarkerMs;
            _depthDropped = depthDropped;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            _frame.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_scene), CaptureWriter.Number(_frameMs),
            CaptureWriter.Number(_rootMs), CaptureWriter.Number(_hookMs), _crossings.ToString(CultureInfo.InvariantCulture),
            _observedGc ? "1" : "0", CaptureWriter.Number(_gcMarkerMs), _depthDropped.ToString(CultureInfo.InvariantCulture),
            _observedGc || _crossings > 0 ? "GC overlap; do not assign whole span to mod" :
                "Compare root spans; uncovered native/game/background/wait work possible");
    }
}
