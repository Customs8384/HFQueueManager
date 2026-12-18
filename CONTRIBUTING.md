# Contributing

Thanks for taking a look. Bug reports, test results from other setups, and focused pull requests are all welcome. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Reporting a bug

Open an issue and fill in the template. The most useful things to include are the version (shown in the title bar), your Windows version, whether the Target Root is a local disk or a network share, and the last lines of the console log around the problem. Console lines are redacted for Hugging Face tokens automatically, but read your log before posting it. Never post a token or the contents of `settings.ini`.

To open the log: Console tab, **Open Log File**.

## Building

```
build.bat
```

Requires Windows. The compiler is the C# 5 `csc.exe` that ships with the .NET Framework, so there is nothing to install.

## Rules for the code

- **C# 5 only.** No `?.`, `$"..."`, `nameof`, `out var`, expression-bodied members, auto-property initialisers, `when` filters or pattern matching. The check below catches most slips.
- **Single file, no dependencies.** New behaviour goes in `HFQueueManager.cs`. Do not add NuGet packages or other build requirements.
- **Never block the UI thread** on the network, the share or a log write. Use a worker thread or a queue.
- **Distinguish "missing" from "failed".** A network error must not be treated as an empty file or folder.
- **Never log secrets.** Do not log text-box contents. Keep tokens off command lines and URLs.
- **Match the surrounding style.** The file has mixed indentation from its history; follow the section you are editing and avoid reformatting unrelated code in the same change.
- **Tooltips.** Give every new button a tooltip (see `AttachButtonTooltips`).

## Before opening a pull request

1. `python tools/static_check.py HFQueueManager.cs` is clean (brackets, C# 5 syntax, duplicate methods, grid cell names).
2. `build.bat` succeeds on Windows.
3. You ran the relevant steps of [docs/TESTING.md](docs/TESTING.md) and say which ones in the PR. If you touched `ConsoleLogService` (log writing, mirroring or retention), also build and run the harness in `tools/tests` (see [docs/TEST_PLAN.md](docs/TEST_PLAN.md)) and report its result.
4. `CHANGELOG.md` has an entry, and the version is bumped if the change is user-visible: `python tools/bump_version.py <version>` sets `AppVersion` and `app.manifest`, then `python tools/bump_version.py --check` confirms the changelog agrees. Be honest in the entry about what was and was not run.
5. Docs are updated if behaviour, settings or files on disk changed.

Keep pull requests small and about one thing. A short description of the problem and how you checked the fix is more useful than a long one.

## Commit messages

A short summary line in the imperative ("Fix resume after a reset connection"), then a paragraph on why, if it is not obvious.

## Security issues

Do not open a public issue. See [SECURITY.md](SECURITY.md).
