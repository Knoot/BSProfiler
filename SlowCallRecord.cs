using System.Globalization;

namespace BSProfiler
{
    // Capture stack text and all timing endpoints on the producer. The writer
    // receives only immutable strings and scalar values, never the live call state.
    internal sealed class SlowCallRecord : DiagnosticRecord
    {
        private readonly double _elapsedMs, _durationMs, _selfMs, _startMs;
        private readonly int _frame, _gc0, _gc1, _gc2, _depth;
        private readonly long _callId;
        private readonly long? _bytes, _parentCallId;
        private readonly bool _crossing;
        private readonly string _assembly, _callback, _stack;
        private readonly string? _exception, _parentCallback, _signature;

        public SlowCallRecord(double elapsedMs, int frame, string assembly, string callback,
            double durationMs, long? bytes, int gc0, int gc1, int gc2, string? exception,
            string stack, long callId, long? parentCallId, string? parentCallback, int depth,
            double selfMs, bool crossing, double startMs, string? signature)
        {
            _elapsedMs = elapsedMs; _frame = frame; _assembly = assembly; _callback = callback;
            _durationMs = durationMs; _bytes = bytes; _gc0 = gc0; _gc1 = gc1; _gc2 = gc2;
            _exception = exception; _stack = stack; _callId = callId; _parentCallId = parentCallId;
            _parentCallback = parentCallback; _depth = depth; _selfMs = selfMs; _crossing = crossing;
            _startMs = startMs; _signature = signature;
        }

        public override string Serialize() => string.Join(",", CaptureWriter.Number(_elapsedMs),
            _frame.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_assembly), CaptureWriter.Csv(_callback),
            CaptureWriter.Number(_durationMs), _bytes?.ToString(CultureInfo.InvariantCulture) ?? "",
            _gc0.ToString(CultureInfo.InvariantCulture), _gc1.ToString(CultureInfo.InvariantCulture),
            _gc2.ToString(CultureInfo.InvariantCulture), CaptureWriter.Csv(_exception), CaptureWriter.Csv(_stack),
            _callId.ToString(CultureInfo.InvariantCulture), _parentCallId?.ToString(CultureInfo.InvariantCulture) ?? "",
            CaptureWriter.Csv(_parentCallback), _depth.ToString(CultureInfo.InvariantCulture), CaptureWriter.Number(_selfMs),
            _crossing ? "gc-overlap: allocation caller unknown" : "no observed GC; unhooked descendants included",
            CaptureWriter.Number(_startMs), CaptureWriter.Csv(_signature));
    }
}
