using System;
using System.Globalization;

namespace BSProfiler
{
    // Main-thread-owned until successful queue admission, then writer-owned.
    // Sort only the populated prefix, preserving schema-7 nearest-rank semantics.
    internal sealed class SummaryRecord
    {
        public readonly double[] Samples = new double[4096];
        public int Used, Frames, SlowFrames, Gc0, Gc1, Gc2, QueueDropped;
        public double EndMs, MeanMs, WorstMs, MeanCpuMs, MeanGpuMs;
        public string Scene = "";

        public string Serialize()
        {
            Array.Sort(Samples, 0, Used);
            return string.Join(",", CaptureWriter.Number(EndMs), CaptureWriter.Csv(Scene),
                Integer(Frames), CaptureWriter.Number(MeanMs),
                Percentile(0.50), Percentile(0.95), Percentile(0.99), CaptureWriter.Number(WorstMs),
                Integer(SlowFrames), CaptureWriter.Number(MeanCpuMs), CaptureWriter.Number(MeanGpuMs),
                Integer(Gc0), Integer(Gc1), Integer(Gc2), Integer(QueueDropped));
        }

        private string Percentile(double quantile) => Used == 0 ? "" :
            CaptureWriter.Number(Samples[Math.Min(Used - 1, (int)Math.Ceiling(Used * quantile) - 1)]);

        private static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
