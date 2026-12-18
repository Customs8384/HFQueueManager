# HF Queue Manager v3.1.1-rc1 (Windows 10 x64)

Release candidate for a Windows desktop tool that discovers, queues, downloads, organizes, resumes and verifies Hugging Face model repositories on local disks or SMB shares.

## Highlights

- Resumable `.part` downloads with pinned repository revisions and integrity verification.
- Queue dashboard, ordering controls, size and parameter metadata, Browse & Search, Verify Past, and Check Updates.
- Local-first logs with mirrored SMB copies, retention checks, retries and recovery behavior.
- UI concurrency fixes for queue reordering during active downloads.

## Validation

- GitHub Actions: static C# 5 check, Windows retention tests, Windows build passed; Windows artifact uploaded.
- Real NAS: extensive interruption/reconnect and slow-link regression testing reported complete by the project author.
- Screenshots demonstrate operation with a large NAS-backed model collection. See [release validation](RELEASE_VALIDATION.md) for scope and limitations.

## Requirements

Windows 10 or 11, .NET Framework 4.x, and `curl.exe` where available (native downloader fallback). Network and gated repositories may require a Hugging Face token.

## Installation

1. Download the release asset ZIP once one is attached to the GitHub Release.
2. Extract `HFQueueManager.exe` and `HFQueueManager.exe.config` into the same folder.
3. Run `HFQueueManager.exe` and set **Target Root Folder** in Settings.
4. Optionally enter a Hugging Face token for gated or private repositories.

Do not package any `settings.ini` file, local tokens, download history, runtime logs, PDB or model files.

## Notes

This is **v3.1.1-rc1**, not v3.1.1 final. The source repository is suited for building the tool; binary downloads belong in GitHub Releases. No endorsement by Hugging Face is implied.
