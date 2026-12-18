# Release packaging checklist

Target tag: `v3.1.1-rc1` (prerelease)

- Keep the main repository private until public visibility is deliberately enabled.
- Use the build artifact from the same verified commit as the release tag; if documentation commits have advanced, rerun CI on the release commit before publishing its artifact.
- Package `HFQueueManager.exe` and `HFQueueManager.exe.config` in `HFQueueManager_v3.1.1-rc1_Win10_x64.zip`.
- Do not include `.pdb`, `.git`, settings, API tokens, local NAS paths or logs in the asset.
- Compute SHA-256 for the ZIP and record it in the release description.
- Mark the GitHub release as a **pre-release**. Use [release notes](RELEASE_NOTES_v3.1.1-rc1.md).
- Do not promote to `v3.1.1` without changing the version in source and manifest and rebuilding.
