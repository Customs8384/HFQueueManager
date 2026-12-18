## What and why

<!-- One or two sentences: the problem and the change. -->

## How it was checked

- [ ] `python tools/static_check.py HFQueueManager.cs` is clean
- [ ] `build.bat` succeeds on Windows
- [ ] Relevant steps of `docs/TESTING.md` run (list the step numbers):

## Checklist

- [ ] C# 5 only (no `?.`, `$"..."`, `nameof`, `out var`, expression-bodied members)
- [ ] Nothing blocks the UI thread on the network, the share or a log write
- [ ] No secrets in code, logs or docs
- [ ] `CHANGELOG.md` updated, honest about what was and was not run
- [ ] `AppVersion` and `app.manifest` bumped if the change is user-visible
- [ ] Docs updated if behaviour, settings or files on disk changed
