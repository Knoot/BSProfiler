using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using IPA.Loader;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using Debug = UnityEngine.Debug;

namespace BSProfiler
{
    internal sealed class ProfilerBehaviour : MonoBehaviour
    {
        private static readonly HashSet<string> WantedMarkers = new HashSet<string>(StringComparer.Ordinal)
        {
            "GC Allocated In Frame", "GC Used Memory", "GC Reserved Memory", "System Used Memory",
            "Profiler Used Memory", "CPU Total Frame Time", "CPU Render Thread Frame Time",
            "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count", "Vertices Count",
            "PlayerLoop", "BehaviourUpdate", "ScriptRunBehaviourUpdate", "ScriptRunBehaviourLateUpdate",
            "ScriptRunBehaviourFixedUpdate", "ScriptRunDelayedTasks", "Camera.Render",
            "RenderPipelineManager.DoRenderLoop_Internal", "Physics.Simulate", "Physics.ProcessReports",
            "Canvas.BuildBatch", "UI.CanvasUpdate", "Gfx.WaitForPresentOnGfxThread",
            "Gfx.WaitForRenderThread", "WaitForTargetFPS", "GC.Collect", "XR.WaitForGPU"
        };

        private readonly List<Metric> _metrics = new List<Metric>();
        private readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();
        private SummaryRecord _summaryWindow = new SummaryRecord();
        private ProfilerRecorder _cpuRecorder;
        private ProfilerRecorder _gpuRecorder;
        private CaptureWriter? _writer;
        private BeatmapSelectionObserver? _selectionObserver;
        private bool _selectionObserverInitAttempted;
        private CallbackProfiler? _callbackProfiler;
        private MemoryDiagnostics? _memoryDiagnostics;
        private MemoryTracker? _memoryTracker;
        private Process? _process;
        private XRDisplaySubsystem? _display;
        private long _startTicks;
        private DateTime _startUtc;
        private long _lastFrameTicks;
        private long _lastLateTicks;
        private long _lastAllocatedBytes = -1;
        private readonly int[] _frameGcCounts = new int[3];
        private double _previousProfilerMs;
        private long _previousProfilerBytes = -1;
        private double _nextSystemSampleMs;
        private double _nextSummaryMs = 10000;
        private string _scene = "";
        private string _lastWriterError = "";
        private long _monoUsedBytes;
        private long _totalAllocatedBytes;
        private long _workingSetBytes = -1;
        private float _refreshHz = 90f;
        private int _windowUsed;
        private int _windowFrames;
        private int _windowSlowFrames;
        private double _windowSum;
        private double _windowWorst;
        private double _windowCpuSum;
        private int _windowCpuCount;
        private double _windowGpuSum;
        private int _windowGpuCount;
        private readonly int[] _lastGcCounts = new int[3];
        private int _incidentSlowFrames;
        private double _incidentStartMs;
        private double _incidentLastSlowMs;
        private double _incidentPeakMs;
        private double _incidentPeakCpuMs;
        private double _incidentPeakGpuMs;
        private long _incidentPeakGcBytes;
        private double _incidentThresholdMs;
        private int _incidentPeakFrame;
        private string _incidentScene = "";
        private bool _stopped;
        private string? _captureDirectory;
        private bool _callbackTracing;
        private GameplaySessionObserver? _gameplaySession;
        private bool _gameplaySessionInitAttempted;
        private ManualStutterMarker? _manualStutterMarker;
        private string _manualStutterStatus = "disabled (not configured)";
        private readonly List<EventRecord> _startupEvents = new List<EventRecord>();

        private void Awake()
        {
            try
            {
                _process = Process.GetCurrentProcess();
                _startUtc = DateTime.UtcNow;
                _startTicks = Stopwatch.GetTimestamp();
                _lastFrameTicks = 0;
                _scene = SceneManager.GetActiveScene().name;
                string root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
                string directory = Path.Combine(root, "UserData", "BSProfiler", _startUtc.ToString("yyyyMMdd-HHmmss") + "-" + _process.Id);
                Directory.CreateDirectory(directory);
                _captureDirectory = directory;
                bool full = Plugin.Mode == CaptureMode.Full;
                bool targeted = Plugin.Mode == CaptureMode.Targeted;
                _callbackTracing = full || targeted;
                bool memoryDiagnostics = Plugin.Mode == CaptureMode.Memory || full || (targeted && Plugin.TargetedMemory);
                bool retention = full || (targeted && Plugin.TargetedRetention);
                Plugin.Log?.Info("BSProfiler bootstrap started");
                StartupPhase("recorder-discovery", () => DiscoverMetrics(directory));
                StartupPhase("frame-recorders", () =>
                {
                    _cpuRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
                    _gpuRecorder = new ProfilerRecorder("GPU Frame Time", options: ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
                });
                StartupPhase("capture-writer", () => _writer = new CaptureWriter(directory, FrameHeader(), _metrics.Count));
                StartupPhase("manual-stutter-input", () => _manualStutterMarker = ManualStutterMarker.Load(
                    Path.Combine(root, "UserData", "BSProfiler"), out _manualStutterStatus));
                StartupPhase("memory-tracker", () => _memoryTracker = new MemoryTracker(_writer!, _startTicks, _startUtc, retention, memoryDiagnostics));
                if (_callbackTracing)
                    StartupPhase("callback-setup", () => _callbackProfiler = new CallbackProfiler(directory, root, _writer!, _startTicks, _memoryTracker!.Retention));
                if (memoryDiagnostics)
                    StartupPhase("memory-parser-hooks", () => _memoryDiagnostics = new MemoryDiagnostics(_writer!, _startTicks));
                foreach (EventRecord row in _startupEvents) _writer!.Event(row);
                _startupEvents.Clear();
                WriteSession(directory);
                Plugin.Log?.Info(_callbackTracing
                    ? "BSProfiler " + Plugin.Mode + " callback tracing explicitly enabled; incremental hook installation adds CPU and GC overhead"
                    : "BSProfiler " + Plugin.Mode + " capture; callback instrumentation disabled");
                Plugin.Log?.Info("BSProfiler memory hooks: " + (_memoryDiagnostics?.HookCount ?? 0) + " installed, " + (_memoryDiagnostics?.FailedCount ?? 0) + " failed");
                if (!AllocationDiagnostics.AllocationCounterAvailable)
                    Plugin.Log?.Warn("BSProfiler allocation readings unavailable: " + AllocationDiagnostics.AllocationCounterStatus);
                for (int generation = 0; generation < 3; generation++)
                {
                    _lastGcCounts[generation] = GC.CollectionCount(generation);
                    _frameGcCounts[generation] = _lastGcCounts[generation];
                }
                SceneManager.activeSceneChanged += SceneChanged;
                SceneManager.sceneLoaded += SceneLoaded;
                SceneManager.sceneUnloaded += SceneUnloaded;
                Application.logMessageReceivedThreaded += LogReceived;
                Plugin.Log?.Info("BSProfiler capture: " + directory);
                if (_callbackTracing) StartCoroutine(_callbackProfiler!.InstallRoutine(() =>
                {
                    if (_stopped) return;
                    WriteSession(directory);
                    Plugin.Log?.Info("BSProfiler callback hooks: " + _callbackProfiler.HookCount + " installed, " +
                        _callbackProfiler.FailedCount + " failed; complete=" + _callbackProfiler.InstallationComplete);
                }));
            }
            catch (Exception ex)
            {
                Plugin.Log?.Error("BSProfiler could not start: " + ex);
                StopCapture();
                enabled = false;
            }
        }

        private void StartupPhase(string name, Action work)
        {
            long start = Stopwatch.GetTimestamp();
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            long heap = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            try { work(); }
            finally
            {
                long end = Stopwatch.GetTimestamp();
                _startupEvents.Add(new EventRecord((end - _startTicks) * 1000.0 / Stopwatch.Frequency,
                    "startup-phase", name + "; start_ms=" + CaptureWriter.Number((start - _startTicks) * 1000.0 / Stopwatch.Frequency) +
                    "; work_ms=" + CaptureWriter.Number((end - start) * 1000.0 / Stopwatch.Frequency) +
                    "; managed_heap_delta_bytes=" + (UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - heap) +
                    "; gc_delta=" + (GC.CollectionCount(0) - gc0) + "/" + (GC.CollectionCount(1) - gc1) + "/" + (GC.CollectionCount(2) - gc2)));
            }
        }

        private void DiscoverMetrics(string directory)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var catalog = new StringBuilder("category,name,unit,flags\n");
            foreach (ProfilerRecorderHandle handle in handles)
            {
                var description = ProfilerRecorderHandle.GetDescription(handle);
                string name = description.Name;
                catalog.Append(CaptureWriter.Csv(description.Category.ToString())).Append(',')
                    .Append(CaptureWriter.Csv(name)).Append(',')
                    .Append(CaptureWriter.Csv(description.UnitType.ToString())).Append(',')
                    .Append(CaptureWriter.Csv(description.Flags.ToString())).AppendLine();
                if (!WantedMarkers.Contains(name) || _metrics.Any(metric => metric.Name == name))
                    continue;
                var recorder = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
                if (recorder.Valid)
                    _metrics.Add(new Metric(name, description.UnitType.ToString(), recorder));
                else
                    recorder.Dispose();
            }
            File.WriteAllText(Path.Combine(directory, "available-markers.csv"), catalog.ToString(), new UTF8Encoding(false));
        }

        private void WriteSession(string directory)
        {
            var session = new StringBuilder();
            session.AppendLine("BSProfiler 0.1.0");
            session.AppendLine("UTC start: " + _startUtc.ToString("O"));
            session.AppendLine("Capture schema: 7");
            session.AppendLine("Profiling mode: " + Plugin.Mode);
            session.AppendLine("Profiling mode source: " + Plugin.ModeSource);
            session.AppendLine("Gameplay session observer: " + (_gameplaySession?.Status ?? (_gameplaySessionInitAttempted ? "unavailable" : "waiting for MainMenu")));
            session.AppendLine("Gameplay attempt events: JSON detail in events.csv; observed standard transition binding and result, not a replay or exact audio start.");
            session.AppendLine("Manual stutter input: " + _manualStutterStatus);
            session.AppendLine("Manual stutter markers are observed input timestamps, not measured stutter onset; no live incident analysis or input suppression.");
            session.AppendLine("Manual stutter input gated by GameCore and running XR display, not desktop focus; input state changes in events.csv.");
            session.AppendLine("XR metrics are raw provider-reported values; success/zero does not establish validity. Verify compositor timings and counters against runtime telemetry.");
            session.AppendLine("Memory/parser instrumentation enabled: " + (_memoryDiagnostics != null));
            session.AppendLine("Callback receiver retention enabled: " + (_memoryTracker?.Retention != null));
            session.AppendLine("Snapshot requests enabled: " + (_memoryTracker?.SnapshotRequestsEnabled ?? false));
            session.AppendLine("Unity development build: " + UnityEngine.Debug.isDebugBuild);
            session.AppendLine("Full callback tracing enabled: " + (Plugin.Mode == CaptureMode.Full));
            session.AppendLine("Callback tracing enabled: " + _callbackTracing);
            if (Plugin.Mode == CaptureMode.Targeted)
                session.AppendLine("Targeted callback assemblies: " + string.Join(", ", Plugin.TargetedAssemblies!.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)));
            if (_process != null)
            {
                try
                {
                    DateTime processStart = _process.StartTime.ToUniversalTime();
                    session.AppendLine("Process UTC start: " + processStart.ToString("O"));
                    session.AppendLine("Process start to capture ms: " + CaptureWriter.Number((_startUtc - processStart).TotalMilliseconds));
                }
                catch (Exception ex) { session.AppendLine("Process start unavailable: " + ex.GetType().Name); }
            }
            session.AppendLine("Callback installation complete: " + (_callbackProfiler?.InstallationComplete ?? false));
            session.AppendLine(_callbackTracing
                ? "Callback setup is incremental on the main thread only while MainMenu is active, soft 2 ms work slices; individual discovery/patch operations can exceed the slice. Installation wall time includes scene waits. Callback startup coverage is partial until callback-install-finished. Installation and active hooks can create CPU/GC stalls; do not treat their cost as normal game behavior."
                : "Callback instrumentation is disabled. Callback/assembly attribution, callback allocation, frame-evidence and callback receiver retention are unavailable. Frame/native markers, GC, process memory, startup phases and scene/log events remain active.");
            session.AppendLine("Select a mode in UserData/BSProfiler/mode.txt before launch. With no mode.txt, full-callbacks.enabled still selects Full; otherwise Passive. Early process/IPA loading before capture requires game logs or an external trace.");
            session.AppendLine("Main thread ID: " + System.Threading.Thread.CurrentThread.ManagedThreadId);
            session.AppendLine(_memoryDiagnostics != null
                ? "Memory operations include CustomJSONData v2/v3 top-level parser spans on their actual thread, with start/end elapsed bounds and most recently observed frame/scene. Nested parser/memory hooks on the same thread are suppressed. GC overlap remains unattributed."
                : "Memory/parser operation spans unavailable: hooks disabled. Natural GC counter observations remain available.");
            session.AppendLine("BSProfiler module MVID: " + typeof(ProfilerBehaviour).Assembly.ManifestModule.ModuleVersionId);
            session.AppendLine("Game version: " + Application.version);
            session.AppendLine("Unity version: " + Application.unityVersion);
            session.AppendLine("CPU: " + SystemInfo.processorType + " (" + SystemInfo.processorCount + " logical)");
            session.AppendLine("GPU: " + SystemInfo.graphicsDeviceName + " / " + SystemInfo.graphicsDeviceType);
            session.AppendLine("System memory MB: " + SystemInfo.systemMemorySize);
            session.AppendLine("Graphics memory MB: " + SystemInfo.graphicsMemorySize);
            session.AppendLine("Resolution: " + Screen.width + "x" + Screen.height);
            session.AppendLine("Quality level: " + QualitySettings.GetQualityLevel());
            session.AppendLine("VSync count: " + QualitySettings.vSyncCount);
            session.AppendLine("Target frame rate: " + Application.targetFrameRate);
            session.AppendLine("CPU main recorder: " + _cpuRecorder.Valid);
            session.AppendLine("GPU span recorder: " + _gpuRecorder.Valid);
            session.AppendLine("Tracked markers: " + string.Join(", ", _metrics.Select(metric => metric.Name)));
            session.AppendLine("Beatmap selection observer: " + (_selectionObserver?.Status ?? (_selectionObserverInitAttempted ? "unavailable" : "waiting for MainMenu")));
            session.AppendLine("Beatmap selection: JSON notifications in events.csv; list/content/difficulty sources are distinct, not necessarily user clicks; late-created controllers may be missed.");
            session.AppendLine("Callback hooks: " + (_callbackProfiler?.HookCount ?? 0));
            session.AppendLine("Callback hook failures: " + (_callbackProfiler?.FailedCount ?? 0));
            session.AppendLine("General delegate/UI hooks: " + (_callbackProfiler?.ExtraHooks ?? 0) +
                "; omitted by limits: " + (_callbackProfiler?.ExtraHooksOmitted ?? 0) +
                "; discovery failures: " + (_callbackProfiler?.DiscoveryFailures ?? 0));
            session.AppendLine("Plugin delegate targets discovered from managed IL; Harmony/MonoMod/Cecil internals excluded; named Handle/On/Refresh methods also covered. Max 256 extra hooks per assembly / 2048 overall, depth 128; omissions in catalog. Runtime subscriptions to existing targets covered; generic library delegates excluded; late-loaded assemblies not rediscovered.");
            session.AppendLine("self_ms excludes hooked descendant spans and their measured diagnostics, but includes unhooked descendants/native work and overlapping GC. GC overlap is not allocation-caller attribution. Hook overhead excludes background writer and unsupported nested overflow.");
            session.AppendLine("Per-thread allocation counter: " + AllocationDiagnostics.AllocationCounterAvailable);
            session.AppendLine("Allocation counter capability: " + AllocationDiagnostics.AllocationCounterStatus);
            session.AppendLine("Memory hooks: " + (_memoryDiagnostics?.HookCount ?? 0));
            session.AppendLine("Memory hook failures: " + (_memoryDiagnostics?.FailedCount ?? 0));
            session.AppendLine("Memory trends: every second and on observed GC; Windows GetProcessMemoryInfo reports resident/private committed memory, blanks on failure.");
            if (_memoryTracker?.Retention != null)
            {
                session.AppendLine("Mod retention: weak callback receiver observations, including background receivers; direct instance fields every 30 seconds, 8192 instance / 256 per type / 512 types / 32 reference-field limits.");
                session.AppendLine("Retention scan: max four instances / soft 0.5 ms per frame; field counts are not retained heap sizes or proof of a leak; shared native references can repeat.");
            }
            session.AppendLine("Static roots and arbitrary object graphs require heap snapshots; no forced GC or global collection-policy changes.");
            session.AppendLine(_memoryTracker?.SnapshotRequestsEnabled == true
                ? "Snapshot request: write a label to UserData/BSProfiler/memory-snapshot.request; consumed after MainMenu is active for 10 seconds. Development Build required by snapshot policy; release requests report unsupported. Full snapshots can pause and produce large files."
                : "Snapshot requests disabled; request files are not consumed.");
            session.AppendLine("Slow-call detail: >=8 ms, GC crossing, exception, or focus callback; max 32 rows per second.");
            session.AppendLine("Writer self-profiling: writer-status.txt reports worker lifetime wall time, Windows thread CPU time, record/flush elapsed time, calibrated worker managed allocation delta (empty if unavailable), written frame rows and approximately 1 s queue-depth samples. These are partial, overlapping measurements, not total profiler overhead. Sampled queue max is not an exact peak; worker CPU excludes final status writing.");
            session.AppendLine("ProfilerBehaviour events and incidents use immutable writer-side CSV serialization; event detail text is still composed on its producer. Other diagnostic producers may submit preformatted rows.");
            session.AppendLine("Summary percentiles: nearest rank over the first min(frames, 4096) samples per window; mean and worst cover all observed frames. Sorting and CSV formatting run on the writer thread.");
            session.AppendLine("Recorder values can lag Update wall-clock samples; inspect neighboring frames.");
            session.AppendLine("Callback time and allocation totals are inclusive; nested rows must not be summed.");
            session.AppendLine("Loaded plugins:");
            foreach (var metadata in PluginManager.EnabledPlugins.OrderBy(metadata => metadata.Id, StringComparer.OrdinalIgnoreCase))
                session.AppendLine("  " + metadata.Id + " | " + metadata.Name + " | " + metadata.HVersion);
            File.WriteAllText(Path.Combine(directory, "session.txt"), session.ToString(), new UTF8Encoding(false));
        }

        private string FrameHeader()
        {
            var line = new StringBuilder("elapsed_ms,frame,scene,focused,frame_ms,fps,refresh_hz,budget_ms,cpu_main_ms,gpu_span_ms,xr_app_gpu_ms,xr_compositor_gpu_ms,xr_dropped_frames,xr_present_count,xr_motion_to_photon_ms,mono_used_bytes,total_allocated_bytes,working_set_bytes,gc_gen0,gc_gen1,gc_gen2,main_thread_alloc_bytes_since_update,previous_profiler_update_ms,previous_profiler_update_alloc_bytes,previous_update_to_late_ms,previous_late_to_update_ms,slow_call_details_dropped");
            foreach (Metric metric in _metrics)
                line.Append(',').Append(CaptureWriter.Csv(metric.Name + " [" + metric.Unit + "]"));
            return line.ToString();
        }

        private void Update()
        {
            if (_writer == null) return;
            long nowTicks = Stopwatch.GetTimestamp();
            long allocatedAtStart = AllocationDiagnostics.AllocatedBytes();
            long allocationDelta = allocatedAtStart < 0 || _lastAllocatedBytes < 0 ? -1 : Math.Max(0, allocatedAtStart - _lastAllocatedBytes);
            _lastAllocatedBytes = allocatedAtStart;
            double elapsedMs = (nowTicks - _startTicks) * 1000.0 / Stopwatch.Frequency;
            double frameMs = _lastFrameTicks == 0 ? double.NaN : (nowTicks - _lastFrameTicks) * 1000.0 / Stopwatch.Frequency;
            double updateToLateMs = _lastLateTicks > _lastFrameTicks && _lastFrameTicks != 0
                ? (_lastLateTicks - _lastFrameTicks) * 1000.0 / Stopwatch.Frequency : double.NaN;
            double lateToUpdateMs = _lastLateTicks > _lastFrameTicks && _lastFrameTicks != 0
                ? (nowTicks - _lastLateTicks) * 1000.0 / Stopwatch.Frequency : double.NaN;
            _lastFrameTicks = nowTicks;
            if (!_gameplaySessionInitAttempted && _scene == "MainMenu")
            {
                _gameplaySessionInitAttempted = true;
                _gameplaySession = GameplaySessionObserver.Create(_writer, _startTicks);
            }
            _gameplaySession?.Tick(elapsedMs, _scene);
            _memoryDiagnostics?.SetFrame(Time.frameCount, _scene);
            _memoryTracker?.Tick(elapsedMs, Time.frameCount, _scene);
            _monoUsedBytes = _memoryTracker?.MonoUsed ?? 0;
            _totalAllocatedBytes = _memoryTracker?.UnityAllocated ?? 0;
            _workingSetBytes = _memoryTracker?.WorkingSet ?? -1;

            if (elapsedMs >= _nextSystemSampleMs)
            {
                _nextSystemSampleMs = elapsedMs + 1000;
                RefreshDisplay();
            }

            if (!_selectionObserverInitAttempted && _scene == "MainMenu")
            {
                _selectionObserverInitAttempted = true;
                _selectionObserver = BeatmapSelectionObserver.Create(_writer, _startTicks);
            }
            _selectionObserver?.Tick(elapsedMs, _scene);
            _manualStutterMarker?.Tick(_writer, _startTicks, Time.frameCount, _scene,
                _display != null && _display.running);
            double cpuMs = ReadMilliseconds(ref _cpuRecorder);
            double gpuMs = ReadMilliseconds(ref _gpuRecorder);
            double xrAppGpuMs = double.NaN;
            double xrCompositorGpuMs = double.NaN;
            int xrDroppedFrames = -1;
            int xrPresentCount = -1;
            double xrMotionToPhotonMs = double.NaN;
            if (_display != null && _display.running)
            {
                if (_display.TryGetAppGPUTimeLastFrame(out float appGpuSeconds) && appGpuSeconds >= 0 && appGpuSeconds < 0.5f)
                    xrAppGpuMs = appGpuSeconds * 1000.0;
                if (_display.TryGetCompositorGPUTimeLastFrame(out float compositorGpuSeconds) && compositorGpuSeconds >= 0 && compositorGpuSeconds < 0.5f)
                    xrCompositorGpuMs = compositorGpuSeconds * 1000.0;
                if (_display.TryGetDroppedFrameCount(out int dropped)) xrDroppedFrames = dropped;
                if (_display.TryGetFramePresentCount(out int presented)) xrPresentCount = presented;
                if (_display.TryGetMotionToPhoton(out float latencySeconds) && latencySeconds >= 0 && latencySeconds < 0.5f)
                    xrMotionToPhotonMs = latencySeconds * 1000.0;
            }
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            bool observedGc = gc0 != _frameGcCounts[0] || gc1 != _frameGcCounts[1] || gc2 != _frameGcCounts[2];
            if (gc0 != _frameGcCounts[0] || gc1 != _frameGcCounts[1] || gc2 != _frameGcCounts[2])
            {
                _writer.Event(elapsedMs, "gc-observed",
                    "frame=" + Time.frameCount + "; gc_delta=" + (gc0 - _frameGcCounts[0]) + "/" + (gc1 - _frameGcCounts[1]) + "/" +
                    (gc2 - _frameGcCounts[2]) + "; main_thread_alloc_bytes=" + allocationDelta +
                    "; no caller attribution for automatic/native collections");
            }
            _frameGcCounts[0] = gc0; _frameGcCounts[1] = gc1; _frameGcCounts[2] = gc2;
            double gcBytes = allocationDelta < 0 ? double.NaN : allocationDelta;
            double gcMarkerMs = double.NaN;
            double budgetMs = 1000.0 / _refreshHz;
            FrameRecord? record = _writer.RentFrame();
            try
            {
                if (record != null)
                {
                    record.ElapsedMs = elapsedMs;
                    record.Frame = Time.frameCount;
                    record.Scene = _scene;
                    record.Focused = Application.isFocused;
                    record.FrameMs = frameMs;
                    record.RefreshHz = _refreshHz;
                    record.BudgetMs = budgetMs;
                    record.CpuMs = cpuMs;
                    record.GpuMs = gpuMs;
                    record.XrAppGpuMs = xrAppGpuMs;
                    record.XrCompositorGpuMs = xrCompositorGpuMs;
                    record.XrDroppedFrames = xrDroppedFrames;
                    record.XrPresentCount = xrPresentCount;
                    record.XrMotionToPhotonMs = xrMotionToPhotonMs;
                    record.MonoUsedBytes = _monoUsedBytes;
                    record.TotalAllocatedBytes = _totalAllocatedBytes;
                    record.WorkingSetBytes = _workingSetBytes;
                    record.Gc0 = gc0; record.Gc1 = gc1; record.Gc2 = gc2;
                    record.AllocationDelta = allocationDelta;
                    record.PreviousProfilerMs = _previousProfilerMs;
                    record.PreviousProfilerBytes = _previousProfilerBytes;
                    record.UpdateToLateMs = updateToLateMs;
                    record.LateToUpdateMs = lateToUpdateMs;
                    record.DetailsDropped = _callbackProfiler?.DetailsDropped ?? 0;
                }
                // Read markers even when a frame cannot be queued: local statistics
                // and callback evidence must not depend on writer admission.
                for (int i = 0; i < _metrics.Count; i++)
                {
                    Metric metric = _metrics[i];
                    long value = metric.Read();
                    if (record != null) record.Markers[i] = value;
                    if (metric.Name == "GC Allocated In Frame" && value >= 0) gcBytes = value;
                    if (metric.Name == "GC.Collect" && value >= 0) gcMarkerMs = value / 1000000.0;
                }
                if (record != null && _writer.Frame(record)) record = null;
            }
            finally
            {
                if (record != null) _writer.ReturnFrame(record);
            }

            if (!double.IsNaN(frameMs))
            {
                _callbackProfiler?.CaptureFrame(_writer, elapsedMs, Time.frameCount, _scene, frameMs,
                    Math.Max(12, budgetMs * 1.5), observedGc, gcMarkerMs);
                UpdateStatistics(elapsedMs, frameMs, cpuMs, gpuMs, gcBytes, budgetMs);
            }
            if (_writer.Failure != null && _lastWriterError.Length == 0)
            {
                _lastWriterError = _writer.Failure.ToString();
                Plugin.Log?.Error("BSProfiler writer failed: " + _lastWriterError);
            }
            _previousProfilerMs = (Stopwatch.GetTimestamp() - nowTicks) * 1000.0 / Stopwatch.Frequency;
            _previousProfilerBytes = allocatedAtStart < 0 ? -1 : Math.Max(0, AllocationDiagnostics.AllocatedBytes() - allocatedAtStart);
        }

        private void LateUpdate() => _lastLateTicks = Stopwatch.GetTimestamp();

        private void RefreshDisplay()
        {
            _displays.Clear();
            SubsystemManager.GetSubsystems(_displays);
            _display = null;
            foreach (XRDisplaySubsystem display in _displays)
            {
                if (!display.running) continue;
                _display = display;
                if (display.TryGetDisplayRefreshRate(out float hz) && hz > 0)
                {
                    _refreshHz = hz;
                    return;
                }
            }
            double desktopHz = Screen.currentResolution.refreshRateRatio.value;
            if (desktopHz > 0) _refreshHz = (float)desktopHz;
        }

        private static double ReadMilliseconds(ref ProfilerRecorder recorder) => recorder.Valid && recorder.Count > 0 && recorder.LastValue >= 0
            ? recorder.LastValue * 0.000001
            : double.NaN;

        private void UpdateStatistics(double elapsedMs, double frameMs, double cpuMs, double gpuMs, double gcBytes, double budgetMs)
        {
            double thresholdMs = Math.Max(12, budgetMs * 1.5);
            bool slow = frameMs >= thresholdMs;
            _windowFrames++;
            _windowSum += frameMs;
            _windowWorst = Math.Max(_windowWorst, frameMs);
            if (_windowUsed < _summaryWindow.Samples.Length) _summaryWindow.Samples[_windowUsed++] = frameMs;
            if (slow) _windowSlowFrames++;
            if (!double.IsNaN(cpuMs)) { _windowCpuSum += cpuMs; _windowCpuCount++; }
            if (!double.IsNaN(gpuMs)) { _windowGpuSum += gpuMs; _windowGpuCount++; }

            if (slow)
            {
                if (_incidentSlowFrames == 0)
                {
                    _incidentStartMs = elapsedMs;
                    _incidentScene = _scene;
                    _incidentPeakMs = 0;
                }
                _incidentSlowFrames++;
                _incidentLastSlowMs = elapsedMs;
                if (frameMs > _incidentPeakMs)
                {
                    _incidentPeakMs = frameMs;
                    _incidentPeakCpuMs = cpuMs;
                    _incidentPeakGpuMs = gpuMs;
                    _incidentPeakGcBytes = double.IsNaN(gcBytes) ? -1 : (long)gcBytes;
                    _incidentThresholdMs = thresholdMs;
                    _incidentPeakFrame = Time.frameCount;
                }
            }
            else if (_incidentSlowFrames > 0 && elapsedMs - _incidentLastSlowMs >= 1000)
                CloseIncident();

            if (elapsedMs >= _nextSummaryMs)
            {
                WriteSummary(elapsedMs);
                _nextSummaryMs = elapsedMs + 10000;
            }
        }

        private void CloseIncident()
        {
            if (_writer == null || _incidentSlowFrames == 0) return;
            _writer.Incident(new IncidentRecord(_incidentStartMs, _incidentLastSlowMs, _incidentScene,
                _incidentSlowFrames, _incidentPeakFrame, _incidentPeakMs, _incidentPeakCpuMs,
                _incidentPeakGpuMs, _incidentPeakGcBytes, _incidentThresholdMs));
            _incidentSlowFrames = 0;
        }

        private void WriteSummary(double elapsedMs)
        {
            if (_writer == null || _windowFrames == 0) return;
            int gc0 = GC.CollectionCount(0);
            int gc1 = GC.CollectionCount(1);
            int gc2 = GC.CollectionCount(2);
            // Rent a replacement before giving the writer exclusive ownership of the
            // current window. If the pool is exhausted, drop this summary (counted by
            // the writer) and keep our buffer; never wait or allocate a fallback.
            SummaryRecord? next = _writer.RentSummary();
            if (next != null)
            {
                SummaryRecord completed = _summaryWindow;
                completed.EndMs = elapsedMs;
                completed.Scene = _scene;
                completed.Used = _windowUsed;
                completed.Frames = _windowFrames;
                completed.MeanMs = _windowSum / _windowFrames;
                completed.WorstMs = _windowWorst;
                completed.SlowFrames = _windowSlowFrames;
                completed.MeanCpuMs = _windowCpuCount == 0 ? double.NaN : _windowCpuSum / _windowCpuCount;
                completed.MeanGpuMs = _windowGpuCount == 0 ? double.NaN : _windowGpuSum / _windowGpuCount;
                completed.Gc0 = gc0 - _lastGcCounts[0];
                completed.Gc1 = gc1 - _lastGcCounts[1];
                completed.Gc2 = gc2 - _lastGcCounts[2];
                completed.QueueDropped = _writer.DroppedRecords;
                _summaryWindow = next;
                if (!_writer.Summary(completed)) _writer.ReturnSummary(completed);
            }
            _lastGcCounts[0] = gc0;
            _lastGcCounts[1] = gc1;
            _lastGcCounts[2] = gc2;
            _windowUsed = _windowFrames = _windowSlowFrames = 0;
            _windowSum = _windowWorst = _windowCpuSum = _windowGpuSum = 0;
            _windowCpuCount = _windowGpuCount = 0;
        }

        private void SceneChanged(Scene previous, Scene current)
        {
            _manualStutterMarker?.Reset();
            _scene = current.name;
            if (_scene != "MainMenu") _selectionObserver?.LeaveMenu();
            _writer?.Event(ElapsedMs(), "scene", previous.name + " -> " + current.name);
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode) => _writer?.Event(
            ElapsedMs(), "scene-loaded", scene.name + "; mode=" + mode);

        private void SceneUnloaded(Scene scene) => _writer?.Event(
            ElapsedMs(), "scene-unloaded", scene.name);

        private void OnApplicationFocus(bool focused)
        {
            // Desktop focus is independent of the headset; keep the XR click sequence intact.
            _writer?.Event(ElapsedMs(), "focus", focused ? "Focused" : "Unfocused");
        }

        private void LogReceived(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Log) return;
            string detail = message + (string.IsNullOrEmpty(stackTrace) ? "" : "\n" + stackTrace);
            if (detail.Length > 6000) detail = detail.Substring(0, 6000);
            _writer?.Event(ElapsedMs(), type.ToString(), detail);
        }

        private double ElapsedMs() => (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency;

        public void StopCapture(bool processQuitting = false)
        {
            if (_stopped) return;
            _stopped = true;
            StopAllCoroutines();
            Plugin.Log?.Info("BSProfiler stopping capture; processQuitting=" + processQuitting);
            SceneManager.activeSceneChanged -= SceneChanged;
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneUnloaded -= SceneUnloaded;
            Application.logMessageReceivedThreaded -= LogReceived;
            _gameplaySession?.Dispose();
            CloseIncident();
            _selectionObserver?.Dispose();
            WriteSummary(ElapsedMs());
            _writer?.Event(ElapsedMs(), "stop", "Capture stopped");
            if (_captureDirectory != null)
            {
                try { WriteSession(_captureDirectory); }
                catch (Exception ex) { Plugin.Log?.Warn("BSProfiler final session write failed: " + ex.Message); }
            }
            _callbackProfiler?.Stop(processQuitting);
            _callbackProfiler = null;
            _memoryTracker?.Dispose();
            _memoryTracker = null;
            _memoryDiagnostics?.Stop(processQuitting);
            _memoryDiagnostics = null;
            _writer?.Dispose();
            _writer = null;
            _cpuRecorder.Dispose();
            _gpuRecorder.Dispose();
            foreach (Metric metric in _metrics) metric.Dispose();
            _metrics.Clear();
            _process?.Dispose();
            _process = null;
            Plugin.Log?.Info("BSProfiler capture stopped");
        }

        private void OnApplicationQuit() => StopCapture(true);
        private void OnDestroy() => StopCapture();

        private sealed class Metric : IDisposable
        {
            public string Name { get; }
            public string Unit { get; }
            private ProfilerRecorder _recorder;

            public Metric(string name, string unit, ProfilerRecorder recorder)
            {
                Name = name;
                Unit = unit;
                _recorder = recorder;
            }

            public long Read() => _recorder.Valid && _recorder.Count > 0 ? _recorder.LastValue : -1;
            public void Dispose() => _recorder.Dispose();
        }
    }
}
