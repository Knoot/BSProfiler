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
}
