# Logging and log redundancy

The console log is the record of what the app did: every download, retry, verification and button press. When something goes wrong during a multi-day queue, this is the first thing you need, so it is written to survive a slow network, an unreachable share and a killed process.

## Design in one paragraph

Every console line is put on an in-memory queue by whichever thread produced it. That call never touches a disk or the network. A **local writer thread** appends the queue to a file on your PC. A separate **sync thread** copies those files to the share and checks the copies with CRC32. If the share is slow or away, only the sync thread waits; the app, the UI and the downloads are unaffected, and the local log keeps growing.

This design exists because earlier builds wrote every line to the share from the calling thread. On wired Ethernet that was invisible; on slow Wi-Fi each button click waited behind the log writes and the window froze.

## Where the files are

| Side | Folder | File names |
| --- | --- | --- |
| This PC | `%APPDATA%\HFQueueManager\logs\` | `console_debug_<yyyyMMdd-HHmmss>_<NN>.log` |
| Share | `<Target Root>\_hfqm_logs\<PC name>\` | the same names |
| This PC | `%APPDATA%\HFQueueManager\logs\logsync.state` | what was last verified identical |

- `<yyyyMMdd-HHmmss>` is the time the app started. `<NN>` is 01, 02, ... A new segment starts when the current one reaches 10 MB. Names never change after they are created, so there is no rotation or renaming to get wrong.
- The share folder is per PC (`<PC name>` is your Windows computer name), so two machines logging to the same share never write the same file.
- `_hfqm_logs` is ignored by the dashboard's folder scan. It is not an organisation folder.
- Files are UTF-8 without a byte order mark, with `\r\n` line endings.
- At most 20 segments are kept on each side. See **Retention** below. If the share is unreachable for a long time, the PC keeps at most 100 segments, and the oldest are dropped with a warning in the console.

Logs from 3.0.7 and earlier (`console_debug.log` and `.1` to `.3` in `%APPDATA%\HFQueueManager`, and `console_debug.log` in the Target Root) are not touched. They are no longer written to; delete them when you no longer need them.

## What the sync thread does

It starts about a second and a half after the app starts, so the settings (and the share path) have loaded.

**At start, the first time the share is reachable**

1. List the log files on both sides.
2. For each name, compare the two copies. The shorter one must be a byte-for-byte prefix of the longer one, which is checked by CRC32 over the common length.
3. If this PC has more, push the missing tail to the share. If the share has more and this PC's bytes match it, **pull** the missing tail to this PC (for example after Windows was reinstalled, `%APPDATA%` was cleaned, or a local file was truncated). If a file exists on only one side, copy it whole. A file that only the share has is restored only if it is among the 5 newest log files, so a long history is not downloaded over Wi-Fi.
4. The newest 3 files are compared by full CRC32 on both sides. Older files that were verified last time and have not changed length are trusted without reading them (the "quick path", reported as `length-checked` in the status line).

**While running** (every 10 seconds)

- Only the new bytes are appended to the share copy. The copy is checked three ways: the share file must have exactly the expected length before the append, the length after must match, and the appended range is read back and its CRC32 compared with the CRC32 of what was sent.
- If anything does not match, that file is forgotten by the state file and fully reconciled on the next pass.

**At exit**

The window close flushes the queue to the local file and gives the sync thread up to 3 seconds for a last push. If the share is slow, the exit is not delayed beyond that; the local file is complete and the next start catches the share up.

## Retention

The newest 20 segments that exist **on both sides** are kept. Older ones are removed, oldest first, but only after the app has read both copies again at that moment and found the same length and the same CRC32. This fresh check is done even for segments that an earlier cycle recorded as verified, because a cached length says nothing about the bytes. If either copy is missing, cannot be read (for example locked on the share), or differs, **neither is deleted**, and no newer segment is deleted in its place. A pair that differs is compared and repaired on the next cycle.

- A segment that exists on only one side is never deleted and does not count toward the 20.
- `.conflict-<time>` files are never pruned automatically; delete them when you have looked at them.
- Retention runs when more than 20 segments exist and the cycle had no failures. When it removes segments it logs a `[LOGSYNC] retention: removed N old log segment(s)...` line.
- Version 3.0.12 skipped segments that were verified in an earlier cycle, so old segments were no longer removed after the first cycle. 3.0.13 fixes that, and `tools/tests` (P07, P09) checks it.

## Differences are never overwritten

If both copies have data and they disagree inside the shared length, neither is trusted over the other silently. The same happens if the share has *more* than the log file currently being written: the sync never writes into the file the log writer is appending to. The share copy is renamed to `<name>.conflict-<yyyyMMdd-HHmmss>` next to it, the file is copied again from this PC, and a `WARNING` line is written to the console. The conflict file stays until you delete it.

Missing and failing are also kept apart. A file that does not exist is treated as missing. Any other error (the share vanished, access denied) is treated as a failure and retried, so a flaky network cannot be mistaken for an empty file and trigger a full re-copy.

## The checksum

CRC32 (IEEE 802.3, the same polynomial as zip and PNG). It is cheap, can be extended block by block, and reliably detects truncation, bit flips and mixed-up copies. It is not a security measure: it does not stop anyone from deliberately editing a log.

## What you see

- **Console tab, top left:** a status line. Green means in sync, amber means retrying or the share is unreachable.
  - `Log sync: in sync 14:03:22 (3 files, CRC32)` or `... (3 files, length-checked)`. CRC32 means checksums were compared on that pass; length-checked means both sides still have exactly the length recorded when they were last verified, so no bytes were read.
  - `Log sync: share unreachable (1.2 MB waiting)`
  - `Log sync: retrying - <file>: <reason>`
- **Verify Sync button:** compares the CRC32 of every file on both sides in the background and repairs differences by copying. Share-only files older than the newest 5 are counted but not downloaded. Use it after you move the share, restore from a backup, or just want to be sure.
- **Console lines tagged `[LOGSYNC]`:** only state changes and events, not every cycle: the share going away or coming back, files restored from the share, a conflict, the result of a verify.
- **Open Log File button:** opens the current segment on this PC.

## If you change the Target Root

The state file remembers which share it last synced with. Pointing the app at a different Target Root clears that memory and runs the start-up comparison again against the new share.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| `share unreachable` but you can browse it | The Target Root text does not match the path Windows can open, or the share needs credentials the app's process does not have. |
| `retrying - ... destination is N bytes, expected M` | Something else wrote to the share copy. The next pass reconciles it; if it repeats, run Verify Sync. |
| `retrying - checksum mismatch after copy` | The share returned different bytes than were written. Suspect the network path or the NAS. |
| A `.conflict-` file appeared | The two copies differed. Compare them; the one without `.conflict-` is the copy of this PC's log. |
| `dropped N console line(s): the log queue was full` | More than 100,000 lines were queued before the local writer could save them, which points at a failing local disk. |
| `local write errors: N` in the status line | The local disk or `%APPDATA%` is not writable. |

## Limits

- A force-kill (Task Manager, power loss) can lose the last half second of lines that had not been written locally yet.
- If a local write fails, the batch is kept and retried (only the part not yet on disk is appended), so a transient error does not duplicate or lose lines. While it keeps failing, new lines queue up to 100,000 and then the oldest are counted as dropped.
- The share copy lags by up to about 10 seconds while running.
- Segments are compared by content, not by time. If you edit a log by hand, the next compare reports a conflict. The segment being written is owned by the writer; editing it while the app runs is not detected.
