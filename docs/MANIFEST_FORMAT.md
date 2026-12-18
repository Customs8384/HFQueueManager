# Manifest format (`.hfqm.json`)

After every file of a repo has been downloaded and checked, the app writes `.hfqm.json` into the repo's folder. It answers a question that `completed.txt` cannot: *does this folder really match a specific commit on Hugging Face, and how sure are we?*

The file is written to a temporary name and swapped in with `File.Replace` (with a preserve-and-restore fallback for SMB shares that reject it), so a crash never leaves a half-written manifest. Verify Past creates manifests for repos that were completed before manifests existed, and refreshes old ones. Repos with problems get no manifest.

## Example

```json
{
  "schema": 1,
  "repo": "Org/Model",
  "commit": "<40-character commit SHA>",
  "commitConfirmed": true,
  "appVersion": "3.0.8-beta",
  "verifiedUtc": "2026-12-17T23:04:11Z",
  "hashVerifyEnabled": true,
  "fileCount": 2,
  "hashVerifiedCount": 2,
  "files": [
    {"path": "config.json", "size": 123, "mtimeUtcTicks": 0, "hashedUtcTicks": 0, "hashType": "git-sha1", "hash": "<40 hex>", "verified": "hash"},
    {"path": "model.safetensors", "size": 456789, "mtimeUtcTicks": 0, "hashedUtcTicks": 0, "hashType": "sha256", "hash": "<64 hex>", "verified": "hash"}
  ]
}
```

(Every value above is a placeholder. Real files carry real sizes, tick counts and hashes.)

## Fields

| Field | Meaning |
| --- | --- |
| `schema` | Format version, currently `1`. |
| `repo` | `Org/Model`. |
| `commit` | The commit SHA that the file list came from (the `sha` in the Hugging Face API response). Downloads are pinned to it. |
| `commitConfirmed` | `true` only when every file was verified by hash. If `false`, some files were checked by size only, so the folder is *probably* this commit but not proven. |
| `appVersion` | The version of the app that wrote the file. |
| `verifiedUtc` | When the repo was last fully checked. |
| `hashVerifyEnabled` | Whether hash verification was on in Settings when it was written. |
| `fileCount`, `hashVerifiedCount` | Totals. |
| `files[].path` | Path relative to the repo folder, as listed by Hugging Face (forward slashes). |
| `files[].size` | Size in bytes. |
| `files[].mtimeUtcTicks` | The file's last-write time (UTC .NET ticks) when it was checked. |
| `files[].hashedUtcTicks` | When the file was last actually hashed. `0` for size-only entries. |
| `files[].hashType` | `sha256` for LFS files, `git-sha1` (the Git blob hash) for others. |
| `files[].hash` | The hash that Hugging Face reported. |
| `files[].verified` | `hash` if the file's bytes were hashed and matched, `size` if only the size was compared. |

## How the app uses it

- **Verified-file cache.** If a file's size, modified time, hash type and expected hash all match a `verified: "hash"` entry, and `hashedUtcTicks` is less than 90 days old, a Quick verify and the download engine skip re-hashing it. A cache hit keeps the original `hashedUtcTicks`, so trust cannot be renewed forever without reading the file. **Deep** verify ignores the cache.
- **Commit pinning.** Downloads use `/resolve/<commit>/<file>`, so every file of one run comes from the same revision.
- **Clean Backups.** A `.corrupt-<timestamp>` backup is offered for deletion only when the repaired file matches the manifest. Backups with no manifest entry are listed as unconfirmed; backups whose repaired file does not match are never deleted.

A manifest is a record of what the app saw, kept next to the data. It is not signed and does not protect against someone editing the folder and the manifest together.
