# Release validation: v3.1.1-rc1

## Automated checks

GitHub Actions passed static C# 5 checks, Windows log retention tests, and Windows C# 5 compilation. The build workflow uploaded the `HFQueueManager-win-x64` artifact. I also ran the log retention harness on Windows: 18 checks, 0 failures.

## Real NAS validation

I tested v3.1.1-rc1 extensively against my own SMB NAS, including connection drops and recovery. Testing turned up a slow-connection bug, which I fixed and retested. I consider the release candidate's testing complete.

My screenshots show 197 of 841 repositories marked complete, a reachable SMB target, and model data on a mapped NAS. Windows Explorer properties for selected model folders show 2,454 files, 312 folders, and 645,382,310,759 bytes (about 645 GB).

This is my own testing, not an independent check of every manual checklist step or every stored file.

## Privacy review

I checked the first two commits for tokens and private paths. The only matches were two Authorization-header references in code and a generic UNC example in the README; none of them disclose anything. No EXE or PDB was committed. A pattern search like this is not a formal security review.

## Release decision

With my NAS testing done and CI passing, testing for this release candidate is complete. Automated SMB integration tests would be a nice addition later, not a requirement. I'll keep the v3.1.1-rc1 version until I'm ready to tag a final release, and the package contains only the built executable and its config from the release commit.
