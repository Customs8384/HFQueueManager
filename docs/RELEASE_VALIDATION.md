# Release validation: v3.1.1-rc1

## Automated checks

GitHub Actions passed static C# 5 checks, Windows log retention tests, and Windows C# 5 compilation. The build workflow uploaded the `HFQueueManager-win-x64` artifact. The log retention harness was also reported as passing 18 checks with zero failures.

## Real NAS validation

The project author reports extensive testing of v3.1.1-rc1 against a real SMB NAS, including connection interruptions and recovery. Testing revealed a slow-connection issue, which was fixed and retested. The author considers the release candidate's testing complete.

Screenshots show 197 of 841 repositories marked complete, a reachable SMB target, and model data on a mapped NAS. Windows Explorer properties for selected model directories show 2,454 files, 312 folders, and 645,382,310,759 logical bytes.

These screenshots document substantial use but are not an independent verification of every manual checklist step or every stored file's integrity.

## Privacy review

A read-only pattern audit covering the first two commits found three matches: two dynamic Authorization-header references and a generic UNC example in README. They were reviewed as non-disclosures. No EXE or PDB was committed. Pattern checks are not formal security assurance.

## Release decision

NAS testing and CI are considered complete for this release candidate based on the author's test report and verified workflow results. Future automated SMB integration testing is optional regression coverage. Preserve the v3.1.1-rc1 version until a separate final-version decision, and package only the build executable and required config from the intended commit.
