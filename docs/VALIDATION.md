# Build and validation protocol

## Current evidence

Baseline commit: `6e226808cdae136794e704ae22e5283dd0f54b59` (schema 7, version 0.1.0).

| Beat Saber | Priority | Baseline build | Baseline launch / capture | Revised build / capture |
|---|---|---|---|---|
| 1.40.8 | Primary | Pass (user build log) | Smoke capture passed | 0002 build and generated manifest passed; 0003 Passive VR and PCMod smoke passed |
| 1.44.1 | Required | Pass (user build log) | Not run | Not run |
| 1.45.2 | Preserve existing compatibility | Not run | Not run | Not run |

Baseline measurements below are from unchanged original code. A successful build is not runtime compatibility evidence. Do not change manifest metadata or game DLLs to hide baseline failures.

## A.02 — compile the unchanged upstream baseline

Run in PowerShell from the repository root, on Windows with .NET SDK and the net48 reference assemblies/developer pack available. Use actual installed game roots; the example base path follows the original csproj and must be adjusted if different. The baseline has a project property for BeatSaberDir, so no tracked file changes are needed. The script uses a separate detached worktree and cleans its generated outputs between versions. Close the game before any installation. The script builds only; it does not deploy or modify game instances.

```powershell
$base = '6e226808cdae136794e704ae22e5283dd0f54b59'
$instances = 'D:\BSManager\BSInstances' # Adjust to your actual instance root
$root = (Get-Location).Path
$worktree = Join-Path (Split-Path $root -Parent) 'BSProfiler-baseline-a02'
$results = Join-Path (Split-Path $root -Parent) 'BSProfiler-baseline-results'
if ((Test-Path $worktree) -or (Test-Path $results)) {
    throw 'Choose new worktree/results paths; do not overwrite previous evidence.'
}
git worktree add --detach $worktree $base
if ($LASTEXITCODE -ne 0) { throw 'Cannot create baseline worktree.' }
New-Item -ItemType Directory -Path $results | Out-Null
$required = @(
    'Beat Saber_Data\Managed\IPA.Loader.dll',
    'Libs\Hive.Versioning.dll',
    'Libs\0Harmony.dll',
    'Beat Saber_Data\Managed\UnityEngine.CoreModule.dll',
    'Beat Saber_Data\Managed\UnityEngine.XRModule.dll',
    'Beat Saber_Data\Managed\UnityEngine.SubsystemsModule.dll'
)
Push-Location $worktree
try {
    git rev-parse HEAD | Set-Content (Join-Path $results 'baseline-commit.txt')
    dotnet --info 2>&1 | Out-File (Join-Path $results 'dotnet-info.txt')
    foreach ($version in @('1.40.8', '1.44.1', '1.45.2')) {
        $game = Join-Path $instances $version
        $out = Join-Path $results $version
        New-Item -ItemType Directory -Path $out | Out-Null
        $missing = @($required | Where-Object { -not (Test-Path (Join-Path $game $_) -PathType Leaf) })
        if ($missing.Count -gt 0) {
            'BLOCKED: missing local references' | Set-Content (Join-Path $out 'status.txt')
            $missing | Set-Content (Join-Path $out 'missing-references.txt')
            continue
        }
        foreach ($rel in $required) {
            $file = Join-Path $game $rel
            $name = [Reflection.AssemblyName]::GetAssemblyName($file)
            $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash
            "$rel`t$($name.Version)`t$hash" | Add-Content (Join-Path $out 'reference-inventory.tsv')
        }
        # Only remove generated output inside the dedicated baseline worktree.
        foreach ($dir in @('bin', 'obj')) {
            if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
        }
        dotnet build BSProfiler.csproj -c Release "-p:BeatSaberDir=$game" -p:DisableCopyToPlugins=true 2>&1 |
            Tee-Object -FilePath (Join-Path $out 'build.log')
        $exitCode = $LASTEXITCODE
        "Build exit code: $exitCode" | Set-Content (Join-Path $out 'status.txt')
        $dll = 'bin\Release\net48\BSProfiler.dll'
        if ($exitCode -eq 0 -and (Test-Path $dll -PathType Leaf)) {
            Copy-Item -LiteralPath $dll -Destination $out
            Get-FileHash -Algorithm SHA256 (Join-Path $out 'BSProfiler.dll') |
                Format-List | Out-File (Join-Path $out 'artifact-sha256.txt')
        } elseif ($exitCode -eq 0) {
            'Expected DLL missing; investigate output' | Add-Content (Join-Path $out 'status.txt')
        }
    }
} finally {
    Pop-Location
}
```

Note: `DisableCopyToPlugins` is included for consistency with upstream README; no copy target uses it in the inspected csproj. Verify local build customization before running. Each version's original embedded manifest still declares gameVersion 1.45.2; loader rejection or warning is a baseline finding, not proof that code cannot be adapted. Keep build logs even on failure. Share `status.txt`, missing reference lists and relevant compiler output for all three versions; do not share proprietary game DLLs or unrelated personal files. Redact private paths if needed. The resulting DLLs are for local validation only until distribution authorization is established.

## A.02 — original runtime smoke test

Test a single version at a time, after a successful build and with a compatible local BSIPA installation. Back up any existing BSProfiler.dll and configuration outside Plugins, close the game, install only the matching build's DLL, then launch. Do not use a 1.45.2 binary to infer compatibility of 1.40.8/1.44.1. If the loader rejects the unchanged manifest, record it and stop that test; do not force loading or edit the baseline.

For each accepted version:

1. Remove/temporarily move `UserData/BSProfiler/full-callbacks.enabled` and `memory-snapshot.request` (preserve original files elsewhere). Original default is NOT a Harmony-free Passive.
2. Launch into menu; wait 30 seconds; play one control map, restart it, return to menu, then play another map. Exit normally.
3. Preserve loader/game log excerpts and the new `UserData/BSProfiler/<session>` directory. Record whether the mod loaded, created files and stopped normally.
4. Check session schema/version, game/Unity versions, monotonic timestamps, recorder availability, allocation calibration, memory-hooks status, XR metrics, process sample status, queue drops and CSV parse consistency. Distinguish empty/unavailable values from zero.
5. Record actual XR refresh and runtime independently of the CSV, headset/runtime, VR settings, mod versions and whether optional CustomJSONData is installed. Record any exception or warning. Do not infer unsupported APIs merely from absent calls.
6. If needed, separately test opt-in Full only in a controlled menu experiment, not an ordinary performance baseline. Wait for installation completion before starting gameplay; do not assume the original code prevents gameplay patching.
7. Snapshot support is a separate explicit menu test: a nonempty completed `.snap` is required as evidence. A failed request does not establish ownership; snapshots can pause the game. Do not use snapshots in ordinary performance baseline runs.

### Capability matrix (fill from actual results)

| API / dependency | 1.40.8 | 1.44.1 | 1.45.2 | Evidence |
|---|---|---|---|---|
| BSIPA / manifest loading | Smoke pass: BSIPA 4.3.6, original manifest 1.45.2 | Not tested | Not tested | Loader log and versions |
| Harmony | 7 memory/parser hooks installed, 0 failed; Full not tested | Not tested | Not tested | Installed/failed hooks, logs |
| ProfilerRecorder and marker units | CPU/GPU recorders valid; 15 tracked markers | Not tested | Not tested | session, marker catalog, frame cells |
| Unity Profiler memory counters | Values recorded; accuracy not independently validated | Not tested | Not tested | memory trend |
| XRDisplaySubsystem / refresh / timing | 120 Hz dominant; source unrecorded; timing/counters suspect | Not tested | Not tested | runtime config and frame values |
| Allocation counter calibration | Unavailable: startup probe failed; cells blank | Not tested | Not tested | session capability status |
| Memory snapshot API | Not tested | Not tested | Not tested | Explicit menu request result |
| Optional CustomJSONData hooks | v2/v3 installed; 22 v3 parser spans observed | Not tested | Not tested | DLL inventory and memory hook catalog |
| Mono runtime/version | Not tested | Not tested | Not tested | Game/runtime evidence where available |

## A.02 — baseline evidence recorded before patch 0002

- SDK 10.0.103, net48/C# 9; unchanged code built successfully against 1.40.8 and 1.44.1 after correcting the local instance path. 1.45.2 not tested. Initial missing references were environmental, not API incompatibilities.
- Local evidence ID: 1.40.8 baseline capture, 2026-12-10; game 1.40.8_7379, Unity 2022.3.33f1, BSIPA 4.3.6, plugin 0.1.0, schema 7. Build/stage reported DLL SHA256 `904C256813CFC4B8FA40D0BBA5676BEF02A5007B698996FDAD5CB87F06A76637`; the archive does not independently verify the loaded DLL hash. Raw archive and mod inventory are kept local.
- Default capture (Full disabled): 573.476 s until stop event, three GameCore visits, 64,898 frame rows (64,897 finite intervals, contiguous frame IDs), 58 summary rows totaling 64,897 intervals. All 16 CSV files parsed with consistent column counts. Recorded queue drops zero; not proof of zero loss on every path. Last frame timestamp 571.647 s; stop occurs later. No BSProfiler exception evident in captured events; game/mod warnings/errors occurred. Loader log, restart-specific evidence, and independent VR runtime checks not supplied.
- CPU/GPU recorders valid; 15 tracked markers. Windows memory sample status available. 7 memory hooks installed (5 GC.Collect overloads, 2 CustomJSONData methods), zero failed, 30 operation rows (8 explicit GC, 22 v3 JSON parser). No callback hooks, callback timing or retention coverage; no snapshot request. Per-thread allocation calibration failed and per-thread allocation columns are blank.
- XR refresh reported 120 Hz on 64,867 rows, 164.999 Hz on 31 rows; actual headset frequency/source not independently confirmed. App GPU time, dropped frame count and motion-to-photon zero-only when present; compositor GPU time almost constant at 447.264 ms; present count absent. Do not interpret as valid VR timing or proof of zero VR drops. Investigate in B/D.
- Frame intervals (ms, recalculated raw quantiles): all Median 8.335, P95 8.950, P99 9.392; GameCore (48,190 rows) Median 8.333, P95 8.929, P99 9.201. GameCore visit P99s: 9.204, 9.188, 9.196. 81 all-scene intervals >=50 ms, 9 in GameCore (including transitions). Different maps/contexts and short duration prevent a degradation conclusion.
- Partial previous Update elapsed cost: mean 0.0419 ms, median 0.037 ms, P95 0.051 ms, P99 0.073 ms, maximum 176.043 ms (menu, observed GC near 27.142 s). Does not include full hook/worker cost or establish causal GC attribution. No matched unprofiled comparison; overhead acceptance remains unverified.
- Settled-menu Mono used: 704,421,888 / 813,555,712 / 943,820,800 bytes. Private committed: 5,759,803,392 / 6,817,402,880 / 6,911,361,024 bytes. Growth warrants longer controlled experiments; not proof of a leak or ownership.
- Smoke test supports 1.40.8 launch, scene transitions, capture and shutdown despite original manifest mismatch. Full, snapshots, other game versions and long-session stability not validated.

## A.04 — build-time manifest selection (patch 0002)

`manifest.json` remains the source template. The build derives `BeatSaberVersion` from an exact numeric final directory component of `BeatSaberDir`, or accepts an explicit `-p:BeatSaberVersion=X.Y.Z`. It generates a manifest under `obj` and embeds it with the original logical resource name `BSProfiler.manifest.json`. No source metadata changes or automatic deployment. Directory names are not proof of the executable version. Other numeric versions are not certified by this change.

For a custom-named directory (for example `1.40.8 (old)`), explicitly pass the actual version. Rebuild when changing game references. Example:

```powershell
$instances = 'X:\BSManager\BSInstances' # Adjust for your machine
dotnet build BSProfiler.csproj -c Release -t:Rebuild "-p:BeatSaberDir=$instances\1.40.8" -p:BeatSaberVersion=1.40.8
```

Validation pending on Windows: build each available target separately; confirm the reported gameVersion, inspect generated JSON under `obj/Release/net48`, and independently inspect `BSProfiler.manifest.json` in the actual compiled DLL. Confirm source manifest is unchanged; test a custom directory with and without explicit version, switching versions without stale resources, and actual BSIPA launch. No runtime C# code or schema changes; 1.44.1/1.45.2 runtime and revised 1.40.8 launch remain pending. A local deployment script checking the *source* manifest will still warn until updated; it is not part of the repository.

## A.03 — baseline performance

Use matched configurations and preserve raw outputs. Compare game without BSProfiler (external timing source needed) and original default schema-7 capture (memory/parser hooks still active); later add Disabled, new Passive, Memory, minimal/extended Targeted and explicit Full. Keep same game version, mods and DLL versions, VR runtime/refresh, graphics settings, map/difficulty, play/restart sequence, and comparable warm-up. Repeated runs help establish natural variation. Avoid external overlays or profilers that differ across runs.

Initial smoke runs do not establish long-session stability. Follow with a menu-only 60-minute run, 30 plays of a fixed map, 30 restarts, repeated map/menu changes and a representative 2–4 hour session where practical. Compare gameplay intervals with gameplay intervals; retain separate menu/loading data. For no-profiler baseline, collect comparable timing via a consistent external runtime tool rather than pretending schema-7 CSV exists.

Metrics: frame-time median/P95/P99/max, budget misses with provenance, confirmed VR drops when supported, GC counts, managed allocation (when available), process/Unity memory, own Update elapsed/allocations and hook overhead where measured, queue/drop state, thread/handle counts where available. Record unsupported measurements. The Passive mean <=0.05 ms/frame target, allocation behavior and percentile impact require measurements; original Update self-time is not total observer overhead.

## B.01 (0003) — mode isolation smoke test

Use the same game instance and build for each run; restart between modes. Back up any existing mode.txt, legacy marker and snapshot request. Verify log and session metadata; no CSV header changes are intended.

- Default (neither mode file nor legacy marker): Passive. Frame/memory trend/summary/events files contain data; memory-hooks.csv and callback-catalog.csv are absent; memory-operations, slow-calls, callback-spikes, callback-allocations, frame-evidence, mod-memory and mod-fields have headers only. No retention-scan events. A harmless pending snapshot request must remain untouched.
- Explicit Passive with a legacy marker: same result; explicit mode wins.
- Disabled: no new session directory and no capture object. Invalid values (including Targeted) disable capture with an error, not a Full fallback.
- Memory: existing memory/parser hook catalog and spans where supported; no callback hooks or retention. Test snapshot separately in menu if desired.
- Full (explicit or legacy marker): old callback and memory instrumentation, retention and snapshot support. Wait in menu for callback installation to complete before gameplay; the inherited installer does not yet enforce a gameplay gate.
- Where a controlled diagnostic harness is available, inspect Harmony patch owners and confirm neither BSProfiler.memory-diagnostics nor BSProfiler.callback-timing is installed in Passive/Disabled. Do not infer absence of foreign patches or prove this solely from an empty CSV.
- Compare Passive against original schema-7 capture under matched settings; measure Update time, P95/P99, GC, loss and memory. No total overhead or long-session claim until validated.

### 0003 control captures (1.40.8)

User-provided local evidence, not committed raw logs. Both captures have MVID `560b3d4b-d17a-49aa-9196-dd5ebaf96ef3`, Passive mode, zero reported hooks and queue drops, 14 structurally valid CSVs and a stop event. Other modes and independent Harmony-owner inspection remain untested.

| Metric (GameCore only) | VR 20261210-022537-16904 | PCMod/F8 20261210-024204-25748 |
|---|---:|---:|
| Rows | 48,201 | 66,272 |
| Median frame ms | 8.332 | 6.060 |
| P95 / P99 frame ms | 8.899 / 9.156 | 6.229 / 6.285 |
| Mean previous Update ms | 0.034409 | 0.023853 |
| P95 / P99 previous Update ms | 0.044 / 0.059 | 0.032 / 0.044 |
| Max previous Update ms | 0.189 | 0.304 |

PCMod: 79,755 total frames, 509.410 s to stop; 1600x900, targetFrameRate 164, reported desktop refresh 164.999 Hz, median frame interval about 6.06 ms. User reports same maps/difficulties and no leaderboard interaction at end. XR fields unavailable. Do not interpret differences between VR and PCMod as code optimization. Per-thread allocation calibration remains unavailable in both.

Use PCMod/F8 for routine 5–10 minute smoke tests and repeated 30–60 minute regression tests: same maps/order, graphics, FPS settings as this control, mods, menu waits and no leaderboard interaction; restart between builds. Compare like-for-like GameCore intervals; repeat to estimate variance. VR remains necessary for XR metrics, VR-specific behavior and real 2–4 hour degradation. PCMod does not replace an external no-profiler control.

## B.02 (0004) — writer lifecycle and accounting

CSV headers and the 4096-entry queue capacity remain unchanged. Producers never wait for admission or disk; contention, full queue and closed/failed writer reject records. Legacy queue_dropped counts rejected submissions; new writer-status.txt records accepted, rejected, write_completed, flush_confirmed, abandoned_queued and accepted_unconfirmed. Flush confirmation means all streams successfully flushed, not durable fsync. An interrupted write or failed flush may leave partially written records; accepted_unconfirmed is conservative, not a proven loss count. Rejected is a snapshot; late rejected callbacks can occur after it. A timeout or inability to write the status file must not be interpreted as a clean capture.

- Normal PCMod smoke: stop normally, parse all CSVs, verify status=completed, accepted=write_completed=flush_confirmed, accepted_unconfirmed=abandoned_queued=0. Sum data rows across the 13 writer-owned CSVs (exclude available-markers.csv and hook catalogs) and compare with accepted. Expect rejected=0 under normal load; investigate any contention/overflow.
- In an isolated harness with a stub logger and temporary directory, exercise concurrent producers, sustained overflow, Dispose racing with producers, repeated Dispose and calls after closure. Check no exception escapes to producers, no deadlock, and accepted/confirmed accounting; late rejections are not necessarily in the status snapshot.
- Fault tests (isolated harness, not a live game): pre-create a directory where a later CSV file is expected to trigger partial startup failure; check earlier handles are released. Inject a stream write/flush/close failure using a test-only harness or filesystem fault; verify failure reporting, closure of every stream, abandonment and conservative flush accounting. A blocked filesystem can exceed the two-second join; verify the caller logs timeout rather than claiming success. No fault tests are claimed executed yet.

### 0004 PCMod evidence (1.40.8)

Session `20261210-025533-34736`: Passive, 79,208 frames, 504.460 s to stop. All 14 CSVs parse with consistent column counts. The 13 writer-owned files contain 79,866 data rows, exactly matching accepted, write_completed and flush_confirmed; rejected, abandoned_queued and accepted_unconfirmed are zero; failure=none. GameCore: 66,266 frames, previous Update mean 0.024015 ms, P95 0.032 ms, P99 0.044 ms; frame P95/P99 6.238/6.324 ms, seven intervals >=50 ms. The preceding PCMod 0003 control has mean 0.023853 ms and the same Update P95/P99. No material regression demonstrated by this single pair. Fault, overflow and shutdown races remain untested.

## B.03 (0005) — worker-side frame serialization

Frame headers, marker order, missing-value conventions and schema 7 are unchanged. The writer preallocates 4098 frame records (4096 queue slots plus producer and worker); each owns an array sized to startup marker count. Main-thread reads of Unity values and marker-derived statistics remain unchanged. Accepted records are exclusively worker-owned until serialized or abandoned; rejected records return to pool on the producer. No Unity API is accessed by the worker. Integer formatting is invariant. Other row kinds still use producer-side strings; P1.01 remains open.

- Repeat the PCMod/F8 control. Confirm all 14 CSVs parse, frame header exactly matches 0004, missing XR/allocation fields remain blank, marker columns align, timestamps and frame indices remain monotonic, and writer counts match data rows. Expect frame_pool_exhausted=0 and rejected=0 on the normal run.
- In an isolated test, cover quoted/comma/newline scenes, NaN/infinity, negative sentinel vs zero, extreme integer values, and alternating marker values across reused buffers. Compare against schema-7 formatting. Force producer rejection, queue saturation, write failure, drain and repeated reuse; verify buffers are never reused before consumption, and that statistics still run when frame admission fails.
- Compare GameCore Update mean/P95/P99 and GC against PCMod 0003/0004 controls. A startup pool allocation and worker-side formatting cost are tradeoffs; neither total overhead nor absence of per-frame allocations is established until measured.

### B.03 observed PCMod control result

User-provided session `20261210-031401-23336` (1.40.8, Passive, PCMod + F8, schema 7, MVID `d48dabed-a180-4e1f-a2d1-0ced43920d3c`). Target frame rate 164, VSync 1, observed GameCore median 6.059 ms (~165 FPS). 79,174 frame rows, 66,283 GameCore rows, 42 columns; all 14 CSVs parse with consistent field counts. 79,831 writer rows match accepted/written/flush-confirmed; rejected, abandoned, unconfirmed and frame pool exhaustion all zero. Final stop event at 506.065 s. GameCore previous Update mean/P50/P95/P99/max 8.99/8/12/16/298 us; GameCore frame P95/P99 6.229/6.282 ms and seven intervals >=50 ms. Compared with the recorded 0004 control (24.02 us mean, 44 us P99), observed mean fell ~62.6%; not a matched repeated trial or a measurement of total observer cost. XR and thread allocation columns remain unavailable. Fault tests remain open.

## B.04 (0006) — worker-side summaries

Preserve schema 7, the 10 s summary cadence, final partial window, nearest-rank percentiles, means, GC deltas and scene-at-summary semantics. One active SummaryRecord plus seven spare/in-flight records bound percentile sample storage to 8 x 4096 doubles (256 KiB plus object overhead). A replacement is rented before transferring the old window to the writer; failed admission returns the old window, and pool exhaustion rejects the summary and reuses the active window. The worker sorts only the populated prefix and writes the same 15 columns; no Unity API is accessed. All frames contribute to mean and worst; percentile coverage is exactly min(frames, 4096) first samples, documented in session.txt (not an unbiased estimate if truncated). A dropped summary loses the interval, not the independent frame records; GC baselines advance as before. `summary_pool_capacity` and `summary_pool_exhausted` are added to writer-status.txt; exhaustion counts as a rejected record.

- Repeat PCMod + F8 control with unchanged settings. Confirm all CSV headers and field counts, final summary, writer reconciliation and zero pool exhaustion/rejection under normal load.
- Compare summary values against a reference nearest-rank sort of the first min(frames, 4096) unrounded samples (rounded frames.csv values allow rounding tolerance only); verify all-frame means, max and GC deltas. Test one sample, partial final window, reused buffers with a shorter prefix, >4096 samples, zero/missing CPU/GPU and quoted scenes. Summary windows may include multiple scenes.
- Stress stalled worker, pool exhaustion, rejection, shutdown and injected I/O failure: no producer waits, no window reuse before worker release, no stale samples or double returns, all rejected/abandoned rows accounted for. These tests are still required.
- Compare Update tail and per-summary spikes against 0005; do not expect a large mean improvement from a once-per-10-second operation. Total overhead remains unmeasured.

### B.04 observed PCMod control result

Session `20261210-032632-40860` (1.40.8, Passive, PCMod/F8, schema 7, MVID `87745f8b-14b5-46a5-a9b7-3d2a3df25f7a`), stop at 512.997 s. All 14 CSVs have consistent field counts; 80,669 frame rows and 81,338 writer-owned data rows match accepted, written and flush-confirmed. Rejected, abandoned, unconfirmed and both pool exhaustion counts are zero. All 52 summary windows account for the 80,668 frame intervals; independently recomputed nearest-rank P50/P95/P99 and maxima match exactly; mean differences <=0.000536 ms (rounded CSV input/output). GameCore 66,280 rows; previous Update mean/P50/P95/P99/max 9.63/9/13/17/161 us; frame P95/P99 6.233/6.298 ms, seven intervals >=50 ms. Aligning the summary's last frame to the next row's previous Update value gives 42 GameCore summary-ending frames (excluding final shutdown window): mean/median/max 11.24/10/73 us vs 41 frames at 165/174/250 us in 0005. This is a single pair, not a controlled repeated trial. Windows >4096 samples, contention and fault injection remain untested.

## B.05 (0007) — writer self-profiling

Keep all schema-7 CSV headers and accounting unchanged. Worker-owned fields are appended to writer-status.txt at finalization, not enqueued. `worker_wall_ms` covers the worker loop through cleanup (includes idle and blocking); `worker_cpu_ms` is Windows GetThreadTimes kernel+user CPU delta in ms (empty if unavailable); `worker_record_elapsed_ms` sums record processing attempts including buffer return; `worker_flush_elapsed_ms` sums explicit all-stream Flush attempts. Elapsed spans include waits and overlap wall/CPU, so never add these to CPU or to one another as total observer CPU. CPU and allocation readings exclude final status formatting/writing; allocation delta begins after worker-specific 4096-byte calibration and is empty if unsupported, including when the shared API probe fails. `worker_frame_rows_written` counts successful frame WriteLine calls, not durable writes. `queue_sample_count`, `queue_depth_sampled_mean` and `queue_depth_sampled_max` describe roughly one-second, unweighted worker-side samples of queued entries excluding the in-flight record (not an exact peak or time-weighted mean). A stalled worker cannot sample while blocked. No new producer-side per-frame measurements or Unity calls on the worker. These are final session totals, not periodic time series. Startup/cleanup cost outside worker, per-hook costs, main-thread collection/processing split and profiler-owned memory are still incomplete.

- Repeat the standard PCMod/F8 control. Verify writer accounting, pool fields, unchanged headers and `worker_frame_rows_written` matching frames.csv when completed without loss. Worker wall and elapsed values should be nonnegative; CPU should be nonnegative and consistent with wall time within clock precision when available. Empty CPU/allocation values are unsupported, not zero. Compare Update mean/tails and GC against 0006; normalize worker CPU by written frame rows only as a session-wide proxy, not gameplay-only or total overhead.
- Confirm queue sample count >0 for a normal session, sampled mean between zero and sampled max, sampled max <=4096. Verify in a harness with idle/loaded writer, controlled queue buildup, unsupported counter, shutdown, fault and blocked disk. No exact high-water or periodic worker timeline is claimed.
- Total observer cost still requires a matched no-profiler control and coverage of other instrumentation paths. No test of this patch is claimed yet.

### B.05 observed PCMod result

Session `20261210-033919-7348` (1.40.8, Passive, PCMod/F8, schema 7, MVID `fc7ae9fa-8978-4c40-a3a8-93367987b991`): 79,210 frame rows, 79,868 writer-owned rows, all accepted/written/flush-confirmed; 14 structurally valid CSV files. Rejected, abandoned, unconfirmed and both pool exhaustion counts are zero; status completed, failure none. Worker wall 504,445.211 ms, CPU 2,593.75 ms (~0.514% of one logical processor), record elapsed 1,239.274 ms, flush elapsed 15.531 ms; allocation unavailable. 498 queue samples, mean 0.01, sampled max 3. CPU normalized by written frame rows is 32.75 us/frame, not a gameplay-only measure. GameCore 66,277 rows; previous Update mean/P50/P95/P99/max 9.39/9/13/16/156 us; frame P95/P99 6.220/6.280 ms, seven intervals >=50 ms. Whole-session previous Update mean 9.55 us. Single normal run; unsupported allocation and fault/long-session tests remain open. CPU and elapsed costs must not be treated as equivalent or summed into a validated overhead metric.

## B.06 (0008) — immutable event and incident records

ProfilerBehaviour event and incident CSV serialization now runs on the writer. Event detail composition (including startup and GC context) remains on the producer; the record stores a timestamp and immutable strings, and incident records copy all scalar values. No Unity API on the worker. Legacy preformatted Event calls from other components are retained. This introduces one small object per migrated low-frequency event/incident and one reference per queue entry, not a per-frame allocation. CSV headers and logical fields are unchanged; event kind is now consistently quoted for migrated events (CSV-equivalent). No schema bump. No changed incident thresholds or event sampling. Rejections and abandoned entries use existing writer accounting. No new pool.

- Repeat PCMod/F8; check all CSV field counts, event kind/detail values including startup, GC, scene, focus and stop; confirm multiline/quoted log entries parse as one logical row if present. Incident field order, blank unavailable readings, units and timestamps must remain unchanged. Confirm writer totals against CSV rows, zero losses in normal operation, and compare self-profiling totals with 0007. A single run cannot establish small overhead changes.
- Remaining producers (memory trend, snapshots, callback/retention diagnostics, legacy event calls), message composition, fault and contention tests are not completed by this patch.

### B.06 runtime evidence

Commit `bc8f1020ff443ba113a9ee687c5aa944eccb1465`, 1.40.8 Passive, PCMod + F8, capture `20261210-035152-15408` (local archive). All 14 CSV files parse with consistent column counts. 79,635 frame rows, 66,280 GameCore rows, 82 events and 16 incidents; 80,296 writer rows equal accepted, write_completed and flush_confirmed; no rejection, abandoned or unconfirmed records or exhausted pools. Worker wall 508,422.145 ms, CPU 2,656.25 ms; queue sample mean 0.008, max 3 (502 samples). GameCore previous Update elapsed mean 8.696 us, P95 12 us, P99 15 us, max 323 us; frame P95 6.229 ms, P99 6.283 ms, seven intervals >=50 ms. GameCore selection is by row scene; previous Update timing can cross scene boundaries. Not a matched repeated experiment or a fault test. Unity log includes one Exception event, also present in the prior capture; no writer failure.

## B.07 (0009) — memory trend records

MemoryTracker captures all 27 fields at the original sampling point and submits an immutable MemoryTrendRecord to the existing bounded writer queue. UTC formatting, integer formatting, CSV escaping and serialization occur on the writer. Process sample age is captured on the producer before enqueue; no Unity or process API calls from serialization. Signed deltas are nullable: null means unavailable, and negative values remain valid decreases. Existing sampling schedule, checkpoints, GC counters, schema and headers remain unchanged. The three MemoryTracker event producers use the typed event path; snapshot rows are still preformatted.

Repeat the standard PCMod + F8 scenario. Check every CSV column count, writer accounting and pool exhaustion; verify memory-trend timestamps, process sample age, GC deltas, previous-sample and startup deltas, and settled-menu deltas. Verify unavailable process samples have blank values, valid zero deltas are retained and negative deltas are not dropped. Compare GameCore Update mean/P95/P99 and worker CPU with 0008. Synthetic missing-counter and signed-delta cases and Memory/Full snapshot tests remain outstanding; a Passive smoke test cannot establish their correctness.

### B.07 runtime evidence

Commit `29a334b06266563e2007b362dc0d2ecc2ed063ae`, 1.40.8 Passive PCMod/F8, capture `20261210-040358-16924` (local archive), MVID `b583e4f3-f08b-4ca9-a357-910b77ec4f28`. Stop at 509.168 s. All 14 CSV files have consistent column counts, 80,061 frame rows and 516 memory-trend rows with 27 fields; 12 negative Mono and 59 negative private-memory previous-sample deltas, unavailable initial process fields blank. 80,725 writer-owned rows equal accepted/written/flush-confirmed; zero rejected, abandoned, unconfirmed and pool exhaustions. GameCore 66,278 rows; previous Update mean/P50/P95/P99/max 9.322/9/12/17/128 us, frame P95/P99 6.230/6.284 ms, seven intervals >=50 ms. Worker wall 509,088.197 ms, CPU 2,828.125 ms, 505 queue samples, mean 0.107, max 3; allocation unavailable. Whole-session Update mean 9.447 us. One ordinary run; not evidence for snapshot paths, fault tolerance or total overhead.

## B.08 (0010) — memory operation and snapshot records

Memory/parser finalizers now submit immutable MemoryOperationRecord values, and snapshot request, timeout, completion and failure paths submit SnapshotRecord values. CSV escaping, integer/decimal formatting and row assembly occur on the writer. Preserve schema-7 headers, signed GC deltas, actual producer thread ID, original start/end context and nullable size/duration. Text quoting may differ but parsed values are unchanged. Stack capture, method description, Unity snapshot request, callback file-size lookup, and existing lifecycle/timeout policy remain on their original threads. This patch does not limit stack-capture cost, change snapshot behavior or resolve existing snapshot/shutdown races. No Unity access from serialization.

- Use a short 1.40.8 PCMod session in Memory mode; verify memory hooks catalog, nonempty memory-operations.csv (15 fields) when covered operations occur, parser spans with original start/end context, nonnegative elapsed duration, and CSV parsing of multiline stack traces. Verify no callback hooks and no retention tracking. Do not compare Memory-mode overhead against Passive as if configurations matched.
- For snapshot validation, use a separate menu-only Memory-mode session with an explicit memory-snapshot.request. Check memory-snapshots.csv (8 fields): requested has blank duration/size/detail; completion/failure preserves actual status and file size if known; timeout preserves blank duration and size and the explanatory detail. Snapshot files can be large and sensitive; share CSV/log evidence only, not the .snap. If the runtime does not support a completed snapshot, report the failure rather than forcing it. No synthetic timeout or fault test is claimed here.
- Verify all writer counters and parsed row counts, including non-frame records. Return to Passive for matched performance tests. Full callback and retention records, startup catalogs and fault/contended shutdown tests remain open.

### B.08 runtime evidence

Commit `7c1abb3238d5597a22713a727b39a4ffb31911e3`, 1.40.8 Memory PCMod/F8, capture `20261210-042540-13572` (local archive), MVID `a08dd670-e4ef-4e19-847a-26d5ea4a004b`. Stop at 503.637 s. All 15 CSV files parse with consistent column counts; 79,084 frame rows, 28 memory-operation rows (8 explicit GC.Collect calls on main thread, 20 JSON parser operations on background threads), 7 installed memory hooks and zero failures. No callback hooks or retention tracking. All 79,770 writer-owned rows match accepted/written/flush-confirmed; zero rejections, abandoned, unconfirmed and pool exhaustions. GameCore 66,281 rows, previous Update mean/P50/P95/P99/max 9.114/9/13/17/151 us; frame P95/P99 6.233/6.289 ms, seven intervals >=50 ms. Worker CPU 2,562.5 ms, sampled queue mean 0.211/max 4. Allocation counter unavailable. Five explicit GC calls with observed collection deltas lasted 81.519, 125.013, 188.568, 200.512 and 208.744 ms; no causal leak conclusion. Snapshots and fault paths remain untested. Not a matched Passive comparison.

## B.09 (0011) — immutable retention records

ModRetentionTracker submits immutable ModMemoryRecord and ModFieldRecord values. Only numeric values and strings enter the queue; no Unity objects, reflected fields, receiver references, or mutable scan state. Existing weak-reference collection, scan schedule, limits, field inspection, baseline updates and schema-7 headers are unchanged. Negative count/alive deltas remain valid, unavailable values remain blank. Retention scan events use the typed event path. Reflection, native size queries, string descriptions and scan aggregation still run on the producer; existing type-cache and scan-budget concerns remain open.

Use a separate Full-mode PCMod smoke test. Stay in the menu until callback installation finishes (callback-install-finished event or completed installation message); if it does not finish, do not proceed to gameplay. Allow at least two completed retention scans and verify nonempty mod-memory.csv (15 fields) and mod-fields.csv (16 fields) where supported, signed deltas, sample IDs, missing fields, consistent CSV quoting and writer accounting. Inspect callback/retention errors and losses. Full can incur significant instrumentation and GC overhead; do not compare it as a matched Passive benchmark. Synthetic field-delta, contention, fault, long-session and menu-only gating tests remain outstanding.

### B.09 runtime evidence

Commit `b82c05ee2efbf0e7ffa5ea25e75d2d2a123e5837`, 1.40.8 Full PCMod/F8, capture `20261210-044652-8816`. Initial Full run crashed in native Mono during callback metadata reflection; this run excludes NalulunaCounters before assembly type discovery. Menu wait increased to two minutes and F8 was activated late on the last map; not a matched performance benchmark. Installation complete, 3656 installed, 17 failed, 8733 omitted by extra-hook limits. Stop at 596.422 s; all 16 CSV files parse with consistent column counts. 92562 frame rows, 3081 mod-memory rows and 43987 mod-field rows; 15 completed retention scans, five scans at 8192 tracked instances and 504713 cumulative rejected observation attempts at last scan (attempts, not unique objects). 148899 writer-owned rows match accepted, written and flush-confirmed; two rejected submissions, no abandoned/unconfirmed accepted rows or pool exhaustion. Rejected kinds and causes unknown. Worker CPU 3406.25 ms, sampled queue mean 0.314/max 9. GameCore 66242 rows; previous Update mean 19.627 us, P95/P99 30/91 us; frame P95/P99 6.250/6.318 ms, eight intervals >=50 ms. Full is experimental; this run does not establish native reflection safety, leak attribution, or complete retention coverage.

## C.01 (0012) — opt-in Full assembly allowlist

Create `UserData/BSProfiler/callback-assemblies.txt` beside mode.txt, one exact assembly simple name per line (case insensitive; blank lines and lines beginning with # ignored). Read at startup of callback installation only. Absent file preserves Full behavior; an empty file selects no callback assemblies. Unexpected read failures abort callback installation instead of silently enabling all assemblies. Existing framework exclusions and the NalulunaCounters quarantine take precedence. Filter before GetTypes and IL scanning of each assembly; the subsequent patch pass uses only discovered assemblies. Emit selection events and catalog entries for skipped and requested-but-unselected assemblies. Memory hooks remain independent. This is not the final Targeted mode: selected assemblies may still reference unselected assemblies during IL resolution; unsafe Mono reflection, method-level selection and a total hook cap remain open. Catalog completion does not mean all requested methods were patched.

Test Full PCMod with allowlist `SongCore` and `Camera2`, wait until installation completes and keep two minutes in menu before F8. Verify callback-selection and callback-selection-result, installed catalog entries only in allowed assemblies, counts/failures, retention coverage, writer accounting and no crash. Check empty and unknown-name lists in separate menu-only tests; check absent file only if unrestricted Full is intentionally desired. Do not interpret the filtered run as a matched benchmark of the earlier unrestricted Full. No new schema.

### C.01 runtime evidence

Commit `ba22a4c42897cf6360471f7c0c78b25c7e3d0038`, 1.40.8 PCMod Full with SongCore and Camera2 allowlist, capture `20261210-050427-22704`, MVID `8226c82c-6cea-4f11-ba8f-8c0b0de44177`. Stop 503.050 s. First MainMenu interval 42.826 s (not the prescribed two minutes); three GameCore intervals. Installation complete, 204 installed (109 SongCore, 95 Camera2), zero failures, 13 discovery failures; 3557.382 ms wall / 488.735 ms work. All 16 CSVs have consistent column counts; 78,642 frames, 81,930 writer-owned rows equal accepted/written/flush-confirmed, two rejected, zero abandoned/unconfirmed and pool exhaustions. Worker CPU 2296.875 ms, queue sampled mean 0.692/max 22; allocations unavailable. GameCore 66,276 frames; previous Update mean/P50/P95/P99/max 11.812/11/17/24/423 us; frame P50/P95/P99 6.059/6.233/6.292 ms, eight intervals >=50 ms. Twelve completed retention scans, four at 8192 observed instances, 83,788 rejected observation attempts at last completed scan. One type, `SongCore.Patches.VariableMovementDataProviderPatch+<>c`, reached 8134 alive observations in a scan. This is a coverage issue, not a leak finding. Not a matched performance comparison; empty/unknown allowlist and reflection safety remain unverified.

## B/E (0013) — bounded retention by type

Keep the existing global limit 8192, add 256 tracked weak observations per concrete runtime type and 512 distinct admitted types per capture (no eviction). Counts include pending observations and dead receivers awaiting scan removal. No receiver is strongly retained by the budgets. Admission remains serialized, with a fast rejection path for an already-saturated type; dead-instance removal returns its slots. The 512-type cap also bounds the existing reflection metadata cache. Type churn can exclude later types; this is intentionally incomplete coverage, not representative sampling or a heap count. The limits are provisional and not configurable yet. `mod-memory.csv` keeps schema 7 and its existing cumulative `observation_attempts_dropped` field, now 64-bit and a sum of the three limit reasons captured once per scan. `retention-scan-complete` includes cumulative reason counters and limits; `retention-type-limit` events report per-type cumulative and new rejected attempts since the prior reported scan. Counters are attempts, not unique objects; independently sampled concurrent counters need not describe one atomic instant. Event delivery is subject to normal writer rejection. No changes to hook selection, scan cadence, field inspection or global writer accounting.

Test with the same 0012 allowlist and PCMod/F8 maps. Verify each `mod-memory.csv` alive count <=256, tracked_types <=512, global tracked count <=8192, reason totals equal the cumulative drop count in scan-complete events and corresponding memory rows; verify per-type limit events when saturated. Compare scan durations, number of completed scans, other observed types, writer status and Update overhead. Test reuse of slots after GC/scan and later maps, preserving signed deltas. Do not interpret a cap-limited count as the true live population or a lower count as a leak fix. Synthetic concurrent admission, distinct-type saturation, overflow, and stress tests remain pending.

### 0013 runtime evidence

Commit `7a1dbfea89e905c79fd4326368441f0746dddbfa`, capture `20261210-052054-38588`, MVID `f60c316d-b97a-4494-bbb2-c5a45fd15288`, 1.40.8 PCMod Full with SongCore and Camera2 allowlist. Shortened scenario: one GameCore interval 48.920–262.107 s, stop 328.926 s. 204 hooks installed, zero failures, 3547.040 ms installation wall. Ten completed scans, maximum 333 observed overall and 256 for any type, maximum scan span 515.163 ms, final menu scans 36 and 33 observed. Last scan: 34,538 rejected observation attempts, all per-type (34,240 VariableMovementDataProviderPatch+<>c and 298 CustomCharacteristicsPatch+<>c__DisplayClass0_0); no global or distinct-type rejection. All 16 CSVs structurally valid; 53,720 writer rows match accepted/written/flush-confirmed, 51,376 frames, zero rejected/abandoned/unconfirmed, pool exhaustions or writer failure. GameCore previous Update mean 10.676 us, P50/P95/P99 10/14/21 us. Shorter run not a matched performance comparison; multi-map reuse and concurrency stress remain untested.

## C.02 (0014) — separate Targeted mode

Set `mode.txt` to `Targeted` and supply nonempty `callback-assemblies.txt` with exact assembly simple names, case insensitive, one per line; blank lines and `#` comments ignored. Missing, unreadable or empty selection disables capture at startup and logs a configuration error, never falling back to unrestricted Full. Targeted captures normal passive telemetry and callback instrumentation for selected assemblies. By default it has no memory/parser hooks, snapshot requests or receiver retention. In Targeted only, presence of `targeted-memory.enabled` enables the Memory hook and snapshot bundle; presence of `targeted-retention.enabled` enables weak receiver observation/scans. Files are sampled at startup; restart for changes. Full's existing optional allowlist/quarantine and Memory/Passive/Disabled behavior remain. This is assembly targeting, not method-level targeting, safe metadata resolution, or a hard overall hook limit. Unknown or quarantined names do not cause unrestricted selection. Schema 7 unchanged. Existing legacy Full-only session flag is preserved; separate callback tracing flag and selected Targeted names added.

Smoke: same SongCore/Camera2 allowlist, no switch files, 30 s in first menu, one F8 map, 30 s menu, exit. Expect selected-only callback catalog and callback rows, no memory or retention rows/hooks/scans, snapshot requests untouched, normal writer completion. Independently test switches one at a time, missing/empty/unknown allowlists, other modes and multiple game versions later. Do not claim zero Harmony hooks for Targeted.

## Later-stage regression tests

- Writer: bounded queue saturation, concurrent producers, ownership of sample buffers, CSV escaping/culture/missing cells, injected I/O failure, partial initialization, shutdown races and accepted/rejected/abandoned record accounting.
- Modes: no BSProfiler-owned patches in Passive; no capture in Disabled; independent switches; no patch/unpatch work during gameplay; existing other owners' patches unchanged.
- Instrumentation: nested/recursive calls, throwing methods, parallel calls, overflow, unobserved parent/async origin, library caller attribution and intentionally partial coverage. Assert observed self time is not full CPU-exclusive time.
- Memory: weak receivers can disappear, distinct-type churn remains bounded, no full scans in gameplay, checkpoint cancellation on scene changes, snapshot request behavior separate from normal telemetry.
- Analyzer: schema-7 fixtures, new schema fixtures, missing/truncated files, time alignment, lost records, no unsupported causal claims, normalized comparisons and controlled multi-mod interaction scenarios.
- Performance: warm-up and matched repeated runs; publish observed overhead and variability rather than only averages. Keep synthetic test components out of user builds.

## Evidence log template

Record each run separately, including failures; use links or local evidence IDs, not copyrighted DLLs or private logs in public git.

| Field | Value |
|---|---|
| Package / requirement IDs | |
| Commit / schema / DLL SHA256 | |
| Game, Unity, BSIPA, Harmony, Mono versions | |
| Mode / diagnostics / mod hashes | |
| Headset, runtime, refresh source, settings | |
| Map, difficulty, scene sequence, duration | |
| Build exit code / warnings | |
| Runtime result / exceptions / capability gaps | |
| Measured overhead / comparison / drops | |
| Evidence location | |
| Not tested / limitations | |
| Acceptance decision | |
