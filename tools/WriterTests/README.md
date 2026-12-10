# CaptureWriter fault tests

Run on Windows with the same .NET SDK and .NET Framework 4.8 targeting pack used to build BSProfiler:

```powershell
dotnet run --project .\tools\WriterTests -c Release
```

No game installation, running game, plugin installation, or real disk-full condition is required. The executable links the actual writer and record sources; only the IPA logger is replaced. The private queue/stream reflection is deliberately confined to this test executable. Test files are kept in the printed unique temporary directory (optional first argument: parent directory). A nonzero exit code means a failed assertion. Expected injected I/O errors may be printed by the logger.

Tests cover partial-constructor stream cleanup, full-queue rejection and pool return, drain/flush and post-close rejection, write failure with abandoned queued pooled records, and flush failure with written but unconfirmed records. Final status is checked after worker termination; post-close rejections are checked in memory because the status is a snapshot. Fault streams replace only a test instance's frame stream while the worker is blocked on an event. The event stream must remain open because its WriteLine receiver has already been evaluated. The frame file's disk contents are not evidence of a successful faulted write; the injected stream is in memory. The tests require the exact injected IOException and allow a periodic flush to confirm the gate event before the faulted frame. The frame header is synthetic; this is not a schema or performance benchmark.

This is a deterministic desktop .NET Framework test, not a Unity Mono runtime or hardware/disk fault test. It does not establish behavior under actual slow I/O, concurrent shutdown, a crash, or all filesystem failure modes.
