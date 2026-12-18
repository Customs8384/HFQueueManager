# Test plan: log retention and SMB fault injection

This page describes the automated harness in `tools/tests/HFQMPruneTests.cs` and a larger matrix of fault scenarios to run against a **disposable** test share. The manual checklist for everything else is [TESTING.md](TESTING.md).

None of this had been compiled or run when it was written (the author's environment had no C# compiler). Treat the first run on Windows as part of the test.

## Safety boundary

- Use a test PC or VM and an **empty, disposable SMB share**. Never point a test at the real model library or at an existing `_hfqm_logs` folder.
- The harness works only inside `%TEMP%\HFQM_TEST_ONLY_<guid>` and deletes only that folder. Read it before you run it.
- For network fault tests, isolate the test server and client, or use a dedicated share. Do not restart the production SMB service, revoke permissions on shares other people use, or block networking system-wide.
- For every scenario record a unique case ID, the UTC time, the client and server OS, the SMB dialect, file sizes and hashes before and after, and the exact error or status observed.
- A fault counts as **injected** only when it is separately observed (a failed read or write, a disconnect, access denied). If the fault did not happen during the relevant I/O, the result is *inconclusive*, not a pass.

## What "correct" means for log retention

Two properties, and both must hold:

- **Safety.** A segment is deleted only if its two copies are proven identical *now*: the same length and the same CRC32, read from both sides immediately before the delete. A cached size, or a CRC recorded in an earlier cycle, is not enough. If either side cannot be read, is missing, or differs, nothing is deleted.
- **Liveness.** Segments that *are* identical eventually age out, also when they were verified in an earlier cycle (the quick path reads no bytes), and a segment that exists on only one side never blocks that.

A test suite that checks only safety would pass a program that never deletes anything. Reading the code, version 3.0.12 had exactly that defect: retention stopped working in normal use, and a safety-only test such as P02 would still have passed. P07 and P09 exist for that reason.

## The harness

`tools/tests/HFQMPruneTests.cs` is compiled together with `HFQueueManager.cs` so it can reach the internal `ConsoleLogService`. It does not start the WinForms app. It calls the real `MirrorCycle` method by reflection and checks the files left behind. It uses the constants in the code (20 segments kept, 100 offline cap).

Build and run on Windows, from a **copy** of the project:

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:exe /out:HFQMPruneTests.exe /main:HFQMTests.Runner ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Security.dll ^
  HFQueueManager.cs tools\tests\HFQMPruneTests.cs
HFQMPruneTests.exe
```

Use `Framework` instead of `Framework64` for the 32-bit compiler. `/main` selects the test runner instead of the WinForms entry point. The exit code is 0 only if every check passes. CI runs the same commands.

| ID | Kind | Setup | Expected |
| --- | --- | --- | --- |
| P01 | safety + basic | 21 identical segments on both sides, full verify | Oldest pair removed, 20 on each side |
| P02 | safety | 21 recorded segments, oldest share copy changed with the same length, quick cycle | Both copies of the oldest segment kept |
| P03 | repair | One segment, share copy changed, full verify | Share copy replaced with the PC copy |
| P04 | repair | (same as P03) | Old share copy preserved as `.conflict-<time>` |
| P05 | policy | Share unreachable, 101 local segments | At most 100 kept (the oldest unsynced history is lost, and a warning is logged) |
| P06a-c | outage | 21 local segments while the share is absent, then present, then a second cycle | Offline: all 21 kept. Reconnect: backlog mirrored, oldest pair pruned, 20 identical pairs. Second cycle: no change |
| P07 | liveness | 22 recorded identical segments, one quick cycle | The oldest two pairs removed, 20 remain. A second cycle changes nothing |
| P08 | safety | Share copy of the oldest segment held open exclusively (unreadable) | Nothing deleted, and **no newer segment deleted instead**. Once readable, the oldest pair is pruned |
| P10 | safety | The share copy can be read but not deleted (held open with read sharing only) | Nothing is deleted on either side, so there is no half-pruned pair and no share-only orphan. Once the hold is released the pair is pruned |
| P11 | safety | The share copy was deleted but the local copy is locked (readable, not deletable) | The local copy stays and is never pushed back to the share. Once the lock is released it is deleted |
| P09 | liveness | 21 pairs plus an older segment that exists only on the share | The share-only segment is left alone and the oldest pair is still pruned |

If a test fails, the line names it. P07 failing means retention has stopped working in normal use; P02 or P08 failing means data can be deleted that should not be.

## Fault matrix for a disposable SMB share

Run P01-P11 on local folders first, to separate retention logic from SMB behaviour. Then work through this table on the test share, restoring connectivity and permissions after each case, running **Verify Sync**, and comparing hashes of the local and share segments. Priority: P0 must pass before a release, P1 should, P2 is for confidence.

| ID | Pri | Area | Fault (test share only) | Trigger | Expected | Evidence | How |
| --- | --- | --- | --- | --- | --- | --- | --- |
| S01 | P0 | Retention | 21 equal segments; change bytes in the oldest share copy without changing its size | Normal quick cycle | Neither copy is deleted. (The quick path reads no bytes, so the difference is found by Verify Sync, see S03.) | CRCs and file list before and after | P02 |
| S02 | P0 | Retention | 21 identical segments | Full Verify Sync | Only the oldest verified pair is removed; 20 remain on each side | File names and CRCs | P01 |
| S03 | P0 | Conflict | Change an equal-length share segment | Full Verify Sync | Old share copy kept as `.conflict-*`, pair restored | Conflict file and CRCs | P03, P04 |
| S04 | P0 | Outage | Disconnect the test host during a segment copy | Wait for retry, then restore | No false success, local logs intact, converges after reconnect without overwriting | Status line, byte comparison | Windows |
| S05 | P0 | Outage | Make the share unavailable during a multi-GB download | Reconnect | File stays `.part` until size and hash pass; no fabricated completion | `.part` offsets, hashes, queue status | Windows |
| S06 | P0 | Permission | Remove WRITE on the test share only | Start log mirror and a download | Access denied is a failure, not "missing"; nothing deleted or "repaired" | Status, zero remote deletions | Windows |
| S07 | P0 | Permission | Remove LIST/READ while files exist | Refresh folder panes, run verify | Panes do not show zero or cache empty; retry with backoff | State age, log tags | Windows |
| S08 | P0 | Concurrency | Three parallel downloads near the limit of a quota-limited volume | Corrupt-file replacement alongside other reservations | Reservations are counted; fail safely, no file lost | Free and reserved bytes | Windows |
| S09 | P1 | Recovery | Interrupt while a `.part` exists | Restart | Resumes at the right offset; hash and size checked before rename | `.part` size, final SHA-256 | Windows |
| S10 | P1 | Log writer | Fail a local write after part of a batch is written | Retry the batch | Every line exactly once, no truncation or duplicate | Line IDs, bytewise | Needs a write seam in the code (not yet present) |
| S11 | P1 | Log writer | Edit the open segment between retries | Retry | Not detected: the writer owns its active segment exclusively. This is documented behaviour, not a bug | Documentation | Doc only |
| S12 | P1 | Retention | Share inaccessible while 101 segments of 10 MB are created | Offline prune | Documented loss of the oldest unsynced history, never reported as complete | Lost segment IDs, warning | P05 + Windows |
| S13 | P1 | Root change | Switch the Target Root from share A to share B after a sync | Mirror cycle | B is rebuilt; A is not treated as synced with B | `logsync.state`, inventory | Windows |
| S14 | P1 | Shutdown | Close while logging and the share is unreachable | Wait for the close timeout, relaunch | No hang, last lines local, catch-up on next start | Duration, last line | Windows |
| S15 | P1 | Idempotence | Five cycles with no changes | After a full verify | No duplicate bytes, no conflict files, no unnecessary remote writes | Hash, mtime, count | Windows |
| S16 | P1 | Partial tail | Truncate a share log to a valid prefix | Verify Sync | Only the missing suffix is copied | Byte equality | Windows |
| S17 | P1 | Corruption | Change the prefix of a share log that is also shorter | Verify Sync | No append onto a different prefix; conflict kept and repaired | Hashes, conflict name | Windows |
| S18 | P1 | File lock | Open an old share log exclusively | Prune or sync | Failure reported; the only good local copy is never removed | Error log, inventory | Windows (P08 covers the logic) |
| S19 | P2 | Performance | Add latency or a rate limit to the test network | Hash 1 GB or more and watch the UI | Bars update, controls stay responsive, Stop works | 500 ms progress callbacks | Windows |
| S20 | P2 | Paths | Long nested path and Unicode file names | Download and verify | Stable mapping; "verified" only when actually checked | Paths, checksums | Windows |
| S21 | P0 | Reconnect | 21 unique segments created while the share is down | Restore, mirror, run again | All mirrored before pruning; exactly 20 identical pairs; second pass is a no-op | Per-segment hashes at each step | P06a-c + Windows |
| S22 | P0 | Retention | 22 segments already recorded as verified | One quick cycle | The oldest two pairs are removed (liveness) | File lists | P07 |
| S23 | P0 | Retention | The share copy of the oldest segment is unreadable | One quick cycle | Nothing deleted, and no newer segment deleted in its place | File lists | P08 |
| S24 | P1 | Retention | A segment exists only on the share, older than all others | One quick cycle | It is left alone and does not block pruning | File lists | P09 |
| S25 | P1 | Interface | Download on slow Wi-Fi; let a repo finish | Watch Active Downloads | The row disappears and does not come back | Screenshot | Manual |
| S26 | P1 | Interface | Click **Check Updates** on slow Wi-Fi | Click, then **Stop Check** | The window stays responsive; stop works | Manual | Manual |

## Procedure

1. Run P01-P11 locally. Fix any failure before touching the network.
2. Work through the matrix on the test share, P0 first.
3. After every case: restore the network and permissions, press **Verify Sync**, and compare local and share segment hashes. Reconcile conflict files.
4. Record PASS, FAIL or INCONCLUSIVE for each case with the evidence.
5. After any fix to retention or the log mirror, re-run P01-P11 and S01-S03, S21-S24.
6. Do not call a release stable until the P0 cases pass on Windows against an isolated SMB target.

## Further reading

- [Troubleshooting SMB (Microsoft)](https://learn.microsoft.com/en-us/windows-server/storage/file-server/troubleshoot/troubleshooting-smb)
- [SMB troubleshooting guidance (Microsoft)](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/troubleshoot-smb-guidance)

Microsoft recommends client and server traces to find where an SMB fault really is, so confirm a fault independently instead of concluding from a stalled window.
