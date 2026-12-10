# BSProfiler development roadmap

Source of requirements: [SPECIFICATION.md](SPECIFICATION.md) (original Russian specification).
Baseline: upstream `SlopSaber/BSProfiler`, `master`, commit `6e226808cdae136794e704ae22e5283dd0f54b59`, plugin 0.1.0, capture schema 7.
See [baseline audit](docs/BASELINE_AUDIT.md) and [validation protocol](docs/VALIDATION.md).

## Status rules

- **Planned**: work not started; existing partial features do not imply acceptance.
- **In Progress**: implementation or investigation underway.
- **Implemented / Pending validation**: implementation exists, but required tests or measurements are outstanding.
- **Validated**: acceptance evidence recorded for the applicable target versions/configurations.
- **Blocked**: a named dependency prevents further progress.
- **Not applicable**: justified and documented exclusion.
- **Deferred**: deliberately postponed; P3 implementation requires separate approval.

A.01 was documentation only. A.02 records baseline builds and the first 1.40.8 runtime capture. A.04 starts build-time manifest selection; plugin version and capture schema remain unchanged.

## Stage A — baseline and compatibility

| Package | Scope | Status | Acceptance / next action |
|---|---|---|---|
| A.01 | Freeze baseline; source audit; license check; roadmap; test protocol | Validated | A.01 published at 157d0c83f179b0ccc22beaea9b35506245448021; license distribution gate remains open. |
| A.02 | P1.07: original baseline builds and runtime capability checks | In Progress | Baseline builds pass on 1.40.8 and 1.44.1; 1.40.8 smoke capture reviewed. 1.44.1 runtime and 1.45.2 build/runtime outstanding. |
| A.03 | Baseline performance captures | In Progress | Short original schema-7 capture reviewed; matched no-profiler and long-session measurements outstanding. |
| A.04 | P1.07: minimal compatibility adaptations and capability report | Implemented / Pending validation | Build-time manifest selection added; compile and inspect embedded resource, verify loader behavior and remaining runtime capabilities. |

License gate: no LICENSE file and no license metadata were found at review. Authorization for redistribution of derived builds is not established. Resolve before distributing them; do not infer permission from public visibility.

## Requirement register

Stage indicates primary implementation package, not priority. All P0 requirements remain cross-cutting acceptance gates in later stages.

| ID | Stage | Requirement | Status | Existing baseline / acceptance target |
|---|---|---|---|---|
| P0.01 | B | Minimize observer impact | Planned | Move recurring formatting/work off main thread; bounded nonblocking hot path, no forced GC or gameplay patching; measure mean overhead <=0.05 ms/frame in Passive and P95/P99 impact. |
| P0.02 | B | Self-profiling | In Progress | 0007 adds worker wall/CPU, record/flush elapsed, calibrated allocations and sampled queue depth. Main-thread breakdown, hook/scan/stack costs and profiler memory remain open. |
| P0.03 | B | Data validity | Planned | Preserve unavailable cells and calibration; explicit metric provenance, units, phase, freshness, coverage and elapsed-vs-CPU semantics. |
| P0.04 | B | Long-session stability | In Progress | Bound queues/caches, handle overflow and I/O faults, safe shutdown; verify 2–4 hour stability. |
| P1.01 | B | Background CSV serialization | In Progress | 0005 frames, 0006 summaries, 0008 events/incidents and 0009 memory trend passed PCMod smoke; 0010 memory operation rows passed Memory smoke (snapshots pending); 0011 retention rows passed Full smoke after a reflection quarantine (two writer rejections). Callback producers, catalog paths and fault tests remain open. |
| P1.02 | B | Disabled / Passive / Memory / Targeted / Full | In Progress | Passive, Memory and Full smoke tested on 1.40.8; 0014 adds independent Targeted mode with optional memory and retention switches; validation and other versions pending. |
| P1.03 | C | Targeted instrumentation | In Progress | 0012 adds assembly allowlist; 0014 requires it in Targeted and separates memory/retention switches. Method targeting, safe metadata discovery and total hook limits remain open. |
| P1.04 | C | Continuous mod load statistics | Planned | Add periodic timing/call counts independent of allocation and slow frames; per-thread accounting and bounded aggregation. |
| P1.05 | D | Configurable lag classification | Planned | Budget-relative classes, absolute freeze and sustained degradation; incident coalescing and diagnostic rate limits. |
| P1.06 | D | VR frame budget | Planned | Override/XR/confirmed-runtime/unknown sources; change events; distinguish application and compositor metrics. |
| P1.07 | A | Three Beat Saber versions | In Progress | Baseline builds: 1.40.8 and 1.44.1 pass; 1.40.8 smoke passes. Revised manifest build, 1.44.1 runtime and 1.45.2 build/runtime pending. |
| P1.08 | C | Cross-mod attribution | Planned | Extend observed nesting into bounded caller/callee and root aggregates; label gaps, threads and async unknowns. |
| P1.09 | C | Instrumentation coverage | Planned | Expand candidate catalog to assembly inventories, hash/version, exclusion reasons, observed counts, late loads and losses. |
| P2.01 | C | Independent diagnostic switches | Planned | Skip disabled work, including per-call allocation/GC/stack/retention/edge collection. |
| P2.02 | E | Harmony-independent Unity object snapshots | Planned | Menu-only bounded scans with type/assembly/scene/resource counts; no strong object retention; preserve existing weak receiver evidence. |
| P2.03 | B | Worker-side statistics | Implemented / Pending validation | 0006 moves summary percentile sorting and serialization to writer-owned windows; bounded nonblocking transfer. |
| P2.04 | E | System resource metrics | Planned | Extend existing Windows memory poll with thread count, handles, process CPU and optional thread CPU. |
| P2.05 | D | Manual lag markers | Planned | Lightweight configurable marker with time/frame/scene/context; no heavy action. |
| P2.06 | E | Memory checkpoints | Planned | Replace single settled-menu checkpoint with cancelable staged samples and natural GC evidence. |
| P2.07 | F | Offline session analyzer | Planned | Schema-aware CLI/HTML, trends, attribution, coverage and evidence-based candidate statuses. |
| P2.08 | F | Compare sessions/configurations | Planned | Compare inventory/configuration, normalized degradation and matched gameplay; support interaction experiments. |
| P3.01 | G | Managed sampling research | Deferred | Technical feasibility report only; no sampler implementation without explicit approval. |

## Implementation sequence

The following packages are provisional boundaries, not completed changes. Split further if needed to keep review and rollback practical.

| Stage | Packages and deliverables | Gate before proceeding |
|---|---|---|
| B | Mode isolation; bounded writer lifecycle; typed frame records; remaining typed records and metadata; worker summaries; self-cost and loss telemetry | Passive owns no patches; no gameplay disk I/O in normal telemetry path; overflow/I/O tests and initial overhead comparison. |
| C | Target selection and safe installation; optional hook features; continuous aggregate timing; thread-local nesting; observed edges/root attribution; coverage inventory | Synthetic recursion, exceptions, concurrent calls, missing coverage, limits and attribution checks. |
| D | VR refresh provenance; lag classes and cooldowns; manual markers | Unknown refresh not replaced by desktop; synthetic threshold and incident tests. |
| E | Menu-only snapshots; system polling; cancellable memory checkpoints | Scene transition tests; bounded memory; no unintended strong object retention. |
| F | Versioned data dictionary; CLI/HTML analyzer; comparisons; synthetic fixtures and validation report | Legacy schema-7 and new-schema fixtures; honest uncertainty and comparable context checks. |
| G | Sampling feasibility report | Separate approval required for implementation. |

## Additional baseline findings

AUD-01 through AUD-11 are static findings; AUD-12 and AUD-13 are baseline data anomalies. See audit and validation evidence.

| ID | Priority | Stage | Finding | Status |
|---|---|---|---|---|
| AUD-01 | P0 | B | Writer cleanup can throw; partial construction can leak opened streams | Implemented / Pending validation |
| AUD-02 | P0 | B | Failed writer does not account for already accepted but unwritten records | Implemented / Pending validation |
| AUD-03 | P0 | C | Incremental patch installer has no explicit gameplay gate | Planned |
| AUD-04 | P0 | B/E | Retention type metadata has no independent cap or eviction | Implemented in 0013 / Pending validation |
| AUD-05 | P1 | B | Percentile window truncates samples without reporting coverage | Implemented / Pending validation |
| AUD-06 | P1 | B | Default mode still constructs callback/retention objects and performs maintenance | Implemented / Pending validation |
| AUD-07 | P0 | B/C | Memory/parser hook stack capture has no rate/budget limit | Planned |
| AUD-08 | P1 | B | Startup/stop/catalog/request filesystem paths are synchronous; full installer completion can run during gameplay | Planned |
| AUD-09 | P1 | B/D | Some defaults and fallback values can imply measurement where data is unknown | Planned |
| AUD-10 | P1 | A | README build property DisableCopyToPlugins is not implemented in the inspected project file | Planned |
| AUD-11 | P0 | B | Threaded log and hook producers may race with shutdown; audit publication and lifecycle | Planned |
| AUD-12 | P0 | B/D | 1.40.8 XR compositor timing almost constant at 447.264 ms; app timing, drops and latency zero-only; validate provenance and availability | Planned |
| AUD-13 | P1 | B | Baseline self Update reaches 176.043 ms in menu with observed GC; investigate observer cost without attributing GC causation | Planned |

## Change and validation record

| Package | Files | Build | Runtime / measured overhead |
|---|---|---|---|
| A.01 | ROADMAP.md, SPECIFICATION.md, docs/BASELINE_AUDIT.md, docs/VALIDATION.md | Not run (documentation-only) | Not run; no new measurements |
| A.02/A.04 (0002) | BSProfiler.csproj, ROADMAP.md, docs/VALIDATION.md | 1.40.8 revised build and generated manifest passed | Original 1.40.8 smoke passed; partial Update mean 0.0419 ms, P99 0.073 ms; no matched control |
| B.01 (0003) | Plugin.cs, CaptureSettings.cs, ProfilerBehaviour.cs, MemoryTracker.cs, MemoryDiagnostics.cs, AllocationDiagnostics.cs, CallbackProfiler.cs, README.md, ROADMAP.md, docs/VALIDATION.md | 1.40.8 passed | Passive VR and PCMod smoke passed; other modes/versions pending. |
| B.02 (0004) | CaptureWriter.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 passed | PCMod smoke passed; 79,866 accepted and flush-confirmed, zero rejected; fault and contention tests pending. |
| B.03 (0005) | FrameRecord.cs, CaptureWriter.cs, ProfilerBehaviour.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 passed | PCMod smoke: 79,831 flush-confirmed, no losses; GameCore Update mean 8.99 us vs 24.02 us in 0004. Fault tests pending. |
| B.04 (0006) | SummaryRecord.cs, CaptureWriter.cs, ProfilerBehaviour.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 passed | PCMod: 81,338 flush-confirmed; no losses; 52 summary windows recomputed from frames; GameCore summary-frame Update mean 11.24 us vs 165 us in 0005. Stress tests pending. |
| B.05 (0007) | WriterTelemetry.cs, CaptureWriter.cs, ProfilerBehaviour.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 passed | PCMod: 79,868 flush-confirmed, zero losses; worker CPU 2,593.75 ms over 504.445 s; allocation counter unavailable. Fault tests pending. |
| B.06 (0008) | DiagnosticRecord.cs, CaptureWriter.cs, ProfilerBehaviour.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 PCMod pass | 80,296 rows flush-confirmed, no losses; Update mean 8.70 us in GameCore. |
| B.07 (0009) | DiagnosticRecord.cs, CaptureWriter.cs, MemoryTracker.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 PCMod passed | 516 memory-trend rows; negative deltas and missing values preserved; no writer losses. |
| B.08 (0010) | DiagnosticRecord.cs, CaptureWriter.cs, MemoryDiagnostics.cs, MemoryTracker.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 PCMod passed | Memory mode: 28 operation rows, no losses; snapshots not tested. |
| B.09 (0011) | DiagnosticRecord.cs, CaptureWriter.cs, ModRetentionTracker.cs, CallbackProfiler.cs, ROADMAP.md, docs/VALIDATION.md | Smoke passed | Full initially crashed in Mono reflection; NalulunaCounters quarantine allowed completion; two rejected records and retention saturation remain open. |
| C.01 (0012) | CallbackProfiler.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 PCMod passed | 204 hooks in SongCore and Camera2 only; two writer rejections; retention still saturated by one type. |
| B/E (0013) | ModRetentionTracker.cs, DiagnosticRecord.cs, ROADMAP.md, docs/VALIDATION.md | 1.40.8 PCMod targeted smoke passed | Per-type cap 256; max 333 observed overall; 10 completed scans, no global-limit rejections or writer losses. |
| C.02 (0014) | CaptureSettings.cs, Plugin.cs, ProfilerBehaviour.cs, CallbackProfiler.cs, ROADMAP.md, docs/VALIDATION.md | Pending | Independent Targeted mode with required assembly allowlist, optional memory and retention switches. |

For each subsequent package record requirement IDs, changed files, base/commit, decisions, build and runtime results, overhead measurements, open assumptions, limits and remaining tasks. Record test environment and evidence location in [validation protocol](docs/VALIDATION.md). Do not label a task Validated without evidence.
