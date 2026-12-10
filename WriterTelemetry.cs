using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BSProfiler
{
    // Worker-owned diagnostics. No Unity API, producer-side timing or extra queue rows.
    internal sealed class WriterTelemetry
    {
        private long _start, _end, _cpuStart = -1, _cpuEnd = -1;
        private long _allocStart = -1, _allocEnd = -1;
        private long _nextQueueSample, _queueSamples, _queueSum;
        private int _queueMax;
        private long _recordTicks, _flushTicks, _frameRows;

        public void Start()
        {
            _start = Stopwatch.GetTimestamp();
            _nextQueueSample = _start;
            _cpuStart = ThreadCpuTicks();
            _allocStart = ProbeAllocationCounter();
        }

        public void SampleQueue(long now, int depth)
        {
            _nextQueueSample = now + Stopwatch.Frequency;
            _queueSamples++;
            _queueSum += depth;
            _queueMax = Math.Max(_queueMax, depth);
        }

        public bool QueueSampleDue(long now) => now >= _nextQueueSample;
        public void RecordCompleted(bool frame) { if (frame) _frameRows++; }
        public void AddRecordTicks(long ticks) => _recordTicks += ticks;
        public void AddFlushTicks(long ticks) => _flushTicks += ticks;

        public void Stop()
        {
            _allocEnd = ReadAllocatedBytes();
            _cpuEnd = ThreadCpuTicks();
            _end = Stopwatch.GetTimestamp();
        }

        public string StatusText()
        {
            return string.Join(Environment.NewLine, new[]
            {
                "worker_wall_ms=" + Number(Milliseconds(_end - _start)),
                "worker_cpu_ms=" + Number(_cpuStart >= 0 && _cpuEnd >= _cpuStart ? (_cpuEnd - _cpuStart) / 10000.0 : double.NaN),
                "worker_cpu_source=Windows GetThreadTimes (kernel+user; empty if unavailable)",
                "worker_record_elapsed_ms=" + Number(Milliseconds(_recordTicks)),
                "worker_flush_elapsed_ms=" + Number(Milliseconds(_flushTicks)),
                "worker_managed_alloc_bytes=" + (_allocStart >= 0 && _allocEnd >= _allocStart ? Integer(_allocEnd - _allocStart) : ""),
                "worker_frame_rows_written=" + Integer(_frameRows),
                "queue_sample_count=" + Integer(_queueSamples),
                "queue_depth_sampled_mean=" + Number(_queueSamples > 0 ? (double)_queueSum / _queueSamples : double.NaN),
                "queue_depth_sampled_max=" + (_queueSamples > 0 ? Integer(_queueMax) : "")
            });
        }

        private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        private static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Number(double value) => CaptureWriter.Number(value);

        private static long ReadAllocatedBytes()
        {
            try { return AllocationDiagnostics.AllocatedBytes(); }
            catch (Exception) { return -1; }
        }

        private static long ProbeAllocationCounter()
        {
            long before = ReadAllocatedBytes();
            if (before < 0) return -1;
            byte[] probe = new byte[4096];
            long after = ReadAllocatedBytes();
            GC.KeepAlive(probe);
            return after >= before && after - before >= probe.Length ? after : -1;
        }

        private static long ThreadCpuTicks()
        {
            try
            {
                // FILETIME values are 64-bit counts of 100 ns units. The current-thread
                // pseudo-handle needs no CloseHandle and never crosses threads.
                return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user)
                    ? kernel + user : -1;
            }
            catch (Exception) { return -1; }
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit,
            out long kernel, out long user);
    }
}
