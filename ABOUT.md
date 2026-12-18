# HF Queue Manager

**A Windows desktop manager for discovering, queueing, downloading, organizing, and verifying Hugging Face model repositories.**

HF Queue Manager is built for people who want to experiment with local AI without spending their time chasing cache directories, repeating terminal commands, or manually recovering interrupted downloads.

[Read the story behind the project](STORY.md)

## The problem

Trying local models should be straightforward: find one, download it, use it, and decide whether to keep it. In practice, different applications often use different caches and workflows. A model library can become fragmented across tools before the experimentation really begins.

HF Queue Manager takes a library-first approach. You choose a destination, maintain a visible repository queue, and keep track of what is present, incomplete, or verified.

## Design philosophy

- **Windows is a first-class platform.** A graphical desktop workflow should not require adopting someone else's CLI-first habits.
- **The library belongs to the user.** The archive should remain understandable independently of the program used to run a model.
- **SMB-first reliability.** The primary development use case is network storage, including latency, interrupted access, and resumed work. Local disks matter too.
- **Visibility is fundamental.** Progress indicators, repository lists, and logs are core capabilities, not optional polish.
- **Integrity over appearances.** Completion and verification should be based on observed state. Problems should be surfaced rather than hidden.
- **Less maintenance, more experimentation.** Time should be spent evaluating models, not managing their acquisition.

## What it does today

The current codebase includes (see [CHANGELOG.md](CHANGELOG.md) for the version):

- Browse/search of Hugging Face models and a queue for repository downloads.
- User-selected local or UNC/SMB destination folders organized by repository.
- Resumable `.part` downloads and retry/recovery logic.
- SHA-256 verification for LFS files and Git blob SHA-1 verification for applicable repository files.
- Commit-pinned downloads and per-repository `.hfqm.json` manifests.
- Quick and deep verification of previously downloaded repositories.
- Live download and checksum progress, with throughput and ETA feedback.
- Console activity logs written locally first, with a separate synchronization process for a target share.
- Queue status, history, and tools for identifying failed or incomplete work.
- A read-only check that compares completed repositories against the latest upstream commit.
- A source-first Windows build approach targeting .NET Framework/C# 5 without NuGet packages.

These are descriptions of the codebase, **not a claim that every feature has passed comprehensive Windows/SMB integration testing**.

## Build and use

See the [README](README.md) for requirements, how to build with `build.bat`, and a quick start.

## Status

**Release candidate.** The project is under active development. The build and the log retention tests have been run on Windows; a long run over a share is still outstanding. Use a test library and verify your results before relying on it for irreplaceable data. Documentation and release artifacts should be checked against the version of the code you download.

The project is independent and is **not affiliated with or endorsed by Hugging Face**.

## Direction

The immediate goal is a reliable, approachable model-library management experience on Windows. I intend to explore a Linux version in the longer term. Opportunities such as checkpoint organization and repeatable model-evaluation workflows are possible future extensions, not current commitments.

## Participate

If a workflow is awkward, a progress indicator is misleading, or a network interruption reveals an edge case, please report it. Testing with different SMB servers, NAS devices, Windows versions, repositories, and storage arrangements is especially useful.

See [Contributing](CONTRIBUTING.md) for contribution guidelines and [the project story](STORY.md) for the motivation behind the app.

## In one sentence

**Take the chore out of managing models so people can spend more time exploring local AI.**
