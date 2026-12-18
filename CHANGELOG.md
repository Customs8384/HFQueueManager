# Changelog

## v3.1.1-rc1 (2026-12-17)

Release candidate. The code is the same as 3.1.1-beta; only the version and the status wording changed. If it passes the remaining checks unchanged, the final release is the same code under the version number without `-rc1`.

### Verified on Windows (by the user)
- `build.bat` builds without errors.
- The log retention harness passes: 18 checks, 0 failures (P01-P11).
- The Queue tab runs with downloads active; Apply Order after a move no longer raises an error (3.1.1-beta fix).

### Release validation update (2026-12-18)
- GitHub Actions static check, Windows retention tests, and Windows C# 5 build passed; a Windows build artifact was uploaded.
- The author reports extensive testing on a real SMB NAS, including connection interruptions, recovery, and retesting of the resolved slow-connection issue on v3.1.1-rc1.
- The author considers testing complete. Individual outcomes of checklist steps 27-33 are not separately recorded here; see `docs/RELEASE_VALIDATION.md` for observed and reported evidence.

## v3.1.1-beta (2026-12-17)

Fixes a crash found while testing 3.1.0-beta. Not compiled or run by the author; run `build.bat` and the checklist on Windows.

### Fixed
- **"Collection was modified; enumeration operation may not execute" in `RenderRecentLog`.** The in-memory console list (`cachedLogLines`) was changed by worker threads in `WriteSafeLog` while the UI thread enumerated it, and the background status refresh also replaced it. Pressing Apply Order with downloads running logged a line at the same moment a worker did, and the UI read hit the list mid-change. The list is now guarded by a lock, additions and trimming happen inside it, and the Dashboard and Console views read a copy taken under the lock. The lock is held only for the in-memory list, never during file or share I/O, so it cannot stall the UI.
- The race existed before 3.1.0; it was not caused by the 3.1.0 size and parameter changes.

### Added
- `docs/TESTING.md` step 33: reorder and tab-switching while downloads run.

## v3.1.0-beta (2026-12-17)

Builds on 3.0.18 (staged reordering, the `#` column and the size and parameter sources). This release fixes the problems found when reading that code, adds the repository files for publishing, and is the first version that is meant to be tried by other people.

### Fixed
- **Sizes: a partial download is no longer saved as the repo's size.** The on-disk fallback now runs only for a repo that is marked Completed, and ignores `.part` files. Before, a half-downloaded or failed repo could be cached at half its size and stay that way.
- **Sizes: more exact sources come first.** Order is now: the repo's own file list (`api`), the recursive tree listing (`tree`), the local manifest (`manifest`), the model's `usedStorage` (`usedStorage`, approximate, since it can include old revisions), and the files on disk (`disk`, completed repos only).
- **Sizes: an incomplete tree listing is not trusted.** The tree call reads one page (about 1000 entries). A listing that long is skipped, because its total could be too low.
- **Sizes: no wasted calls for repos you cannot read.** After an HTTP 401, 403 or 404 on the first call, the tree call is skipped, since it would fail the same way. This keeps Fetch Sizes close to its stated rate on a queue with many gated repos.
- **Parameters: repos with no findable count are not asked about again.** Fetch Sizes used to re-query every GGUF or mirror repo with no size tag on each run. A "looked, found nothing" mark is now saved in `repo_params.txt`. **Fetch Selected** asks again.
- **Parameters: approximate values look approximate.** A count taken from the base model or a tag is shown with a leading `~` (for example `~70B`), because an adapter, merge or quantized copy is not the same model. Counts from `safetensors.total` or the repo name are shown plain. `repo_params.txt` now has a third column with the source; older two-column files still load.
- **Sorting: unknown sizes and parameter counts stay last in both directions.** Descending order used to put them first.

### Added
- **`tools/bump_version.py`:** `--check` verifies that the source, the manifest and the top changelog heading carry the same version (CI runs it); `bump_version.py 3.1.1-beta` sets the source and manifest.
- **`CODE_OF_CONDUCT.md`.**
- **`docs/`:** size and parameter resolution in `ARCHITECTURE.md`, new manual test steps 27-32 in `TESTING.md`, `repo_params.txt` in `SETTINGS.md`, a refreshed `GITHUB_SETUP.md`.
- The settings label **Connections / Repo** now says `(unused)`. The engine still uses one stream per file; the setting is kept so existing `settings.ini` files stay valid.

### Notes
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). `tools/static_check.py` passes on the source and the harness. Nothing in `ConsoleLogService` changed since 3.0.16.
- The tree page limit and the `usedStorage` behaviour come from reading the API, not from a measured run. Check them with steps 29-32 in `docs/TESTING.md`.
- The descending-sort fix assumes the grid reverses a custom comparer's result for descending order. Check it by clicking Size and Params twice (step 28).
- In a column-sorted Queue view the in-place update does not re-sort when a value changes; click the header again.
- Before dropping `-beta`: run `build.bat`, the harness (P01-P11), the manual checklist, and one long run over the share. See `docs/TESTING.md`.

## v3.0.18-beta (2026-12-17)

### Added
- **Multi-Source Parameter Count Resolution (`repo_params.txt`)**: **Fetch Sizes** now reuses the same `/api/models/<repo>?blobs=true` response to resolve parameter counts across four tiers: (1) exact `safetensors.total`, (2) repo name regex, (3) `cardData.base_model` (great for GGUFs and quantized mirrors), and (4) exact size tags (e.g., `7b`, `24b`, `8x7b`).
- **Cached Across Sessions**: Saved to `%APPDATA%\HFQueueManager\repo_params.txt` alongside `repo_sizes.txt` and automatically used by the **Params** column, numeric column sorting, and **Rewrite Order → Parameter Size**.

### Notes
- Passed strict C# 5 lexer audit and grid cell-name validation. Not compiled in the Linux sandbox (no `csc.exe`); run `build.bat` on Windows to verify.

## v3.0.17-beta (2026-12-17)

### Added
- **Queue `#` (`Order`) Column & `Next` Indicator**: Added a numeric `#` column at the front of the Queue / Repos grid showing each repo's 1-based position in the effective queue order (live or staged `pendingRepoOrder`). The first pending (`Queued`) repo is highlighted in amber as `Queued (Next)` (matching `PickNextPending`). Added `gridRepos.SortCompare` so `#`, `Size`, and `Params` sort numerically with unknown values placed last.
- **Multi-Source Repo Size Fetching (`TryFetchRepoSize`)**: `Fetch Sizes` now falls back through four sources in order: (1) `?blobs=true` sibling sizes, (2) `usedStorage` on the model metadata JSON, (3) `/api/models/<repo>/tree/main?recursive=true`, and (4) local `.hfqm.json` manifest or on-disk folder scan (skipping `.corrupt-*`). Logs the source breakdown on completion.

### Notes
- Passed strict C# 5 lexer audit and grid cell-name validation. Not compiled or run in the Linux sandbox (no `csc.exe`); run `build.bat` on Windows to verify.

## v3.0.16-beta (2026-12-17)

### Fixed
- **A locked local log segment is no longer copied back to the share.** If retention deleted the share copy but the local copy was held open by another program, the next sync saw a local-only segment and pushed it back to the share, and retention then deleted it again, every cycle. Such a segment is now remembered for the session: it is never pushed, and its local delete is retried each cycle until the lock goes away. After a restart it can be pushed once and is then handled the same way.

### Added
- **Harness scenario P11:** the share copy is gone and the local copy is locked. It checks that the share does not get the segment back, that later cycles do not push it, and that it is deleted once the lock is released.

### Notes
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). The source and the harness pass `tools/static_check.py`. Run the harness (P01-P11) on Windows.

## v3.0.15-beta (2026-12-17)

### Fixed
- **Log retention no longer half-prunes a pair (`ConsoleLogService.Prune`).** It used to delete the local copy and then the share copy, and counted the segment as removed if either delete worked. A failed share delete (permissions, a reader holding the file) left a share-only segment that retention never looks at again. Now the share copy is deleted first. If that fails, the local copy is kept too and the pair is retried next cycle. Only a fully removed pair counts as removed, and a failed local delete after a successful share delete is logged separately.
- **`repo_sizes.txt` location in the docs.** The app keeps it in `%APPDATA%\HFQueueManager`, not on the target share. README and `docs/SETTINGS.md` said otherwise.

### Added
- **Harness scenario P10:** the share copy can be read but not deleted. Nothing may be deleted on either side until the hold is released.

### Notes
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). The source and the harness pass `tools/static_check.py`. Run the harness (P01-P10) on Windows.

## v3.0.14-beta (2026-12-17)

This release merges two changes that were both numbered 3.0.13: the staged queue reordering (from the 3.0.13 that crashed on startup) and the log-retention, ghost-row and Check Updates fixes (a separate build that was never released). **3.0.14 supersedes both.**

### Fixed
- **Startup crash in 3.0.13 (`Column named OrgFolder cannot be found`).** The in-place update path in `RenderRepoGrid` looked up `Cells["OrgFolder"]` on the Queue grid, whose column is named `Org` (`OrgFolder` belongs to the Folder Breakdown grid). Every status refresh threw a `UI ThreadException`. Both lookups now use `Cells["Org"]`.
- Log retention, the Active Downloads ghost row and the Check Updates UI-thread read, all described in the entry below.

### Added
- **Staged reordering, Apply Order and Rewrite Order** (from 3.0.13, see below), now working.
- **`tools/static_check.py` checks grid cell names.** A method that uses one grid and asks for `Cells["X"]` must name a column that grid defines. It flags the 3.0.13 bug.

### Notes
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). The source and the test harness pass `tools/static_check.py`. Build with `build.bat`, run the harness, then the checklist in `docs/TESTING.md`. Leave the Queue tab open through several refresh ticks and confirm no error dialog appears and `startup_crash.log` gets no new entries.
- In a column-sorted view the in-place cell update does not re-sort when a value changes; click the header again to re-sort. This was read from the code, not observed.

## v3.0.13-beta, staged reordering (2026-12-17, crashed on startup, fixed in 3.0.14)

### Added
- **Staged Reordering + Apply Order Button**: `Top` / `Up` / `Down` / `Bottom` now stage changes locally in memory without hitting `repos.txt` on every click. Clicking **Apply Order** writes the staged order to `repos.txt` (preserving `# comment` lines and filtered-out repos) so running queues switch cleanly on the next free worker slot.
- **Rewrite Queue Order by Size or Params**: Added a **Rewrite Order** dropdown button (`GB Size` / `Parameter Size`, smallest or largest first; unknown values placed last) that rewrites the entire `repos.txt` immediately.

### Fixed
- **Sort-Then-Move Order Preservation**: Moving a repo after sorting a column now seeds the staged order from the current sorted view instead of resetting back to raw `repos.txt` order.
- **Scroll-Preserving Queue Refresh**: `RenderRepoGrid()` now updates changed cells in place (both unsorted and column-sorted views) instead of clearing and rebuilding `gridRepos` on every refresh tick, preventing scroll interruption and scrollbar thumb jumps.

## Folded into 3.0.14: retention, ghost-row and Check Updates fixes (2026-12-17)

These were prepared as a separate 3.0.13-beta that was never released. They ship in 3.0.14-beta.

### Fixed
- **Log retention works in normal use again (`ConsoleLogService.Prune`).** In 3.0.12 only segments that had been deep-checked in the *same* cycle were eligible for deletion, but old segments take the length-only quick path, so after the first cycle nothing was ever pruned and logs piled up on both sides. `Prune` now lists both folders fresh, counts only segments that exist on **both** sides, and for each of the oldest excess segments reads both copies again (same length and same CRC32) immediately before deleting. If a copy is missing, unreadable (for example locked) or different, neither is deleted and no newer segment is deleted in its place. A segment that exists on only one side is never deleted and does not count toward the 20. It logs `[LOGSYNC] retention: removed N old log segment(s)...` when it removes something. The old `clean` set was removed.
- **No ghost row in Active Downloads.** The 1-second `.part` progress timer no longer re-creates a repo's row if it was already removed (a callback that was still running over a slow share when the timer was disposed could bring a finished repo's bar back). Ticks also no longer overlap: a tick that is still running makes the next one skip.
- **Check Updates no longer reads `completed.txt` on the UI thread.** The read moved into the worker, so a slow share cannot stall the window when you press the button. An empty or unreadable `completed.txt` is reported in the console and the summary.

### Added
- **`tools/tests/HFQMPruneTests.cs`:** a framework-only harness compiled with the app that runs the real `MirrorCycle` against temporary folders (P01-P09). It covers safety (nothing is deleted unless both copies are proven identical: P02, P08) and liveness (identical old segments do age out: P07, P09), plus repair, conflict files, the offline cap and reconnect (P03-P06). CI builds and runs it on Windows.
- **`docs/TEST_PLAN.md`:** the harness, its safety boundary, the correctness criteria, and a 26-scenario fault matrix for a disposable SMB share (corrected S01 and S11, new S22-S26).
- **`ABOUT.md` and `STORY.md`:** the project description and the story behind it.
- Documentation and repository files for publishing: README rewritten for the current feature set, `docs/LOGGING.md` (retention, `length-checked`), `docs/TESTING.md` (harness and three new manual steps), `docs/GITHUB_SETUP.md`, `CONTRIBUTING.md`, `LICENSE` (MIT, Eric Baker).

### Notes
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). `tools/static_check.py` passes on the source and on the harness. Build with `build.bat`, run the harness, then the checklist in `docs/TESTING.md`.
- `Prune` now lists the segment folders again when more than 20 names exist, which costs two directory listings per 10-second cycle in that case only.

## v3.0.12-beta (2026-12-17)

### Fixed
- **P0 Segment Pruning Integrity (`ConsoleLogService`)**: Removed `clean.Add(name)` from `SyncResult.InSyncLength` and added a fresh byte-level length + CRC32 verification inside `Prune()` immediately before deleting either copy. Divergent equal-length segments are no longer deleted and have their cached state invalidated so the next sync repairs them (fixes regression test `P02`).
- **Corruption-Replacement Disk Check**: Included `diskReservedBytes` held by other concurrent workers in the post-`HashResult.Mismatch` free-space check inside `CompleteRepoWithCurl`, matching the pre-flight check.
- **Offline Hard-Cap Warning**: `PruneLocalHardCap()` now logs a `[WARN]` message reporting how many oldest local segments were dropped before share sync when hitting the 100-segment offline cap.

## v3.0.11-beta (2026-12-17)

### Fixed
- **Verify Past Live Progress Bars**: Enabled `updateBar = true` in `VerifySelectedCompleted` so **Verify Past** shows live hashing progress, throughput, and ETA on the Dashboard's **Active Downloads** panel, and clears each repo's bar in a `finally` block when verification finishes.
- **Offset-Aware Local Log Retries**: `ConsoleLogService.LocalWriterLoop()` and `WriteLocal()` now pin each pending batch to its original segment name and starting file offset (`batchSegment`, `batchOffset`). On retry after a partial write or post-write `Flush()` exception, only unwritten trailing bytes are appended—preventing duplicate log lines.

## v3.0.10-beta (2026-12-17)

### Added
- **Checksum Progress & Diagnostics**: Added a 5-argument `VerifyFileHash` overload with a 500 ms throttled progress callback (`Stopwatch`-based) for both SHA-256 (LFS) and Git Blob SHA-1 hashing.
- **Live Active Downloads Feedback During Hashing**: `CompleteRepoWithCurl` now updates the Dashboard's **Active Downloads** bar live (`hashing <file>` / `verifying <file>`, bytes hashed / total, `MB/s`, and ETA) instead of leaving rows at `starting... (0%)` while validating large existing or newly downloaded files over SMB.
- **Console Start, Heartbeat, and Completion Logs**: Logs `[DEBUG]` start for files >= 50 MB, a `[VERIFY]` heartbeat every 15 seconds for files >= 1 GB, and completion elapsed time + throughput (`MB/s`).
- **Per-Repo Checksum Counters**: `Check complete:` and `[VERIFY] OK` summary lines now include hash count, total bytes hashed, elapsed time, and average `MB/s`.

## v3.0.9-beta (Windows 10 x64)
- **Local log writer retry:** `LocalWriterLoop()` now retains failed batches (`pendingData`) and retries instead of dropping lines when `WriteLocal()` encounters an I/O error (up to 3 final retries on exit).
- **Honest log-sync status:** `SyncSegment()` now returns `InSyncLength` on the length-only fast path; the Console status line and log message report `CRC32` only when checksums were actually computed on that pass, and `length-checked` otherwise.
- **A10 — Live bytes, speed & ETA progress:** Active Downloads bars now show live `cur / total • speed/s • ETA` for both `curl.exe` and native HTTP downloads via a lightweight 1-second `.part` progress timer (`StartPartProgressTimer`).
- **A3 — Check Updates (read-only):** added **Check Updates** button on the Queue ribbon to compare completed repos' `.hfqm.json` commit SHAs against upstream Hugging Face (`~3 req/sec`, cancellable, logs `[UPDATE]` lines without modifying `completed.txt`).

## v3.0.8-beta (Windows 10 x64)
- **Verified log mirroring (`ConsoleLogService`).** Console lines go to an in-memory queue (callers never touch disk or network). A local writer thread saves them to segment files in `%APPDATA%\HFQueueManager\logs`. A separate sync thread mirrors them to `<TargetRoot>\_hfqm_logs\<PC name>`. The local file is always complete even when the share is slow or away. See `docs/LOGGING.md`.
- **Two-way sync with CRC32 checks.** At start (the first time the share is reachable) the sync thread compares both sides: a file only one side has is copied across, a shorter copy that is a byte-for-byte prefix of the longer one is completed from it (PC to share, or share to PC when the local log was lost or truncated), and the newest 3 files are compared by whole-file CRC32. While running, each push is length-checked and read back and its CRC32 compared. A copy that differs is never overwritten: the share copy is kept as `<name>.conflict-<time>` and the file is copied again from the PC. The log file being written is never written to by the sync.
- **Missing is not the same as failing.** The sync treats only "file not found" as missing; any other I/O error is a failure that is retried, so a flaky share cannot be mistaken for an empty file.
- **Segments instead of rotation.** Logs are written as `console_debug_<start time>_<NN>.log` and a new segment starts at 10 MB. Names never change, so there is no rename race. 20 segments are kept per side; old ones are deleted only after they are verified identical on both sides (100 at most on the PC while the share is unreachable). Logs from 3.0.7 and earlier are left untouched.
- **Exit flush that actually exists.** 3.0.7's notes promised a mirror "on exit", but the flag that triggered it was never set and nothing waited for the writer. Closing the window now flushes the queue and gives the sync thread up to 3 seconds for a last push.
- **Console tab:** a status line (`Log sync: in sync 14:03:22 (3 files, CRC32)`, green; amber when retrying or the share is unreachable), a **Verify Sync** button (full CRC32 comparison of every file on both sides, repairs by copying) and **Open Log File** now opens the current local segment. `[LOGSYNC]` console lines report state changes and events only.
- **`_hfqm_logs` is not an organisation:** the dashboard folder scan, Verify Past and Start Queue skip folders starting with `_hfqm`.
- **Default Target Root** is now `Documents\AI Models` instead of a private share path. Existing `settings.ini` files keep their value; only a fresh install or **Reset Defaults** is affected.
- **Repository files for GitHub:** `README.md` rewritten, `LICENSE` (MIT), `.gitignore`, `.gitattributes`, `CONTRIBUTING.md`, `SECURITY.md`, `docs/` (architecture, logging, settings, manifest format, testing, GitHub setup), issue and pull-request templates, a CI workflow, and `tools/static_check.py`.
- Not compiled or run by the author of this change (Linux sandbox, no C# compiler). `tools/static_check.py` reports balanced brackets, C# 5 syntax only and no duplicate methods; run `build.bat` and the checklist in `docs/TESTING.md`.

## v3.0.7-beta (Windows 10 x64)
- **Local-first console logging with periodic NAS sync:** `ConsoleLogWriter` now writes every log line immediately to `%APPDATA%\HFQueueManager\console_debug.log` (local SSD, 10 MB × 3 rotation) and mirrors buffered batches to `<TargetRoot>\console_debug.log` every **15 seconds** (plus on exit, capped at ~2 MB if offline). Keeps the app responsive on both wired Ethernet and slower Wi-Fi links.
- **Note / deprecated builds:** `v2.9.3-beta` through `v3.0.5-beta` are affected by synchronous UI-thread SMB writes to `console_debug.log` over slow links (confirmed fixed by moving off the UI thread in `v3.0.6-beta` and local-first buffering in `v3.0.7-beta`).

## v3.0.6-beta (Windows 10 x64)
- **Fixed UI freezes / `(Not Responding)` when starting or interacting with a running queue (regression since v2.9.3):** `LogUi(...)` hooked every button click, tab switch, and checkbox toggle to `AppendConsoleLine()`, which previously called `Directory.Exists()`, `lock (consoleFileLock)`, and `File.AppendAllText()` on `console_debug.log` (over SMB) **synchronously on the UI thread**. `AppendConsoleToFile()` now enqueues lines to a dedicated background batch writer thread (`ConsoleLogWriter`) so UI and worker threads never block on NAS log I/O.

## v3.0.5-beta (Windows 10 x64)
- **Human-paced button tooltips:** added a shared `ToolTip` (`InitialDelay = 650ms`, `AutoPopDelay = 12s`, `ReshowDelay = 200ms`, fade/animation enabled) describing what every button does across Header, Browse & Search, Queue / Repos, ribbon overflow arrows, Console Output, Activity Log, Settings, Manage Favorites, Model Card, and Inspect Files dialogs.

## v3.0.4-beta (Windows 10 x64)
- **Settings tab card layout:** grouped controls into 4 uniform 820px dark cards (**Storage & Refresh**, **Downloads & Retries**, **Authentication & Verification**, **Tool Diagnostics**) with aligned 4-column numeric grids (`178px` wide, `20px` gutters) and even vertical spacing.
- **Fixed swallowed `&` characters:** set `UseMnemonic = false` on Settings headers, labels, checkboxes, and hints so literal ampersands (`Queue & Environment Configuration`, `download_history.log & console_debug.log`, etc.) render properly.

## v3.0.3-beta (Windows 10 x64)
- **Settings descriptions:** added concise muted helper text under every control explaining what it does and which file, environment variable, or network behavior it touches (including noting that `Connections / Repo` is currently unused by the single-stream engine).
- **Placeholder examples (`EM_SETCUEBANNER`):** added native Win32 cue-banner hints (hidden on focus/click and typing, never written to `.Text`) for Queue **Filter**, Browse **Search** & **Org**, Settings **Target Root Folder**, and **API Token**.
- **Atomic manifest swap:** `WriteManifest()` now uses `File.Replace(tmp, path, bak, true)` when updating an existing `.hfqm.json` (with a `.bak` preserve-and-restore fallback for SMB shares that reject `File.Replace`).
- **Post-mismatch free-space check:** when `HashResult.Mismatch` forces a re-download alongside a `.corrupt-*` backup, checks free space for that replacement file (+ 1 GB buffer) and marks `Failed - low disk space` without retrying if insufficient—without inflating initial preflight checks for healthy resumes.
- Updated `README.md` and bumped `app.manifest` to `3.0.3.0`. Not compiled or run in the Linux sandbox; run `build.bat` on Windows to verify.

## v3.0.2-beta (Windows 10 x64)
- **Verify Past depth prompt.** New second prompt: **Deep** (default) re-hashes every file and ignores the verified-file cache, so silent corruption that keeps a file's size and date is still found. **Quick** uses the cache. The start line logs `deep=True/False`.
- **Verified-file cache expires after 90 days.** Manifest entries now record `hashedUtcTicks` (when the file was last actually hashed). A cache hit carries the original timestamp forward instead of refreshing it, so trust can no longer last forever. Older manifests without the field fall back to the manifest's `verifiedUtc`; if neither parses, the file is re-hashed.
- **Low disk space is no longer retried.** A repo that fails the free-space check logs one `[WARN]` line, is not retried, and shows `Failed - low disk space` in the Status column (Reset Failed clears it). The retry-skip message now reads "this will not fix itself" instead of mentioning access.
- **Free-space reservations.** Repos running in parallel now reserve the bytes they still need; each check counts what the others have reserved, and the check-and-reserve step is serialized, so parallel repos can no longer all pass on the same free space. Reservations are released when a repo finishes.
- **Log rotation check throttled** to at most once every 10 seconds (it used to stat the log on the share for every console line).
- **`GetEffectiveToken()` cached** for 5 seconds (it read up to nine environment variables and a file on every call). Changing the Settings field is picked up immediately.
- **Sorting vs reordering.** Move Top/Up/Down/Bottom clears an active column sort on the Queue grid (and logs it) so the new queue order is visible; clicking a header sorts again.
- README rewritten for the current feature set (no `hfdownloader`, new depth prompt, free-space behavior, token cache note, regression list). `app.manifest` is 3.0.2.0.
- Not compiled or run by the author. Run the regression list in the README.

## v3.0.1 (2026-12-17)
- Preserved column sort (`SortedColumn` and `SortOrder`) in the **Queue / Repos** table across refresh cycles (`RenderRepoGrid`).

## v3.0.0 (2026-12-17)
- **Removed legacy `hfdownloader.exe` integration** completely (settings flag, UI checkbox, worker branch, `RunHfDownloader`, CLI `-t <token>` exposure, process scan, and missing-tool block). The built-in 307-safe `curl.exe`/native HTTP engine is now the sole engine.
- **A4 — Verified-file cache:** `.hfqm.json` manifests now record `mtimeUtcTicks` per file. Both the download engine and **Verify Past** skip re-hashing unchanged files whose size, UTC modification time, hash type, and expected hash match a previously hash-verified manifest entry. Existing manifests continue to work and populate `mtimeUtcTicks` on their next verification.
- **A12 — Log rotation:** `console_debug.log` now rotates automatically at 10 MB, keeping up to 3 backups (`.1`, `.2`, `.3`).

## v2.10.4 (2026-12-17)
- Fixed **Active Downloads** bottom splitter (`dashSplitTop`) fighting itself when dragging: `dashSplitBottom.SizeChanged` now updates only the bottom split (`ApplyDashBottomCollapse`) instead of rewriting `dashSplitTop.SplitterDistance` mid-drag.
- Calculated `dashSplitTop.Panel2MinSize` dynamically (`hdr + sw + 70` when one bottom pane is collapsed vs. `140` when both are expanded) so dragging works smoothly in all collapse states.

## v2.10.3 (2026-12-17)
- Tightened **Active Downloads** pane padding: removed redundant `Padding(8)` on `pnlActiveDownloads`, reduced outer bottom padding (`activeWrap`), trimmed row margins (`8px` -> `4px` left/right, `6px` -> `4px` top, `36px` -> `34px` row step, `34px` -> `32px` row height), and dropped extra right-side gap when no vertical scrollbar is visible.
- Raised default `dashSplitTop` height (`135px` -> `Sc(148)`) so 3 active download bars display completely with all dashboard panes expanded.

## v2.10.2 (Windows 10 x64) - cleanup & scroll polish
- **Console incremental updates (`AppendText` + Win32 `WM_VSCROLL`).** Stopped reassigning `txtConsoleOut.Text` on every 500 ms tick; new lines are appended incrementally (full rebuild only after the 3,000-line cap rolls over). Turning **Auto-scroll** off now holds both your scroll position and selection while logs stream; toggling it back on snaps cleanly to the bottom-left.
- **Dashboard & log scroll preservation.** `gridFolders` updates in place when the org list is unchanged (preserving selection and scroll on rebuilds). `txtRecentLog` and `txtFullLog` only replace `.Text` when new lines actually arrive.
- **Active Downloads vertical-only scroll & padding.** Suppressed horizontal overflow and scaled row width against `SystemInformation.VerticalScrollBarWidth` when visible.
- **A6 (`.download` cleanup).** Removed legacy `.download` counting from folder scans (`.part` only) and renamed the purple KPI card from `ACTIVE .DOWNLOAD*` to `PARTIAL FILES (.part)`.
- **S4 (token lookup order).** Expanded `GetEffectiveToken()` to check Settings field -> `HF_TOKEN` -> `HUGGING_FACE_HUB_TOKEN` -> `HUGGINGFACE_API_TOKEN` (process/machine/user) -> `%USERPROFILE%\.cache\huggingface\token`.
- **A7 (UNC/local free-space pre-flight).** Added `GetDiskFreeSpaceExW` check before downloading a repo; logs `[WARN]` and skips the repo if free space is below remaining bytes + 1 GB buffer (fails open if SMB denies the query).
- Promoted from `2.10.1-beta` to `2.10.2`. Not compiled by the assistant (Linux sandbox has no `csc`); run `build.bat` to build.

## v2.10.1-beta (Windows 10 x64)
- **Collapsible dashboard panes.** Click the Active Downloads, Folder Breakdown or Recent Log Entries header to collapse that pane to its header (arrow shows the state). Other panes take the space; expanding restores your splitter positions. Saved as `DashCollapsed`.
- **Auto-scroll snaps to the bottom-left** in the Console and the dashboard's recent log (caret goes to the start of the last line; with word wrap on, to the end).
- **Console Word wrap checkbox**, saved as `ConsoleWordWrap`. Reset Defaults keeps both new UI settings.
- Not compiled or run by the author.

## v2.10.0-beta (Windows 10 x64) - everything at once
- **Manifests step 2.** Downloads are pinned to the commit SHA in the repo's file list (`/resolve/<sha>/...`). Clean Backups now checks each repaired file against `.hfqm.json`: confirmed backups are deleted, unconfirmed ones only if you choose, suspect ones (size or hash mismatch) never. The dialog defaults to Cancel.
- **Gated/private repos.** HTTP 401/403 are not retried. One clear log line says to accept the terms, the repo is marked failed with its reason (shown in the Status column), and Reset Failed clears it.
- **curl retry.** Retryable curl exits (6, 7, 18, 28, 35, 52, 55, 56) are retried twice (3 s, 6 s, URL re-resolved, `.part` resumed) before the built-in downloader takes over.
- **Redirect lines hidden by default.** New Settings option `LogRedirects` ("Debug: log every HTTP redirect hop").
- **Queue reordering.** Top / Up / Down / Bottom buttons and right-click menu; written to `repos.txt`; running queues pick the next repo from the live order.
- **Params and Size columns**, with on-demand, throttled size fetching (`repo_sizes.txt`).
- **Browse & Search.** Editable favorites bar with a pinned +/- manager and scroll arrows, a heart column to toggle an org, an info column that opens the model card.
- **Display scaling pass.** `CreateStyledButton` scales by the system display scale; fixed row heights, grid row/header heights and the absolute layouts of the Settings, Browse and Log tabs are scaled too.
- Not compiled or run by the author. Large single drop: test it before relying on it.

## v2.9.6-beta (Windows 10 x64) - toolbar
- **Scrollable, DPI-aware button ribbon (Queue tab).** The seven buttons sit in a strip that detects when it would overrun the available width. When it does, `<` / `>` arrows appear (greyed at either end) and the strip scrolls; focusing a hidden button with Tab scrolls it into view. Nothing is clipped or overlaps the Filter/Reload controls any more, whatever the window width.
- Toolbar sizes (row height, button sizes and margins, Filter box, Reload position, arrow width) are multiplied by the system display scale (`Graphics.DpiX / 96`), so text isn't cut off at 125%, 150% or 200%. Only the Queue toolbar is scaled; other tabs (for example the fixed-position Settings tab) are unchanged and still need their own pass.
- No change to what the buttons do. Layout is untested at runtime: check at 100/125/150% and with the window narrowed to the minimum. Not compiled or run by the author.

## v2.9.5-beta (Windows 10 x64)
- **A1/A2 step 1, per-repo manifests.** After a repo finishes with every file present and checked, `.hfqm.json` is written into its folder (temp file then rename): `schema`, `repo`, `commit` (the API's `sha`), `commitConfirmed` (true only if every file was hash-verified), `appVersion`, `verifiedUtc`, `hashVerifyEnabled`, `fileCount`, `hashVerifiedCount`, and a sorted `files` list (`path`, `size`, `hashType`, `hash`, `verified` = `hash` or `size`).
- **Verify Past** creates manifests for already-completed repos that pass (backfill) and refreshes existing ones; if the commit changed, it logs `commit old -> new (folder matches the newer listing)`. The summary line now reports `N manifest(s) written`. Nothing is re-downloaded, and repos with issues get no manifest.
- A manifest write failure only logs a warning; it never fails a repo. `completed.txt` behavior is unchanged.
- Not yet: downloads are not pinned to the manifest's commit (step 2), and Clean Backups does not read manifests yet. Not compiled or run by the author.

## v2.9.4-beta (Windows 10 x64)
- **A9, HTTP retry with backoff.** HTTP 429, 502, 503 and 504 are retried up to 4 times per request (metadata calls, redirect hops, native downloads and the curl URL pre-resolve) instead of failing the file at once. `Retry-After` (seconds or date) is honored up to 120 s; otherwise the wait is 2, 4, 8, 16 s plus a little jitter. Each retry is logged (`HTTP 429 from host; retrying in 4s (retry 1/4)`) and the wait ends immediately on Stop. Other errors (401, 403, 404, etc.) are not retried. If curl itself fails on an HTTP error, the file falls back to the native downloader, which retries the same way.
- **Clearer Stop messages.** A user Stop no longer logs `curl failed (exit -1)` / `Download failed for ...`. It logs `curl stopped for <file> (cancelled)` and `Cancelled before <file> finished; the .part file is kept for resume.`, and the repo ends the run without being marked failed for that file.
- Not compiled or run by the author.

## v2.9.3-beta (Windows 10 x64)
- **UI action log.** Every button press, checkbox toggle, dropdown change and tab switch is written to the console and `console_debug.log` as `[SYSTEM] [UI] ...` (for example `[UI] Button clicked: Stop`). Also logged: `Stop requested` (and whether the window was closing), `Window close requested (reason)` while an operation runs, and the answer to the exit confirmation. This makes it clear who cancelled a running queue. Text box contents (such as the token) are never logged. The Inspect Files dialog buttons are covered too.

## v2.9.2-beta (Windows 10 x64)
- **Fixed: some repos failed instantly with `Value cannot be null. Parameter name: type`** (seen with `facebook/opt-125m`). The beta 2 diagnostics showed it came from .NET's `JavaScriptSerializer` (`ObjectConverter.ConvertDictionaryToObject` -> `Activator.CreateInstance`) while parsing the API response, not from downloading. All four JSON reads now go through `ParseJsonObject`/`ParseJsonArray`, which use the built-in serializer first and fall back to a small built-in parser (`MiniJson`) if it throws. The parsing path is unchanged for repos that already worked. The root cause inside the serializer was not identified; the fallback avoids it. Not compiled or run by the author.

## v2.9.1-beta (Windows 10 x64)
- **S3, DPAPI-encrypted saved token.** `settings.ini` now stores `ApiTokenProtected=<base64>` (`ProtectedData`, CurrentUser scope, app-specific entropy) instead of a plaintext `ApiToken`. Old plaintext files are migrated automatically on first load (the plaintext line is removed). If saving is off, nothing is stored. A token that can't be decrypted (other user/machine) is left untouched in the file and treated as blank, so the environment variable still applies. The Settings checkbox text no longer says plaintext.
- Includes the 2.9.0-beta2 diagnostics. Token precedence is unchanged: Settings field, then `HUGGINGFACE_API_TOKEN` (process, machine, user). Not compiled or run by the author.

## v2.9.0-beta2 (Windows 10 x64)
- Diagnostics only: when a repo fails with an unexpected exception in the download/verify engine, the log now also shows the exception type and the first four stack frames (`[DEBUG] <type> at ...`). Added to trace `Value cannot be null. Parameter name: type`, seen once on `facebook/opt-125m` in beta 1. No download behavior changed.

## v2.9.0-beta (Windows 10 x64) - security
- **S1, manual redirects with token scoping.** New `GetResponseFollowingRedirects` walks redirects itself (max 10 hops, HTTPS only, `AllowAutoRedirect=false`) and attaches `Authorization: Bearer` only while the URL is on `huggingface.co`, `www.huggingface.co` or `hf.co`. Subdomains such as the LFS/xet CDNs get no token (their URLs are pre-signed). Used by the native downloader and all four API calls (`HfApiGetString`: Verify Past, repo metadata, model search, file preview).
- **S2, curl token off the command line.** Before each curl download the app resolves the URL itself with HEAD requests. If the chain leaves Hugging Face, curl is given the final signed URL with no token. If it never does, curl gets the token via `-H @file` from a private temp file (`hfqm_*.hdr`, deleted in a `finally`; leftovers from a crash are swept once per run) together with `--max-redirs 0` so an older curl cannot forward it. If resolution fails, that file uses the native downloader.
- Redirect logging shows scheme, host and path only (`[DEBUG] HTTP 302 -> https://host/path (no token)`); signed query strings are never logged.
- Known gap: legacy `hfdownloader` (off by default) still receives `-t <token>` on its command line. The signed CDN URL passed to curl is visible on the command line, but it carries no HF token and expires.
- Requires curl 7.55+ for `-H @file` (Windows 10 1803+); with an older curl the download fails and falls back to the native downloader.
- Version bumped to 2.9.0-beta; 2.8.9 behavior is otherwise unchanged. Not compiled or run by the author.

## v2.8.9 (Final, Windows 10 x64)
- Consolidated release: the changes below were developed as 2.8.7 and are shipped as 2.8.9 (no 2.8.8 was released). `AppVersion`, the manifest assembly version, the window title and the README now all read 2.8.9. This is the last planned 2.8.x release.
- **Verify Past badge:** repos that could not be checked (API/network/IO errors) are now counted as unchecked. The final badge is amber `INCOMPLETE (N unchecked)` (or `ISSUES: n (+N unchecked)`) instead of a green `VERIFIED`, and the summary dialog explains that those repos remain in `completed.txt` unverified.
- **Per-org scan scheduler:** replaced the global full/partial scan model with per-org state (`LastSuccessUtc`, `NextAttemptUtc`, `RetryCount`, dirty generation). A failing org retries with exponential backoff (2/4/8 min, capped at 15 min) while keeping its last good numbers; healthy orgs are not rescanned because another org fails. Root-listing failures back off separately. The Disk KPI tag shows `N org(s) retrying`.
- **Coordinated shutdown:** closing the window during a queue, verify or backup clean now requests a stop and keeps the window open until workers drain, with a 20 s watchdog. The semaphore lock is released only afterwards. Windows shutdown / Task Manager closes are not blocked. Clean Backups now has its own cancel token so it also stops cooperatively.
- **Queue toolbar restored to the 2.8.3 layout:** all seven buttons (Mark Done, Reset Selected, Reset Failed, Verify Past, Clean Backups, Open Folder, Remove) are visible in a single non-wrapping row inside a fixed 42 px toolbar row. This removes the wrapping / auto-height toolbar introduced in 2.8.4 and 2.8.5 (and the short-lived "More..." menu). The Filter box now shrinks to make room on narrow windows, and the minimum window width is 1000 px.
- **Clean Backups:** the base file is now derived from the backup file *name* with `LastIndexOf(".corrupt-")`, so folder names containing that text cannot produce a wrong base path.
- **Clean Backups** now enables the Stop button while it runs (and disables it again afterwards).
- Cancellation sources are disposed when replaced (`ReplaceQueueCts`), and `StopQueue` tolerates an already-disposed source.
- Verify Past / Clean Backups skip their final summary dialogs while the window is closing, so a pending modal box cannot stall the close.
- **Forced shutdown no longer releases the single-instance lock.** If the 20 s watchdog (or an OS shutdown) closes the window while a worker is still running, the semaphore is neither released nor disposed, so the OS frees it only when the process really ends. A background hard-exit backstop terminates the process 5 s later if a worker is stuck in uninterruptible I/O. Graceful closes still release the lock after the workers drain.
- **Vanished org folders keep their cached numbers.** An org that previously had non-empty stats but is no longer listed is treated as a scan failure (backoff + `retrying` tag + a `[SCAN]` log line) instead of being overwritten with zero. Orgs that never had data (not created yet / empty) still scan as zero.
- **`HashResult.Missing` handled everywhere.** Verify Past counts it as a missing file; the pre-download check re-downloads; the post-download check refuses to move a vanished `.part` into place and marks the repo for retry. Previously the first two silently counted such a file as OK.
- README wording fixed (removed "Safely deletes"); version bumped to 2.8.9.
- Not yet run or compiled by the author of this change: build and test before relying on it (see README notes).

## v2.8.6
- Added per-org dirty generation counters (`orgDirtyGen`) so a scan started before a repo finishes cannot clear a newer dirty flag.
- Automated `.corrupt-*` backup deletion in `CompleteRepoWithCurl()` now runs only when the replacement passed cryptographic hash verification (`HashResult.Verified`); size-only or `VerifyHashes=false` replacements retain backups and log `[WARN]`.

## v2.8.5
- Preserved `dirtyOrgKeys` across full scans until each org actually succeeds, preventing lost dirty state on root/enumeration errors.
- Updated scan freshness indicator to show `[partial HH:mm:ss]` after targeted/incomplete updates vs. `[HH:mm:ss]` after a clean full scan.
- Changed **Clean Backups** prompt wording from "safe-to-delete" to "eligible (replacement exists, NOT re-verified)" and suggested running **Verify Past** first.
- Switched the Queue tab toolbar row to `SizeType.AutoSize` with `topBar.AutoSize = true` (`MinimumSize.Height = 42`) so wrapped buttons never clip vertically.
- Removed the leftover `cached background scans (\`A5\`)` entry from `README.md`.

## v2.8.4
- Fixed tight rescan loop on failed/unreachable scans by adding global `lastScanAttemptUtc` (60s minimum interval on every attempt, success or failure).
- Added per-org `lastOrgScanAttemptUtc` throttle (60s per org) and safely re-added failed org scans to `dirtyOrgKeys`.
- Extended full-scan TTL to 15 minutes when idle (3 minutes while a queue/verify is running) so the NAS isn't traversed constantly when idle.
- **Clean Backups** safety & accounting: skips orphan `.corrupt-*` backups whose base file doesn't exist, defaults confirmation dialog to **No**, tracks deleted vs. failed byte totals separately, and logs individual deletion errors.
- Enabled `WrapContents = true` on the Queue toolbar button strip for narrow windows / high DPI.
- Updated `README.md` (documented Clean Backups, background scan TTL, and `COMPLETE (N failed)` badge; removed completed A5 from 2.9 TODO).

## v2.8.3
- Final queue badge now counts `Failed` repos and displays `COMPLETE (N failed)` in amber instead of green `COMPLETE`.
- Decoupled SMB folder scanning from the 5-second dashboard refresh onto its own background task with per-org dirty tracking (`MarkOrgScanDirty`), a 60s minimum interval, and 180s full-scan TTL.
- Skips caching any org scan that encountered an enumeration error so partial totals are never cached.
- Disk KPI now displays `[HH:mm:ss]` (or `[scanning]`) so scan freshness is visible.
- Added **Clean Backups** button on the Queue tab to scan and permanently delete old `.corrupt-*` backup files under the shared semaphore lock.
- `RemoveLockFile()` now deletes the informational lock file only when this instance owned the semaphore.
- Fixed `README.md` UNC path typo and added a `HFQueueManager.exe.config` presence check in `build.bat` (dropped hardcoded version from `build.bat`).

## v2.8.2
- Unified exclusive-operation locking: `StartVerifyPastCompleted()` now acquires/releases the same named `Semaphore(1, 1)` as `StartQueue()`.
- Stopped swallowing worker exceptions as `COMPLETE`: tracks `faultedWorkers`, logs errors, and shows `ERROR (N)` badge if any worker faults.
- Decoupled SMB folder scans from the 5-second dashboard refresh: switched to `DirectoryInfo.EnumerateFiles` with a 3-minute per-org cache (invalidated on manual Refresh/Reload, repo completion, or Verify Past finish).
- Updated Verify Past prompt text to reflect `.corrupt-<timestamp>` renames instead of deletion.

## v2.8.1
- Fixed status badge sticking on `STOPPING...` after a normal queue finish.
- Replaced thread-affined `Mutex` with named `Semaphore(1, 1)` (`Global\HFQueueManager` / `Local\HFQueueManager`); `AcquireLockFile` now fails closed on unexpected errors.
- Fixed `.corrupt-*` storage leak: deletes all sibling `outFile.corrupt-*` backups after a verified move; deletes bad `.part` on post-download mismatch instead of creating extra `.corrupt-*` files.
- Counts `.part` bytes in folder size and displays `.corrupt-*` backup total separately in the Disk KPI when `>= 0.01 GB`.
- Recomputes `canResume` from `.part` size after a `curl` failure before native HTTP fallback; skips download if `.part` already equals `expectedSize`; updates progress label to `(native)` on fallback.
- Dropped `PerMonitorV2` from `app.manifest` (kept `dpiAware=true`); added `HFQueueManager.exe.config` to enable `longPathAware` on .NET 4.6.2+.
- Cleaned up `README.md` and split history into `CHANGELOG.md`.

## v2.8
- Centralized `Program.AppVersion` constant.
- Fixed `StartQueue` cancellation race (`sem.Wait` catch, `Task.WaitAll` in `finally`, `sem.Dispose()`).
- Added `HashResult` enum and `CancellationToken` checks in hash read loops.
- Raised `DefaultConnectionLimit = 32` and disabled `Expect100Continue`.
- Switched to `.part` downloads and non-destructive `.corrupt-*` renames.
- Handled HTTP `416` as already-complete and logged HTTP `200` replies to `Range` requests.
- Registered `cancel.Register(req.Abort)` and waited for killed child processes to exit.
- Dropped TLS 1.0, added TLS 1.3 when supported, added repo-ID regex validation and URL encoding.
- Updated `app.manifest` (`asInvoker`, `longPathAware`) and `build.bat` (`AnyCPU`, `/codepage:65001`, `/debug:pdbonly`, `/warn:4`, `/r:System.Security.dll`, `nopause`).

## v2.7
- Added **Verify Past** button on the Queue tab (Auto-Fix and Read-Only modes).

## v2.6.1
- Fixed critical LFS hash bug: reads `lfs.sha256` first (with `lfs.oid` fallback) and never falls back to `blobId` when an `lfs` object is present.

## v2.6
- Made built-in 307-safe `curl.exe -L` / native `HttpWebRequest` engine the default (`UseHfDownloader=False`), eliminating `hfdownloader.exe` 307 errors and subfolder flattening.

## v2.5
- Fixed `JavaScriptSerializer` `ArrayList` cast (`meta["siblings"] as object[]` -> `ExtractSiblingsList()`) in both `CompleteRepoWithCurl` and `Inspect Files`.

## v2.4.1 / v2.4
- Fixed `SplitContainer` pre-layout startup crash (`ApplySafeSplit`), added global crash log (`%APPDATA%\HFQueueManager\startup_crash.log`), and fixed `CS1009` escape sequence.

## v2.3
- Added `console_debug.log`, `[DEBUG]` tracing, native `HttpWebRequest` 307 fallback, **Reset Failed** button, and horizontal `SplitContainer` panes.
