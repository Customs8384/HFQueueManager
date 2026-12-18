# Architecture

HF Queue Manager is deliberately one source file, `HFQueueManager.cs`, with no dependencies beyond the .NET Framework that ships with Windows. That keeps the build to one command and the whole program greppable. The cost is a long file (about 8,000 lines), so this page is the map.

## Constraints that shape the code

- **C# 5 only.** The build uses the `csc.exe` that is part of Windows, which does not understand C# 6 or newer: no `?.`, no `$"..."`, no `nameof`, no `out var`, no expression-bodied members. `tools/static_check.py` enforces this.
- **No installs on the target PC.** The app uses `curl.exe` when present and falls back to `HttpWebRequest`.
- **The target is often a NAS over SMB.** Everything that touches the share can be slow or fail, so the UI thread must never wait on it and failures must be recoverable, not fatal.

## Main parts

| Part | What it is |
| --- | --- |
| `Program` | Entry point: TLS settings, global exception handlers (`startup_crash.log`), the `AppVersion` constant. |
| `AppSettings` | `settings.ini` load/save, DPAPI token protection, token lookup. |
| `MainForm` | The Windows Forms UI and the download engine. Most of the file. |
| `ConsoleLogService` | The local-first console log with the verified share mirror. See [LOGGING.md](LOGGING.md). |
| `Crc32` | Chainable CRC32 used by the log mirror. |
| JSON helpers | `ParseJsonObject` / `ParseJsonArray` use `JavaScriptSerializer` and fall back to a small built-in parser, because the serializer threw on some Hugging Face responses. |

## Life of a repo

1. **Queue.** `StartQueue` reads `repos.txt` and `completed.txt`, takes the single-instance lock, and starts `MaxParallel` workers. Workers pick the next repo from the live list, so reordering the queue while it runs takes effect once Apply Order writes `repos.txt`.
2. **Metadata.** The repo's file list comes from `GET /api/models/<repo>?blobs=true`. The `siblings` list gives paths, sizes and hashes; `sha` is the commit. An HTTP 401/403 marks the repo failed with a reason and is not retried.
3. **Free space.** The bytes still needed, plus 1 GB, are reserved against the free space of the Target Root. Parallel repos count each other's reservations. Not enough space marks the repo failed without retrying.
4. **Per file** (in `CompleteRepoWithCurl`):
   - If the file exists with the right size and its hash matches the verified-file cache or is re-hashed, it is skipped. A mismatch renames it to `.corrupt-<timestamp>`.
   - The download URL is resolved by following redirects manually (HTTPS only, at most 10 hops). The token is attached only while the URL is on `huggingface.co` / `hf.co`.
   - curl downloads into `<name>.part` (resuming), with the token in a private temporary header file. Retryable curl failures are retried twice; then the built-in downloader takes over.
   - HTTP 429/502/503/504 are retried with backoff, honouring `Retry-After`.
   - The `.part` file is hashed, and renamed over the final name only if the hash matches.
5. **Finish.** `.hfqm.json` is written, the repo is added to `completed.txt`, and the folder scan for that organisation is marked dirty.

Hashing a large file over a share takes minutes, so the hash loops report progress every 500 ms (bytes, speed, ETA) to the Active Downloads bars, and large files get a heartbeat line in the console. **Check Updates** is separate and read-only: a background task compares each completed repo's manifest commit with the commit Hugging Face reports now, at about three requests per second, and logs the repos that have moved.

## Concurrency model

- **UI thread.** Rendering only. It reads cached data and never waits on the share or on log I/O.
- **Workers.** One task per parallel repo, cancelled through one `CancellationTokenSource` (`ReplaceQueueCts` disposes the previous one).
- **Single instance.** A named semaphore (`Global\HFQueueManager`, falling back to `Local\`) means one queue, Verify Past or Clean Backups runs at a time, even across two copies of the app. A forced shutdown deliberately does not release it while a worker is still running; Windows frees it when the process ends.
- **Folder scans.** A scheduler scans each organisation folder on its own timer with per-organisation state, backoff on failure, and a rule that a folder that vanished keeps its last good numbers. The log mirror folder `_hfqm_logs` is excluded.
- **Log threads.** One writer and one sync thread, described in [LOGGING.md](LOGGING.md).
- **Shutdown.** Closing during a queue asks for confirmation, requests a stop and waits up to 20 seconds for the workers; a hard-exit backstop ends the process five seconds later if a worker is stuck in I/O. The console log is flushed on close.

## Sizes and parameter counts

**Fetch Sizes** (and **Fetch Selected**) run on a background task at about three requests per second. For each repo it reads `/api/models/<repo>?blobs=true` once and uses that one response for both values.

Size, from the first source that works:

1. `api`: the sum of the sibling file sizes in that response.
2. `tree`: the recursive tree listing. Only the first page (about 1000 entries) is read, so a listing that long is not trusted.
3. `manifest`: the sizes recorded in the repo's `.hfqm.json` (only written for finished repos).
4. `usedStorage`: the model's reported storage. Approximate: it can include old revisions.
5. `disk`: the files on disk, only for a repo marked Completed. `.part`, `.corrupt-*` and the manifest are skipped.

After an HTTP 401, 403 or 404 on the first call the tree call is skipped, because it would fail the same way.

Parameter count, from the first tier that matches: `safetensors.total` (exact), the repo name (`125M`, `8x7B`), `cardData.base_model`, then an exact size tag such as `7b`. The last two are shown with a leading `~`. When the API answers but nothing matches, the repo is saved as "looked, found nothing" so the next Fetch Sizes skips it.

Both caches live in `%APPDATA%\HFQueueManager` (`repo_sizes.txt`, `repo_params.txt`). The Queue grid's Size and Params columns sort numerically with unknown values last; **Rewrite Order** uses the same values.

## Token handling

The token is resolved from the Settings field or environment (see [SETTINGS.md](SETTINGS.md)), never logged (`hf_...` strings are redacted from every console line), never put on a command line, and attached to requests only for Hugging Face hosts. A saved token is encrypted with DPAPI for the current Windows user.

## Safety rules the code follows

- Nothing is deleted on a verification failure; the file is renamed to `.corrupt-<timestamp>`.
- Downloads go to `.part` and are renamed only after verification.
- A flaky share must not be mistaken for an empty one: "missing" and "error" are different results (for example in the log mirror's `FileLength`).
- Log and manifest writes are atomic or append-only, and a failure to write them never fails a download.
- Log retention deletes a segment only after reading both copies again at that moment and finding the same length and CRC32. Any error, missing copy or difference keeps both. Retention is tested for both halves of that rule (nothing wrong is deleted, and what is identical does age out) by `tools/tests/HFQMPruneTests.cs`; see [TEST_PLAN.md](TEST_PLAN.md).

## Extending it

Add behaviour next to the code it relates to, keep to C# 5, and run `python tools/static_check.py HFQueueManager.cs` before building. When you add a button, set a tooltip in `AttachButtonTooltips`; every button click is logged automatically by `HookUiLogging`, so text boxes (which can hold the token) are never logged. The roadmap includes splitting the file by area; until then, keep methods grouped by feature.
