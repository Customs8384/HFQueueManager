# HF Queue Manager

**A Windows desktop manager for discovering, queueing, downloading, organizing and verifying [Hugging Face](https://huggingface.co) model repositories** on a local disk or a network share.

It keeps a long queue of repositories moving and survives the things that interrupt long downloads: dropped connections, a sleeping NAS, a closed laptop, a killed process. It is one C# source file, built with the compiler that ships with Windows. No SDK, no NuGet packages, no installer.

> **Status: release candidate.** I've built it and run it on Windows, including the Queue tab and the log retention tests (all 18 checks pass). GitHub Actions CI also passes the static check, the retention tests and the Windows C# 5 build, and uploads the build artifact. Beyond that, I've used it heavily on my own NAS: I've pulled the network mid-download, let the share drop and reconnect, and retested a slow-connection bug after fixing it. The automated tests only cover logging so far; everything else I've tested by hand. Please verify results on a test library before you rely on this for data you can't download again. Not affiliated with or endorsed by Hugging Face.

- [About the project](ABOUT.md): the problem it solves and its design principles.
- [The story behind it](STORY.md): why I built it.

## Download HF Queue Manager

[![Download HF Queue Manager v3.1.1-rc1](https://img.shields.io/badge/Download-v3.1.1--rc1-brightgreen?style=for-the-badge)](https://github.com/Customs8384/HFQueueManager/releases/download/v3.1.1-rc1/HFQueueManager_v3.1.1-rc1_Win10_x64.zip)

**Windows 10/11 x64** | No installer required | **Pre-release**

[Direct ZIP download](https://github.com/Customs8384/HFQueueManager/releases/download/v3.1.1-rc1/HFQueueManager_v3.1.1-rc1_Win10_x64.zip) · [Release notes and SHA-256](https://github.com/Customs8384/HFQueueManager/releases/tag/v3.1.1-rc1)

## Screenshots

### Dashboard

![HF Queue Manager dashboard](docs/screenshots/Dashboard_View.jpeg)

### Queue / Repos

![HF Queue Manager queue and repository management](docs/screenshots/Queue_Repos.jpeg)

[View all six screenshots](docs/SCREENSHOTS.md), including Browse & Search, Console Output, Activity Log, and Settings.

## Why it exists

Pulling hundreds of gigabytes of models onto a NAS means days of downloading. Browsers and one-shot scripts give up halfway and leave you guessing which files are good. HF Queue Manager treats the download as a queue that can be stopped and resumed at any point, and treats the result as something to verify, not assume.

## Features

- **Queue with resume.** Repos are listed in `repos.txt` and downloaded in parallel. Every file is written as `<name>.part` and renamed only when complete, so a stop, crash or unplugged cable resumes where it left off.
- **Verification.** LFS files are checked with SHA-256, other files with the Git blob SHA-1. A mismatch is renamed to `<name>.corrupt-<timestamp>` and kept until a verified replacement is in place.
- **Per-repo manifests.** After a repo is fully checked, a `.hfqm.json` records the commit it matches and how each file was verified. Downloads are pinned to that commit so a repo that changes mid-download cannot end up half old, half new. See [docs/MANIFEST_FORMAT.md](docs/MANIFEST_FORMAT.md).
- **Verify Past.** Audits completed repos against Hugging Face. *Deep* re-hashes everything (the only way to catch silent corruption on a NAS); *Quick* trusts hashes that are less than 90 days old.
- **Check Updates.** A read-only pass that compares each completed repo's manifest with the latest upstream commit and logs the ones that have moved. It changes nothing.
- **Live progress.** Download and checksum bars show bytes, speed and ETA, so hashing a large file over a share is visibly working and not a frozen window.
- **Token safety.** Your token is sent only to `huggingface.co` / `hf.co` over HTTPS, never to the CDN a download redirects to, and never on a command line. It can be saved encrypted with Windows DPAPI.
- **Log redundancy.** The console log is written to your PC first and mirrored to the share by a separate thread, with CRC32 checks in both directions and verified retention. See [docs/LOGGING.md](docs/LOGGING.md).
- **Resilience.** Retries with backoff for HTTP 429/5xx (honouring `Retry-After`), no pointless retries for gated repos (401/403) or a full disk, a free-space check before each repo, and a clean shutdown that does not leave a stuck lock behind.
- **Interface.** Dashboard with live bars, a queue grid with a `#` position column, a `Queued (Next)` marker, staged reordering (Apply Order) and Rewrite Order by size or parameters, Size and Params columns, Browse & Search with favourite organisations and model cards, collapsible panes, a scrollable button ribbon, and a tooltip on every button.
- **Sizes and parameter counts.** Fetch Sizes looks up each repo's total size and parameter count (one request per repo, about three per second) so the queue can be sorted or reordered by them. Counts taken from a base model or a tag are marked `~`.

## Requirements

- Windows 10 or 11 (64-bit recommended).
- .NET Framework 4.x. It is part of Windows. Version 4.6.2 or newer is needed for long file paths.
- `curl.exe` (included with Windows 10 1803 and later). If it is missing, the built-in HTTP downloader is used instead.
- A Hugging Face account token if you want gated or private repos.

## Build

```bat
build.bat
```

That runs the Windows-supplied `csc.exe` (C# 5) and produces `HFQueueManager.exe`. Keep `HFQueueManager.exe.config` next to the exe; it enables long paths. `build.bat nopause` skips the final pause for scripted builds. The version is shown in the title bar and listed in [CHANGELOG.md](CHANGELOG.md).

The compiler is the old one on purpose, so the source avoids C# 6 and newer syntax. `python tools/static_check.py HFQueueManager.cs` checks for that without needing Windows.

## Quick start

1. Run `HFQueueManager.exe`.
2. Open **Settings** and set **Target Root Folder**. A local folder or a UNC path such as `\\server\share\AI Models` both work.
3. Optional: paste a Hugging Face token (or set `HF_TOKEN`) for gated repos.
4. On **Browse & Search**, find models and add them to the queue, or add `Org/Model` lines to `repos.txt` yourself.
5. On **Queue / Repos**, press **Start Queue**.

Close the window at any time. The app asks, stops the workers and exits; the next start resumes from the `.part` files.

## Where things live

| What | Where |
| --- | --- |
| Settings (token encrypted) | `%APPDATA%\HFQueueManager\settings.ini` |
| Console log segments | `%APPDATA%\HFQueueManager\logs\` |
| Crash log | `%APPDATA%\HFQueueManager\startup_crash.log` |
| Queue and history | `<Target Root>\repos.txt`, `completed.txt`, `download_history.log` |
| Size cache | `%APPDATA%\HFQueueManager\repo_sizes.txt` |
| Parameter-count cache | `%APPDATA%\HFQueueManager\repo_params.txt` |
| Downloaded models | `<Target Root>\<Org>\<Model>\...` |
| Manifest per repo | `<Target Root>\<Org>\<Model>\.hfqm.json` |
| Mirror of the console logs | `<Target Root>\_hfqm_logs\<PC name>\` |

Every setting is described in [docs/SETTINGS.md](docs/SETTINGS.md).

## Documentation

- [Architecture](docs/ARCHITECTURE.md): how the single file is organised and how a repo moves through the engine.
- [Logging](docs/LOGGING.md): the local-first log, the share mirror, the checksums and retention.
- [Settings](docs/SETTINGS.md): every `settings.ini` key and environment variable.
- [Manifest format](docs/MANIFEST_FORMAT.md): the `.hfqm.json` schema.
- [Testing](docs/TESTING.md) and [Test plan](docs/TEST_PLAN.md): the manual checklist, the automated log retention harness and an SMB fault matrix.
- [Changelog](CHANGELOG.md), [Contributing](CONTRIBUTING.md), [Code of Conduct](CODE_OF_CONDUCT.md), [Security](SECURITY.md).

## Known limitations

- One stream per file. The `Connections / Repo` setting is shown as unused: it is saved, but the engine does not read it.
- Downloads come from the `main` revision, pinned to the commit seen when the repo starts.
- The automated tests only cover log retention and the log mirror. The retention harness passes on Windows (18 checks, 0 failures), and CI passes the static check, the retention tests and the Windows build. I haven't written automated tests for the rest yet. I've tested it by hand, including a lot of SMB testing on my own NAS.
- A hash check can only prove a file matches what Hugging Face reported. Files without a hash (small text files) are checked by size.
- Check Updates reports that a newer commit exists; it does not download it.
- Sizes are exact when they come from the repo's file list, the tree listing or a manifest. `usedStorage` is approximate and can include old revisions. The on-disk size is used only for repos marked Completed.
- Parameter counts marked `~` describe a related model (the base model, or a tag), not necessarily this repo.
- In a column-sorted Queue view, rows do not re-sort by themselves when a value changes; click the header again.
- Before the final release, I run the build, the log harness and the manual checklist in [docs/TESTING.md](docs/TESTING.md). If this release candidate passes all three with no changes, it becomes the final version.

## Roadmap

I've published v3.1.1-rc1 as a tested release candidate with a downloadable Windows package, and I've finished my manual and NAS testing. Once it clears the release gate, I'll tag a final version. After that, I plan to add include and exclude patterns per repo, segmented downloads, better handling of long and reserved paths, an injectable file layer so I can run repeatable fault tests, and a split of the source into several files.

## License

[MIT](LICENSE).

