using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace BSProfiler
{
    internal sealed class CaptureWriter : IDisposable
    {
        private readonly BlockingCollection<Entry> _queue = new BlockingCollection<Entry>(4096);
        private readonly Thread _thread;
        private readonly List<StreamWriter> _streams = new List<StreamWriter>(13);
        private readonly object _admission = new object();
        private bool _closed;
        private int _disposeStarted;
        private int _dropped;
        private long _accepted, _written, _flushed, _abandoned;
        private Exception? _failure;

        public string DirectoryPath { get; }
        public Exception? Failure => Volatile.Read(ref _failure);
        // Legacy summary field: rejected submissions only. Accepted but unconfirmed
        // records are accounted for separately in writer-status.txt.
        public int DroppedRecords => Volatile.Read(ref _dropped);

        public CaptureWriter(string directory, string frameHeader)
        {
            DirectoryPath = directory;
            try
            {
                Directory.CreateDirectory(directory);
                Open("frames.csv", frameHeader);
                Open("incidents.csv", "start_ms,end_ms,scene,slow_frames,peak_frame,peak_frame_ms,peak_cpu_main_ms,peak_gpu_span_ms,peak_gc_alloc_bytes,threshold_ms");
                Open("summaries.csv", "end_ms,scene,frames,mean_ms,p50_ms,p95_ms,p99_ms,worst_ms,slow_frames,mean_cpu_main_ms,mean_gpu_span_ms,gc_gen0,gc_gen1,gc_gen2,queue_dropped");
                Open("events.csv", "elapsed_ms,kind,detail");
                Open("callback-spikes.csv", "elapsed_ms,frame,scene,frame_ms,scope,assembly,callback,calls,total_ms,max_ms,total_alloc_bytes,max_call_alloc_bytes,gc_crossing_calls,self_ms,no_observed_gc_ms,gc_overlap_ms,method_signature");
                Open("callback-allocations.csv", "end_ms,interval_ms,frame,scene,scope,assembly,callback,calls,total_alloc_bytes,max_call_alloc_bytes,total_ms,gc_crossing_calls");
                Open("memory-operations.csv", "elapsed_ms,frame,scene,thread_id,operation,duration_ms,gc_gen0_delta,gc_gen1_delta,gc_gen2_delta,exception,caller_stack,start_ms,start_frame,start_scene,kind");
                Open("slow-calls.csv", "elapsed_ms,frame,assembly,callback,duration_ms,alloc_bytes,gc_gen0_delta,gc_gen1_delta,gc_gen2_delta,exception,caller_stack,call_id,parent_call_id,parent_callback,depth,self_ms,timing_evidence,start_ms,method_signature");
                Open("memory-trend.csv", "elapsed_ms,utc,frame,scene,scene_visit,reason,mono_used_bytes,mono_reserved_bytes,unity_allocated_bytes,unity_reserved_bytes,working_set_bytes,private_committed_bytes,peak_working_set_bytes,process_sample_age_ms,process_counter_status,mono_delta_bytes,mono_growth_from_start_bytes,private_delta_bytes,private_growth_from_start_bytes,mono_change_since_previous_menu_bytes,private_change_since_previous_menu_bytes,gc_gen0,gc_gen1,gc_gen2,gc_gen0_delta,gc_gen1_delta,gc_gen2_delta");
                Open("mod-memory.csv", "sample_id,start_ms,end_ms,frame,scene,assembly,type,alive_observed_instances,alive_after_observed_gc,destroyed_unity_shells,alive_delta,reference_fields_inspected,reference_fields_omitted,field_read_failures,observation_attempts_dropped");
                Open("mod-fields.csv", "sample_id,elapsed_ms,frame,scene,assembly,owner_type,observed_instance_id,first_observed_ms,alive_after_observed_gc,field,value_type,kind,count,count_delta,payload_bytes,native_object_bytes");
                Open("memory-snapshots.csv", "elapsed_ms,request_frame,request_scene,path,status,duration_ms,file_bytes,detail");
                Open("frame-evidence.csv", "elapsed_ms,frame,scene,frame_ms,root_callback_ms,measured_hook_ms,root_gc_overlap_calls,gc_observed,gc_marker_ms,depth_dropped,evidence");
                _thread = new Thread(WriteLoop) { IsBackground = true, Name = "BSProfiler writer" };
                _thread.Start();
            }
            catch
            {
                // Preserve the original startup exception; attempt every close.
                CloseStreams();
                _queue.Dispose();
                throw;
            }
        }

        private void Open(string name, string header)
        {
            var writer = new StreamWriter(Path.Combine(DirectoryPath, name), false, new UTF8Encoding(false), 65536);
            // Register before writing the header, so a header failure is cleaned up too.
            _streams.Add(writer);
            writer.WriteLine(header);
        }

        public void Frame(string line) => Enqueue(0, line);
        public void Incident(string line) => Enqueue(1, line);
        public void Summary(string line) => Enqueue(2, line);
        public void Event(string line) => Enqueue(3, line);
        public void Callback(string line) => Enqueue(4, line);
        public void Allocation(string line) => Enqueue(5, line);
        public void Memory(string line) => Enqueue(6, line);
        public void SlowCall(string line) => Enqueue(7, line);
        public void MemoryTrend(string line) => Enqueue(8, line);
        public void ModMemory(string line) => Enqueue(9, line);
        public void ModField(string line) => Enqueue(10, line);
        public void Snapshot(string line) => Enqueue(11, line);
        public void FrameEvidence(string line) => Enqueue(12, line);

        private void Enqueue(byte kind, string line)
        {
            // Never wait for another producer or for disk I/O. Admission is serialized
            // only across TryAdd, accounting and closure; contention is a rejection.
            if (!Monitor.TryEnter(_admission))
            {
                Interlocked.Increment(ref _dropped);
                return;
            }
            try
            {
                if (_closed || Failure != null || !_queue.TryAdd(new Entry(kind, line)))
                    Interlocked.Increment(ref _dropped);
                else
                    Interlocked.Increment(ref _accepted);
            }
            finally { Monitor.Exit(_admission); }
        }

        private void CloseAdmission()
        {
            lock (_admission)
            {
                if (_closed) return;
                _closed = true;
                _queue.CompleteAdding();
            }
        }

        private void RememberFailure(Exception ex) => Interlocked.CompareExchange(ref _failure, ex, null);

        private void WriteLoop()
        {
            try
            {
                long lastFlush = Stopwatch.GetTimestamp();
                while (true)
                {
                    // Wake on idle too: a quiet capture must not leave buffered data
                    // indefinitely. No producer calls Flush or touches a stream.
                    if (_queue.TryTake(out Entry entry, 1000))
                    {
                        _streams[entry.Kind].WriteLine(entry.Line);
                        Interlocked.Increment(ref _written);
                    }
                    else if (_queue.IsCompleted) break;

                    long now = Stopwatch.GetTimestamp();
                    if ((now - lastFlush) / (double)Stopwatch.Frequency >= 5)
                    {
                        Flush();
                        lastFlush = now;
                    }
                }
                Flush();
            }
            catch (Exception ex)
            {
                RememberFailure(ex);
            }
            finally
            {
                CloseAdmission();
                // After admission closes, no successful producer can add records.
                // Count queued entries that will never reach a stream, and release them.
                while (_queue.TryTake(out _)) Interlocked.Increment(ref _abandoned);
                CloseStreams();
                _queue.Dispose();
                try
                {
                    File.WriteAllText(Path.Combine(DirectoryPath, "writer-status.txt"), StatusText(), new UTF8Encoding(false));
                }
                catch (Exception ex) { RememberFailure(ex); }
            }
        }

        private void Flush()
        {
            foreach (StreamWriter writer in _streams) writer.Flush();
            // Conservative all-stream checkpoint, not fsync or guaranteed disk durability.
            Interlocked.Exchange(ref _flushed, Interlocked.Read(ref _written));
        }

        private void CloseStreams()
        {
            foreach (StreamWriter writer in _streams)
            {
                try { writer.Dispose(); }
                catch (Exception ex) { RememberFailure(ex); }
            }
        }

        private string StatusText()
        {
            long accepted = Interlocked.Read(ref _accepted);
            long written = Interlocked.Read(ref _written);
            long flushed = Interlocked.Read(ref _flushed);
            return string.Join(Environment.NewLine, new[]
            {
                "status=" + (Failure == null ? "completed" : "failed"),
                "accepted=" + accepted.ToString(CultureInfo.InvariantCulture),
                "rejected=" + DroppedRecords.ToString(CultureInfo.InvariantCulture),
                "write_completed=" + written.ToString(CultureInfo.InvariantCulture),
                "flush_confirmed=" + flushed.ToString(CultureInfo.InvariantCulture),
                "abandoned_queued=" + Interlocked.Read(ref _abandoned).ToString(CultureInfo.InvariantCulture),
                "accepted_unconfirmed=" + Math.Max(0, accepted - flushed).ToString(CultureInfo.InvariantCulture),
                "failure=" + (Failure?.ToString() ?? "none")
            }) + Environment.NewLine;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeStarted, 1) != 0) return;
            CloseAdmission();
            if (!_thread.Join(2000))
            {
                Plugin.Log?.Warn("BSProfiler writer drain exceeded 2 seconds; final status unavailable; accepted=" +
                    Interlocked.Read(ref _accepted) + "; write_completed=" + Interlocked.Read(ref _written) +
                    "; flush_confirmed=" + Interlocked.Read(ref _flushed) + "; rejected=" + DroppedRecords);
                return;
            }
            if (Failure != null) Plugin.Log?.Error("BSProfiler writer failed: " + StatusText());
        }

        public static string Number(double value) => double.IsNaN(value) || double.IsInfinity(value)
            ? ""
            : value.ToString("0.###", CultureInfo.InvariantCulture);

        public static string Csv(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return '"' + value!.Replace("\"", "\"\"") + '"';
        }

        private readonly struct Entry
        {
            public readonly byte Kind;
            public readonly string Line;
            public Entry(byte kind, string line) { Kind = kind; Line = line; }
        }
    }
}
