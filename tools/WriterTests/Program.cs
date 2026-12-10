using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace BSProfiler
{
    // Only the logging boundary is replaced; the writer runs unchanged.
    internal static class Plugin
    {
        public static readonly TestLogger Log = new TestLogger();
    }
    internal sealed class TestLogger
    {
        public void Warn(string text) => Console.WriteLine("WARN: " + text);
        public void Error(string text) => Console.WriteLine("ERROR: " + text);
    }

    internal static class Program
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const int Capacity = 4096, FramePool = 4098, SummaryPool = 7;

        private static int Main(string[] args)
        {
            string root = Path.Combine(args.Length == 0 ? Path.GetTempPath() : Path.GetFullPath(args[0]),
                "BSProfiler-writer-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Console.WriteLine("Artifacts: " + root);
            Console.WriteLine("Runtime: " + Environment.Version);
            int failed = 0;
            foreach (var test in new (string Name, Action<string> Run)[]
            {
                ("startup-failure", StartupFailure), ("queue-full", QueueFull),
                ("write-failure", WriteFailure), ("flush-failure", FlushFailure)
            })
            {
                try { test.Run(Path.Combine(root, test.Name)); Console.WriteLine("PASS " + test.Name); }
                catch (Exception ex) { failed++; Console.WriteLine("FAIL " + test.Name + ": " + ex); }
            }
            string result = "RESULT " + (4 - failed) + "/4 passed";
            File.WriteAllText(Path.Combine(root, "result.txt"), result + Environment.NewLine);
            Console.WriteLine(result);
            return failed == 0 ? 0 : 1;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static T Field<T>(CaptureWriter writer, string name) =>
            (T)typeof(CaptureWriter).GetField(name, PrivateInstance)!.GetValue(writer)!;

        // A test-only diagnostic record enters the real admission path. The worker
        // blocks inside Serialize until released, so queue capacity is reproducible.
        private static void AdmitGate(CaptureWriter writer, GateRecord gate)
        {
            Type entry = typeof(CaptureWriter).GetNestedType("Entry", BindingFlags.NonPublic)!;
            object item = Activator.CreateInstance(entry, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new object[] { (byte)3, gate }, CultureInfo.InvariantCulture)!;
            MethodInfo enqueue = typeof(CaptureWriter).GetMethod("Enqueue", PrivateInstance, null, new[] { entry }, null)!;
            Check((bool)enqueue.Invoke(writer, new[] { item })!, "gate admission failed");
            Check(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "worker did not enter gate");
        }

        private static void Finish(CaptureWriter writer, GateRecord gate)
        {
            gate.Release.Set();
            writer.Dispose();
            Check(Field<Thread>(writer, "_thread").Join(10000), "worker failed to terminate");
        }

        private static Dictionary<string, string> Status(string dir) => File.ReadLines(Path.Combine(dir, "writer-status.txt"))
            .Where(line => line.Contains("=")).Select(line => line.Split(new[] { '=' }, 2))
            .GroupBy(pair => pair[0]).ToDictionary(group => group.Key, group => group.First()[1]);

        private static void Expect(Dictionary<string, string> status, string key, long value) =>
            Check(status.TryGetValue(key, out string actual) && actual == value.ToString(CultureInfo.InvariantCulture),
                key + ": expected " + value + ", got " + actual);

        private static void CheckPools(CaptureWriter writer)
        {
            var frames = Field<ConcurrentQueue<FrameRecord>>(writer, "_framePool").ToArray();
            var summaries = Field<ConcurrentQueue<SummaryRecord>>(writer, "_summaryPool").ToArray();
            Check(frames.Length == FramePool && frames.Distinct().Count() == FramePool, "frame pool lost or duplicated records");
            Check(summaries.Length == SummaryPool && summaries.Distinct().Count() == SummaryPool, "summary pool lost or duplicated records");
        }

        private static void StartupFailure(string dir)
        {
            Directory.CreateDirectory(Path.Combine(dir, "events.csv"));
            bool failed = false;
            try { using (var writer = new CaptureWriter(dir, "test-header", 0)) { } }
            catch (IOException) { failed = true; }
            catch (UnauthorizedAccessException) { failed = true; }
            Check(failed, "expected constructor to fail opening events.csv");
            foreach (string name in new[] { "frames.csv", "incidents.csv", "summaries.csv" })
                using (File.Open(Path.Combine(dir, name), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }

        private static FrameRecord RentFrame(CaptureWriter writer) => writer.RentFrame() ?? throw new InvalidOperationException("unexpected empty frame pool");
        private static SummaryRecord RentSummary(CaptureWriter writer) => writer.RentSummary() ?? throw new InvalidOperationException("unexpected empty summary pool");

        private static void QueueFrame(CaptureWriter writer, int number, string scene = "test")
        {
            FrameRecord frame = RentFrame(writer);
            frame.Frame = number; frame.FrameMs = 6; frame.Scene = scene;
            if (!writer.Frame(frame)) { writer.ReturnFrame(frame); throw new InvalidOperationException("expected frame admission"); }
        }

        private static void QueueSummary(CaptureWriter writer)
        {
            SummaryRecord summary = RentSummary(writer);
            summary.Used = 1; summary.Samples[0] = 6; summary.Frames = 1; summary.Scene = "test";
            if (!writer.Summary(summary)) { writer.ReturnSummary(summary); throw new InvalidOperationException("expected summary admission"); }
        }

        private static void QueueFull(string dir)
        {
            using var gate = new GateRecord("0,\"test\",\"gate\"");
            using var writer = new CaptureWriter(dir, "test-header", 0);
            try
            {
                AdmitGate(writer, gate);
                for (int i = 0; i < Capacity - 1; i++) QueueFrame(writer, i);
                QueueSummary(writer);
                FrameRecord frame = RentFrame(writer);
                bool frameAccepted = writer.Frame(frame);
                if (!frameAccepted) writer.ReturnFrame(frame);
                Check(!frameAccepted, "full queue accepted a frame");
                SummaryRecord summary = RentSummary(writer);
                bool summaryAccepted = writer.Summary(summary);
                if (!summaryAccepted) writer.ReturnSummary(summary);
                Check(!summaryAccepted, "full queue accepted a summary");
                writer.Event(0, "test", "must reject");
                Check(writer.DroppedRecords == 3, "expected three queue-full rejections");
            }
            finally { Finish(writer, gate); }
            var s = Status(dir);
            Check(s["status"] == "completed" && writer.Failure == null, "writer did not drain cleanly");
            Expect(s, "accepted", Capacity + 1); Expect(s, "rejected", 3);
            Expect(s, "write_completed", Capacity + 1); Expect(s, "flush_confirmed", Capacity + 1);
            Expect(s, "abandoned_queued", 0); Expect(s, "accepted_unconfirmed", 0);
            Expect(s, "frame_pool_exhausted", 0); Expect(s, "summary_pool_exhausted", 0);
            Check(File.ReadLines(Path.Combine(dir, "frames.csv")).Count() == Capacity, "frame row count mismatch");
            Check(File.ReadLines(Path.Combine(dir, "summaries.csv")).Count() == 2, "summary row count mismatch");
            Check(File.ReadLines(Path.Combine(dir, "events.csv")).Count() == 2, "event row count mismatch");
            CheckPools(writer);
            writer.Event(0, "test", "after close");
            Check(writer.DroppedRecords == 4, "late submission was not rejected");
        }

        // The gate is serializing an event and already holds streams[3] as the
        // WriteLine receiver. Replace the frame stream instead, which the worker
        // has not accessed yet. The gate must complete before the faulted frame.
        private static void InjectFault(CaptureWriter writer, bool failWrite)
        {
            var streams = Field<List<StreamWriter>>(writer, "_streams");
            streams[0].Dispose();
            streams[0] = new StreamWriter(new FaultStream(failWrite), new UTF8Encoding(false), 128);
        }

        private static void WriteFailure(string dir)
        {
            using var gate = new GateRecord("0,\"test\",\"gate\"");
            using var writer = new CaptureWriter(dir, "test-header", 0);
            try
            {
                AdmitGate(writer, gate);
                InjectFault(writer, true);
                QueueFrame(writer, 1, new string('x', 1024)); // Exceed the StreamWriter buffer.
                QueueFrame(writer, 2); QueueSummary(writer);
            }
            finally { Finish(writer, gate); }
            var s = Status(dir);
            Check(s["status"] == "failed" && writer.Failure is IOException ex && ex.Message == "injected write failure",
                "injected write failure not recorded");
            Expect(s, "accepted", 4); Expect(s, "write_completed", 1);
            // A periodic flush may have confirmed the gate before the failing frame.
            long flushed = long.Parse(s["flush_confirmed"], CultureInfo.InvariantCulture);
            Check(flushed == 0 || flushed == 1, "unexpected flush count before write failure");
            Expect(s, "abandoned_queued", 2); Expect(s, "accepted_unconfirmed", 4 - flushed);
            CheckPools(writer);
            writer.Event(0, "test", "after failure");
            Check(writer.DroppedRecords == 1, "submission after failure was not rejected");
        }

        private static void FlushFailure(string dir)
        {
            using var gate = new GateRecord("0,\"test\",\"gate\"");
            using var writer = new CaptureWriter(dir, "test-header", 0);
            try { AdmitGate(writer, gate); InjectFault(writer, false); QueueFrame(writer, 1); }
            finally { Finish(writer, gate); }
            var s = Status(dir);
            Check(s["status"] == "failed" && writer.Failure is IOException ex && ex.Message == "injected flush failure",
                "injected flush failure not recorded");
            Expect(s, "accepted", 2); Expect(s, "write_completed", 2);
            long flushed = long.Parse(s["flush_confirmed"], CultureInfo.InvariantCulture);
            Check(flushed == 0 || flushed == 1, "faulted frame was incorrectly confirmed");
            Expect(s, "abandoned_queued", 0); Expect(s, "accepted_unconfirmed", 2 - flushed);
            CheckPools(writer);
        }

        private sealed class GateRecord : DiagnosticRecord, IDisposable
        {
            public readonly ManualResetEventSlim Entered = new ManualResetEventSlim(false);
            public readonly ManualResetEventSlim Release = new ManualResetEventSlim(false);
            private readonly string _line;
            public GateRecord(string line) => _line = line;
            public override string Serialize()
            {
                Entered.Set();
                if (!Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("test gate timed out");
                return _line;
            }
            public void Dispose() { Entered.Dispose(); Release.Dispose(); }
        }

        private sealed class FaultStream : MemoryStream
        {
            private readonly bool _failWrite;
            public FaultStream(bool failWrite) => _failWrite = failWrite;
            public override void Write(byte[] buffer, int offset, int count)
            {
                if (_failWrite) throw new IOException("injected write failure");
                base.Write(buffer, offset, count);
            }
            public override void Flush()
            {
                // Empty periodic flushes before the test frame must succeed.
                if (!_failWrite && Length > 0) throw new IOException("injected flush failure");
                base.Flush();
            }
        }
    }
}
