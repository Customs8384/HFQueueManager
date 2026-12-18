# Settings

Settings are saved in `%APPDATA%\HFQueueManager\settings.ini` as `Key=Value` lines. Lines starting with `#` are ignored. Out-of-range numbers are ignored and the default is kept. You normally edit them on the **Settings** tab; the file can also be edited while the app is closed.

## Keys

| Key | Default | Range | Meaning |
| --- | --- | --- | --- |
| `TargetRoot` | `Documents\AI Models` | any folder or UNC path | Where repos download (`<Org>\<Model>`) and where `repos.txt`, `completed.txt` and `download_history.log` live. Console logs are mirrored to `_hfqm_logs` below it. |
| `MaxParallel` | 3 | 1 to 16 | How many repos download at once. |
| `ConnsPerRepo` | 4 | 1 to 32 | Shown as "(unused)" in Settings. It is saved but not read: the engine uses one stream per file. |
| `MaxRetries` | 3 | 1 to 10 | Attempts per repo. Gated repos (401/403) and low disk space are not retried. |
| `RetryDelaySeconds` | 15 | 1 to 300 | Wait between attempts. |
| `ShareWaitAttempts` | 24 | 1 to 120 | How many times (5 seconds apart) to check that the Target Root is reachable before giving up on starting. |
| `StatusRefreshSeconds` | 5 | 2 to 300 | UI refresh interval. Folder scans of the share run on their own schedule. |
| `AutoRefreshStatus` | `True` | True/False | Refresh the dashboard automatically. |
| `VerifyHashes` | `True` | True/False | Verify SHA-256 / blob SHA-1 and write `.hfqm.json` manifests. |
| `LogRedirects` | `False` | True/False | Log every HTTP redirect hop (scheme, host and path only). |
| `FavoriteOrgs` | empty | comma-separated | Organisations on the Browse & Search favourites bar. Empty uses the built-in list. |
| `ConsoleWordWrap` | `False` | True/False | Word wrap in the Console tab. |
| `DashCollapsed` | empty | subset of `active,folders,log` | Dashboard panes the user has collapsed. |
| `SaveTokenLocally` | `False` | True/False | Whether to keep the token between runs. |
| `ApiTokenProtected` | empty | base64 | The token, encrypted with Windows DPAPI for the current user. Written only when `SaveTokenLocally` is on. |

An old plaintext `ApiToken=` line (from versions before 2.9.1) is read once, then the file is rewritten without it.

## Token lookup order

The first non-empty value wins. The result is cached for 5 seconds.

1. The token typed on the Settings tab (or loaded from `ApiTokenProtected`).
2. `HF_TOKEN`
3. `HUGGING_FACE_HUB_TOKEN`
4. `HUGGINGFACE_API_TOKEN`
5. `%USERPROFILE%\.cache\huggingface\token` (the file written by `huggingface-cli login`)

Environment variables are read from the process, then the machine, then the user scope. Note that step 5 is used silently when nothing else is set.

The token is sent only to `huggingface.co`, `www.huggingface.co` and `hf.co` over HTTPS. Redirects to any other host (for example the download CDN) are followed without it. With curl, the token is passed in a private temporary header file, never on the command line. See [../SECURITY.md](../SECURITY.md).

## Files outside settings.ini

| File | Purpose |
| --- | --- |
| `<Target Root>\repos.txt` | The queue: one `Org/Model` per line, in download order. |
| `<Target Root>\completed.txt` | Repos that finished. Verify Past audits these. |
| `<Target Root>\download_history.log` | One line per repo event (the Activity Log tab). |
| `%APPDATA%\HFQueueManager\repo_sizes.txt` | Cached sizes for the Size column (per PC, not on the share). |
| `%APPDATA%\HFQueueManager\repo_params.txt` | Cached parameter counts for the Params column, one `repo|label|source` per line. A label of `-` means a fetch looked and found nothing. Delete a line (or the file) to ask again. |
| `%APPDATA%\HFQueueManager\startup_crash.log` | Unhandled errors, with a stack trace. |
| `%APPDATA%\HFQueueManager\logs\` | Console log segments and `logsync.state`. See [LOGGING.md](LOGGING.md). |
