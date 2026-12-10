# Baseline source audit — A.01

## Scope and reproducibility

- Reviewed upstream tree and source paths at [`6e226808cdae136794e704ae22e5283dd0f54b59`](https://github.com/SlopSaber/BSProfiler/tree/6e226808cdae136794e704ae22e5283dd0f54b59), master tip returned during review on 2026-12-10.
- Upstream commit message: `Disable mass callback tracing by default`.
- `BSProfiler.csproj`: SDK project, net48, C# 9, nullable enabled; default local instance path `D:\BSManager\BSInstances\1.45.2`.
- `manifest.json`: BSProfiler 0.1.0, gameVersion 1.45.2, BSIPA `^4.3.0`.
- `ProfilerBehaviour.WriteSession`: capture schema 7; no new schema is introduced by A.01.
- Tree includes nine C# files, project, manifest, README and .gitignore. No automated test project, offline analyzer, CI configuration or LICENSE file was present. Repository API license field was null. Redistribution authorization remains unverified; resolve with rights holder before distributing derived builds.
- Static source review, not a compiler run, Unity/Mono API compatibility test, exhaustive concurrency proof or performance measurement. README reports historical measurements, not new evidence from this review.

Source references below identify paths and symbols in the immutable baseline, not a moving branch. See the [roadmap](../ROADMAP.md) for requirement statuses and [specification](../SPECIFICATION.md) for full acceptance criteria.

## Existing architecture and mechanisms to retain

| Component | Responsibility / useful mechanisms |
|---|---|
| Plugin.cs | BSIPA lifecycle, persistent GameObject, capture shutdown. |
| ProfilerBehaviour.cs | Monotonic Stopwatch origin, Update/LateUpdate intervals, ProfilerRecorder catalog, XR metrics, scene/log events, startup phases, incident coalescing, periodic statistics and self-Update timing. |
| CaptureWriter.cs | Dedicated writer thread, bounded BlockingCollection of 4096 entries, non-waiting TryAdd, drop counter, CSV escaping, unavailable double values serialized as empty. |
| CallbackDiscovery.cs | Reflection and managed IL ldftn/ldvirtftn target discovery without running mod code. |
| CallbackProfiler.cs | Opt-in mass hooks, assembly discovery in Plugins/Libs, Harmony own ID, bounded extra delegate hooks (256/assembly, 2048 total), depth 128, parent call IDs, inclusive and observed self timing, slow detail cap, candidate catalog. |
| MemoryDiagnostics.cs | Independent Harmony owner; GC.Collect, Resources.UnloadUnusedAssets and optional CustomJSONData parser hooks; thread-local nested-operation suppression, allocation counter calibration and capability status. |
| MemoryTracker.cs | Periodic and observed-GC memory trends, one process task at a time, 10-second menu checkpoint, optional menu snapshot request with timeout and no overlapping capture. |
| ModRetentionTracker.cs | Weak receiver references, 8192 active tracked instances, 32 fields/type, scans in small slices, observed-GC and destroyed-wrapper evidence; not GC-root attribution. |
| ProcessMemory.cs | Windows GetProcessMemoryInfo, sample timestamp, resident/private/peak counters and explicit failures. |

Baseline outputs: `session.txt`, `available-markers.csv`, `frames.csv`, `incidents.csv`, `summaries.csv`, `events.csv`, `callback-spikes.csv`, `callback-allocations.csv`, `memory-operations.csv`, `slow-calls.csv`, `memory-trend.csv`, `mod-memory.csv`, `mod-fields.csv`, `memory-snapshots.csv`, `frame-evidence.csv`, `memory-hooks.csv`, `callback-catalog.csv` (Full attempt/cleanup), optional `.snap` files. Some files can be header-only or absent depending on mode and failures. Preserve schema-7 interpretation, including the README's timing and coverage caveats; version future semantic/format changes.

## Requirements cross-check

| Requirement | Static evidence | Gap / direction |
|---|---|---|
| P0.01, P1.01 | ProfilerBehaviour.Update builds `_frameLine`, calls Number/Csv/ToString, then `_writer.Frame(string)`; CaptureWriter.Entry stores a string. Other producers format rows in ProfilerBehaviour, CallbackProfiler, MemoryDiagnostics, MemoryTracker, ModRetentionTracker. | Worker currently handles disk writes, not producer-side serialization. Introduce owned bounded samples; preserve unavailable cells, invariant formatting, column order and escaping. Unity calls remain on main thread where required. |
| P0.02 | ProfilerBehaviour measures previous Update elapsed/allocated bytes; CallbackProfiler collects measured hook/root time and startup reports. | Partial measurement only: no full worker time, stack generation, queue high-water/occupancy, retention cost, all drops or aggregate own memory. Hook accounting excludes skipped paths. |
| P0.03 | Number emits empty NaN/infinity; recorder validity, calibrated allocation API, process status/sample age, README phase/GC/self-time caveats. | Some defaults/zeros are ambiguous; XR budget fallback invalid for VR; not every metric has provenance or freshness. GC crossings and nested elapsed time are not CPU time or causal attribution. |
| P0.04 | Bounded writer queue and receiver count; single process polling task; subscriptions removed and recorder disposal attempted in StopCapture. | Audit failure paths, in-flight shutdown races, collection bounds, resource ownership, and dropped accepted records. Runtime stress evidence absent. |
| P1.02 | Awake always constructs MemoryDiagnostics, whose constructor calls Install; Full flag only gates CallbackProfiler.InstallRoutine. | No truly hook-free Passive, Disabled, Memory or Targeted configuration. Preserve capability probe independently of hooks. |
| P1.03 | CallbackProfiler.Install discovers candidates in Plugins and Libs; IL delegates/state machines primarily Plugins; excludes self/Harmony/MonoMod/Cecil; skips unsupported/generic methods; own Harmony ID. | No configurable assembly/type/method/category filters, safe gameplay gate, arbitrary explicit library methods, or comprehensive reasons for omissions. Keep exclusion safeguards and validate actual Harmony behavior. |
| P1.04 | CaptureFrame emits timing rows on slow frames; one-second allocation reports filter WindowBytes > 0 and select top N. | Allocation-dependent output is not continuous timing statistics; no full independent per-method/assembly time/call trends or background timing. |
| P1.05 | UpdateStatistics uses max(12 ms, 1.5 x budget), closes incidents after 1 s quiet; slow-call detail fixed >=8 ms or GC/exception/focus with 32/s cap. | Preserve coalescing and caps; add configurable independent classes, sustained degradation and bounded heavy evidence. |
| P1.06 | RefreshDisplay polls running XR subsystems every second but falls back to Screen.currentResolution.refreshRateRatio; budget from `_refreshHz`. | Unknown/override/provenance/change reporting and distinct runtime rates absent. No proof desktop rate is headset rate. |
| P1.07 | Project references local IPA.Loader, Hive.Versioning, 0Harmony, Unity CoreModule/XRModule/SubsystemsModule; manifest targets 1.45.2. | Compilation and runtime on 1.40.8/1.44.1/1.45.2 not verified here. Direct API references require compatibility check before adapters. |
| P1.08 | Main-thread ActiveCall[128], parent IDs in slow-calls.csv, observed self and root elapsed totals. | No periodic caller/callee or observed-root-by-assembly aggregates; no async provenance or background timing; parent is observed ancestor, not necessarily direct caller. Assembly inclusive totals double count nesting. |
| P1.09 | callback-catalog contains attempted/limited candidate paths, signatures and status; session reports hook counts and discovery failures. | Not a full assembly census; lacks per-method observed counts/reasons for all skips, hash/version inventory, late loads, thread coverage and data-loss linkage. |
| P2.01 | Single full-callback marker; per-call GC/allocations and retention integrated; memory hooks unconditional. | Independent feature toggles and cheap timing-only path missing. |
| P2.02 | Weak callback receivers, direct field inspection and optional Unity MemoryProfiler.TakeSnapshot. | No independent grouped Unity-object census; existing retention is partial and not proof of ownership. Full heap snapshot is a separate heavy operation. |
| P2.03 | WriteSummary calls Array.Sort; CaptureFrame runs LINQ rankings; all on producer thread. | Worker-side sort/report processing and owned/double-buffered snapshots missing. |
| P2.04 | MemoryTracker runs Task.Run(ProcessMemory.Read) at most once concurrently, nominally every second; Windows memory counters. | Process CPU, handles, thread counts and optional per-thread CPU absent. |
| P2.05 | Scene/focus/log events and snapshot request. | No dedicated lightweight manual lag marker. |
| P2.06 | MemoryTracker samples on GC and every second; one settled-menu checkpoint after 10 seconds. | Multiple cancelable checkpoints and explicit context boundaries needed. |
| P2.07, P2.08 | README documents CSV/manual investigation; no offline analyzer in tree. | Add schema-aware analysis and comparison with provenance, coverage, drops, matched context and uncertainty. |
| P3.01 | No sampling-profiler component in tree. | Deferred feasibility investigation; no implementation without approval. |
| Specification section 8 | Session UTC/MVID/game/Unity versions, plugin list, configuration flag, startup/scene/log events. | Add session ID, commit, schema metadata, assembly hash/version, configuration, capability and loss reporting; map/restart/pause/context markers where reliable. |

## Additional findings and priorities

The following describe source behavior or conditional failure risks, not proven defects observed in-game.

| ID | Evidence and impact | Action |
|---|---|---|
| AUD-01 | CaptureWriter constructor opens streams sequentially without a partial-open rollback; WriteLoop finally disposes sequentially without per-stream guards. An open or dispose exception can leave resources unclosed; a dispose exception can escape the worker. | B/P0: explicit ownership, exception-safe cleanup, fault tests. |
| AUD-02 | WriteLoop exits on exception; queue drop count increments for failed TryAdd, but already accepted records abandoned after failure are not included. Join timeout warns but cannot establish durable completion. | B/P0: distinguish rejected, abandoned and uncertain durability; record final state and loss by stream; no gameplay blocking. |
| AUD-03 | CallbackProfiler.InstallRoutine yields and resumes until completed/disposed; no explicit scene safety check before MoveNext/Patch; non-process-quitting Stop calls UnpatchSelf. | C/P0 (B for mode isolation): explicit safe-state policy; no rewrites during gameplay, including teardown outside process exit. |
| AUD-04 | ModRetentionTracker._types caches TypeSample/FieldInfo; dead instances are removed but type entries are not separately capped/evicted. Active receiver cap does not bound lifetime distinct types. | B/E/P0: bound metadata and document overflow; test churn. |
| AUD-05 | ProfilerBehaviour stores first 4096 window frame times, while mean/max count all frames; no recorded percentile sample coverage. During long windows/high rates, tail samples may be omitted. | B/P1: explicit coverage and bounded representative sampling or worker-owned complete window with loss reporting. |
| AUD-06 | Awake constructs CallbackProfiler and MemoryTracker.Retention unconditionally; Update calls CaptureFrame and Retention.Tick even without mass hooks; periodic empty scans/reports are possible. | B/P1: avoid allocating/running disabled components; maintain explicit unavailable/disabled distinction. |
| AUD-07 | MemoryDiagnostics.Begin builds StackTrace.ToString on every outer observed operation; substring cap applies only after construction; GC reads unconditional. CallbackProfiler separately caps slow-call details. | B/C/P0: make memory/parser details opt-in; rate/work caps before stack capture; measure and report omitted details. |
| AUD-08 | Synchronous writes in writer setup, DiscoverMetrics, WriteSession, MemoryDiagnostics.Install, CallbackProfiler.Install/Stop, and MemoryTracker.CheckSnapshotRequest. Some are intended bootstrap/teardown/menu operations; full installer completion is not scene-gated. | B/C/P1: classify startup/menu/gameplay/exit paths, eliminate normal gameplay disk I/O; maintain explicit user-requested heavy snapshot exception outside Passive. |
| AUD-09 | ProfilerBehaviour.Update uses zero fallback for absent memory tracker and callback counters; CaptureFrame may emit zero callback evidence even with no installed callbacks; refresh fallback can be desktop. | B/D/P1: distinguish unavailable, disabled, unsampled and measured zero. |
| AUD-10 | README documents `DisableCopyToPlugins=true`; inspected csproj has no copy target/property. | A/P1: verify build output and deployment manually; do not assume property guarantees behavior in an externally customized build. |
| AUD-11 | Application.logMessageReceivedThreaded and background hook finalizers can overlap StopCapture. Writer Failure uses auto-property, queue closes separately; snapshot callback and process task can complete after disposal. | B/P0: explicit shutdown state/publication/producer ownership; test races, no claims of proven data race failures without reproduction. |

## Validation and open issues

A.01 does not change source code or schema. No build artifacts, local game assemblies or in-game session data were available for this review. Therefore API presence, manifest acceptance, BSIPA/Harmony versions, release-player snapshot support, actual allocation-counter support, patch compatibility and performance targets remain unverified. The validation protocol defines how to collect the missing evidence. Fix only confirmed or well-defined architectural gaps in subsequent reviewable changes; do not discard existing useful diagnostics or claim complete coverage.
