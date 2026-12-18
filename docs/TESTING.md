# Testing

There is one small automated suite, for log retention and the log mirror (section 3). Everything else is checked by hand. Two cheap checks run anywhere, a harness runs on Windows, and a manual checklist covers behaviour. Run all of them before publishing a release, and the relevant parts after any change to the download engine, shutdown, logging or settings.

## 1. Static check (any OS)

```
python tools/static_check.py HFQueueManager.cs
```

Looks for unbalanced brackets, C# 6+ syntax and duplicate method declarations. It is not a compiler. It runs in CI.

## 2. Build (Windows)

```
build.bat
```

Must finish with `BUILD SUCCEEDED` and no new warnings. Check that `HFQueueManager.exe.config` sits next to the exe.

## 3. Log retention harness (Windows)

`tools/tests/HFQMPruneTests.cs` is compiled with the app and runs eleven scenarios (P01-P11) against the real `ConsoleLogService` in a temporary folder. It checks that identical old log segments are pruned (liveness) and that nothing is deleted unless both copies are proven identical (safety). The build command, the scenario table and a larger fault matrix for a disposable SMB share are in [TEST_PLAN.md](TEST_PLAN.md). CI runs it on every push.

## 4. Manual regression checklist

Use a scratch Target Root with a few small repos (for example a few KB to a few MB each) plus one gated repo you have not accepted.

**Downloads and resume**
1. Start a queue, press **Stop** mid-download, restart: `.part` files resume, nothing restarts from zero.
2. Force-close the app (Task Manager) during a download and start again: the app starts cleanly and resumes.
3. Unplug the network cable (or disable the adapter) for 30 seconds during a download: lines report the failure, the repo retries after the delay and resumes.
4. Queue a repo that does not fit in the free space: one `[WARN] Low disk space` line, no retries, `Failed - low disk space` in Status; **Reset Failed** clears it.
5. Queue a gated repo you have not accepted: no retries, a clear message with where to accept the terms.

**Verification and manifests**
6. **Verify Past**, Deep, on a few completed repos: every file is re-hashed. Open a `.hfqm.json` and confirm the fields in [MANIFEST_FORMAT.md](MANIFEST_FORMAT.md).
7. Run **Verify Past** Quick a second time: it reports cached hits.
8. Edit a manifest's `hashedUtcTicks` to an old value, then run Quick: that file is re-hashed.
9. Corrupt one byte of a downloaded file (keep its size), run Deep with Auto-Fix: the file is renamed to `.corrupt-<timestamp>` and the repo is removed from `completed.txt`. Press **Start Queue**: a verified replacement is downloaded. **Clean Backups** then offers the backup for deletion.
10. Run Verify Past with the network off: the badge is amber `INCOMPLETE`, not green.

**Logging** (see [LOGGING.md](LOGGING.md))
11. Start a queue and click around (tabs, buttons, Stop) over a slow link or Wi-Fi: the window stays responsive.
12. In the Console tab the status line turns green `in sync` and the segment files exist in both folders with the same names and sizes.
13. Disconnect from the share, let the app log for a minute, reconnect: the status goes `share unreachable`, then `in sync`, and the share copy catches up.
14. Delete the local `logs` folder, restart: the newest share copies are restored (`restored N log file(s)`).
15. Close the app. Change one character inside the first line of a share copy (not at the end) and start the app, or press **Verify Sync**: a `.conflict-` file appears next to it and the share copy is replaced by the PC's copy.
    Then append a line to the *end* of an older share copy and press **Verify Sync**: the extra line is copied to this PC (the share had more and the rest matched).
16. Close the app during a download: the last lines are in both copies after the next start (or at exit).
17. Check the dashboard folder breakdown: there is no `_hfqm_logs` entry.

**Interface**
18. Check every tab at 100%, 125% and 150% display scaling, and with the window at its minimum size (the toolbar ribbon scrolls instead of clipping).
19. Collapse and expand each dashboard pane; restart and confirm they come back as left.
20. Move repos with Top/Up/Down/Bottom: the order changes on screen, **Apply Order** turns green with a `*`, and `repos.txt` is not touched until you click it. After Apply Order, a running queue picks its next repo from the new order.
20a. Rewrite Order: choose GB Size or Parameter Size, smallest and largest first; unknown values go last and `# comment` lines stay in place.
20b. Sort a column, then move a repo: the order starts from the sorted view, not from the raw file.
20c. **Regression (3.0.13 crash):** leave the Queue tab open through several refresh ticks while downloads run. No error dialog appears and `startup_crash.log` gets no new entries.

**Security**
21. While a large LFS file downloads, open Task Manager's command-line column: curl's arguments contain no `hf_` token.
22. With `LogRedirects` on, redirect lines to the CDN say the request is sent without the token.
23. Save a token, restart, confirm it still works; confirm `settings.ini` contains `ApiTokenProtected` and no plaintext token.

**Progress and updates**
24. Verify Past Deep on a repo with a large file over a share: the Active Downloads bar shows the file, bytes hashed, speed and ETA, and the bar disappears when the repo is done.
25. Let a download finish on a slow link and watch Active Downloads: the finished repo's row goes away and does not reappear.
26. Click **Check Updates** (the window must stay responsive, also on slow Wi-Fi). Click **Stop Check** part-way: the check stops. Repos with a newer upstream commit are logged as `[UPDATE]` lines; nothing in `completed.txt` changes.

**Queue columns, sizes and parameters**
27. The Queue grid's first column is `#`. The first Queued repo shows `Queued (Next)` in amber. Move a repo with Top, press **Apply Order**: the numbers and the Next marker follow the new order.
28. Click **Size** twice and **Params** twice: repos with an unknown value are last in both ascending and descending order. (If they are first when descending, the grid does not reverse the comparer as assumed; report it.)
29. Select a few repos and press **Fetch Sizes**. The console shows `[SIZE]` lines with the source (`api`, `tree`, `manifest`, `usedStorage`, `disk`) for anything that is not `api`, and a final line with the breakdown. A gated repo you have no access to fails once, with no second request in the log.
30. Params: a repo whose name has no size tag but a `safetensors` total shows a plain value; one resolved from `base_model` or a tag shows `~`. A repo where nothing is found shows `-`. Press **Fetch Sizes** again: repos already looked at and not found are not requested again. Select one and press **Fetch Selected**: it is requested again.
31. Disconnect the network, then **Fetch Selected** on a half-downloaded repo: its Size stays `-` and no partial number is saved. Do the same for a Completed repo: its size comes from the manifest or the disk. Reconnect afterwards.
32. A repo with more than about 1000 files: its size comes from `api` or another source, not from `tree`, and matches the size shown on the Hugging Face page.
33. With three downloads running, press **Apply Order**, **Rewrite Order** and the Move buttons several times, and switch between the Dashboard and Console tabs while workers are logging. No "Collection was modified" dialog appears and `startup_crash.log` gets no new entry.

## Reporting a failure

Include the app version (title bar), the step number, the last lines of the console log (token redacted automatically), and what you expected. See [CONTRIBUTING.md](../CONTRIBUTING.md).
