# Publishing this on GitHub

A checklist for the first publish. Delete this file afterwards if you like; nothing else links to it.

## Repository details

**Name:** `hf-queue-manager`

**Description** (the box under the name, 350 characters max):

> Windows desktop queue manager for downloading and verifying Hugging Face model repos to a local disk or NAS. Resumable, hash-verified, token-safe. One C# file, built with the compiler that ships with Windows.

**Website:** leave empty, or link to the Releases page.

**Topics:** `huggingface`, `hugging-face`, `model-downloader`, `download-manager`, `nas`, `csharp`, `winforms`, `windows`, `dotnet-framework`, `llm`, `machine-learning`, `resumable-downloads`

**Social preview image:** a 1280x640 screenshot of the Dashboard with the queue running looks best. Add screenshots to `docs/images/` and reference them from the README under "Features".

## Before you make it public

- [ ] `LICENSE` names the right copyright holder. It reads "Eric Baker"; change it if you want a different name or handle.
- [ ] Read `ABOUT.md` and `STORY.md` once more as a stranger would. They are personal and public; remove anything you would rather not publish.
- [ ] `SECURITY.md`: turn on **Settings > Code security > Private vulnerability reporting** so the "Report a vulnerability" button it mentions exists.
- [ ] No secrets or personal data in the tree: `settings.ini`, logs, `repos.txt`, `completed.txt`. The `.gitignore` excludes them; run `git status` and look before the first commit. The default Target Root in the source is now `Documents\AI Models` rather than a private share path.
- [ ] Search the history of anything you copy in for tokens (`hf_`) and server names.
- [ ] Add one or two screenshots to the README.

## First push

```bash
git init -b main
git add .
git commit -m "Initial public release"
gh repo create hf-queue-manager --public --source . --remote origin --push \
  --description "Windows desktop queue manager for downloading and verifying Hugging Face model repos to a local disk or NAS."
```

Without the GitHub CLI: create an empty repository on github.com, then `git remote add origin <url>` and `git push -u origin main`.

## Releasing a build

The `.gitignore` keeps `HFQueueManager.exe` out of the repository. Publish it as a release asset instead:

1. Build on Windows: `build.bat`.
2. Zip `HFQueueManager.exe`, `HFQueueManager.exe.config` and `README.md` as `HFQueueManager_v<version>_Win10_x64.zip`. The config must stay next to the exe.
3. `python tools/bump_version.py --check`, then `git tag v3.1.1-rc1 && git push --tags` (use the version in `CHANGELOG.md`).
4. On GitHub: **Releases > Draft a new release**, pick the tag, tick **Set as a pre-release** while the version says beta or rc, paste the matching section of `CHANGELOG.md`, attach the zip.

The workflow in `.github/workflows/build.yml` runs the static check, builds the app, builds and runs the log retention tests in `tools/tests`, and uploads the exe and config as a build artifact, which is handy for a quick check without a local Windows machine.

## Suggested settings

- **Issues:** on. The issue templates are in `.github/ISSUE_TEMPLATE`.
- **Discussions:** optional, for questions that are not bugs.
- **Branch protection on `main`:** optional for a solo project. If you turn it on, require the `build` workflow to pass.
- **Wiki:** off. The `docs/` folder is the documentation.

## Things to know

- GitHub shows the `LICENSE`, `README.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md` and `SECURITY.md` in the repository's Community Standards panel. `CODE_OF_CONDUCT.md` is a short statement written for this project; replace it with the Contributor Covenant if you prefer a standard text.
- The CI workflow was written without being run. If a Windows job fails on `csc.exe`, open the log: the path in `build.bat` is the one used on standard Windows installs. If `retention-tests` fails, read its output first: it names the test that failed (P01 to P09 in [TEST_PLAN.md](TEST_PLAN.md)).
- "Hugging Face" is a trademark of its owner. The README says the project is not affiliated with them; keep that line.
