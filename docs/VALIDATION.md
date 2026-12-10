# Build and validation protocol

## Current evidence

Baseline commit: `6e226808cdae136794e704ae22e5283dd0f54b59` (schema 7, version 0.1.0).

| Beat Saber | Priority | Baseline build | Baseline launch / capture | Revised build / capture |
|---|---|---|---|---|
| 1.40.8 | Primary | Pass (user build log) | Smoke capture passed | 0002 build and generated manifest passed; 0003 not run |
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
