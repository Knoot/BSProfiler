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

This first change is documentation only. No runtime behavior, plugin version, manifest or capture schema changes. No build or in-game test has been run as part of this change.

## Stage A — baseline and compatibility

| Package | Scope | Status | Acceptance / next action |
|---|---|---|---|
| A.01 | Freeze baseline; source audit; license check; roadmap; test protocol | Implemented / Pending validation | Confirm patch on intended branch; review findings and license authorization. |
| A.02 | P1.07: original baseline builds and runtime capability checks | In Progress | Obtain local game references; compile unchanged baseline separately against 1.40.8, 1.44.1, 1.45.2; record failures and smoke-test results. |
| A.03 | Baseline performance captures | Planned | Preserve no-profiler and original schema-7 captures with comparable settings; record actual overhead/limitations. |
| A.04 | P1.07: minimal compatibility adaptations and capability report | Planned | Use results of A.02; verify all three game versions, including manifest/loader behavior and optional APIs. |

License gate: no LICENSE file and no license metadata were found at review. Authorization for redistribution of derived builds is not established. Resolve before distributing them; do not infer permission from public visibility.

## Requirement register

Stage indicates primary implementation package, not priority. All P0 requirements remain cross-cutting acceptance gates in later stages.

| ID | Stage | Requirement | Status | Existing baseline / acceptance target |
|---|---|---|---|---|
| P0.01 | B | Minimize observer impact | Planned | Move recurring formatting/work off main thread; bounded nonblocking hot path, no forced GC or gameplay patching; measure mean overhead <=0.05 ms/frame in Passive and P95/P99 impact. |
| P0.02 | B | Self-profiling | Planned | Extend Update/hook/startup evidence with coverage, allocation, worker, queue and drop metrics; mark partial measurements. |
| P0.03 | B | Data validity | Planned | Preserve unavailable cells and calibration; explicit metric provenance, units, phase, freshness, coverage and elapsed-vs-CPU semantics. |
| P0.04 | B | Long-session stability | Planned | Bound queues/caches, handle overflow and I/O faults, safe shutdown; verify 2–4 hour stability. |
| P1.01 | B | Background CSV serialization | Planned | Replace producer-side row strings with bounded owned data; audit every output path, not just frames. |
| P1.02 | B | Disabled / Passive / Memory / Targeted / Full | Planned | Passive default without own Harmony hooks; independent opt-in instrumentation; safe mode selection before launch. |
| P1.03 | C | Targeted instrumentation | Planned | Preserve IL/reflection discovery; filters, allow/deny lists, library targets, patch safety and omission reporting. |
| P1.04 | C | Continuous mod load statistics | Planned | Add periodic timing/call counts independent of allocation and slow frames; per-thread accounting and bounded aggregation. |
| P1.05 | D | Configurable lag classification | Planned | Budget-relative classes, absolute freeze and sustained degradation; incident coalescing and diagnostic rate limits. |
| P1.06 | D | VR frame budget | Planned | Override/XR/confirmed-runtime/unknown sources; change events; distinguish application and compositor metrics. |
| P1.07 | A | Three Beat Saber versions | In Progress | Baseline targets 1.45.2; all three compile/runtime checks outstanding; 1.40.8 first. |
| P1.08 | C | Cross-mod attribution | Planned | Extend observed nesting into bounded caller/callee and root aggregates; label gaps, threads and async unknowns. |
| P1.09 | C | Instrumentation coverage | Planned | Expand candidate catalog to assembly inventories, hash/version, exclusion reasons, observed counts, late loads and losses. |
| P2.01 | C | Independent diagnostic switches | Planned | Skip disabled work, including per-call allocation/GC/stack/retention/edge collection. |
| P2.02 | E | Harmony-independent Unity object snapshots | Planned | Menu-only bounded scans with type/assembly/scene/resource counts; no strong object retention; preserve existing weak receiver evidence. |
| P2.03 | B | Worker-side statistics | Planned | Move percentile sorting and report preparation to worker; transfer immutable/owned snapshots without blocking main thread. |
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

These are static findings, not demonstrated runtime failures. See audit for evidence and details.

| ID | Priority | Stage | Finding | Status |
|---|---|---|---|---|
| AUD-01 | P0 | B | Writer cleanup can throw; partial construction can leak opened streams | Planned |
| AUD-02 | P0 | B | Failed writer does not account for already accepted but unwritten records | Planned |
| AUD-03 | P0 | C | Incremental patch installer has no explicit gameplay gate | Planned |
| AUD-04 | P0 | B/E | Retention type metadata has no independent cap or eviction | Planned |
| AUD-05 | P1 | B | Percentile window truncates samples without reporting coverage | Planned |
| AUD-06 | P1 | B | Default mode still constructs callback/retention objects and performs maintenance | Planned |
| AUD-07 | P0 | B/C | Memory/parser hook stack capture has no rate/budget limit | Planned |
| AUD-08 | P1 | B | Startup/stop/catalog/request filesystem paths are synchronous; full installer completion can run during gameplay | Planned |
| AUD-09 | P1 | B/D | Some defaults and fallback values can imply measurement where data is unknown | Planned |
| AUD-10 | P1 | A | README build property DisableCopyToPlugins is not implemented in the inspected project file | Planned |
| AUD-11 | P0 | B | Threaded log and hook producers may race with shutdown; audit publication and lifecycle | Planned |

## Change and validation record

| Package | Files | Build | Runtime / measured overhead |
|---|---|---|---|
| A.01 | ROADMAP.md, SPECIFICATION.md, docs/BASELINE_AUDIT.md, docs/VALIDATION.md | Not run (documentation-only) | Not run; no new measurements |

For each subsequent package record requirement IDs, changed files, base/commit, decisions, build and runtime results, overhead measurements, open assumptions, limits and remaining tasks. Record test environment and evidence location in [validation protocol](docs/VALIDATION.md). Do not label a task Validated without evidence.
