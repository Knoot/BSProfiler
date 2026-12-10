using System.Globalization;
using System.Text;

namespace BSProfiler
{
    // Ownership moves from main thread to writer on successful admission.
    // Only plain values and a scene string cross the thread boundary; no Unity objects.
    internal sealed class FrameRecord
    {
        public double ElapsedMs, FrameMs, RefreshHz, BudgetMs, CpuMs, GpuMs;
        public double XrAppGpuMs, XrCompositorGpuMs, XrMotionToPhotonMs;
        public double PreviousProfilerMs, UpdateToLateMs, LateToUpdateMs;
        public int Frame, XrDroppedFrames, XrPresentCount, Gc0, Gc1, Gc2, DetailsDropped;
        public long MonoUsedBytes, TotalAllocatedBytes, WorkingSetBytes, AllocationDelta, PreviousProfilerBytes;
        public bool Focused;
        public string Scene = "";
        public readonly long[] Markers;

        public FrameRecord(int markerCount) => Markers = new long[markerCount];

        // Schema 7 column order and missing-value conventions are unchanged.
        // Called exclusively by CaptureWriter on its worker thread.
        public void Serialize(StringBuilder line)
        {
            line.Clear();
            line.Append(CaptureWriter.Number(ElapsedMs)).Append(',').Append(Integer(Frame)).Append(',')
                .Append(CaptureWriter.Csv(Scene)).Append(',').Append(Focused ? '1' : '0').Append(',')
                .Append(CaptureWriter.Number(FrameMs)).Append(',')
                .Append(CaptureWriter.Number(1000.0 / FrameMs)).Append(',')
                .Append(CaptureWriter.Number(RefreshHz)).Append(',')
                .Append(CaptureWriter.Number(BudgetMs)).Append(',')
                .Append(CaptureWriter.Number(CpuMs)).Append(',')
                .Append(CaptureWriter.Number(GpuMs)).Append(',')
                .Append(CaptureWriter.Number(XrAppGpuMs)).Append(',')
                .Append(CaptureWriter.Number(XrCompositorGpuMs)).Append(',')
                .Append(OptionalInteger(XrDroppedFrames)).Append(',')
                .Append(OptionalInteger(XrPresentCount)).Append(',')
                .Append(CaptureWriter.Number(XrMotionToPhotonMs)).Append(',')
                .Append(Integer(MonoUsedBytes)).Append(',').Append(Integer(TotalAllocatedBytes)).Append(',')
                .Append(OptionalInteger(WorkingSetBytes)).Append(',')
                .Append(Integer(Gc0)).Append(',').Append(Integer(Gc1)).Append(',').Append(Integer(Gc2)).Append(',')
                .Append(OptionalInteger(AllocationDelta)).Append(',')
                .Append(CaptureWriter.Number(PreviousProfilerMs)).Append(',')
                .Append(OptionalInteger(PreviousProfilerBytes)).Append(',')
                .Append(CaptureWriter.Number(UpdateToLateMs)).Append(',')
                .Append(CaptureWriter.Number(LateToUpdateMs)).Append(',')
                .Append(Integer(DetailsDropped));
            foreach (long value in Markers)
                line.Append(',').Append(OptionalInteger(value));
        }

        private static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);
        private static string OptionalInteger(long value) => value < 0 ? "" : Integer(value);
    }
}
