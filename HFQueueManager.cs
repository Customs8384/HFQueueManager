using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace HFQueueManager
{
    public enum HashResult
    {
        Verified,
        Mismatch,
        Unsupported,
        NoHash,
        Missing
    }

    static class Program
    {
        public const string AppVersion = "3.1.1-rc1";

        [STAThread]
        static void Main()
        {
            try
            {
                // TLS 1.2 (3072) + TLS 1.1 (768) fallback; drop TLS 1.0
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768;
                // Add TLS 1.3 (12288) when supported by OS/.NET
                try { ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)12288; } catch { }
                ServicePointManager.DefaultConnectionLimit = 32;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                LogFatalException("UI ThreadException", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogFatalException("UnhandledException", e.ExceptionObject as Exception);
            };
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                LogFatalException("Startup Exception", ex);
            }
        }
        static void LogFatalException(string kind, Exception ex)
        {
            string msg = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + kind + Environment.NewLine + (ex != null ? ex.ToString() : "Unknown error");
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HFQueueManager");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "startup_crash.log"), msg + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
            try
            {
                MessageBox.Show(kind + ":" + Environment.NewLine + (ex != null ? ex.Message : "Unknown error") + Environment.NewLine + Environment.NewLine + "Details saved to %APPDATA%\\HFQueueManager\\startup_crash.log", "HF Queue Manager Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }

    public class AppSettings
    {
        public string TargetRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AI Models");
        public int MaxParallel = 3;
        public int ConnsPerRepo = 4;
        public int MaxRetries = 3;
        public int RetryDelaySeconds = 15;
        public int ShareWaitAttempts = 24;
        public int StatusRefreshSeconds = 5;
        public bool AutoRefreshStatus = true;
        public bool VerifyHashes = true;
        public bool SaveTokenLocally = false;
        public string ApiToken = "";
        public bool LogRedirects = false;
        public bool ConsoleWordWrap = false;
        // Dashboard panes collapsed by the user: comma-separated subset of active,folders,log.
        public string DashCollapsed = "";
        // Comma-separated org names shown on the Browse & Search favorites bar. Empty = use the built-in defaults.
        public string FavoriteOrgs = "";
        // True when a saved token exists but could not be decrypted (different Windows user or machine, or a damaged file).
        public bool TokenDecryptFailed = false;
        private static readonly byte[] TokenEntropy = Encoding.UTF8.GetBytes("HFQueueManager.ApiToken.v1");

        // DPAPI (current Windows user): the saved token can only be decrypted by the same user on the same machine.
        private static string ProtectToken(string plain)
        {
            byte[] enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), TokenEntropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }
        private static string UnprotectToken(string b64)
        {
            byte[] dec = ProtectedData.Unprotect(Convert.FromBase64String(b64), TokenEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(dec);
        }

        public static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HFQueueManager");
                return Path.Combine(dir, "settings.ini");
            }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            bool legacyPlaintextToken = false;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string[] lines = File.ReadAllLines(SettingsPath, Encoding.UTF8);
                    foreach (string raw in lines)
                    {
                        string line = raw.Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string key = line.Substring(0, idx).Trim();
                        string val = line.Substring(idx + 1).Trim();
                        int n;
                        bool b;
                        switch (key)
                        {
                            case "TargetRoot": if (!string.IsNullOrEmpty(val)) s.TargetRoot = val; break;
                            case "MaxParallel": if (int.TryParse(val, out n) && n >= 1 && n <= 16) s.MaxParallel = n; break;
                            case "ConnsPerRepo": if (int.TryParse(val, out n) && n >= 1 && n <= 32) s.ConnsPerRepo = n; break;
                            case "MaxRetries": if (int.TryParse(val, out n) && n >= 1 && n <= 10) s.MaxRetries = n; break;
                            case "RetryDelaySeconds": if (int.TryParse(val, out n) && n >= 1 && n <= 300) s.RetryDelaySeconds = n; break;
                            case "ShareWaitAttempts": if (int.TryParse(val, out n) && n >= 1 && n <= 120) s.ShareWaitAttempts = n; break;
                            case "StatusRefreshSeconds": if (int.TryParse(val, out n) && n >= 2 && n <= 300) s.StatusRefreshSeconds = n; break;
                            case "AutoRefreshStatus": if (bool.TryParse(val, out b)) s.AutoRefreshStatus = b; break;
                            case "VerifyHashes": if (bool.TryParse(val, out b)) s.VerifyHashes = b; break;
                            case "LogRedirects": if (bool.TryParse(val, out b)) s.LogRedirects = b; break;
                            case "FavoriteOrgs": s.FavoriteOrgs = val; break;
                            case "ConsoleWordWrap": if (bool.TryParse(val, out b)) s.ConsoleWordWrap = b; break;
                            case "DashCollapsed": s.DashCollapsed = val; break;
                            case "SaveTokenLocally": if (bool.TryParse(val, out b)) s.SaveTokenLocally = b; break;
                            case "ApiToken":
                                // Pre-2.9.1 files stored the token in plaintext. Read it once, then rewrite the file below.
                                if (!string.IsNullOrEmpty(val)) { s.ApiToken = val; legacyPlaintextToken = true; }
                                break;
                            case "ApiTokenProtected":
                                if (!string.IsNullOrEmpty(val))
                                {
                                    try { s.ApiToken = UnprotectToken(val); }
                                    catch { s.ApiToken = ""; s.TokenDecryptFailed = true; }
                                }
                                break;
                        }
                    }
                }
            }
            catch { }
            if (legacyPlaintextToken)
            {
                // Migrate: Save() writes the DPAPI-protected form (or no token if saving is switched off), removing the plaintext.
                try { s.Save(); } catch { }
            }
            return s;
        }

        public void Save()
        {
            string dir = Path.GetDirectoryName(SettingsPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# HF Queue Manager Settings");
            sb.AppendLine("TargetRoot=" + TargetRoot);
            sb.AppendLine("MaxParallel=" + MaxParallel);
            sb.AppendLine("ConnsPerRepo=" + ConnsPerRepo);
            sb.AppendLine("MaxRetries=" + MaxRetries);
            sb.AppendLine("RetryDelaySeconds=" + RetryDelaySeconds);
            sb.AppendLine("ShareWaitAttempts=" + ShareWaitAttempts);
            sb.AppendLine("StatusRefreshSeconds=" + StatusRefreshSeconds);
            sb.AppendLine("AutoRefreshStatus=" + AutoRefreshStatus);
            sb.AppendLine("VerifyHashes=" + VerifyHashes);
            sb.AppendLine("LogRedirects=" + LogRedirects);
            sb.AppendLine("FavoriteOrgs=" + (FavoriteOrgs ?? ""));
            sb.AppendLine("ConsoleWordWrap=" + ConsoleWordWrap);
            sb.AppendLine("DashCollapsed=" + (DashCollapsed ?? ""));
            sb.AppendLine("SaveTokenLocally=" + SaveTokenLocally);
            string protectedToken = "";
            if (SaveTokenLocally && !string.IsNullOrEmpty(ApiToken))
            {
                protectedToken = ProtectToken(ApiToken);
            }
            else if (SaveTokenLocally && TokenDecryptFailed)
            {
                // Keep an undecryptable saved token as-is rather than silently erasing it (it may belong to another Windows user).
                protectedToken = PreservedProtectedToken();
            }
            sb.AppendLine("ApiTokenProtected=" + protectedToken);
            File.WriteAllText(SettingsPath, sb.ToString(), Encoding.UTF8);
        }

        private static string PreservedProtectedToken()
        {
            try
            {
                foreach (string raw in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("ApiTokenProtected=")) return line.Substring("ApiTokenProtected=".Length).Trim();
                }
            }
            catch { }
            return "";
        }

        private static string GetEnvVarAnyScope(string name)
        {
            string t = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            t = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            t = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            return string.IsNullOrWhiteSpace(t) ? "" : t.Trim();
        }

        // Resolving the token reads environment variables in three scopes and a file, and it is called often (every request and
        // every settings refresh), so the result is cached for a few seconds. Changing the Settings field takes effect at once.
        private string tokCache = null;
        private string tokCacheKey = null;
        private DateTime tokCacheUtc = DateTime.MinValue;
        private readonly object tokLock = new object();
        public string GetEffectiveToken()
        {
            string key = ApiToken ?? "";
            lock (tokLock)
            {
                if (tokCache != null && tokCacheKey == key && (DateTime.UtcNow - tokCacheUtc).TotalSeconds < 5) return tokCache;
                string resolved = ResolveEffectiveToken();
                tokCache = resolved;
                tokCacheKey = key;
                tokCacheUtc = DateTime.UtcNow;
                return resolved;
            }
        }
        private string ResolveEffectiveToken()
        {
            if (!string.IsNullOrWhiteSpace(ApiToken)) return ApiToken.Trim();
            string t = GetEnvVarAnyScope("HF_TOKEN");
            if (!string.IsNullOrEmpty(t)) return t;
            t = GetEnvVarAnyScope("HUGGING_FACE_HUB_TOKEN");
            if (!string.IsNullOrEmpty(t)) return t;
            t = GetEnvVarAnyScope("HUGGINGFACE_API_TOKEN");
            if (!string.IsNullOrEmpty(t)) return t;
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    string cacheTokenPath = Path.Combine(profile, ".cache", "huggingface", "token");
                    if (File.Exists(cacheTokenPath))
                    {
                        string fileTok = File.ReadAllText(cacheTokenPath, Encoding.UTF8).Trim();
                        if (!string.IsNullOrEmpty(fileTok)) return fileTok;
                    }
                }
            }
            catch { }
            return "";
        }
    }

    public class RepoWorkItem
    {
        public string Repo;
        public string DestDir;
        public string OrgFolder;
    }

    public class ActiveDownloadProgress
    {
        public string Repo;
        public string CurrentFile;
        public int Percent;
        public string SpeedAndSize;
    }

    public class ActiveRowWidgets
    {
        public Panel Container;
        public Label TitleLabel;
        public ProgressBar Bar;
    }

    public class FolderStat
    {
        public string OrgFolder;
        public int DoneCount;
        public int TotalCount;
        public int ActiveFiles;
        public double DiskSizeGB;
    }

    public class RepoStatusEntry
    {
        public string Repo;
        public string OrgFolder;
        public string Status;
        public string DestDir;
    }

    // ---- Console log: local first, mirrored to the share, checksummed both ways -----------------------------------------
    // CRC32 (IEEE 802.3). It is a transfer check that tells whether two copies of a log are byte-identical; it is not security.
    internal static class Crc32
    {
        private static readonly uint[] table = BuildTable();
        private static uint[] BuildTable()
        {
            uint[] t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                t[i] = c;
            }
            return t;
        }
        // Chainable: pass the previous result (0 for the first block) to continue a running checksum.
        public static uint Update(uint crc, byte[] buf, int offset, int count)
        {
            uint c = ~crc;
            int end = offset + count;
            for (int i = offset; i < end; i++) c = table[(c ^ buf[i]) & 0xFF] ^ (c >> 8);
            return ~c;
        }
    }

    // Console log service.
    //  * A local writer thread appends every console line to a segment file under %APPDATA%\HFQueueManager\logs. Nothing that
    //    calls Enqueue ever waits on disk or on the network.
    //  * A separate sync thread mirrors the segments to <TargetRoot>\_hfqm_logs\<PC name>. At start it first compares both sides
    //    (restoring files that only the share has), then pushes new bytes every few seconds. Every copy is verified: the length is
    //    checked, the copied range is read back and its CRC32 compared, and a start-up or user-requested verify compares the
    //    CRC32 of both whole files. A difference is never overwritten: the share copy is kept as <name>.conflict-<time>.
    //  * Segments are immutable names (console_debug_<start time>_<NN>.log), so there is no renaming and no rotation race.
    internal sealed class ConsoleLogService
    {
        public const long SegmentMaxBytes = 10L * 1024L * 1024L;
        public const string RemoteDirName = "_hfqm_logs";
        private const string SegPrefix = "console_debug_";
        private const string SegSuffix = ".log";
        private const int KeepSegments = 20;
        private const int HardCapLocal = 100;
        private const int PullRecent = 5;
        private const int StartupDeepCount = 3;
        private const int MaxQueuedLines = 100000;
        private const int MirrorIntervalMs = 10000;

        private enum SyncResult { InSync, InSyncLength, Pushed, Pulled, Repaired, Failed, Skipped }

        private sealed class SegState
        {
            public long Len;
            public uint Crc;
        }

        private readonly string localDir;
        private readonly Func<string> remoteRootProvider;
        private readonly Action<string> report;
        private readonly string hostName;

        private readonly object startLock = new object();
        private volatile bool started;
        private volatile bool stopping;
        private volatile bool localDone;
        private volatile bool verifyRequested;

        private readonly object queueLock = new object();
        private readonly Queue<string> queue = new Queue<string>();
        private int droppedLines;
        private readonly AutoResetEvent localSignal = new AutoResetEvent(false);
        private readonly AutoResetEvent mirrorSignal = new AutoResetEvent(false);

        private readonly object activeLock = new object();
        private string activeName = "";
        private long activeLen;
        private string sessionStamp = "";
        private int segIndex = 1;

        private Thread localThread;
        private Thread mirrorThread;
        private volatile int localErrors;

        // Owned by the sync thread.
        private readonly Dictionary<string, SegState> synced = new Dictionary<string, SegState>(StringComparer.OrdinalIgnoreCase);
        // Segments whose share copy retention already deleted but whose local copy could not be deleted yet (locked by another program).
        // They are never copied back to the share; the local delete is retried every cycle.
        private readonly HashSet<string> retired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private long pushedFilesTotal;
        private string lastRemoteRoot = "";
        private bool stateDirty;
        private bool startupDone;
        private string lastReportKey = "";

        private readonly object statusLock = new object();
        private string statusText = "Log sync: starting";

        public ConsoleLogService(string localDirectory, Func<string> remoteRootProvider, Action<string> report)
        {
            this.localDir = localDirectory;
            this.remoteRootProvider = remoteRootProvider;
            this.report = report;
            this.hostName = CleanName(Environment.MachineName);
        }

        public string StatusText { get { lock (statusLock) { return statusText; } } }
        public string CurrentLocalPath
        {
            get
            {
                lock (activeLock) { return string.IsNullOrEmpty(activeName) ? "" : Path.Combine(localDir, activeName); }
            }
        }
        public string LocalDirectory { get { return localDir; } }
        public string RemoteFolderName { get { return RemoteDirName + "\\" + hostName; } }

        private static string CleanName(string s)
        {
            StringBuilder sb = new StringBuilder();
            string src = s ?? "";
            foreach (char c in src)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else sb.Append('_');
            }
            return sb.Length == 0 ? "host" : sb.ToString();
        }

        private static string Short(string s)
        {
            string t = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return t.Length > 70 ? t.Substring(0, 70) + "..." : t;
        }

        public static string FormatBytes(long b)
        {
            if (b < 1024L) return b + " B";
            if (b < 1024L * 1024L) return (b / 1024.0).ToString("0.#") + " KB";
            return (b / (1024.0 * 1024.0)).ToString("0.#") + " MB";
        }

        public void Start()
        {
            lock (startLock)
            {
                if (started) return;
                try { Directory.CreateDirectory(localDir); } catch { }
                sessionStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                segIndex = 1;
                ChooseSegmentName();
                localThread = new Thread(LocalWriterLoop);
                localThread.IsBackground = true;
                localThread.Name = "ConsoleLogWriter";
                localThread.Start();
                mirrorThread = new Thread(MirrorLoop);
                mirrorThread.IsBackground = true;
                mirrorThread.Name = "ConsoleLogSync";
                mirrorThread.Start();
                started = true;
            }
        }

        // Never blocks: the line goes into a queue that the writer thread drains.
        public void Enqueue(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (!started) Start();
            lock (queueLock)
            {
                if (queue.Count >= MaxQueuedLines) { droppedLines++; return; }
                queue.Enqueue(line);
            }
            localSignal.Set();
        }

        // Compare every segment on both sides by CRC32 and repair differences by copying (runs on the sync thread).
        public void RequestVerify()
        {
            verifyRequested = true;
            mirrorSignal.Set();
        }

        // Flushes the queue to the local file and gives the sync thread a last chance to push. Local data is safe even if this times out.
        public void Shutdown(int timeoutMs)
        {
            if (!started) return;
            stopping = true;
            localSignal.Set();
            mirrorSignal.Set();
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            JoinUntil(localThread, end);
            JoinUntil(mirrorThread, end);
        }

        private static void JoinUntil(Thread t, DateTime endUtc)
        {
            if (t == null) return;
            int ms = (int)Math.Max(0.0, (endUtc - DateTime.UtcNow).TotalMilliseconds);
            try { t.Join(ms); } catch { }
        }

        // ---- local writer ------------------------------------------------------------------------------------------
        private void ChooseSegmentName()
        {
            string name = "";
            for (int guard = 0; guard < 120; guard++)
            {
                name = SegPrefix + sessionStamp + "_" + segIndex.ToString("00") + SegSuffix;
                if (!File.Exists(Path.Combine(localDir, name))) break;
                segIndex++;
            }
            lock (activeLock) { activeName = name; activeLen = 0; }
        }

        private void LocalWriterLoop()
        {
            StringBuilder sb = new StringBuilder();
            UTF8Encoding enc = new UTF8Encoding(false);
            byte[] pendingData = null;
            string pendingSegment = null;
            long pendingOffset = -1;
            int stopRetries = 0;
            while (true)
            {
                localSignal.WaitOne(500);
                if (pendingData == null)
                {
                    sb.Length = 0;
                    int dropped = 0;
                    lock (queueLock)
                    {
                        while (queue.Count > 0) sb.Append(queue.Dequeue()).Append("\r\n");
                        dropped = droppedLines;
                        droppedLines = 0;
                    }
                    if (dropped > 0) sb.Append("[LOGSYNC] dropped ").Append(dropped).Append(" console line(s): the log queue was full\r\n");
                    if (sb.Length > 0)
                    {
                        pendingData = enc.GetBytes(sb.ToString());
                        pendingSegment = null;
                        pendingOffset = -1;
                    }
                }
                if (pendingData != null)
                {
                    if (WriteLocal(pendingData, ref pendingSegment, ref pendingOffset))
                    {
                        pendingData = null;
                        pendingSegment = null;
                        pendingOffset = -1;
                        stopRetries = 0;
                    }
                    else if (stopping)
                    {
                        stopRetries++;
                    }
                }
                if (stopping)
                {
                    bool more;
                    lock (queueLock) { more = queue.Count > 0; }
                    if ((!more && pendingData == null) || stopRetries >= 3) break;
                }
            }
            localDone = true;
            mirrorSignal.Set();
        }

        private bool WriteLocal(byte[] data, ref string batchSegment, ref long batchOffset)
        {
            string currentName;
            lock (activeLock) { currentName = activeName; }
            if (batchSegment == null)
            {
                batchSegment = currentName;
                batchOffset = -1;
            }
            string targetPath = Path.Combine(localDir, batchSegment);
            try
            {
                long len;
                using (FileStream fs = new FileStream(targetPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
                {
                    if (batchOffset < 0) batchOffset = fs.Length;
                    long written = fs.Length - batchOffset;
                    if (written < 0)
                    {
                        // File was externally truncated or recreated; restart batch from current end.
                        fs.Seek(0, SeekOrigin.End);
                        batchOffset = fs.Length;
                        fs.Write(data, 0, data.Length);
                        fs.Flush();
                    }
                    else if (written < data.Length)
                    {
                        // Normal first write (written == 0) or tail-only retry after a partial write.
                        fs.Seek(0, SeekOrigin.End);
                        fs.Write(data, (int)written, data.Length - (int)written);
                        fs.Flush();
                    }
                    // If written >= data.Length, the full batch already landed on disk before a prior error.
                    len = fs.Length;
                }
                bool isCurrent;
                lock (activeLock)
                {
                    isCurrent = (batchSegment == activeName);
                    if (isCurrent) activeLen = len;
                }
                if (isCurrent && len >= SegmentMaxBytes && segIndex < 99)
                {
                    segIndex++;
                    ChooseSegmentName();
                    mirrorSignal.Set();
                }
                return true;
            }
            catch
            {
                localErrors++;
                try { Directory.CreateDirectory(localDir); } catch { }
                return false;
            }
        }

        // ---- sync thread -------------------------------------------------------------------------------------------
        private string StatePath { get { return Path.Combine(localDir, "logsync.state"); } }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                foreach (string raw in File.ReadAllLines(StatePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                    string[] p = line.Split('|');
                    if (p.Length == 2 && p[0] == "root") { lastRemoteRoot = p[1]; continue; }
                    if (p.Length != 3) continue;
                    long len;
                    uint crc;
                    if (!long.TryParse(p[1], out len) || len < 0) continue;
                    if (!uint.TryParse(p[2], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out crc)) continue;
                    SegState st = new SegState();
                    st.Len = len;
                    st.Crc = crc;
                    synced[p[0]] = st;
                }
            }
            catch { }
        }

        private void SaveState()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# HF Queue Manager log sync state: segment|synced bytes|CRC32 of those bytes");
                sb.AppendLine("root|" + lastRemoteRoot);
                foreach (KeyValuePair<string, SegState> kv in synced)
                {
                    sb.AppendLine(kv.Key + "|" + kv.Value.Len + "|" + kv.Value.Crc.ToString("x8", System.Globalization.CultureInfo.InvariantCulture));
                }
                File.WriteAllText(StatePath, sb.ToString(), Encoding.UTF8);
                stateDirty = false;
            }
            catch { }
        }

        private void SetStatus(string text)
        {
            lock (statusLock) { statusText = text; }
        }

        // key != null: a repeat of the same key is dropped, so state changes are reported once, not every cycle.
        private void Report(string key, string message)
        {
            if (key != null)
            {
                if (string.Equals(key, lastReportKey, StringComparison.Ordinal)) return;
                lastReportKey = key;
            }
            try { if (report != null) report(message); } catch { }
        }

        private void MirrorLoop()
        {
            // Let the form load its settings (the share path) before the first look at the share.
            for (int i = 0; i < 15 && !stopping; i++) Thread.Sleep(100);
            LoadState();
            int mode = 0;   // 0 = quick, 1 = start-up check (first time the share is reachable), 2 = full verify asked for by the user
            while (true)
            {
                bool finalCycle = stopping && localDone;
                if (verifyRequested) { verifyRequested = false; mode = 2; }
                int runMode = mode;
                if (runMode == 0 && !startupDone && !finalCycle) runMode = 1;
                try { MirrorCycle(runMode); }
                catch (Exception ex)
                {
                    SetStatus("Log sync: error - " + Short(ex.Message));
                    Report("err:" + Short(ex.Message), "sync error: " + Short(ex.Message) + " (will retry)");
                }
                mode = 0;
                if (finalCycle) break;
                mirrorSignal.WaitOne(MirrorIntervalMs);
            }
        }

        private static List<string> ListSegments(string dir)
        {
            List<string> res = new List<string>();
            if (!Directory.Exists(dir)) return res;
            foreach (string f in Directory.GetFiles(dir, SegPrefix + "*"))
            {
                string n = Path.GetFileName(f);
                if (n.StartsWith(SegPrefix, StringComparison.OrdinalIgnoreCase) && n.EndsWith(SegSuffix, StringComparison.OrdinalIgnoreCase)) res.Add(n);
            }
            return res;
        }

        private void MirrorCycle(int mode)
        {
            string root = null;
            try { root = remoteRootProvider != null ? remoteRootProvider() : null; } catch { }
            string actName;
            long actLen;
            lock (activeLock) { actName = activeName; actLen = activeLen; }

            string remoteDir = null;
            if (!string.IsNullOrWhiteSpace(root))
            {
                try
                {
                    if (Directory.Exists(root)) remoteDir = Path.Combine(Path.Combine(root, RemoteDirName), hostName);
                }
                catch { remoteDir = null; }
            }
            if (remoteDir == null)
            {
                SetStatus("Log sync: share unreachable (" + FormatBytes(PendingBytes(actName, actLen)) + " waiting)");
                Report("down", "the share is not reachable. Logging continues on this PC and will sync when the share is back.");
                PruneLocalHardCap(actName);
                return;
            }
            if (!string.Equals(root, lastRemoteRoot, StringComparison.OrdinalIgnoreCase))
            {
                // A different share than last time: nothing recorded about the old one applies.
                synced.Clear();
                lastRemoteRoot = root;
                stateDirty = true;
                if (mode == 0) mode = 1;
            }
            if (!Directory.Exists(remoteDir)) Directory.CreateDirectory(remoteDir);

            List<string> localNames = ListSegments(localDir);
            List<string> remoteNames = ListSegments(remoteDir);
                HashSet<string> union = new HashSet<string>(localNames, StringComparer.OrdinalIgnoreCase);
            union.UnionWith(remoteNames);
            List<string> names = new List<string>(union);
            names.Sort(StringComparer.Ordinal);

            int inSync = 0, inSyncLen = 0, pushedFiles = 0, pulledFiles = 0, repaired = 0, failed = 0, skipped = 0;
            long pushedBytes = 0, pulledBytes = 0;
            string firstError = null;

            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                int fromNewest = names.Count - 1 - i;
                bool isActive = string.Equals(name, actName, StringComparison.OrdinalIgnoreCase);
                bool deep = mode == 2 || (mode == 1 && fromNewest < StartupDeepCount);
                bool allowPull = fromNewest < PullRecent;
                if (!isActive && retired.Contains(name))
                {
                    string retiredPath = Path.Combine(localDir, name);
                    try { if (File.Exists(retiredPath)) File.Delete(retiredPath); } catch { }
                    if (!File.Exists(retiredPath)) retired.Remove(name);
                    if (synced.Remove(name)) stateDirty = true;
                    continue;
                }
                long moved;
                string info;
                SyncResult r;
                try
                {
                    r = SyncSegment(name, Path.Combine(localDir, name), Path.Combine(remoteDir, name), isActive ? actLen : -1L, deep, allowPull, out moved, out info);
                }
                catch (Exception ex)
                {
                    r = SyncResult.Failed;
                    moved = 0;
                    info = ex.Message;
                    synced.Remove(name);
                    stateDirty = true;
                }
                switch (r)
                {
                    case SyncResult.InSync:
                        inSync++;
                        break;
                    case SyncResult.InSyncLength:
                        inSync++;
                        inSyncLen++;
                        break;
                    case SyncResult.Pushed:
                        pushedFiles++;
                        pushedFilesTotal++;
                        pushedBytes += moved;
                        break;
                    case SyncResult.Pulled:
                        pulledFiles++;
                        pulledBytes += moved;
                        break;
                    case SyncResult.Repaired:
                        repaired++;
                        pushedBytes += moved;
                        Report(null, "WARNING: " + name + " differed between this PC and the share. The share copy was kept as " + info + " and the file was copied again from this PC.");
                        break;
                    case SyncResult.Skipped:
                        skipped++;
                        break;
                    default:
                        failed++;
                        if (firstError == null) firstError = name + ": " + info;
                        break;
                }
            }
            startupDone = true;
            if (failed == 0) Prune(names, actName, remoteDir);
            if (stateDirty) SaveState();

            if (pulledFiles > 0)
            {
                Report(null, "restored " + pulledFiles + " log file(s) (" + FormatBytes(pulledBytes) + ") from the share to this PC.");
            }
            string extra = localErrors > 0 ? " | local write errors: " + localErrors : "";
            if (failed > 0)
            {
                SetStatus("Log sync: retrying - " + Short(firstError) + extra);
                Report("fail:" + Short(firstError), "sync problem, will retry: " + Short(firstError));
            }
            else
            {
                string st = "Log sync: in sync " + DateTime.Now.ToString("HH:mm:ss") + " (" + names.Count + (names.Count == 1 ? " file" : " files") + (inSyncLen > 0 ? ", length-checked" : ", CRC32") + ")";
                if (skipped > 0) st += ", " + skipped + " older on share";
                SetStatus(st + extra);
                string prev = lastReportKey;
                Report("ok", prev == "down" ? "the share is reachable again and the logs are in sync." : "in sync with the share (" + names.Count + " file(s), " + (inSyncLen > 0 ? "length-checked" : "CRC32 verified") + ").");
            }
            if (mode == 2)
            {
                Report(null, "verify finished: " + names.Count + " file(s) compared by CRC32 on both sides; " + inSync + " identical, " + (pushedFiles + pulledFiles) + " repaired by copying, " + repaired + " conflicting (share copy kept), " + failed + " failed" + (skipped > 0 ? ", " + skipped + " older share-only file(s) not downloaded" : "") + ".");
            }
        }

        // Returns the segment's state after reconciling both sides. Never overwrites a differing copy: it is moved aside first.
        private SyncResult SyncSegment(string name, string lp, string rp, long localLimit, bool deep, bool allowPull, out long moved, out string info)
        {
            moved = 0;
            info = null;
            long ll = FileLength(lp);
            if (localLimit >= 0 && ll > localLimit) ll = localLimit;
            long rl = FileLength(rp);
            SegState st;
            synced.TryGetValue(name, out st);

            // Quick checks that read no bytes: both sides are exactly as last verified, or only this PC has grown since.
            if (!deep && st != null)
            {
                if (ll == st.Len && rl == st.Len) return SyncResult.InSyncLength;
                if (ll > st.Len && rl == st.Len) return Transfer(name, lp, rp, st.Len, ll, st.Crc, true, out moved, out info);
            }
            if (ll < 0 && !allowPull) return SyncResult.Skipped;
            if (localLimit >= 0 && rl > ll)
            {
                // The share has more than this session has written. Never write into the file the log writer is appending to:
                // keep the share copy aside and copy this PC's file again.
                return MoveAsideAndRepush(name, lp, rp, ll, out moved, out info);
            }
            if (ll <= 0 && rl <= 0)
            {
                synced.Remove(name);
                return SyncResult.InSync;
            }
            if (rl <= 0) return Transfer(name, lp, rp, 0, ll, 0, true, out moved, out info);
            if (ll <= 0) return Transfer(name, rp, lp, 0, rl, 0, false, out moved, out info);

            // Both sides have data: the shorter one must be a byte-for-byte prefix of the longer one.
            long common = Math.Min(ll, rl);
            uint lc = FileCrcRange(lp, 0, common);
            uint rc = FileCrcRange(rp, 0, common);
            if (lc != rc) return MoveAsideAndRepush(name, lp, rp, ll, out moved, out info);
            if (ll == rl)
            {
                SegState ok = new SegState();
                ok.Len = ll;
                ok.Crc = lc;
                synced[name] = ok;
                stateDirty = true;
                return SyncResult.InSync;
            }
            if (ll > rl) return Transfer(name, lp, rp, rl, ll, rc, true, out moved, out info);
            return Transfer(name, rp, lp, ll, rl, lc, false, out moved, out info);
        }

        // The two copies disagree: keep the share copy as <name>.conflict-<time> and copy this PC's file again. Nothing is overwritten.
        private SyncResult MoveAsideAndRepush(string name, string lp, string rp, long ll, out long moved, out string info)
        {
            moved = 0;
            string aside = rp + ".conflict-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(rp, aside);
            synced.Remove(name);
            stateDirty = true;
            if (ll <= 0)
            {
                info = Path.GetFileName(aside);
                return SyncResult.Repaired;
            }
            SyncResult tr = Transfer(name, lp, rp, 0, ll, 0, true, out moved, out info);
            if (tr == SyncResult.Pushed)
            {
                info = Path.GetFileName(aside);
                return SyncResult.Repaired;
            }
            return tr;
        }

        private SyncResult Transfer(string name, string src, string dst, long startOff, long endOff, uint baseCrc, bool push, out long moved, out string info)
        {
            moved = 0;
            info = null;
            uint newCrc;
            string error;
            if (!CopyTail(src, dst, startOff, endOff, baseCrc, out newCrc, out error))
            {
                synced.Remove(name);
                stateDirty = true;
                info = error;
                return SyncResult.Failed;
            }
            SegState st = new SegState();
            st.Len = endOff;
            st.Crc = newCrc;
            synced[name] = st;
            stateDirty = true;
            moved = endOff - startOff;
            return push ? SyncResult.Pushed : SyncResult.Pulled;
        }

        // Appends src[from..to) to dst, which must be exactly 'from' bytes long. Then checks the length and reads the copied
        // range back to compare its CRC32. newCrc is the running CRC32 of dst[0..to).
        private static bool CopyTail(string src, string dst, long startOff, long endOff, uint baseCrc, out uint newCrc, out string error)
        {
            newCrc = baseCrc;
            error = null;
            try
            {
                string dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir)) Directory.CreateDirectory(dstDir);
                long dl = FileLength(dst);
                if (dl != startOff && !(dl < 0 && startOff == 0))
                {
                    error = "destination is " + dl + " bytes, expected " + startOff;
                    return false;
                }
                byte[] buf = new byte[65536];
                uint chunkCrc = 0;
                using (FileStream rs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (FileStream ws = new FileStream(dst, FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    if (ws.Length != startOff)
                    {
                        error = "destination changed while opening (" + ws.Length + " bytes, expected " + startOff + ")";
                        return false;
                    }
                    if (startOff > 0) rs.Seek(startOff, SeekOrigin.Begin);
                    long left = endOff - startOff;
                    while (left > 0)
                    {
                        int want = (int)Math.Min((long)buf.Length, left);
                        int got = rs.Read(buf, 0, want);
                        if (got <= 0)
                        {
                            error = "source ended early";
                            return false;
                        }
                        ws.Write(buf, 0, got);
                        chunkCrc = Crc32.Update(chunkCrc, buf, 0, got);
                        newCrc = Crc32.Update(newCrc, buf, 0, got);
                        left -= got;
                    }
                    ws.Flush();
                }
                long after = FileLength(dst);
                if (after != endOff)
                {
                    error = "length after copy is " + after + ", expected " + endOff;
                    return false;
                }
                if (FileCrcRange(dst, startOff, endOff) != chunkCrc)
                {
                    error = "checksum mismatch after copy";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // -1 only when the file definitely does not exist. Any other failure throws, so a flaky share can never look "empty".
        private static long FileLength(string path)
        {
            try { return new FileInfo(path).Length; }
            catch (FileNotFoundException) { return -1L; }
            catch (DirectoryNotFoundException) { return -1L; }
        }

        private static uint FileCrcRange(string path, long startOff, long endOff)
        {
            uint crc = 0;
            if (endOff <= startOff) return crc;
            byte[] buf = new byte[65536];
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (startOff > 0) fs.Seek(startOff, SeekOrigin.Begin);
                long left = endOff - startOff;
                while (left > 0)
                {
                    int want = (int)Math.Min((long)buf.Length, left);
                    int got = fs.Read(buf, 0, want);
                    if (got <= 0) throw new IOException("file is shorter than expected: " + Path.GetFileName(path));
                    crc = Crc32.Update(crc, buf, 0, got);
                    left -= got;
                }
            }
            return crc;
        }

        // Retention. Keeps the newest KeepSegments segments that exist on BOTH sides and removes older ones, but only a segment
        // whose two copies are proven identical right now (same length and same CRC32, read immediately before deleting).
        // Any error, missing copy or mismatch means nothing is deleted. Safety: never delete what is not proven identical.
        // Liveness: segments that were verified in an earlier cycle (the quick path reads no bytes) still age out.
        // Only the oldest 'excess' segments are candidates. If one of them cannot be proven identical it stays, and no newer
        // segment is deleted in its place.
        private void Prune(List<string> names, string actName, string remoteDir)
        {
            if (names.Count <= KeepSegments) return;
            List<string> paired = new List<string>();
            try
            {
                // Fresh listings: a segment pushed earlier in this cycle must count, and one-sided segments must not.
                HashSet<string> remoteSet = new HashSet<string>(ListSegments(remoteDir), StringComparer.OrdinalIgnoreCase);
                foreach (string n in ListSegments(localDir))
                {
                    if (remoteSet.Contains(n)) paired.Add(n);
                }
            }
            catch { return; }
            paired.Sort(StringComparer.Ordinal);
            int excess = paired.Count - KeepSegments;
            int removed = 0, remoteKept = 0, localKept = 0;
            for (int i = 0; i < excess && i < paired.Count; i++)
            {
                string name = paired[i];
                if (string.Equals(name, actName, StringComparison.OrdinalIgnoreCase)) continue;
                string lp = Path.Combine(localDir, name);
                string rp = Path.Combine(remoteDir, name);
                try
                {
                    long ll = FileLength(lp);
                    long rl = FileLength(rp);
                    if (ll < 0 || rl < 0 || ll != rl) continue;
                    if (ll > 0)
                    {
                        uint lc = FileCrcRange(lp, 0, ll);
                        uint rc = FileCrcRange(rp, 0, rl);
                        if (lc != rc)
                        {
                            // Same length, different bytes: keep both. Forget the recorded state so the next cycle compares and repairs.
                            synced.Remove(name);
                            stateDirty = true;
                            continue;
                        }
                    }
                }
                catch { continue; }
                // Delete the share copy first. If that fails (permissions, a reader holding the file), keep the local copy too, so the
                // pair stays intact and is retried next cycle. Deleting local first would leave a share-only orphan that is never pruned.
                bool rDeleted = false, lDeleted = false;
                try { File.Delete(rp); rDeleted = true; } catch { }
                if (!rDeleted)
                {
                    remoteKept++;
                    continue;
                }
                try { File.Delete(lp); lDeleted = true; } catch { }
                synced.Remove(name);
                stateDirty = true;
                if (lDeleted) removed++;
                else { localKept++; retired.Add(name); }
            }
            if (removed > 0)
            {
                Report(null, "retention: removed " + removed + " old log segment(s) that were verified identical on both sides.");
            }
            if (remoteKept > 0)
            {
                Report(null, "retention: " + remoteKept + " old log segment(s) kept on both sides because the share copy could not be deleted; will retry.");
            }
            if (localKept > 0)
            {
                Report(null, "retention: " + localKept + " old log segment(s) were deleted on the share but the local copy is locked; it will not be copied back and the delete is retried each cycle.");
            }
        }

        // While the share is away, keep the local folder from growing without limit.
        private void PruneLocalHardCap(string actName)
        {
            try
            {
                List<string> local = ListSegments(localDir);
                local.Sort(StringComparer.Ordinal);
                int excess = local.Count - HardCapLocal;
                int dropped = 0;
                for (int i = 0; i < excess; i++)
                {
                    if (string.Equals(local[i], actName, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(Path.Combine(localDir, local[i])); dropped++; } catch { }
                    synced.Remove(local[i]);
                    stateDirty = true;
                }
                if (dropped > 0)
                {
                    Report("cap", "WARNING: offline hard cap (" + HardCapLocal + " segments) deleted " + dropped + " oldest local log segment(s) before share sync.");
                }
            }
            catch { }
        }

        private long PendingBytes(string actName, long actLen)
        {
            long total = 0;
            try
            {
                foreach (string n in ListSegments(localDir))
                {
                    long len = string.Equals(n, actName, StringComparison.OrdinalIgnoreCase) ? actLen : FileLength(Path.Combine(localDir, n));
                    SegState st;
                    long done = synced.TryGetValue(n, out st) ? st.Len : 0;
                    if (len > done) total += len - done;
                }
            }
            catch { }
            return total;
        }
    }

    public class MainForm : Form
    {
        private AppSettings settings;
        private readonly object fileLock = new object();
        private readonly object procLock = new object();
        private readonly object consoleLock = new object();
        private readonly object activeProgLock = new object();

        private readonly List<Process> activeProcesses = new List<Process>();
        private readonly Dictionary<string, string> runtimeRepoState = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ActiveDownloadProgress> activeDownloads = new Dictionary<string, ActiveDownloadProgress>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> consoleBuffer = new Queue<string>();
        private readonly List<string> consolePendingLines = new List<string>();
        private bool consoleNeedsFullRebuild = true;
        private const int WM_VSCROLL = 0x0115;
        private const int SB_BOTTOM = 7;

        private const int EM_SETCUEBANNER = 0x1501;
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, string lParam);
        private static void SetCueBanner(TextBox tb, string text)
        {
            if (tb == null || tb.IsDisposed || tb.Multiline) return;
            string cue = text ?? "";
            tb.HandleCreated += delegate { try { SendMessage(tb.Handle, EM_SETCUEBANNER, IntPtr.Zero, cue); } catch { } };
            if (tb.IsHandleCreated) { try { SendMessage(tb.Handle, EM_SETCUEBANNER, IntPtr.Zero, cue); } catch { } }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool GetDiskFreeSpaceExW(string lpDirectoryName, out ulong lpFreeBytesAvailable, out ulong lpTotalNumberOfBytes, out ulong lpTotalNumberOfFreeBytes);

        private static bool TryGetFreeBytes(string path, out ulong freeBytes)
        {
            freeBytes = 0;
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return false;
                string dir = path;
                if (!dir.EndsWith("\\")) dir = dir + "\\";
                ulong freeAvail, totalBytes, totalFree;
                if (GetDiskFreeSpaceExW(dir, out freeAvail, out totalBytes, out totalFree))
                {
                    freeBytes = freeAvail;
                    return true;
                }
            }
            catch { }
            return false;
        }
        private volatile ConsoleLogService consoleLog;
        private readonly object consoleLogInitLock = new object();
        private string lastLogSyncLabel = "";

        private CancellationTokenSource queueCts;
        private Semaphore queueSemaphore;
        private bool ownsQueueSemaphore = false;
        private bool isQueueRunning = false;
        private bool isRefreshingStatus = false;
        private bool closeAfterStop = false;
        private bool forceClose = false;
        private DateTime closeRequestedUtc = DateTime.MinValue;
        private System.Windows.Forms.Timer closeWatchTimer;
        private const int CloseWatchdogSeconds = 20;
        private class OrgScanState
        {
            public double SizeGB;
            public double BackupGB;
            public int ActiveFiles;
            public bool HasData;
            public DateTime LastSuccessUtc = DateTime.MinValue;
            public DateTime NextAttemptUtc = DateTime.MinValue;
            public int RetryCount;
            public bool Dirty;
            public long DirtyGen;
        }
        private readonly object scanCacheLock = new object();
        private readonly Dictionary<string, OrgScanState> orgScan = new Dictionary<string, OrgScanState>(StringComparer.OrdinalIgnoreCase);
        private DateTime lastScanStartUtc = DateTime.MinValue;
        private DateTime lastRootListUtc = DateTime.MinValue;
        private DateTime rootNextAttemptUtc = DateTime.MinValue;
        private int rootRetryCount = 0;
        private DateTime lastScanCompletedLocal = DateTime.MinValue;
        private bool isScanningFolders = false;
        private const int FolderScanTtlActiveSeconds = 180;
        private const int FolderScanTtlIdleSeconds = 900;
        private const int FolderScanMinIntervalSeconds = 60;
        private const int FolderScanMaxBackoffSeconds = 900;
        // Exponential backoff: 120s, 240s, 480s, then capped at 900s.
        private static int ScanBackoffSeconds(int retryCount)
        {
            int shift = Math.Min(Math.Max(retryCount, 1), 10);
            long secs = (long)FolderScanMinIntervalSeconds * (1L << shift);
            return (int)Math.Min(secs, (long)FolderScanMaxBackoffSeconds);
        }
        private OrgScanState GetOrgScanStateLocked(string key)
        {
            OrgScanState st;
            if (!orgScan.TryGetValue(key, out st))
            {
                st = new OrgScanState();
                orgScan[key] = st;
            }
            return st;
        }
        // Marks every known org as due again and clears backoff. Cached numbers stay visible until the rescan replaces them.
        private void InvalidateFolderScanCache()
        {
            lock (scanCacheLock)
            {
                foreach (KeyValuePair<string, OrgScanState> kv in orgScan)
                {
                    kv.Value.LastSuccessUtc = DateTime.MinValue;
                    kv.Value.NextAttemptUtc = DateTime.MinValue;
                    kv.Value.RetryCount = 0;
                }
                lastRootListUtc = DateTime.MinValue;
                rootNextAttemptUtc = DateTime.MinValue;
                rootRetryCount = 0;
            }
        }
        private void MarkOrgScanDirty(string orgOrRepo)
        {
            if (string.IsNullOrEmpty(orgOrRepo)) return;
            string orgKey = orgOrRepo.Split('/')[0].ToLowerInvariant();
            lock (scanCacheLock)
            {
                OrgScanState st = GetOrgScanStateLocked(orgKey);
                st.Dirty = true;
                st.DirtyGen++;
            }
        }
        // Per-org scheduling: an org is rescanned when forced, dirty, or older than the TTL, and never before its own
        // NextAttemptUtc. Success pushes NextAttemptUtc out by the 60s minimum; failure applies exponential backoff and keeps
        // the org dirty so it retries, while healthy orgs keep their cached numbers and are not rescanned because of it.
        private void TriggerFolderScan(bool force)
        {
            DateTime nowUtc = DateTime.UtcNow;
            int ttlSec = isQueueRunning ? FolderScanTtlActiveSeconds : FolderScanTtlIdleSeconds;
            List<string> targets = new List<string>();
            lock (scanCacheLock)
            {
                if (isScanningFolders) return;
                if (!force)
                {
                    if ((nowUtc - lastScanStartUtc).TotalSeconds < FolderScanMinIntervalSeconds) return;
                    if (nowUtc < rootNextAttemptUtc) return;
                }
                bool rootListDue = force || (nowUtc - lastRootListUtc).TotalSeconds >= ttlSec;
                foreach (KeyValuePair<string, OrgScanState> kv in orgScan)
                {
                    OrgScanState st = kv.Value;
                    bool due = force || st.Dirty || (nowUtc - st.LastSuccessUtc).TotalSeconds >= ttlSec;
                    if (!due) continue;
                    if (!force && nowUtc < st.NextAttemptUtc) continue;
                    targets.Add(kv.Key);
                }
                if (!rootListDue && targets.Count == 0) return;
                lastScanStartUtc = nowUtc;
                isScanningFolders = true;
            }
            string root = settings.TargetRoot;
            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, string> orgDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    bool rootOk = false;
                    try
                    {
                        if (Directory.Exists(root))
                        {
                            foreach (string d in Directory.GetDirectories(root))
                            {
                                string name = Path.GetFileName(d);
if (IsReservedRootName(name)) continue;
                                if (!orgDirs.ContainsKey(name)) orgDirs[name] = d;
                            }
                            rootOk = true;
                        }
                    }
                    catch { rootOk = false; }
                    if (!rootOk)
                    {
                        lock (scanCacheLock)
                        {
                            rootRetryCount++;
                            rootNextAttemptUtc = DateTime.UtcNow.AddSeconds(ScanBackoffSeconds(rootRetryCount));
                        }
                        return;
                    }
                    lock (scanCacheLock)
                    {
                        rootRetryCount = 0;
                        rootNextAttemptUtc = DateTime.MinValue;
                        lastRootListUtc = DateTime.UtcNow;
                        foreach (string dirName in orgDirs.Keys)
                        {
                            string lowerName = dirName.ToLowerInvariant();
                            bool isNewOrg = !orgScan.ContainsKey(lowerName);
                            GetOrgScanStateLocked(lowerName);
                            if (isNewOrg && !targets.Contains(lowerName)) targets.Add(lowerName);
                        }
                    }
                    foreach (string key in targets)
                    {
                        long genAtStart = 0;
                        lock (scanCacheLock) { genAtStart = GetOrgScanStateLocked(key).DirtyGen; }
                        string matchedPath;
                        bool dirExists = orgDirs.TryGetValue(key, out matchedPath);
                        long bytes = 0;
                        long backupBytes = 0;
                        int activeFiles = 0;
                        bool orgError = false;
                        if (dirExists)
                        {
                            try
                            {
                                DirectoryInfo di = new DirectoryInfo(matchedPath);
                                foreach (FileInfo fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                                {
                                    try
                                    {
                                        if (fi.Name.IndexOf(".corrupt-", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            backupBytes += fi.Length;
                                            continue;
                                        }
                                        bytes += fi.Length;
                                        if (fi.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                                        {
                                            activeFiles++;
                                        }
                                    }
                                    catch { orgError = true; }
                                }
                            }
                            catch { orgError = true; }
                        }
                        else
                        {
                            // Folder not listed. If we previously saw non-empty numbers for this org, treat it as a failure
                            // (keep the cached numbers, back off) instead of overwriting them with zero. An org that never
                            // had data (folder not created yet, or empty) is a legitimate zero.
                            bool vanished = false;
                            lock (scanCacheLock)
                            {
                                OrgScanState prev = GetOrgScanStateLocked(key);
                                vanished = prev.HasData && (prev.SizeGB > 0 || prev.BackupGB > 0 || prev.ActiveFiles > 0);
                            }
                            if (vanished)
                            {
                                orgError = true;
                                AppendConsoleLine("SYSTEM", "[SCAN] Org folder '" + key + "' is no longer visible under the target root; keeping last known numbers and retrying with backoff.");
                            }
                        }
                        lock (scanCacheLock)
                        {
                            OrgScanState st = GetOrgScanStateLocked(key);
                            DateTime doneUtc = DateTime.UtcNow;
                            if (!orgError)
                            {
                                st.SizeGB = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 2);
                                st.BackupGB = backupBytes / (1024.0 * 1024.0 * 1024.0);
                                st.ActiveFiles = activeFiles;
                                st.HasData = true;
                                st.LastSuccessUtc = doneUtc;
                                st.NextAttemptUtc = doneUtc.AddSeconds(FolderScanMinIntervalSeconds);
                                st.RetryCount = 0;
                                st.Dirty = (st.DirtyGen != genAtStart);
                                lastScanCompletedLocal = DateTime.Now;
                            }
                            else
                            {
                                st.RetryCount++;
                                st.NextAttemptUtc = doneUtc.AddSeconds(ScanBackoffSeconds(st.RetryCount));
                                st.Dirty = true;
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    lock (scanCacheLock) { isScanningFolders = false; }
                    SafeBeginInvoke(new Action(delegate { TriggerStatusRefresh(); }));
                }
            });
        }
        private int inAppActiveWorkers = 0;
        private string lockFilePath;
        private string curlPath = "";

        private static readonly string HfHost = "https://" + "huggingface" + ".co";
        private static readonly Regex PctRegex = new Regex(@"(\d+(?:\.\d+)?)\s*%", RegexOptions.Compiled);
        private static readonly Regex SpeedRegex = new Regex(@"([\d\.]+\s*[KMG]i?B/s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Colors (Modern Dark Slate)
        private readonly Color bgDark = Color.FromArgb(20, 24, 33);
        private readonly Color bgCard = Color.FromArgb(30, 36, 48);
        private readonly Color bgInput = Color.FromArgb(38, 46, 61);
        private readonly Color borderCol = Color.FromArgb(52, 62, 82);
        private readonly Color textPrimary = Color.FromArgb(236, 240, 248);
        private readonly Color textMuted = Color.FromArgb(154, 166, 188);
        private readonly Color accentBlue = Color.FromArgb(59, 130, 246);
        private readonly Color accentGreen = Color.FromArgb(34, 197, 94);
        private readonly Color accentAmber = Color.FromArgb(245, 158, 11);
        private readonly Color accentRed = Color.FromArgb(239, 68, 68);

        // Header Controls
        private Label lblTitle;
        private Label lblShareBadge;
        private Label lblQueueState;
        private ToolTip uiTips;
private Button btnStartQueue;
        private Button btnStopQueue;
        private Button btnRefreshNow;

        private TabControl tabs;

        // Dashboard Controls
        private Label lblKpiWorkers;
        private Label lblKpiProgress;
        private Label lblKpiDisk;
        private Label lblKpiActiveFiles;
        private ProgressBar progressOverall;
        private Label lblProgressCaption;
        private Panel pnlActiveDownloads;
        private DataGridView gridFolders;
        private TextBox txtRecentLog;

        // Browse & Search HF Tab Controls
        private TextBox txtHfQuery;
        private TextBox txtHfAuthor;
        private ComboBox cmbHfFilter;
        private ComboBox cmbHfSort;
        private Button btnHfSearch;
        private Label lblHfStatus;
        private DataGridView gridHfResults;
        private Panel favBar;
        private Panel favViewport;
        private FlowLayoutPanel favStrip;
        private Button btnFavManage;
        private Button btnFavLeft;
        private Button btnFavRight;
        private bool favUpdating = false;
        private readonly Dictionary<string, string> modelCardCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] DefaultFavoriteOrgs = new string[] {
            "Qwen", "deepseek-ai", "nvidia", "microsoft", "meta-llama",
            "google", "mistralai", "zai-org", "moonshotai", "tencent", "amazon", "allenai"
        };
        private Button btnHfInspect;
        private Button btnHfQueueSelected;

        // Queue Tab Controls
        private TextBox txtRepoFilter;
        private DataGridView gridRepos;
        private TextBox txtAddRepos;
        private Button btnAddRepos;
        private Button btnRemoveRepo;
private Button btnMoveTop;
private Button btnMoveUp;
private Button btnMoveDown;
private Button btnMoveBottom;
private Button btnApplyOrder;
private Button btnRewriteOrder;
private ContextMenuStrip rewriteOrderMenu;
private Button btnFetchSizes;
private Button btnCheckUpdates;
private CancellationTokenSource updateCheckCts;
private ContextMenuStrip repoMenu;
        private Button btnMarkCompleted;
        private Button btnMarkPending;
        private Button btnOpenRepoFolder;
        private Button btnReloadRepos;

        // Console Output Tab Controls
        private CheckBox chkConsoleAutoScroll;
        private Button btnClearConsole;
        private Button btnCopyConsole;
        private Button btnOpenConsoleLog;
        private Button btnVerifyLogSync;
        private Label lblConsoleInfo;
        private Button btnResetFailed;
        private Button btnVerifyPast;
        private Button btnCleanBackups;
        private SplitContainer dashSplitTop;
        private SplitContainer dashSplitBottom;
        private Label dashHdrActive;
        private Label dashHdrFolders;
        private Label dashHdrLog;
        private bool dashCollapseActive = false;
        private bool dashCollapseFolders = false;
        private bool dashCollapseLog = false;
        private bool dashApplying = false;
        private int dashTopSaved = -1;
        private int dashBotSaved = -1;
        private CheckBox chkConsoleWrap;
        private SplitContainer queueSplit;
        private TextBox txtConsoleOut;

        // Log Tab Controls
        private ComboBox cmbLogFilter;
private TextBox txtFullLog;
private Button btnRefreshLog;
private Button btnOpenLogFile;
private Button btnClearLogView;
// Settings Tab Controls
private TextBox txtTargetRoot;
private Button btnBrowseRoot;
private Button btnTestShare;
private NumericUpDown numMaxParallel;
private NumericUpDown numConnsPerRepo;
private NumericUpDown numMaxRetries;
private NumericUpDown numRetryDelay;
private NumericUpDown numShareWait;
private NumericUpDown numRefreshSec;
private CheckBox chkAutoRefresh;
private CheckBox chkVerifyHashes;
private CheckBox chkLogRedirects;
private TextBox txtToken;
private CheckBox chkShowToken;
private CheckBox chkSaveToken;
private Label lblToolStatus;
private Button btnSaveSettings;
private Button btnResetDefaults;
// Timers & Cache
private System.Windows.Forms.Timer refreshTimer;
private System.Windows.Forms.Timer liveUiTimer;
private List<string> cachedLogLines = new List<string>();
// Guards cachedLogLines. Workers add lines (WriteSafeLog) while the UI thread reads them (RenderRecentLog, RenderFullLog), and the status
// refresh replaces the list. It is held only for a copy or an add, never during file or share I/O, so it cannot stall the UI.
private readonly object logLinesLock = new object();
private string[] SnapshotLogLines()
{
    lock (logLinesLock) { return cachedLogLines.ToArray(); }
}
private List<RepoStatusEntry> cachedRepoEntries = new List<RepoStatusEntry>();
private volatile bool consoleDirty = false;
private volatile bool activeProgDirty = false;
private Font activeRowFont;
private Label lblActiveIdle;
private readonly Dictionary<string, ActiveRowWidgets> activeRowControls = new Dictionary<string, ActiveRowWidgets>(StringComparer.OrdinalIgnoreCase);
public MainForm()
{
settings = AppSettings.Load();
LoadRepoSizes();
LoadRepoParams();
lockFilePath = Path.Combine(Path.GetTempPath(), "hf_queue.lock");
ResolveTools();
InitializeUi();
ApplySettingsToControls();
UpdateToolDiagnostics();
WireEvents();
AttachButtonTooltips();
refreshTimer = new System.Windows.Forms.Timer();
refreshTimer.Interval = Math.Max(2000, settings.StatusRefreshSeconds * 1000);
refreshTimer.Tick += delegate
{
if (settings.AutoRefreshStatus && !isRefreshingStatus)
{
TriggerStatusRefresh();
}
};
refreshTimer.Start();
liveUiTimer = new System.Windows.Forms.Timer();
liveUiTimer.Interval = 500;
liveUiTimer.Tick += delegate
{
UpdateLogSyncLabel();
if (consoleDirty)
{
consoleDirty = false;
RenderConsoleOutput();
}
if (activeProgDirty)
{
activeProgDirty = false;
RenderActiveDownloadBars();
}
};
liveUiTimer.Start();
Shown += delegate
{
TriggerStatusRefresh();
SearchHuggingFace();
};
}
private string GetExtendedPath()
{
string goBin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"go\bin");
string current = Environment.GetEnvironmentVariable("PATH") ?? "";
if (current.IndexOf(goBin, StringComparison.OrdinalIgnoreCase) < 0)
{
return current + ";" + goBin;
}
return current;
}
private string FindExecutable(string name)
{
string searchPath = GetExtendedPath();
string[] dirs = searchPath.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
foreach (string dir in dirs)
{
try
{
string candidate = Path.Combine(dir.Trim(), name);
if (File.Exists(candidate)) return candidate;
}
catch { }
}
return "";
}
private void ResolveTools()
{
curlPath = FindExecutable("curl.exe");
if (string.IsNullOrEmpty(curlPath))
{
string sysCurl = Path.Combine(Environment.SystemDirectory, "curl.exe");
if (File.Exists(sysCurl)) curlPath = sysCurl;
}
}
private string RepoListFile { get { return Path.Combine(settings.TargetRoot, "repos.txt"); } }
private string CompletedFile { get { return Path.Combine(settings.TargetRoot, "completed.txt"); } }
private string LogFile { get { return Path.Combine(settings.TargetRoot, "download_history.log"); } }
private void InitializeUi()
{
Text = "HF Queue Manager v" + Program.AppVersion + " (Windows 10 x64)";
activeRowFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
Size = new Size(1180, 780);
MinimumSize = new Size(1000, 660);
StartPosition = FormStartPosition.CenterScreen;
BackColor = bgDark;
ForeColor = textPrimary;
Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
// Top Header Panel
Panel header = new Panel();
header.Dock = DockStyle.Top;
header.Height = 68;
header.BackColor = bgCard;
header.Padding = new Padding(16, 10, 16, 10);
lblTitle = new Label();
lblTitle.Text = "HF Queue Manager";
lblTitle.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
lblTitle.ForeColor = textPrimary;
lblTitle.AutoSize = true;
lblTitle.Location = new Point(18, 12);
lblShareBadge = new Label();
lblShareBadge.Text = settings.TargetRoot;
lblShareBadge.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
lblShareBadge.ForeColor = textMuted;
lblShareBadge.AutoSize = true;
lblShareBadge.Location = new Point(20, 40);
lblQueueState = new Label();
lblQueueState.Text = "IDLE";
lblQueueState.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
lblQueueState.ForeColor = textPrimary;
lblQueueState.BackColor = Color.FromArgb(65, 76, 98);
lblQueueState.TextAlign = ContentAlignment.MiddleCenter;
lblQueueState.Size = new Size(116, 26);
lblQueueState.Margin = new Padding(0, 10, 10, 0);
btnStartQueue = CreateStyledButton("Start Queue", accentGreen, 110, 34);
btnStartQueue.Margin = new Padding(0, 6, 8, 0);
btnStopQueue = CreateStyledButton("Stop Queue", accentRed, 105, 34);
btnStopQueue.Margin = new Padding(0, 6, 8, 0);
btnStopQueue.Enabled = false;
btnRefreshNow = CreateStyledButton("Refresh", accentBlue, 88, 34);
btnRefreshNow.Margin = new Padding(0, 6, 0, 0);
FlowLayoutPanel headerRight = new FlowLayoutPanel();
headerRight.Dock = DockStyle.Right;
headerRight.AutoSize = true;
headerRight.WrapContents = false;
headerRight.FlowDirection = FlowDirection.LeftToRight;
headerRight.BackColor = Color.Transparent;
headerRight.Padding = new Padding(0, 4, 0, 0);
headerRight.Controls.Add(lblQueueState);
headerRight.Controls.Add(btnStartQueue);
headerRight.Controls.Add(btnStopQueue);
headerRight.Controls.Add(btnRefreshNow);
header.Controls.Add(headerRight);
header.Controls.Add(lblTitle);
header.Controls.Add(lblShareBadge);
Panel divider = new Panel();
divider.Dock = DockStyle.Top;
divider.Height = 1;
divider.BackColor = borderCol;
tabs = new TabControl();
tabs.Dock = DockStyle.Fill;
tabs.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
tabs.Padding = new Point(14, 6);
TabPage tabDash = new TabPage("Dashboard");
TabPage tabBrowse = new TabPage("Browse & Search HF");
TabPage tabQueue = new TabPage("Queue / Repos");
TabPage tabConsole = new TabPage("Console Output");
TabPage tabLog = new TabPage("Activity Log");
TabPage tabSettings = new TabPage("Settings");
tabDash.BackColor = bgDark;
tabBrowse.BackColor = bgDark;
tabQueue.BackColor = bgDark;
tabConsole.BackColor = bgDark;
tabLog.BackColor = bgDark;
tabSettings.BackColor = bgDark;
BuildDashboardTab(tabDash);
BuildBrowseTab(tabBrowse);
BuildQueueTab(tabQueue);
BuildConsoleTab(tabConsole);
BuildLogTab(tabLog);
BuildSettingsTab(tabSettings);
tabs.TabPages.Add(tabDash);
tabs.TabPages.Add(tabBrowse);
tabs.TabPages.Add(tabQueue);
tabs.TabPages.Add(tabConsole);
tabs.TabPages.Add(tabLog);
tabs.TabPages.Add(tabSettings);
Controls.Add(tabs);
Controls.Add(divider);
Controls.Add(header);
}
private void BuildDashboardTab(TabPage page)
{
TableLayoutPanel layout = new TableLayoutPanel();
layout.Dock = DockStyle.Fill;
layout.Padding = new Padding(14);
layout.ColumnCount = 1;
layout.RowCount = 3;
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(84)));
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(48)));
layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
// Row 0: KPI Cards
TableLayoutPanel kpis = new TableLayoutPanel();
kpis.Dock = DockStyle.Fill;
kpis.ColumnCount = 4;
kpis.RowCount = 1;
for (int i = 0; i < 4; i++) kpis.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
lblKpiWorkers = CreateKpiCard(kpis, 0, "ACTIVE WORKERS", "0", accentBlue);
lblKpiProgress = CreateKpiCard(kpis, 1, "COMPLETED REPOS", "0 / 0", accentGreen);
lblKpiDisk = CreateKpiCard(kpis, 2, "TOTAL DISK SIZE", "0.00 GB", accentAmber);
lblKpiActiveFiles = CreateKpiCard(kpis, 3, "PARTIAL FILES (.part)", "0", Color.FromArgb(168, 85, 247));
// Row 1: Overall progress bar
Panel progPanel = new Panel();
progPanel.Dock = DockStyle.Fill;
progPanel.Padding = new Padding(4, 4, 4, 2);
lblProgressCaption = new Label();
lblProgressCaption.Text = "Overall Progress: 0%";
lblProgressCaption.ForeColor = textMuted;
lblProgressCaption.AutoSize = true;
lblProgressCaption.Location = new Point(4, 2);
progressOverall = new ProgressBar();
progressOverall.Location = new Point(4, 22);
progressOverall.Size = new Size(1100, 18);
progressOverall.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
progressOverall.Minimum = 0;
progressOverall.Maximum = 100;
progressOverall.Value = 0;
progPanel.Controls.Add(lblProgressCaption);
progPanel.Controls.Add(progressOverall);
// Row 2: Per-Download Live Progress Bars
Panel activeWrap = new Panel();
activeWrap.Dock = DockStyle.Fill;
activeWrap.Padding = new Padding(4, 2, 4, 2);
Label lblActiveTitle = new Label();
lblActiveTitle.Text = "Active Downloads (Per-Worker Live Progress)";
lblActiveTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
lblActiveTitle.ForeColor = textPrimary;
lblActiveTitle.Dock = DockStyle.Top;
lblActiveTitle.Height = 22;
MakeDashHeader(lblActiveTitle, "active", "Active Downloads (Per-Worker Live Progress)");
pnlActiveDownloads = new Panel();
pnlActiveDownloads.Dock = DockStyle.Fill;
pnlActiveDownloads.BackColor = bgCard;
pnlActiveDownloads.BorderStyle = BorderStyle.FixedSingle;
pnlActiveDownloads.AutoScroll = false;
pnlActiveDownloads.HorizontalScroll.Maximum = 0;
pnlActiveDownloads.HorizontalScroll.Visible = false;
pnlActiveDownloads.AutoScroll = true;
pnlActiveDownloads.Padding = new Padding(0);
activeWrap.Controls.Add(pnlActiveDownloads);
activeWrap.Controls.Add(lblActiveTitle);
// Row 3: Folder breakdown grid
Panel folderWrap = new Panel();
folderWrap.Dock = DockStyle.Fill;
folderWrap.Padding = new Padding(4, 2, 4, 4);
Label lblFolders = new Label();
lblFolders.Text = "Folder Breakdown";
lblFolders.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
lblFolders.ForeColor = textPrimary;
lblFolders.Dock = DockStyle.Top;
lblFolders.Height = 22;
MakeDashHeader(lblFolders, "folders", "Folder Breakdown");
gridFolders = CreateDarkGrid();
gridFolders.Columns.Add("OrgFolder", "Org Folder");
gridFolders.Columns.Add("Completed", "Completed");
gridFolders.Columns.Add("ActiveFiles", "Active Files");
gridFolders.Columns.Add("DiskSizeGB", "Disk Size (GB)");
gridFolders.Columns["OrgFolder"].FillWeight = 40;
gridFolders.Columns["Completed"].FillWeight = 22;
gridFolders.Columns["ActiveFiles"].FillWeight = 18;
gridFolders.Columns["DiskSizeGB"].FillWeight = 20;
gridFolders.Columns["DiskSizeGB"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
gridFolders.Columns["ActiveFiles"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
folderWrap.Controls.Add(gridFolders);
folderWrap.Controls.Add(lblFolders);
// Row 4: Recent log tail
Panel logWrap = new Panel();
logWrap.Dock = DockStyle.Fill;
logWrap.Padding = new Padding(4, 2, 4, 2);
Label lblRecent = new Label();
lblRecent.Text = "Recent Log Entries (Last 10)";
lblRecent.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
lblRecent.ForeColor = textPrimary;
lblRecent.Dock = DockStyle.Top;
lblRecent.Height = 22;
MakeDashHeader(lblRecent, "log", "Recent Log Entries (Last 10)");
txtRecentLog = new TextBox();
txtRecentLog.Multiline = true;
txtRecentLog.ReadOnly = true;
txtRecentLog.ScrollBars = ScrollBars.Vertical;
txtRecentLog.Dock = DockStyle.Fill;
txtRecentLog.BackColor = bgCard;
txtRecentLog.ForeColor = textPrimary;
txtRecentLog.BorderStyle = BorderStyle.FixedSingle;
txtRecentLog.Font = new Font("Consolas", 9f, FontStyle.Regular);
logWrap.Controls.Add(txtRecentLog);
logWrap.Controls.Add(lblRecent);
dashSplitTop = new SplitContainer();
dashSplitTop.Dock = DockStyle.Fill;
dashSplitTop.Orientation = Orientation.Horizontal;
dashSplitTop.SplitterWidth = 6;
dashSplitTop.BackColor = Color.FromArgb(45, 53, 68);
dashSplitTop.Panel1MinSize = 0;
dashSplitTop.Panel2MinSize = 0;
dashSplitTop.Panel1.BackColor = bgDark;
dashSplitTop.Panel2.BackColor = bgDark;
dashSplitTop.Panel1.Controls.Add(activeWrap);

dashSplitBottom = new SplitContainer();
dashSplitBottom.Dock = DockStyle.Fill;
dashSplitBottom.Orientation = Orientation.Horizontal;
dashSplitBottom.SplitterWidth = 6;
dashSplitBottom.BackColor = Color.FromArgb(45, 53, 68);
dashSplitBottom.Panel1MinSize = 0;
dashSplitBottom.Panel2MinSize = 0;
dashSplitBottom.Panel1.BackColor = bgDark;
dashSplitBottom.Panel2.BackColor = bgDark;
dashSplitBottom.Panel1.Controls.Add(folderWrap);
dashSplitBottom.Panel2.Controls.Add(logWrap);
dashSplitTop.Panel2.Controls.Add(dashSplitBottom);

layout.Controls.Add(kpis, 0, 0);
layout.Controls.Add(progPanel, 0, 1);
layout.Controls.Add(dashSplitTop, 0, 2);
page.Controls.Add(layout);
string[] collapsedNow = (settings.DashCollapsed ?? "").Split(',');
foreach (string cn0 in collapsedNow)
{
    string cn1 = cn0.Trim().ToLowerInvariant();
    if (cn1 == "active") dashCollapseActive = true;
    else if (cn1 == "folders") dashCollapseFolders = true;
    else if (cn1 == "log") dashCollapseLog = true;
}
dashSplitTop.SplitterMoved += delegate
{
    if (!dashApplying && !dashCollapseActive && !(dashCollapseFolders && dashCollapseLog))
    {
        dashTopSaved = dashSplitTop.SplitterDistance;
        if (dashCollapseFolders || dashCollapseLog) ApplyDashBottomCollapse();
    }
};
dashSplitBottom.SplitterMoved += delegate
{
    if (!dashApplying && !dashCollapseFolders && !dashCollapseLog) dashBotSaved = dashSplitBottom.SplitterDistance;
};
dashSplitTop.SizeChanged += delegate { if (dashCollapseActive || dashCollapseFolders || dashCollapseLog) ApplyDashCollapse(); };
dashSplitBottom.SizeChanged += delegate { if (dashCollapseFolders || dashCollapseLog) ApplyDashBottomCollapse(); };
UpdateDashHeaders();
RenderActiveDownloadBars();
}
private void BuildBrowseTab(TabPage page)
{
TableLayoutPanel layout = new TableLayoutPanel();
layout.Dock = DockStyle.Fill;
layout.Padding = new Padding(14);
layout.ColumnCount = 1;
layout.RowCount = 4;
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(42)));
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(36)));
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(24)));
layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
// Row 0: Search controls
Panel searchBar = new Panel();
searchBar.Dock = DockStyle.Fill;
txtHfQuery = new TextBox();
txtHfQuery.BackColor = bgInput;
txtHfQuery.ForeColor = textPrimary;
txtHfQuery.BorderStyle = BorderStyle.FixedSingle;
txtHfQuery.Location = new Point(2, 7);
txtHfQuery.Width = 280;
SetCueBanner(txtHfQuery, "e.g. Qwen3-8B, DeepSeek, GGUF...");
Label lblOrg = new Label();
lblOrg.Text = "Org:";
lblOrg.ForeColor = textMuted;
lblOrg.AutoSize = true;
lblOrg.Location = new Point(292, 10);
txtHfAuthor = new TextBox();
txtHfAuthor.BackColor = bgInput;
txtHfAuthor.ForeColor = textPrimary;
txtHfAuthor.BorderStyle = BorderStyle.FixedSingle;
txtHfAuthor.Location = new Point(326, 7);
txtHfAuthor.Width = 140;
SetCueBanner(txtHfAuthor, "e.g. mistralai");
cmbHfFilter = new ComboBox();
cmbHfFilter.DropDownStyle = ComboBoxStyle.DropDownList;
cmbHfFilter.BackColor = bgInput;
cmbHfFilter.ForeColor = textPrimary;
cmbHfFilter.Location = new Point(476, 6);
cmbHfFilter.Width = 145;
cmbHfFilter.Items.AddRange(new object[] { "All Formats", "gguf", "safetensors", "text-generation", "image-text-to-text" });
cmbHfFilter.SelectedIndex = 0;
cmbHfSort = new ComboBox();
cmbHfSort.DropDownStyle = ComboBoxStyle.DropDownList;
cmbHfSort.BackColor = bgInput;
cmbHfSort.ForeColor = textPrimary;
cmbHfSort.Location = new Point(629, 6);
cmbHfSort.Width = 130;
cmbHfSort.Items.AddRange(new object[] { "downloads", "likes", "lastModified" });
cmbHfSort.SelectedIndex = 0;
btnHfSearch = CreateStyledButton("Search HF", accentBlue, 96, 30);
btnHfSearch.Location = new Point(768, 4);
btnHfInspect = CreateStyledButton("Inspect Files", bgCard, 104, 30);
btnHfInspect.Margin = new Padding(0, 4, 6, 0);
btnHfQueueSelected = CreateStyledButton("+ Queue Selected", accentGreen, 124, 30);
btnHfQueueSelected.Margin = new Padding(0, 4, 0, 0);
FlowLayoutPanel searchRight = new FlowLayoutPanel();
searchRight.Dock = DockStyle.Right;
searchRight.AutoSize = true;
searchRight.WrapContents = false;
searchRight.FlowDirection = FlowDirection.LeftToRight;
searchRight.Controls.Add(btnHfInspect);
searchRight.Controls.Add(btnHfQueueSelected);
searchBar.Controls.Add(searchRight);
searchBar.Controls.Add(txtHfQuery);
searchBar.Controls.Add(lblOrg);
searchBar.Controls.Add(txtHfAuthor);
searchBar.Controls.Add(cmbHfFilter);
searchBar.Controls.Add(cmbHfSort);
searchBar.Controls.Add(btnHfSearch);
ScaleAbsoluteChildren(searchBar);
// Row 1: Favorites bar (pinned +/- manager, scrollable pill strip with < > arrows on overflow)
favBar = new Panel();
favBar.Dock = DockStyle.Fill;
favViewport = new Panel();
favViewport.Dock = DockStyle.Fill;
favStrip = new FlowLayoutPanel();
favStrip.AutoSize = true;
favStrip.AutoSizeMode = AutoSizeMode.GrowAndShrink;
favStrip.WrapContents = false;
favStrip.FlowDirection = FlowDirection.LeftToRight;
favStrip.Location = new Point(0, 0);
favViewport.Controls.Add(favStrip);
btnFavRight = CreateStyledButton(">", bgCard, 26, 26);
btnFavRight.Dock = DockStyle.Right;
btnFavRight.Visible = false;
btnFavLeft = CreateStyledButton("<", bgCard, 26, 26);
btnFavLeft.Dock = DockStyle.Left;
btnFavLeft.Visible = false;
btnFavManage = CreateStyledButton("+ / -", accentBlue, 52, 26);
btnFavManage.Dock = DockStyle.Left;
btnFavLeft.Click += delegate { ScrollFavBar(-1); };
btnFavRight.Click += delegate { ScrollFavBar(1); };
btnFavManage.Click += delegate { ShowFavoritesManager(); };
// Fill first, then edge-docked controls, so the edges claim their space first.
favBar.Controls.Add(favViewport);
favBar.Controls.Add(btnFavRight);
favBar.Controls.Add(btnFavLeft);
favBar.Controls.Add(btnFavManage);
favBar.Resize += delegate { UpdateFavScroll(); };
favViewport.Resize += delegate { UpdateFavScroll(); };
RebuildFavoriteBar();
// Row 2: Search status
lblHfStatus = new Label();
lblHfStatus.Text = "Search Hugging Face or pick a favorite org above (+ / - edits the list).";
lblHfStatus.ForeColor = textMuted;
lblHfStatus.Dock = DockStyle.Fill;
// Row 3: Results grid
gridHfResults = CreateDarkGrid();
gridHfResults.MultiSelect = true;
gridHfResults.Columns.Add("Fav", "");
gridHfResults.Columns.Add("RepoId", "Repository ID");
gridHfResults.Columns.Add("ArchiveState", "Archive Status");
gridHfResults.Columns.Add("Pipeline", "Task / Pipeline");
gridHfResults.Columns.Add("Gated", "Access");
gridHfResults.Columns.Add("Downloads", "Downloads");
gridHfResults.Columns.Add("Likes", "Likes");
gridHfResults.Columns.Add("Info", "");
gridHfResults.Columns["RepoId"].FillWeight = 38;
gridHfResults.Columns["ArchiveState"].FillWeight = 14;
gridHfResults.Columns["Pipeline"].FillWeight = 18;
gridHfResults.Columns["Gated"].FillWeight = 10;
gridHfResults.Columns["Downloads"].FillWeight = 11;
gridHfResults.Columns["Likes"].FillWeight = 9;
gridHfResults.Columns["Downloads"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
gridHfResults.Columns["Likes"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
foreach (string iconCol in new string[] { "Fav", "Info" })
{
    DataGridViewColumn ic = gridHfResults.Columns[iconCol];
    ic.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
    ic.Width = Sc(36);
    ic.MinimumWidth = Sc(36);
    ic.Resizable = DataGridViewTriState.False;
    ic.SortMode = DataGridViewColumnSortMode.NotSortable;
    ic.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
}
gridHfResults.Columns["Fav"].DefaultCellStyle.Font = new Font("Segoe UI Symbol", 11f);
gridHfResults.Columns["Fav"].ToolTipText = "Click the heart to add or remove this repo's org from your favorites bar";
gridHfResults.Columns["Info"].ToolTipText = "Click for the model card";
gridHfResults.CellClick += HfGridCellClick;
gridHfResults.CellPainting += HfGridCellPainting;
gridHfResults.CellMouseEnter += HfGridCellMouseEnter;
gridHfResults.CellMouseLeave += delegate { gridHfResults.Cursor = Cursors.Default; };
layout.Controls.Add(searchBar, 0, 0);
layout.Controls.Add(favBar, 0, 1);
layout.Controls.Add(lblHfStatus, 0, 2);
layout.Controls.Add(gridHfResults, 0, 3);
page.Controls.Add(layout);
}
private void BuildConsoleTab(TabPage page)
{
TableLayoutPanel layout = new TableLayoutPanel();
layout.Dock = DockStyle.Fill;
layout.Padding = new Padding(14);
layout.ColumnCount = 1;
layout.RowCount = 2;
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(38)));
layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
Panel bar = new Panel();
bar.Dock = DockStyle.Fill;
Label lblInfo = new Label();
lblConsoleInfo = lblInfo;
lblInfo.Text = "Log sync: starting";
lblInfo.ForeColor = textMuted;
lblInfo.AutoSize = true;
lblInfo.Location = new Point(2, 9);
chkConsoleAutoScroll = new CheckBox();
chkConsoleAutoScroll.Text = "Auto-scroll";
chkConsoleAutoScroll.Checked = true;
chkConsoleAutoScroll.ForeColor = textPrimary;
chkConsoleAutoScroll.AutoSize = true;
chkConsoleAutoScroll.Margin = new Padding(0, 8, 10, 0);
chkConsoleWrap = new CheckBox();
chkConsoleWrap.Text = "Word wrap";
chkConsoleWrap.Checked = settings.ConsoleWordWrap;
chkConsoleWrap.ForeColor = textPrimary;
chkConsoleWrap.AutoSize = true;
chkConsoleWrap.Margin = new Padding(0, 8, 10, 0);
btnCopyConsole = CreateStyledButton("Copy All", bgCard, 84, 28);
btnCopyConsole.Margin = new Padding(0, 3, 6, 0);
btnOpenConsoleLog = CreateStyledButton("Open Log File", accentBlue, 108, 28);
btnOpenConsoleLog.Margin = new Padding(0, 3, 6, 0);
btnVerifyLogSync = CreateStyledButton("Verify Sync", bgCard, 96, 28);
btnVerifyLogSync.Margin = new Padding(0, 3, 6, 0);
btnVerifyLogSync.Click += delegate { VerifyLogSyncNow(); };
btnClearConsole = CreateStyledButton("Clear Console", bgCard, 108, 28);
btnClearConsole.Margin = new Padding(0, 3, 0, 0);
FlowLayoutPanel consoleRight = new FlowLayoutPanel();
consoleRight.Dock = DockStyle.Right;
consoleRight.AutoSize = true;
consoleRight.WrapContents = false;
consoleRight.Controls.Add(chkConsoleAutoScroll);
consoleRight.Controls.Add(chkConsoleWrap);
consoleRight.Controls.Add(btnCopyConsole);
consoleRight.Controls.Add(btnVerifyLogSync);
consoleRight.Controls.Add(btnOpenConsoleLog);
consoleRight.Controls.Add(btnClearConsole);
bar.Controls.Add(consoleRight);
bar.Controls.Add(lblInfo);
txtConsoleOut = new TextBox();
txtConsoleOut.Multiline = true;
txtConsoleOut.ReadOnly = true;
txtConsoleOut.ScrollBars = ScrollBars.Both;
txtConsoleOut.WordWrap = settings.ConsoleWordWrap;
txtConsoleOut.Dock = DockStyle.Fill;
txtConsoleOut.BackColor = Color.FromArgb(13, 16, 22);
txtConsoleOut.ForeColor = Color.FromArgb(147, 197, 253);
txtConsoleOut.BorderStyle = BorderStyle.FixedSingle;
txtConsoleOut.Font = new Font("Consolas", 9f);
layout.Controls.Add(bar, 0, 0);
layout.Controls.Add(txtConsoleOut, 0, 1);
page.Controls.Add(layout);
}
// Display scale (system DPI / 96). Used to size the toolbar so it stays correct at 125% / 150% / 200%.
private float uiScaleCache = 0f;
private float UiScale
{
get
{
if (uiScaleCache <= 0f)
{
try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { uiScaleCache = g.DpiX / 96f; } }
catch { uiScaleCache = 1f; }
if (uiScaleCache < 1f) uiScaleCache = 1f;
}
return uiScaleCache;
}
}
// Scales controls that were placed with absolute coordinates (Dock = None) to the display scale. Buttons are already sized
// by CreateStyledButton, so only their position is scaled here.
private void ScaleAbsoluteChildren(Control parent)
{
    float k = UiScale;
    if (k <= 1.01f) return;
    foreach (Control c in parent.Controls)
    {
        if (c.Dock != DockStyle.None) continue;
        c.Left = (int)Math.Round(c.Left * k);
        c.Top = (int)Math.Round(c.Top * k);
        if (c is Button || c.AutoSize) continue;
        c.Width = (int)Math.Round(c.Width * k);
        if (c is Panel || c is GroupBox || c is ListBox || c is Label || (c is TextBox && ((TextBox)c).Multiline))
        {
            c.Height = (int)Math.Round(c.Height * k);
        }
    }
}
private int Sc(int px)
{
return (int)Math.Round(px * UiScale);
}
private void BuildQueueTab(TabPage page)
{
TableLayoutPanel layout = new TableLayoutPanel();
layout.Dock = DockStyle.Fill;
layout.Padding = new Padding(14);
layout.ColumnCount = 1;
layout.RowCount = 2;
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(42)));
layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
Panel topBar = new Panel();
topBar.Dock = DockStyle.Fill;
Label lblFilter = new Label();
lblFilter.Text = "Filter:";
lblFilter.ForeColor = textMuted;
lblFilter.AutoSize = true;
lblFilter.Location = new Point(Sc(2), Sc(10));
txtRepoFilter = new TextBox();
txtRepoFilter.BackColor = bgInput;
txtRepoFilter.ForeColor = textPrimary;
txtRepoFilter.BorderStyle = BorderStyle.FixedSingle;
txtRepoFilter.Location = new Point(Sc(48), Sc(7));
txtRepoFilter.Width = Sc(220);
SetCueBanner(txtRepoFilter, "e.g. llama, gguf, Failed");
btnReloadRepos = CreateStyledButton("Reload", bgCard, 80, 30);
btnReloadRepos.Location = new Point(Sc(282), Sc(4));
btnMarkCompleted = CreateStyledButton("Mark Done", accentGreen, 94, 30);
btnMarkCompleted.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnMarkPending = CreateStyledButton("Reset Selected", accentAmber, 108, 30);
btnMarkPending.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnResetFailed = CreateStyledButton("Reset Failed", accentAmber, 98, 30);
btnResetFailed.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnVerifyPast = CreateStyledButton("Verify Past", accentBlue, 96, 30);
btnVerifyPast.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnCleanBackups = CreateStyledButton("Clean Backups", bgCard, 108, 30);
btnCleanBackups.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnOpenRepoFolder = CreateStyledButton("Open Folder", accentBlue, 96, 30);
btnOpenRepoFolder.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnRemoveRepo = CreateStyledButton("Remove", accentRed, 84, 30);
btnRemoveRepo.Margin = new Padding(0, Sc(4), Sc(14), 0);
btnMoveTop = CreateStyledButton("Top", bgCard, 52, 30);
btnMoveTop.Margin = new Padding(0, Sc(4), Sc(4), 0);
btnMoveUp = CreateStyledButton("Up", bgCard, 46, 30);
btnMoveUp.Margin = new Padding(0, Sc(4), Sc(4), 0);
btnMoveDown = CreateStyledButton("Down", bgCard, 56, 30);
btnMoveDown.Margin = new Padding(0, Sc(4), Sc(4), 0);
btnMoveBottom = CreateStyledButton("Bottom", bgCard, 66, 30);
btnMoveBottom.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnApplyOrder = CreateStyledButton("Apply Order", bgCard, 102, 30);
btnApplyOrder.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnApplyOrder.Enabled = false;
btnRewriteOrder = CreateStyledButton("Rewrite Order", bgCard, 114, 30);
btnRewriteOrder.Margin = new Padding(0, Sc(4), Sc(14), 0);
rewriteOrderMenu = new ContextMenuStrip();
rewriteOrderMenu.Items.Add("GB Size (Smallest First)", null, delegate { RewriteQueueOrder("size-asc"); });
rewriteOrderMenu.Items.Add("GB Size (Largest First)", null, delegate { RewriteQueueOrder("size-desc"); });
rewriteOrderMenu.Items.Add(new ToolStripSeparator());
rewriteOrderMenu.Items.Add("Parameter Size (Smallest First)", null, delegate { RewriteQueueOrder("params-asc"); });
rewriteOrderMenu.Items.Add("Parameter Size (Largest First)", null, delegate { RewriteQueueOrder("params-desc"); });
btnFetchSizes = CreateStyledButton("Fetch Sizes", accentBlue, 100, 30);
btnFetchSizes.Margin = new Padding(0, Sc(4), Sc(6), 0);
btnCheckUpdates = CreateStyledButton("Check Updates", bgCard, 114, 30);
btnCheckUpdates.Margin = new Padding(0, Sc(4), 0, 0);
// Scrollable button ribbon: all seven buttons stay in one row. If the window is too narrow (or the display scale is high)
// and the row would run past the edge, the strip becomes scrollable with < > arrows instead of clipping or overlapping.
FlowLayoutPanel queueRight = new FlowLayoutPanel();
queueRight.AutoSize = true;
queueRight.WrapContents = false;
queueRight.Margin = new Padding(0);
queueRight.Padding = new Padding(0);
queueRight.Controls.Add(btnMarkCompleted);
queueRight.Controls.Add(btnMarkPending);
queueRight.Controls.Add(btnResetFailed);
queueRight.Controls.Add(btnVerifyPast);
queueRight.Controls.Add(btnCleanBackups);
queueRight.Controls.Add(btnOpenRepoFolder);
queueRight.Controls.Add(btnRemoveRepo);
queueRight.Controls.Add(btnMoveTop);
queueRight.Controls.Add(btnMoveUp);
queueRight.Controls.Add(btnMoveDown);
queueRight.Controls.Add(btnMoveBottom);
queueRight.Controls.Add(btnApplyOrder);
queueRight.Controls.Add(btnRewriteOrder);
queueRight.Controls.Add(btnFetchSizes);
queueRight.Controls.Add(btnCheckUpdates);
Panel ribbonHost = new Panel();
ribbonHost.Dock = DockStyle.Right;
Panel ribbonView = new Panel();
ribbonView.Dock = DockStyle.Fill;
Button btnRibbonLeft = CreateStyledButton("<", bgCard, 24, 30);
SetTip(btnRibbonLeft, "Scroll the Queue toolbar buttons left.");
btnRibbonLeft.Dock = DockStyle.Left;
btnRibbonLeft.Margin = new Padding(0);
Button btnRibbonRight = CreateStyledButton(">", bgCard, 24, 30);
SetTip(btnRibbonRight, "Scroll the Queue toolbar buttons right.");
btnRibbonRight.Dock = DockStyle.Right;
btnRibbonRight.Margin = new Padding(0);
ribbonView.Controls.Add(queueRight);
ribbonHost.Controls.Add(ribbonView);
ribbonHost.Controls.Add(btnRibbonLeft);
ribbonHost.Controls.Add(btnRibbonRight);
topBar.Controls.Add(ribbonHost);
int ribbonScroll = 0;
EventHandler layoutRibbon = null;
layoutRibbon = delegate
{
    int contentW = queueRight.GetPreferredSize(Size.Empty).Width;
    int filterReserve = Sc(48) + Sc(80) + Sc(14) + btnReloadRepos.Width + Sc(28);
    int available = Math.Max(Sc(160), topBar.ClientSize.Width - filterReserve);
    bool overflow = contentW > available;
    int arrowW = Sc(24);
    btnRibbonLeft.Visible = overflow;
    btnRibbonRight.Visible = overflow;
    if (!overflow)
    {
        ribbonScroll = 0;
        ribbonHost.Width = contentW;
        queueRight.Left = 0;
    }
    else
    {
        ribbonHost.Width = available;
        int viewW = Math.Max(Sc(40), available - 2 * arrowW);
        int maxScroll = Math.Max(0, contentW - viewW);
        if (ribbonScroll > maxScroll) ribbonScroll = maxScroll;
        if (ribbonScroll < 0) ribbonScroll = 0;
        queueRight.Left = -ribbonScroll;
        btnRibbonLeft.Enabled = ribbonScroll > 0;
        btnRibbonRight.Enabled = ribbonScroll < maxScroll;
    }
    queueRight.Top = 0;
};
btnRibbonLeft.Click += delegate { ribbonScroll -= Sc(140); layoutRibbon(null, EventArgs.Empty); };
btnRibbonRight.Click += delegate { ribbonScroll += Sc(140); layoutRibbon(null, EventArgs.Empty); };
// Tabbing to a button that is scrolled out of view brings it into view.
foreach (Control rc in queueRight.Controls)
{
    Control ribbonBtn = rc;
    ribbonBtn.GotFocus += delegate
    {
        int arrowW2 = Sc(24);
        int viewW2 = Math.Max(Sc(40), ribbonHost.Width - 2 * arrowW2);
        if (ribbonBtn.Left < ribbonScroll) ribbonScroll = ribbonBtn.Left;
        else if (ribbonBtn.Right > ribbonScroll + viewW2) ribbonScroll = ribbonBtn.Right - viewW2;
        layoutRibbon(null, EventArgs.Empty);
    };
}
// The Filter box shrinks (down to a minimum) before the ribbon has to scroll.
EventHandler fitFilterBox = delegate
{
    layoutRibbon(null, EventArgs.Empty);
    int room = topBar.ClientSize.Width - ribbonHost.Width - Sc(48) - btnReloadRepos.Width - Sc(28);
    int w = Math.Max(Sc(80), Math.Min(Sc(220), room));
    txtRepoFilter.Width = w;
    btnReloadRepos.Left = txtRepoFilter.Left + w + Sc(14);
};
topBar.Resize += fitFilterBox;
queueRight.SizeChanged += fitFilterBox;
topBar.Controls.Add(lblFilter);
topBar.Controls.Add(txtRepoFilter);
topBar.Controls.Add(btnReloadRepos);
gridRepos = CreateDarkGrid();
gridRepos.MultiSelect = true;
gridRepos.Columns.Add("Order", "#");
gridRepos.Columns.Add("Repo", "Repository (org/model)");
gridRepos.Columns.Add("Org", "Org Folder");
gridRepos.Columns.Add("Status", "Status");
gridRepos.Columns.Add("Params", "Params");
gridRepos.Columns.Add("Size", "Size");
gridRepos.Columns.Add("DestDir", "Destination Path");
gridRepos.Columns["Order"].FillWeight = 5;
gridRepos.Columns["Order"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
gridRepos.Columns["Repo"].FillWeight = 26;
gridRepos.Columns["Org"].FillWeight = 11;
gridRepos.Columns["Status"].FillWeight = 17;
gridRepos.Columns["Params"].FillWeight = 8;
gridRepos.Columns["Size"].FillWeight = 9;
gridRepos.Columns["DestDir"].FillWeight = 24;
gridRepos.SortCompare += delegate(object sender, DataGridViewSortCompareEventArgs sce)
{
    // Unknown sizes and parameter counts always go last. The grid reverses the result for a descending sort, so the unknown-vs-known
    // result is reversed here once more to cancel that out. Known-vs-known results are left to the grid to reverse.
    string colName = sce.Column.Name;
    if (colName == "Order")
    {
        int a, b;
        bool oa = int.TryParse(Convert.ToString(sce.CellValue1), out a);
        bool ob = int.TryParse(Convert.ToString(sce.CellValue2), out b);
        if (oa && ob) { sce.SortResult = a.CompareTo(b); sce.Handled = true; }
    }
    else if (colName == "Size")
    {
        string r1 = Convert.ToString(gridRepos.Rows[sce.RowIndex1].Cells["Repo"].Value);
        string r2 = Convert.ToString(gridRepos.Rows[sce.RowIndex2].Cells["Repo"].Value);
        long s1 = -1, s2 = -1;
        lock (repoSizes)
        {
            long t1, t2;
            if (!string.IsNullOrEmpty(r1) && repoSizes.TryGetValue(r1, out t1) && t1 > 0) s1 = t1;
            if (!string.IsNullOrEmpty(r2) && repoSizes.TryGetValue(r2, out t2) && t2 > 0) s2 = t2;
        }
        bool k1 = s1 >= 0, k2 = s2 >= 0;
        if (k1 != k2) { sce.SortResult = (k1 ? -1 : 1) * (gridRepos.SortOrder == SortOrder.Descending ? -1 : 1); sce.Handled = true; }
        else if (k1) { sce.SortResult = s1.CompareTo(s2); sce.Handled = true; }
        else { sce.SortResult = 0; sce.Handled = true; }
    }
    else if (colName == "Params")
    {
        string r1 = Convert.ToString(gridRepos.Rows[sce.RowIndex1].Cells["Repo"].Value);
        string r2 = Convert.ToString(gridRepos.Rows[sce.RowIndex2].Cells["Repo"].Value);
        double p1 = GetEffectiveParamsSortKey(r1);
        double p2 = GetEffectiveParamsSortKey(r2);
        bool k1 = p1 >= 0, k2 = p2 >= 0;
        if (k1 != k2) { sce.SortResult = (k1 ? -1 : 1) * (gridRepos.SortOrder == SortOrder.Descending ? -1 : 1); sce.Handled = true; }
        else if (k1) { sce.SortResult = p1.CompareTo(p2); sce.Handled = true; }
        else { sce.SortResult = 0; sce.Handled = true; }
    }
};
repoMenu = new ContextMenuStrip();
repoMenu.Items.Add("Move to Top", null, delegate { MoveSelectedRepos("top"); });
repoMenu.Items.Add("Move Up", null, delegate { MoveSelectedRepos("up"); });
repoMenu.Items.Add("Move Down", null, delegate { MoveSelectedRepos("down"); });
repoMenu.Items.Add("Move to Bottom", null, delegate { MoveSelectedRepos("bottom"); });
repoMenu.Items.Add(new ToolStripSeparator());
repoMenu.Items.Add("Fetch size of selected", null, delegate { ToggleFetchSizes(true); });
gridRepos.ContextMenuStrip = repoMenu;
gridRepos.MouseDown += delegate(object sender, MouseEventArgs me)
{
if (me.Button != MouseButtons.Right) return;
DataGridView.HitTestInfo hit = gridRepos.HitTest(me.X, me.Y);
if (hit.RowIndex >= 0 && !gridRepos.Rows[hit.RowIndex].Selected)
{
gridRepos.ClearSelection();
gridRepos.Rows[hit.RowIndex].Selected = true;
}
};
Panel addPanel = new Panel();
addPanel.Dock = DockStyle.Fill;
addPanel.BackColor = bgCard;
addPanel.Padding = new Padding(10);
Label lblAdd = new Label();
lblAdd.Text = "Add Repositories (one per line, e.g. org/model-name; # comments ignored):";
lblAdd.ForeColor = textMuted;
lblAdd.Dock = DockStyle.Top;
lblAdd.Height = 22;
TableLayoutPanel addRow = new TableLayoutPanel();
addRow.Dock = DockStyle.Fill;
addRow.ColumnCount = 2;
addRow.RowCount = 1;
addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Sc(134)));
txtAddRepos = new TextBox();
txtAddRepos.Multiline = true;
txtAddRepos.ScrollBars = ScrollBars.Vertical;
txtAddRepos.BackColor = bgInput;
txtAddRepos.ForeColor = textPrimary;
txtAddRepos.BorderStyle = BorderStyle.FixedSingle;
txtAddRepos.Font = new Font("Consolas", 9.25f);
txtAddRepos.Dock = DockStyle.Fill;
Panel addBtnWrap = new Panel();
addBtnWrap.Dock = DockStyle.Fill;
addBtnWrap.Padding = new Padding(10, 14, 0, 14);
btnAddRepos = CreateStyledButton("Add to Queue", accentBlue, 120, 42);
btnAddRepos.Dock = DockStyle.Fill;
addBtnWrap.Controls.Add(btnAddRepos);
addRow.Controls.Add(txtAddRepos, 0, 0);
addRow.Controls.Add(addBtnWrap, 1, 0);
addPanel.Controls.Add(addRow);
addPanel.Controls.Add(lblAdd);
queueSplit = new SplitContainer();
queueSplit.Dock = DockStyle.Fill;
queueSplit.Orientation = Orientation.Horizontal;
queueSplit.SplitterWidth = 6;
queueSplit.BackColor = Color.FromArgb(45, 53, 68);
queueSplit.Panel1MinSize = 0;
queueSplit.Panel2MinSize = 0;
queueSplit.Panel1.BackColor = bgDark;
queueSplit.Panel2.BackColor = bgDark;
queueSplit.Panel1.Controls.Add(gridRepos);
queueSplit.Panel2.Controls.Add(addPanel);

layout.Controls.Add(topBar, 0, 0);
layout.Controls.Add(queueSplit, 0, 1);
page.Controls.Add(layout);
}
private void BuildLogTab(TabPage page)
{
TableLayoutPanel layout = new TableLayoutPanel();
layout.Dock = DockStyle.Fill;
layout.Padding = new Padding(14);
layout.ColumnCount = 1;
layout.RowCount = 2;
layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Sc(42)));
layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
Panel bar = new Panel();
bar.Dock = DockStyle.Fill;
Label lblF = new Label();
lblF.Text = "Show:";
lblF.ForeColor = textMuted;
lblF.AutoSize = true;
lblF.Location = new Point(2, 10);
cmbLogFilter = new ComboBox();
cmbLogFilter.DropDownStyle = ComboBoxStyle.DropDownList;
cmbLogFilter.BackColor = bgInput;
cmbLogFilter.ForeColor = textPrimary;
cmbLogFilter.Location = new Point(48, 7);
cmbLogFilter.Width = 140;
cmbLogFilter.Items.AddRange(new object[] { "All Entries", "START", "SUCCESS", "FAILED", "INFO / ERROR" });
cmbLogFilter.SelectedIndex = 0;
btnRefreshLog = CreateStyledButton("Refresh Log", accentBlue, 102, 30);
btnRefreshLog.Location = new Point(204, 4);
btnOpenLogFile = CreateStyledButton("Open Log File", bgCard, 112, 30);
btnOpenLogFile.Location = new Point(314, 4);
btnClearLogView = CreateStyledButton("Clear View", bgCard, 92, 30);
btnClearLogView.Margin = new Padding(0, 4, 0, 0);
FlowLayoutPanel logRight = new FlowLayoutPanel();
logRight.Dock = DockStyle.Right;
logRight.AutoSize = true;
logRight.WrapContents = false;
logRight.Controls.Add(btnClearLogView);
bar.Controls.Add(logRight);
bar.Controls.Add(lblF);
bar.Controls.Add(cmbLogFilter);
bar.Controls.Add(btnRefreshLog);
bar.Controls.Add(btnOpenLogFile);
ScaleAbsoluteChildren(bar);
txtFullLog = new TextBox();
txtFullLog.Multiline = true;
txtFullLog.ReadOnly = true;
txtFullLog.ScrollBars = ScrollBars.Both;
txtFullLog.WordWrap = false;
txtFullLog.Dock = DockStyle.Fill;
txtFullLog.BackColor = bgCard;
txtFullLog.ForeColor = textPrimary;
txtFullLog.BorderStyle = BorderStyle.FixedSingle;
txtFullLog.Font = new Font("Consolas", 9.25f);
layout.Controls.Add(bar, 0, 0);
layout.Controls.Add(txtFullLog, 0, 1);
page.Controls.Add(layout);
}
private void BuildSettingsTab(TabPage page)
{
Panel container = new Panel();
container.Dock = DockStyle.Fill;
container.AutoScroll = true;
container.Padding = new Padding(20);
int cardW = 820;
int padX = 16;
int innerW = cardW - padX * 2;
int y = 16;
Label lblHead = new Label();
lblHead.Text = "Queue & Environment Configuration";
lblHead.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
lblHead.ForeColor = textPrimary;
lblHead.AutoSize = true;
lblHead.UseMnemonic = false;
lblHead.Location = new Point(20, y);
container.Controls.Add(lblHead);
y += 38;

// Card 1: Storage & Refresh
Panel cardStorage = CreateSettingCard(20, y, cardW, 184, "Storage & Refresh");
int sy = 36;
AddSettingLabel(cardStorage, "Target Root Folder (UNC or local path):", padX, sy);
sy += 20;
txtTargetRoot = new TextBox();
txtTargetRoot.Location = new Point(padX, sy);
txtTargetRoot.Width = 590;
txtTargetRoot.BackColor = bgInput;
txtTargetRoot.ForeColor = textPrimary;
txtTargetRoot.BorderStyle = BorderStyle.FixedSingle;
SetCueBanner(txtTargetRoot, "e.g. \\\\server\\share\\AI Models or D:\\AI Models");
cardStorage.Controls.Add(txtTargetRoot);
btnBrowseRoot = CreateStyledButton("Browse...", bgDark, 88, 25);
btnBrowseRoot.Location = new Point(padX + 600, sy - 1);
cardStorage.Controls.Add(btnBrowseRoot);
btnTestShare = CreateStyledButton("Test Path", accentBlue, 88, 25);
btnTestShare.Location = new Point(padX + 698, sy - 1);
cardStorage.Controls.Add(btnTestShare);
sy += 28;
AddSettingHint(cardStorage, "Where repos download (<Org>\\<Model>) and where repos.txt, completed.txt, repo_sizes.txt, and download_history.log live. Console logs are saved on this PC and mirrored to _hfqm_logs.", padX, sy, innerW, 20);
sy += 26;
AddSettingLabel(cardStorage, "Share Wait Attempts (x5s):", padX, sy);
numShareWait = CreateNumeric(padX, sy + 20, 1, 120, 24);
numShareWait.Width = 178;
cardStorage.Controls.Add(numShareWait);
AddSettingLabel(cardStorage, "Status Refresh (sec):", padX + 198, sy);
numRefreshSec = CreateNumeric(padX + 198, sy + 20, 2, 300, 5);
numRefreshSec.Width = 178;
cardStorage.Controls.Add(numRefreshSec);
chkAutoRefresh = new CheckBox();
chkAutoRefresh.Text = "Enable Auto-Refresh";
chkAutoRefresh.ForeColor = textPrimary;
chkAutoRefresh.AutoSize = true;
chkAutoRefresh.UseMnemonic = false;
chkAutoRefresh.Location = new Point(padX + 396, sy + 22);
cardStorage.Controls.Add(chkAutoRefresh);
sy += 48;
AddSettingHint(cardStorage, "Share Wait: checks if Target Root is mounted before starting. Status Refresh / Auto-Refresh: UI timer for Dashboard, Queue & logs (SMB scans run on their own TTL).", padX, sy, innerW, 24);
ScaleAbsoluteChildren(cardStorage);
container.Controls.Add(cardStorage);
y += 184 + 14;

// Card 2: Downloads & Retries
Panel cardDl = CreateSettingCard(20, y, cardW, 128, "Downloads & Retries");
int dy = 36;
AddSettingLabel(cardDl, "Max Parallel Repos:", padX, dy);
numMaxParallel = CreateNumeric(padX, dy + 20, 1, 16, 3);
numMaxParallel.Width = 178;
cardDl.Controls.Add(numMaxParallel);
AddSettingLabel(cardDl, "Connections / Repo (unused):", padX + 198, dy);
numConnsPerRepo = CreateNumeric(padX + 198, dy + 20, 1, 32, 4);
numConnsPerRepo.Width = 178;
cardDl.Controls.Add(numConnsPerRepo);
AddSettingLabel(cardDl, "Max Retries / Repo:", padX + 396, dy);
numMaxRetries = CreateNumeric(padX + 396, dy + 20, 1, 10, 3);
numMaxRetries.Width = 178;
cardDl.Controls.Add(numMaxRetries);
AddSettingLabel(cardDl, "Retry Delay (sec):", padX + 594, dy);
numRetryDelay = CreateNumeric(padX + 594, dy + 20, 1, 300, 15);
numRetryDelay.Width = 178;
cardDl.Controls.Add(numRetryDelay);
dy += 48;
AddSettingHint(cardDl, "Max Parallel: concurrent repos. Connections/Repo: saved in settings.ini (currently unused by single-stream engine). Retries/Delay: retry loop (skips 401/403 & low disk).", padX, dy, innerW, 30);
ScaleAbsoluteChildren(cardDl);
container.Controls.Add(cardDl);
y += 128 + 14;

// Card 3: Authentication & Verification
Panel cardAuth = CreateSettingCard(20, y, cardW, 272, "Authentication & Verification");
int ay = 36;
AddSettingLabel(cardAuth, "Hugging Face API Token:", padX, ay);
ay += 20;
txtToken = new TextBox();
txtToken.Location = new Point(padX, ay);
txtToken.Width = 590;
txtToken.UseSystemPasswordChar = true;
txtToken.BackColor = bgInput;
txtToken.ForeColor = textPrimary;
txtToken.BorderStyle = BorderStyle.FixedSingle;
SetCueBanner(txtToken, "hf_... (leave blank to use env vars or HF cache)");
cardAuth.Controls.Add(txtToken);
chkShowToken = new CheckBox();
chkShowToken.Text = "Show";
chkShowToken.ForeColor = textMuted;
chkShowToken.AutoSize = true;
chkShowToken.UseMnemonic = false;
chkShowToken.Location = new Point(padX + 602, ay + 2);
cardAuth.Controls.Add(chkShowToken);
ay += 28;
AddSettingHint(cardAuth, "Sent only to huggingface.co/hf.co over HTTPS (never CDN, never CLI). Blank falls back: HF_TOKEN -> HUGGING_FACE_HUB_TOKEN -> HUGGINGFACE_API_TOKEN -> %USERPROFILE%\\.cache\\huggingface\\token (cached 5s).", padX, ay, innerW, 30);
ay += 38;
chkSaveToken = new CheckBox();
chkSaveToken.Text = "Save token inside %APPDATA%\\HFQueueManager\\settings.ini (encrypted for this Windows user)";
chkSaveToken.ForeColor = textPrimary;
chkSaveToken.AutoSize = true;
chkSaveToken.UseMnemonic = false;
chkSaveToken.Location = new Point(padX, ay);
cardAuth.Controls.Add(chkSaveToken);
ay += 21;
AddSettingHint(cardAuth, "Stores ApiTokenProtected via Windows DPAPI (CurrentUser scope). Uncheck to clear it from settings.ini on save.", padX + 20, ay, innerW - 20, 20);
ay += 28;
chkVerifyHashes = new CheckBox();
chkVerifyHashes.Text = "Verify SHA-256 (LFS) and Git Blob SHA-1 (non-LFS) hashes via ?blobs=true";
chkVerifyHashes.ForeColor = textPrimary;
chkVerifyHashes.AutoSize = true;
chkVerifyHashes.UseMnemonic = false;
chkVerifyHashes.Location = new Point(padX, ay);
cardAuth.Controls.Add(chkVerifyHashes);
ay += 21;
AddSettingHint(cardAuth, "Writes .hfqm.json manifests (90-day verified-file cache). Mismatches are renamed to .corrupt-<timestamp> until a verified replacement arrives.", padX + 20, ay, innerW - 20, 20);
ay += 28;
chkLogRedirects = new CheckBox();
chkLogRedirects.Text = "Debug: log every HTTP redirect hop (302/307) in the console";
chkLogRedirects.ForeColor = textPrimary;
chkLogRedirects.AutoSize = true;
chkLogRedirects.UseMnemonic = false;
chkLogRedirects.Location = new Point(padX, ay);
cardAuth.Controls.Add(chkLogRedirects);
ay += 21;
AddSettingHint(cardAuth, "Writes scheme/host/path only (signed query strings and tokens are never logged) to Console Output and the console log (10 MB segments, mirrored to the share).", padX + 20, ay, innerW - 20, 20);
ScaleAbsoluteChildren(cardAuth);
container.Controls.Add(cardAuth);
y += 272 + 18;

// Action buttons
btnSaveSettings = CreateStyledButton("Save Settings", accentGreen, 136, 34);
btnSaveSettings.Location = new Point(20, y);
container.Controls.Add(btnSaveSettings);
btnResetDefaults = CreateStyledButton("Reset Defaults", bgCard, 136, 34);
btnResetDefaults.Location = new Point(168, y);
container.Controls.Add(btnResetDefaults);
y += 50;

// Card 4: Tool Diagnostics
Panel diagBox = CreateSettingCard(20, y, cardW, 108, "Tool Diagnostics");
lblToolStatus = new Label();
lblToolStatus.Text = "Checking...";
lblToolStatus.ForeColor = textMuted;
lblToolStatus.UseMnemonic = false;
lblToolStatus.Location = new Point(padX, 34);
lblToolStatus.Size = new Size(innerW, 64);
lblToolStatus.Font = new Font("Consolas", 9f);
diagBox.Controls.Add(lblToolStatus);
ScaleAbsoluteChildren(diagBox);
container.Controls.Add(diagBox);
y += 108 + 20;

// Bottom spacer so AutoScroll gives clean breathing room below Tool Diagnostics
Label spacer = new Label();
spacer.Location = new Point(20, y);
spacer.Size = new Size(10, 8);
container.Controls.Add(spacer);

ScaleAbsoluteChildren(container);
page.Controls.Add(container);
}
private Panel CreateSettingCard(int x, int y, int width, int height, string title)
{
Panel card = new Panel();
card.Location = new Point(x, y);
card.Size = new Size(width, height);
card.BackColor = bgCard;
card.BorderStyle = BorderStyle.FixedSingle;
Label lblTitle = new Label();
lblTitle.Text = title;
lblTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
lblTitle.ForeColor = textPrimary;
lblTitle.AutoSize = true;
lblTitle.UseMnemonic = false;
lblTitle.Location = new Point(16, 10);
card.Controls.Add(lblTitle);
return card;
}
private Label CreateKpiCard(TableLayoutPanel parent, int col, string title, string value, Color accent)
{
Panel card = new Panel();
card.Dock = DockStyle.Fill;
card.Margin = new Padding(4);
card.BackColor = bgCard;
Panel bar = new Panel();
bar.Dock = DockStyle.Left;
bar.Width = 4;
bar.BackColor = accent;
Label lblT = new Label();
lblT.Text = title;
lblT.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
lblT.ForeColor = textMuted;
lblT.AutoSize = true;
lblT.Location = new Point(16, 10);
Label lblV = new Label();
lblV.Text = value;
lblV.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
lblV.ForeColor = textPrimary;
lblV.AutoSize = true;
lblV.Location = new Point(14, 30);
card.Controls.Add(lblV);
card.Controls.Add(lblT);
card.Controls.Add(bar);
parent.Controls.Add(card, col, 0);
return lblV;
}
private DataGridView CreateDarkGrid()
{
DataGridView g = new DataGridView();
g.Dock = DockStyle.Fill;
g.BackgroundColor = bgCard;
g.BorderStyle = BorderStyle.FixedSingle;
g.EnableHeadersVisualStyles = false;
g.GridColor = borderCol;
g.RowHeadersVisible = false;
g.AllowUserToAddRows = false;
g.AllowUserToDeleteRows = false;
g.AllowUserToResizeRows = false;
g.ReadOnly = true;
g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
g.ColumnHeadersHeight = Sc(32);
g.RowTemplate.Height = Sc(28);
g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(38, 46, 61);
g.ColumnHeadersDefaultCellStyle.ForeColor = textPrimary;
g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(38, 46, 61);
g.DefaultCellStyle.BackColor = bgCard;
g.DefaultCellStyle.ForeColor = textPrimary;
g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(51, 88, 148);
g.DefaultCellStyle.SelectionForeColor = Color.White;
g.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(26, 31, 42);
return g;
}
private void SetTip(Control ctrl, string text)
{
    if (ctrl == null || ctrl.IsDisposed || string.IsNullOrEmpty(text)) return;
    if (uiTips == null)
    {
        uiTips = new ToolTip();
        uiTips.InitialDelay = 650;
        uiTips.AutoPopDelay = 12000;
        uiTips.ReshowDelay = 200;
        uiTips.ShowAlways = true;
        uiTips.UseAnimation = true;
        uiTips.UseFading = true;
    }
    uiTips.SetToolTip(ctrl, text);
}
private void AttachButtonTooltips()
{
    // Header
    SetTip(btnStartQueue, "Start downloading pending repos from repos.txt using your Settings.");
    SetTip(btnStopQueue, "Request a graceful stop of the active queue, verify, or cleanup run. Partial .part files are kept for resume.");
    SetTip(btnRefreshNow, "Immediately refresh Dashboard, Queue, and log views from cached data.");

    // Browse & Search HF
    SetTip(btnHfSearch, "Search Hugging Face models using the query, org, format filter, and sort order.");
    SetTip(btnHfInspect, "List every file, size, and LFS status inside the selected Hugging Face repo before queueing.");
    SetTip(btnHfQueueSelected, "Add all selected search results to repos.txt (duplicates are skipped).");
    SetTip(btnFavManage, "Open Manage Favorites to add, remove, reorder, or restore default org pills.");
    SetTip(btnFavLeft, "Scroll the favorite org pills left.");
    SetTip(btnFavRight, "Scroll the favorite org pills right.");

    // Queue / Repos
    SetTip(btnReloadRepos, "Force a fresh background SMB folder scan and reload repos.txt and completed.txt.");
    SetTip(btnMarkCompleted, "Manually add the selected repo(s) to completed.txt so the queue skips them.");
    SetTip(btnMarkPending, "Remove the selected repo(s) from completed.txt and clear any saved failure reason so they download again.");
    SetTip(btnResetFailed, "Clear Failed status and saved failure reasons (401/403, low disk, etc.) so those repos retry on the next run.");
    SetTip(btnVerifyPast, "Audit completed repos against Hugging Face. Choose Auto-Fix or Read-Only, then Deep (full re-hash) or Quick (90-day cache).");
    SetTip(btnCleanBackups, "Inspect .corrupt-* backups against .hfqm.json manifests and delete confirmed ones (suspect backups are never deleted).");
    SetTip(btnOpenRepoFolder, "Open the selected repo's local or NAS folder in Windows Explorer.");
    SetTip(btnRemoveRepo, "Remove the selected repo(s) from repos.txt (files on disk are not deleted).");
    SetTip(btnMoveTop, "Stage selected repo(s) at the top of the current view. Click Apply Order to write repos.txt.");
    SetTip(btnMoveUp, "Stage selected repo(s) up one row in the current view. Click Apply Order to write repos.txt.");
    SetTip(btnMoveDown, "Stage selected repo(s) down one row in the current view. Click Apply Order to write repos.txt.");
    SetTip(btnMoveBottom, "Stage selected repo(s) at the bottom of the current view. Click Apply Order to write repos.txt.");
    SetTip(btnApplyOrder, "Write the staged queue order to repos.txt. Any running queue picks it up cleanly as workers finish their current repo.");
    SetTip(btnRewriteOrder, "Sort and immediately rewrite all of repos.txt by cached GB size or parsed parameter size (unknowns placed last).");
    SetTip(btnFetchSizes, "Fetch byte sizes (api, usedStorage, tree, manifest/disk) and parameter counts (safetensors.total, name, base_model, tags) in one pass (~3 req/sec). Cached in repo_sizes.txt & repo_params.txt.");
    SetTip(btnCheckUpdates, "Check completed repos that have .hfqm.json manifests against Hugging Face to detect newer upstream commits (read-only).");
    SetTip(btnAddRepos, "Parse each line as owner/model (# comments ignored) and append new entries to repos.txt.");

    // Console Output
    SetTip(btnCopyConsole, "Copy the entire Console Output buffer to the clipboard.");
    SetTip(btnOpenConsoleLog, "Open the current console log in your default text editor. It is saved on this PC and mirrored to the share.");
    SetTip(btnVerifyLogSync, "Compare every console log file on this PC with its copy on the share (CRC32) and repair any difference by copying. Runs in the background.");
    SetTip(btnClearConsole, "Clear the on-screen Console Output view (does not erase the log files).");

    // Activity Log
    SetTip(btnRefreshLog, "Reload download_history.log from the Target Root folder.");
    SetTip(btnOpenLogFile, "Open download_history.log in your default text editor.");
    SetTip(btnClearLogView, "Clear the on-screen Activity Log view (does not erase download_history.log).");

    // Settings
    SetTip(btnBrowseRoot, "Choose a local or network folder to store downloaded models and queue files.");
    SetTip(btnTestShare, "Check whether the Target Root folder is reachable and writable right now.");
    SetTip(btnSaveSettings, "Save all settings to %APPDATA%\\HFQueueManager\\settings.ini and apply immediately.");
    SetTip(btnResetDefaults, "Reset settings to built-in defaults (keeps your saved dashboard collapse and word-wrap preferences).");
}
private Button CreateStyledButton(string text, Color back, int width, int height)
{
Button b = new Button();
b.Text = text;
b.Size = new Size(Sc(width), Sc(height));
b.BackColor = back;
b.ForeColor = Color.White;
b.FlatStyle = FlatStyle.Flat;
b.FlatAppearance.BorderSize = 0;
b.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
b.Cursor = Cursors.Hand;
return b;
}
private void AddSettingHint(Control parent, string text, int x, int y, int width, int height)
{
    Label lbl = new Label();
    lbl.Text = text;
    lbl.ForeColor = Color.FromArgb(148, 163, 184);
    lbl.Font = new Font("Segoe UI", 8f, FontStyle.Regular);
    lbl.UseMnemonic = false;
    lbl.Location = new Point(x, y);
    lbl.Size = new Size(width, height);
    lbl.AutoSize = false;
    parent.Controls.Add(lbl);
}
private void AddSettingLabel(Control parent, string text, int x, int y)
{
Label l = new Label();
l.Text = text;
l.ForeColor = textMuted;
l.AutoSize = true;
l.UseMnemonic = false;
l.Location = new Point(x, y);
parent.Controls.Add(l);
}
private NumericUpDown CreateNumeric(int x, int y, int min, int max, int val)
{
NumericUpDown n = new NumericUpDown();
n.Location = new Point(x, y);
n.Width = 130;
n.Minimum = min;
n.Maximum = max;
n.Value = val;
n.BackColor = bgInput;
n.ForeColor = textPrimary;
return n;
}
private void ApplySettingsToControls()
{
txtTargetRoot.Text = settings.TargetRoot;
numMaxParallel.Value = settings.MaxParallel;
numConnsPerRepo.Value = settings.ConnsPerRepo;
numMaxRetries.Value = settings.MaxRetries;
numRetryDelay.Value = settings.RetryDelaySeconds;
numShareWait.Value = settings.ShareWaitAttempts;
numRefreshSec.Value = settings.StatusRefreshSeconds;
chkAutoRefresh.Checked = settings.AutoRefreshStatus;
chkVerifyHashes.Checked = settings.VerifyHashes;
chkLogRedirects.Checked = settings.LogRedirects;
txtToken.Text = settings.ApiToken;
chkSaveToken.Checked = settings.SaveTokenLocally;
lblShareBadge.Text = settings.TargetRoot;
}
private void UpdateToolDiagnostics()
{
ResolveTools();
string tokenEnv = string.IsNullOrEmpty(settings.GetEffectiveToken()) ? "Not set" : "Configured";
StringBuilder sb = new StringBuilder();
sb.AppendLine("curl.exe     : " + (string.IsNullOrEmpty(curlPath) ? "NOT FOUND" : curlPath));
sb.AppendLine("HF Token     : " + tokenEnv + "   |   Lock file: " + lockFilePath);
lblToolStatus.Text = sb.ToString();
}
// ---- UI action log ---------------------------------------------------------------------------------------------
// Every button press, checkbox toggle, dropdown change and tab switch is written to the console log as "[UI] ...",
// together with who stopped or closed a running operation. Values typed into text boxes (such as the token) are never logged.
private void LogUi(string message)
{
try { AppendConsoleLine("SYSTEM", "[UI] " + message); } catch { }
}
private static string UiLabel(Control c)
{
string t = (c.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
if (t.Length > 60) t = t.Substring(0, 60) + "...";
if (t.Length == 0) t = string.IsNullOrEmpty(c.Name) ? c.GetType().Name : c.Name;
return t;
}
private void HookUiLogging(Control root)
{
foreach (Control c in root.Controls)
{
Control ctl = c;
Button b = ctl as Button;
CheckBox cb = ctl as CheckBox;
ComboBox combo = ctl as ComboBox;
TabControl tc = ctl as TabControl;
if (b != null)
{
b.Click += delegate { LogUi("Button clicked: " + UiLabel(b)); };
}
else if (cb != null)
{
cb.CheckedChanged += delegate { LogUi("Checkbox '" + UiLabel(cb) + "' set to " + (cb.Checked ? "ON" : "OFF")); };
}
else if (combo != null)
{
combo.SelectedIndexChanged += delegate { LogUi("Dropdown changed: " + (combo.Name.Length > 0 ? combo.Name : "list") + " = " + Convert.ToString(combo.SelectedItem)); };
}
else if (tc != null)
{
tc.SelectedIndexChanged += delegate { LogUi("Tab selected: " + (tc.SelectedTab != null ? tc.SelectedTab.Text : "?")); };
}
if (ctl.HasChildren) HookUiLogging(ctl);
}
}
private void WireEvents()
{
// Subscribed first, so each click is logged before the action it triggers.
HookUiLogging(this);
this.FormClosed += delegate { try { ConsoleLogService svcRef = consoleLog; if (svcRef != null) svcRef.Shutdown(3000); } catch { } };
btnStartQueue.Click += delegate { StartQueue(); };
btnStopQueue.Click += delegate { StopQueue(); };
btnRefreshNow.Click += delegate { InvalidateFolderScanCache(); TriggerFolderScan(true); TriggerStatusRefresh(); };
// Browse & Search HF events
btnHfSearch.Click += delegate { SearchHuggingFace(); };
txtHfQuery.KeyDown += delegate(object s, KeyEventArgs e)
{
if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SearchHuggingFace(); }
};
txtHfAuthor.KeyDown += delegate(object s, KeyEventArgs e)
{
if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SearchHuggingFace(); }
};
cmbHfFilter.SelectedIndexChanged += delegate { SearchHuggingFace(); };
cmbHfSort.SelectedIndexChanged += delegate { SearchHuggingFace(); };
btnHfQueueSelected.Click += delegate { QueueSelectedSearchResults(); };
btnHfInspect.Click += delegate { InspectSelectedSearchResult(); };
gridHfResults.CellDoubleClick += delegate(object senderX, DataGridViewCellEventArgs ea)
{
    if (ea.RowIndex >= 0 && ea.ColumnIndex >= 0)
    {
        string dcName = gridHfResults.Columns[ea.ColumnIndex].Name;
        if (dcName == "Fav" || dcName == "Info") return;
    }
    InspectSelectedSearchResult();
};
// Console Output events
btnClearConsole.Click += delegate
{
lock (consoleLock)
{
consoleBuffer.Clear();
consolePendingLines.Clear();
consoleNeedsFullRebuild = false;
}
txtConsoleOut.Clear();
};
btnCopyConsole.Click += delegate
{
try
{
string text = txtConsoleOut.Text;
if (!string.IsNullOrEmpty(text)) Clipboard.SetText(text);
}
catch { }
};
btnOpenConsoleLog.Click += delegate { OpenConsoleLogFile(); };
chkConsoleAutoScroll.CheckedChanged += delegate
{
    if (chkConsoleAutoScroll.Checked) ScrollToBottomLeft(txtConsoleOut);
};
chkConsoleWrap.CheckedChanged += delegate
{
    txtConsoleOut.WordWrap = chkConsoleWrap.Checked;
    settings.ConsoleWordWrap = chkConsoleWrap.Checked;
    try { settings.Save(); } catch (Exception ex) { AppendConsoleLine("SYSTEM", "[WARN] Could not save wrap setting: " + ex.Message); }
    if (chkConsoleAutoScroll.Checked) ScrollToBottomLeft(txtConsoleOut);
};
this.Shown += delegate
{
ApplySafeSplit(dashSplitTop, 60, 140, Sc(148));
ApplySafeSplit(dashSplitBottom, 70, 70, 210);
ApplyDashCollapse();
ApplySafeSplit(queueSplit, 120, 80, 360);
};
tabs.SelectedIndexChanged += delegate
{
ApplySafeSplit(dashSplitTop, 60, 140, Sc(148));
ApplySafeSplit(dashSplitBottom, 70, 70, 210);
ApplyDashCollapse();
ApplySafeSplit(queueSplit, 120, 80, 360);
};
// Queue events
txtRepoFilter.TextChanged += delegate { RenderRepoGrid(); };
gridRepos.ColumnHeaderMouseClick += delegate
{
    repoSortSuppressed = false;
    if (queueOrderDirty)
    {
        queueOrderDirty = false;
        pendingRepoOrder = null;
        UpdateApplyOrderButton();
        AppendConsoleLine("SYSTEM", "[DEBUG] Column sort replaced staged manual order.");
    }
};
btnReloadRepos.Click += delegate { InvalidateFolderScanCache(); TriggerFolderScan(true); TriggerStatusRefresh(); };
btnAddRepos.Click += delegate { AddReposFromInput(); };
btnRemoveRepo.Click += delegate { RemoveSelectedRepos(); };
btnMoveTop.Click += delegate { MoveSelectedRepos("top"); };
btnMoveUp.Click += delegate { MoveSelectedRepos("up"); };
btnMoveDown.Click += delegate { MoveSelectedRepos("down"); };
btnMoveBottom.Click += delegate { MoveSelectedRepos("bottom"); };
btnApplyOrder.Click += delegate { ApplyPendingQueueOrder(); };
btnRewriteOrder.Click += delegate { rewriteOrderMenu.Show(btnRewriteOrder, new Point(0, btnRewriteOrder.Height)); };
btnFetchSizes.Click += delegate { ToggleFetchSizes(false); };
btnCheckUpdates.Click += delegate { ToggleCheckUpdates(); };
btnMarkCompleted.Click += delegate { UpdateSelectedRepoCompletion(true); };
btnMarkPending.Click += delegate { UpdateSelectedRepoCompletion(false); };
btnResetFailed.Click += delegate { ResetFailedStates(); };
btnVerifyPast.Click += delegate { StartVerifyPastCompleted(); };
btnCleanBackups.Click += delegate { StartCleanCorruptBackups(); };
btnOpenRepoFolder.Click += delegate { OpenSelectedRepoFolder(); };
// Log events
cmbLogFilter.SelectedIndexChanged += delegate { RenderFullLog(); };
btnRefreshLog.Click += delegate { TriggerStatusRefresh(); };
btnOpenLogFile.Click += delegate { OpenLogFile(); };
btnClearLogView.Click += delegate { txtFullLog.Clear(); };
// Settings events
chkShowToken.CheckedChanged += delegate { txtToken.UseSystemPasswordChar = !chkShowToken.Checked; };
btnBrowseRoot.Click += delegate { BrowseTargetRoot(); };
btnTestShare.Click += delegate { TestTargetPath(); };
btnSaveSettings.Click += delegate { SaveSettingsFromUi(); };
btnResetDefaults.Click += delegate
{
string keepFavorites = settings.FavoriteOrgs;
string keepDash = settings.DashCollapsed;
bool keepWrap = settings.ConsoleWordWrap;
settings = new AppSettings();
settings.FavoriteOrgs = keepFavorites;
settings.DashCollapsed = keepDash;
settings.ConsoleWordWrap = keepWrap;
ApplySettingsToControls();
settings.Save();
UpdateToolDiagnostics();
MessageBox.Show("Settings reset to defaults.", "HF Queue Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
};
FormClosing += OnFormClosing;
}
private void OnFormClosing(object sender, FormClosingEventArgs e)
{
if (isQueueRunning && !closeAfterStop && !forceClose)
{
LogUi("Window close requested (" + e.CloseReason + ") while an operation is running");
}
bool urgent = (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing);
if (!forceClose && isQueueRunning)
{
if (urgent)
{
// The OS will not wait for us: request the stop and continue closing.
StopQueue();
}
else
{
if (closeAfterStop)
{
// Already waiting for workers to drain; keep the window open until they have.
e.Cancel = true;
return;
}
DialogResult res = MessageBox.Show(
"An operation (queue, verify or backup clean) is still running. Stop it and exit?\n\nThe window will close as soon as the workers have stopped (at most " + CloseWatchdogSeconds + " seconds).",
"Confirm Exit",
MessageBoxButtons.YesNo,
MessageBoxIcon.Warning);
LogUi("Exit confirmation answered: " + res);
if (res == DialogResult.No)
{
e.Cancel = true;
return;
}
closeAfterStop = true;
closeRequestedUtc = DateTime.UtcNow;
e.Cancel = true;
StopQueue();
if (closeWatchTimer == null)
{
closeWatchTimer = new System.Windows.Forms.Timer();
closeWatchTimer.Interval = 250;
closeWatchTimer.Tick += CloseWatchTick;
}
closeWatchTimer.Start();
return;
}
}
if (closeWatchTimer != null)
{
closeWatchTimer.Stop();
closeWatchTimer.Dispose();
closeWatchTimer = null;
}
refreshTimer.Stop();
liveUiTimer.Stop();
if (activeRowFont != null)
{
activeRowFont.Dispose();
activeRowFont = null;
}
// Graceful close: the workers have stopped, so release the single-instance lock.
// Forced close (watchdog timeout or OS shutdown) with work still running: keep the lock. Releasing or even closing our
// semaphore handle would free the name while a stuck worker may still be writing; the OS releases it when the process ends.
if (isQueueRunning)
{
StartHardExitBackstop();
}
else
{
RemoveLockFile();
}
}
// Safety net for a forced close: if a worker is blocked in uninterruptible I/O and the process has not exited normally,
// terminate it after a few seconds. Background thread, so it never keeps a healthy process alive.
private void StartHardExitBackstop()
{
try
{
Thread backstop = new Thread(delegate()
{
try
{
Thread.Sleep(5000);
Process.GetCurrentProcess().Kill();
}
catch { }
});
backstop.IsBackground = true;
backstop.Start();
}
catch { }
}
private void CloseWatchTick(object sender, EventArgs e)
{
if (!isQueueRunning)
{
closeWatchTimer.Stop();
Close();
return;
}
double waited = (DateTime.UtcNow - closeRequestedUtc).TotalSeconds;
if (waited >= CloseWatchdogSeconds)
{
// A worker is stuck (for example blocked SMB I/O). Exit anyway; .part files resume on the next run.
closeWatchTimer.Stop();
forceClose = true;
Close();
return;
}
Text = "HF Queue Manager v" + Program.AppVersion + " - stopping, exiting in up to " + ((int)Math.Ceiling(CloseWatchdogSeconds - waited)) + "s...";
}
private void SafeBeginInvoke(Action action)
{
if (IsDisposed || !IsHandleCreated) return;
try
{
BeginInvoke(action);
}
catch (ObjectDisposedException) { }
catch (InvalidOperationException) { }
}
// --- LIVE CONSOLE & ACTIVE PROGRESS BARS ---
private static readonly Regex HfTokenRegex = new Regex(@"hf_[A-Za-z0-9]{6,}", RegexOptions.Compiled);
private void AppendConsoleLine(string repoPrefix, string rawLine)
{
if (string.IsNullOrWhiteSpace(rawLine)) return;
string line = HfTokenRegex.Replace(rawLine.Trim(), "hf_***REDACTED***");
// Update per-worker progress bar if line contains percentage/file progress
Match pm = PctRegex.Match(line);
if (pm.Success)
{
double pctVal;
if (double.TryParse(pm.Groups[1].Value, out pctVal))
{
int pct = Math.Max(0, Math.Min(100, (int)Math.Round(pctVal)));
string speedInfo = "";
Match sm = SpeedRegex.Match(line);
if (sm.Success) speedInfo = sm.Groups[1].Value;
string fileHint = "";
int idxBracket = line.IndexOf('[');
if (idxBracket > 0)
{
fileHint = line.Substring(0, idxBracket).Trim();
int slashIdx = fileHint.LastIndexOf('/');
if (slashIdx >= 0 && slashIdx < fileHint.Length - 1)
{
fileHint = fileHint.Substring(slashIdx + 1);
}
}
lock (activeProgLock)
{
ActiveDownloadProgress prog;
if (!activeDownloads.TryGetValue(repoPrefix, out prog))
{
prog = new ActiveDownloadProgress { Repo = repoPrefix };
activeDownloads[repoPrefix] = prog;
}
prog.Percent = pct;
if (!string.IsNullOrEmpty(fileHint)) prog.CurrentFile = fileHint;
if (!string.IsNullOrEmpty(speedInfo)) prog.SpeedAndSize = speedInfo;
activeProgDirty = true;
}
}
}
string formatted = "[" + DateTime.Now.ToString("HH:mm:ss") + "] [" + repoPrefix + "] " + line;
lock (consoleLock)
{
consoleBuffer.Enqueue(formatted);
bool trimmed = false;
while (consoleBuffer.Count > 3000)
{
consoleBuffer.Dequeue();
trimmed = true;
}
if (trimmed)
{
consoleNeedsFullRebuild = true;
consolePendingLines.Clear();
}
else
{
consolePendingLines.Add(formatted);
}
consoleDirty = true;
}
AppendConsoleToFile(formatted);
}
private ConsoleLogService GetConsoleLog()
{
ConsoleLogService s = consoleLog;
if (s != null) return s;
lock (consoleLogInitLock)
{
if (consoleLog == null)
{
string dir = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HFQueueManager"), "logs");
consoleLog = new ConsoleLogService(
dir,
delegate { return settings != null ? settings.TargetRoot : null; },
delegate(string message) { try { AppendConsoleLine("SYSTEM", "[LOGSYNC] " + message); } catch { } });
}
return consoleLog;
}
}
// Console lines go to a queue; a writer thread saves them locally and a separate sync thread mirrors them to the share.
private void AppendConsoleToFile(string formattedLine)
{
if (string.IsNullOrEmpty(formattedLine)) return;
try { GetConsoleLog().Enqueue(formattedLine); } catch { }
}
// The log mirror lives in <TargetRoot>\_hfqm_logs; it is not an organization folder.
private static bool IsReservedRootName(string name)
{
return name != null && name.StartsWith("_hfqm", StringComparison.OrdinalIgnoreCase);
}
private void UpdateLogSyncLabel()
{
try
{
ConsoleLogService s = consoleLog;
if (s == null || lblConsoleInfo == null) return;
string text = s.StatusText;
if (text == lastLogSyncLabel) return;
lastLogSyncLabel = text;
lblConsoleInfo.Text = text;
lblConsoleInfo.ForeColor = text.IndexOf("in sync", StringComparison.Ordinal) >= 0 ? accentGreen : accentAmber;
}
catch { }
}
private void VerifyLogSyncNow()
{
try
{
AppendConsoleLine("SYSTEM", "[LOGSYNC] full verify requested: comparing every log file on this PC with the share by CRC32...");
GetConsoleLog().RequestVerify();
}
catch { }
}
private readonly HashSet<SplitContainer> splitsApplied = new HashSet<SplitContainer>();
private void ApplySafeSplit(SplitContainer sc, int min1, int min2, int desiredDist)
{
if (sc == null || sc.IsDisposed || splitsApplied.Contains(sc)) return;
try
{
int total = sc.Orientation == Orientation.Horizontal ? sc.ClientSize.Height : sc.ClientSize.Width;
int maxAvail = total - sc.SplitterWidth;
if (maxAvail <= min1 + min2 + 10) return;
sc.Panel1MinSize = 0;
sc.Panel2MinSize = 0;
int clamped = Math.Max(min1, Math.Min(desiredDist, maxAvail - min2));
sc.SplitterDistance = clamped;
sc.Panel1MinSize = min1;
sc.Panel2MinSize = min2;
splitsApplied.Add(sc);
}
catch { }
}
private void OpenConsoleLogFile()
{
try
{
string logPath = GetConsoleLog().CurrentLocalPath;
if (!File.Exists(logPath))
{
MessageBox.Show("Console log file has not been created yet:\n" + logPath, "No Log File", MessageBoxButtons.OK, MessageBoxIcon.Information);
return;
}
Process.Start("notepad.exe", logPath);
}
catch (Exception ex)
{
MessageBox.Show("Could not open console log: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}

private void StartCleanCorruptBackups()
{
    if (isQueueRunning)
    {
        MessageBox.Show("Stop the running queue before cleaning .corrupt-* backup files.", "Queue Busy", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
    }
    string root = settings.TargetRoot;
    if (!Directory.Exists(root))
    {
        MessageBox.Show("Target directory is not reachable:\n" + root, "Clean Backups", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
    }
    if (!AcquireLockFile()) return;
    isQueueRunning = true;
    btnStartQueue.Enabled = false;
    btnVerifyPast.Enabled = false;
    btnCleanBackups.Enabled = false;
    btnStopQueue.Enabled = true;
    SetQueueStateBadge("SCANNING BAK", accentBlue);
    ReplaceQueueCts();
    CancellationToken cancel = queueCts.Token;
    Task.Run(delegate
    {
        List<Tuple<string, long>> deletable = new List<Tuple<string, long>>();
        Dictionary<string, string> bakBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long deletableBytes = 0;
        int orphanCount = 0;
        long orphanBytes = 0;
        try
        {
            DirectoryInfo di = new DirectoryInfo(root);
            foreach (FileInfo fi in di.EnumerateFiles("*.corrupt-*", SearchOption.AllDirectories))
            {
                if (cancel.IsCancellationRequested) break;
                try
                {
                    string bakName = fi.Name;
                    int markerIdx = bakName.LastIndexOf(".corrupt-", StringComparison.OrdinalIgnoreCase);
                    if (markerIdx <= 0) continue;
                    string basePath = Path.Combine(fi.DirectoryName, bakName.Substring(0, markerIdx));
                    long fLen = fi.Length;
if (File.Exists(basePath))
{
deletable.Add(Tuple.Create(fi.FullName, fLen));
deletableBytes += fLen;
bakBase[fi.FullName] = basePath;
}
                    else
                    {
                        orphanCount++;
                        orphanBytes += fLen;
                    }
                }
                catch { }
            }
            if (cancel.IsCancellationRequested) return;
            double deletableGB = deletableBytes / (1024.0 * 1024.0 * 1024.0);
            double orphanGB = orphanBytes / (1024.0 * 1024.0 * 1024.0);
            if (deletable.Count == 0)
            {
                string msg = (orphanCount > 0)
                    ? ("No eligible backups found (no backup has an existing replacement file).\nSkipped " + orphanCount + " orphan backup(s) (" + orphanGB.ToString("0.00") + " GB) whose repaired base file does not exist yet.")
                    : ("No .corrupt-* backup files were found under:\n" + root);
                SafeBeginInvoke(new Action(delegate
                {
                    if (!IsClosingNow) MessageBox.Show(msg, "Clean Backups", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }));
                return;
            }
            // Classify each backup against the repo manifest (.hfqm.json): the replacement file is hashed and compared with the
// hash recorded by a verified run. Only a match counts as "confirmed". No manifest, a size-only entry or an unsupported
// hash type is "unconfirmed". A hash that does not match is "suspect" and is never deleted.
List<Tuple<string, long>> confirmedList = new List<Tuple<string, long>>();
List<Tuple<string, long>> unconfirmedList = new List<Tuple<string, long>>();
int suspectCount = 0;
Dictionary<string, Dictionary<string, object>> manifestCache = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
Dictionary<string, string> baseVerdict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
SetQueueStateBadge("CHECKING BAK", accentBlue);
int bakIdx = 0;
foreach (Tuple<string, long> d in deletable)
{
if (cancel.IsCancellationRequested) break;
bakIdx++;
string basePath = bakBase[d.Item1];
string verdict;
if (!baseVerdict.TryGetValue(basePath, out verdict))
{
verdict = "unconfirmed";
try
{
string rel = basePath.Substring(root.Length).TrimStart('\\', '/');
string[] segs = rel.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
if (segs.Length >= 3)
{
string repoDir = Path.Combine(Path.Combine(root, segs[0]), segs[1]);
Dictionary<string, object> man;
if (!manifestCache.TryGetValue(repoDir, out man))
{
man = ReadManifest(repoDir);
manifestCache[repoDir] = man;
}
if (man != null && man.ContainsKey("files") && man["files"] is System.Collections.IList)
{
string relInRepo = string.Join("/", segs, 2, segs.Length - 2);
foreach (object fo in (System.Collections.IList)man["files"])
{
Dictionary<string, object> fe = fo as Dictionary<string, object>;
if (fe == null || !fe.ContainsKey("path")) continue;
if (!string.Equals(Convert.ToString(fe["path"]), relInRepo, StringComparison.Ordinal)) continue;
string level = fe.ContainsKey("verified") ? Convert.ToString(fe["verified"]) : "";
string mHash = fe.ContainsKey("hash") ? Convert.ToString(fe["hash"]) : "";
long mSize = -1;
if (fe.ContainsKey("size") && fe["size"] != null) { try { mSize = Convert.ToInt64(fe["size"]); } catch { mSize = -1; } }
if (level == "hash" && !string.IsNullOrEmpty(mHash))
{
long baseLen = new FileInfo(basePath).Length;
if (mSize >= 0 && baseLen != mSize)
{
verdict = "suspect";
}
else
{
AppendConsoleLine("SYSTEM", "[CLEAN] Checking " + relInRepo + " against manifest (" + bakIdx + "/" + deletable.Count + ")...");
HashResult hr = VerifyFileHash(basePath, mHash, Convert.ToString(fe.ContainsKey("hashType") ? fe["hashType"] : "") == "sha256", cancel);
verdict = (hr == HashResult.Verified) ? "confirmed" : (hr == HashResult.Mismatch ? "suspect" : "unconfirmed");
}
}
break;
}
}
}
}
catch (OperationCanceledException) { break; }
catch { verdict = "unconfirmed"; }
baseVerdict[basePath] = verdict;
}
if (verdict == "confirmed") confirmedList.Add(d);
else if (verdict == "suspect") { suspectCount++; AppendConsoleLine("SYSTEM", "[CLEAN] KEEPING backup (replacement does not match the manifest): " + d.Item1); }
else unconfirmedList.Add(d);
}
if (cancel.IsCancellationRequested) return;
long confirmedBytes = 0;
foreach (Tuple<string, long> c1 in confirmedList) confirmedBytes += c1.Item2;
long unconfirmedBytes = 0;
foreach (Tuple<string, long> u1 in unconfirmedList) unconfirmedBytes += u1.Item2;
int chosen = 0; // 0 = cancel, 1 = confirmed only, 2 = confirmed + unconfirmed
ManualResetEvent doneEvt = new ManualResetEvent(false);
SafeBeginInvoke(new Action(delegate
{
string prompt = "Found " + deletable.Count + " backup(s) whose replacement file exists (" + deletableGB.ToString("0.00") + " GB):\n" +
"  - " + confirmedList.Count + " confirmed against the manifest hash (" + (confirmedBytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB)\n" +
"  - " + unconfirmedList.Count + " not confirmable: no manifest, size-only, or unsupported hash (" + (unconfirmedBytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB)\n" +
"  - " + suspectCount + " kept: replacement does not match its manifest\n";
if (orphanCount > 0)
{
prompt += "Skipped " + orphanCount + " orphan backup(s) (" + orphanGB.ToString("0.00") + " GB) whose repaired file does not exist yet.\n";
}
prompt += "\nYes = delete only the confirmed backups (recommended)\nNo = delete confirmed AND not-confirmable backups\nCancel = delete nothing\n\nTip: run Verify Past first to create manifests so more backups become confirmable.";
DialogResult dr = MessageBox.Show(prompt, "Clean Corrupt Backups", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button3);
chosen = (dr == DialogResult.Yes) ? 1 : (dr == DialogResult.No ? 2 : 0);
doneEvt.Set();
}));
doneEvt.WaitOne();
doneEvt.Dispose();
if (chosen == 0) return;
deletable = new List<Tuple<string, long>>(confirmedList);
if (chosen == 2) deletable.AddRange(unconfirmedList);
if (deletable.Count == 0)
{
AppendConsoleLine("SYSTEM", "[CLEAN] Nothing to delete for that choice.");
return;
}
            int deleted = 0;
            long deletedBytes = 0;
            int failed = 0;
            long failedBytes = 0;
            foreach (Tuple<string, long> entry in deletable)
            {
                if (cancel.IsCancellationRequested) break;
                try
                {
                    File.Delete(entry.Item1);
                    deleted++;
                    deletedBytes += entry.Item2;
                }
                catch (Exception delEx)
                {
                    failed++;
                    failedBytes += entry.Item2;
                    AppendConsoleLine("SYSTEM", "[CLEAN] Failed to delete " + entry.Item1 + ": " + delEx.Message);
                }
            }
            double deletedGB = deletedBytes / (1024.0 * 1024.0 * 1024.0);
            double failedGB = failedBytes / (1024.0 * 1024.0 * 1024.0);
            string summary = (cancel.IsCancellationRequested ? "Stopped early: " : "") + "Deleted " + deleted + " backup file(s) (" + deletedGB.ToString("0.00") + " GB)" +
                (failed > 0 ? (", " + failed + " failed (" + failedGB.ToString("0.00") + " GB)") : "") +
                (orphanCount > 0 ? (", " + orphanCount + " orphan(s) kept (" + orphanGB.ToString("0.00") + " GB)") : "") + ".";
            AppendConsoleLine("SYSTEM", "[CLEAN] " + summary);
            SafeBeginInvoke(new Action(delegate
            {
                InvalidateFolderScanCache();
                TriggerFolderScan(true);
                if (!IsClosingNow) MessageBox.Show(summary, "Clean Backups", MessageBoxButtons.OK, failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }));
        }
        catch (Exception ex)
        {
            AppendConsoleLine("SYSTEM", "[CLEAN] Error scanning backups: " + ex.Message);
        }
        finally
        {
            RemoveLockFile();
            isQueueRunning = false;
            SafeBeginInvoke(new Action(delegate
            {
                btnStartQueue.Enabled = true;
                btnVerifyPast.Enabled = true;
                btnCleanBackups.Enabled = true;
                btnStopQueue.Enabled = false;
                SetQueueStateBadge("IDLE", bgCard);
            }));
        }
    });
}
private void StartVerifyPastCompleted()
{
    if (isQueueRunning)
    {
        MessageBox.Show("Stop the running queue (or wait for it to finish) before verifying past downloads.", "Queue Busy", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
    }
    if (!Directory.Exists(settings.TargetRoot))
    {
        MessageBox.Show("Target directory is not reachable:\n" + settings.TargetRoot, "Verify Past", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
    }
    List<string> completedAll = ReadCleanLines(CompletedFile, false);
    HashSet<string> completedSet = new HashSet<string>(completedAll, StringComparer.OrdinalIgnoreCase);
    List<string> targets = new List<string>();
    if (gridRepos != null && gridRepos.SelectedRows.Count > 0)
    {
        foreach (DataGridViewRow row in gridRepos.SelectedRows)
        {
            string r = Convert.ToString(row.Cells["Repo"].Value);
            if (!string.IsNullOrEmpty(r) && completedSet.Contains(r) && !targets.Contains(r))
            {
                targets.Add(r);
            }
        }
    }
    string scopeLabel;
    if (targets.Count > 0)
    {
        scopeLabel = targets.Count + " selected completed repo(s)";
    }
    else
    {
        targets = new List<string>(completedAll);
        scopeLabel = targets.Count + " completed repo(s) in completed.txt";
    }
    if (targets.Count == 0)
    {
        MessageBox.Show("No completed repositories found to verify.", "Verify Past", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
    }
    DialogResult modeChoice = MessageBox.Show(
        "Verify " + scopeLabel + " against Hugging Face (?blobs=true) using SHA-256 (LFS) and Git Blob SHA-1 (non-LFS)?\n\n" +
        "YES = Auto-Fix (rename corrupt files to .corrupt-<timestamp> & remove failed repos from completed.txt so Start Queue repairs them)\n" +
        "NO = Read-Only Report (log missing/corrupt files without changing anything)\n" +
        "CANCEL = Abort",
        "Verify Past Downloads",
        MessageBoxButtons.YesNoCancel,
        MessageBoxIcon.Question);
    if (modeChoice == DialogResult.Cancel) return;
    bool autoFix = (modeChoice == DialogResult.Yes);
bool verifyHashesPre = (chkVerifyHashes != null) ? chkVerifyHashes.Checked : settings.VerifyHashes;
bool deepVerify = true;
if (verifyHashesPre)
{
    DialogResult depthChoice = MessageBox.Show(
        "Deep verify (recommended)?\n\n" +
        "YES = Deep: re-hash every file and ignore the verified-file cache. Slow on a big archive, but it is the only way to catch silent corruption on the NAS (a damaged file usually keeps its size and date).\n" +
        "NO = Quick: skip re-hashing files whose size and modified time still match a hash-verified manifest entry (entries older than 90 days are always re-hashed).\n" +
        "CANCEL = Abort",
        "Verify depth",
        MessageBoxButtons.YesNoCancel,
        MessageBoxIcon.Question,
        MessageBoxDefaultButton.Button1);
    if (depthChoice == DialogResult.Cancel) return;
    deepVerify = (depthChoice == DialogResult.Yes);
}
    bool verifyHashes = (chkVerifyHashes != null) ? chkVerifyHashes.Checked : settings.VerifyHashes;
    string apiToken = settings.GetEffectiveToken();
    string targetRoot = settings.TargetRoot;

    if (!AcquireLockFile()) return;
    isQueueRunning = true;
    ReplaceQueueCts();
    CancellationToken cancel = queueCts.Token;
    btnStartQueue.Enabled = false;
    btnStopQueue.Enabled = true;
    btnVerifyPast.Enabled = false;
    SetQueueStateBadge("VERIFYING", accentBlue);
    AppendConsoleLine("SYSTEM", "[VERIFY] === Starting verification of " + scopeLabel + " (autoFix=" + autoFix + ", hashVerify=" + verifyHashes + ", deep=" + deepVerify + ") ===");

    Task.Run(delegate
    {
        int okCount = 0;
        int issueCount = 0;
        int errorCount = 0;
        int manifestsWritten = 0;
        List<string> badRepos = new List<string>();
        try
        {
            Dictionary<string, string> orgMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in Directory.GetDirectories(targetRoot))
            {
                string name = Path.GetFileName(dir);
if (IsReservedRootName(name)) continue;
                if (!orgMap.ContainsKey(name)) orgMap[name] = name;
            }
            for (int rIdx = 0; rIdx < targets.Count; rIdx++)
            {
                if (cancel.IsCancellationRequested) break;
                string repo = targets[rIdx];
                string[] parts = repo.Split(new char[] { '/' }, 2);
                string orgDir = (parts.Length == 2 && orgMap.ContainsKey(parts[0])) ? orgMap[parts[0]] : (parts.Length == 2 ? parts[0] : repo);
                string modelDir = (parts.Length == 2) ? parts[1] : repo;
                string destDir = Path.Combine(Path.Combine(targetRoot, orgDir), modelDir);

                AppendConsoleLine("VERIFY", "(" + (rIdx + 1) + "/" + targets.Count + ") Checking " + repo + "...");
                int missing = 0;
                int sizeBad = 0;
                int hashBad = 0;
                bool repoOk = true;
                int vCacheHits = 0;
int vHashedCount = 0;
long vTotalHashedBytes = 0;
double vTotalHashSec = 0;
                try
                {
                    if (!Directory.Exists(destDir))
                    {
                        AppendConsoleLine(repo, "[VERIFY] Folder missing: " + destDir);
                        repoOk = false;
                        missing = -1;
                    }
                    else
                    {
                        string apiUri = HfHost + "/api/models/" + EncodeRepoId(repo) + "?blobs=true";
                        string json = HfApiGetString(apiUri, apiToken, 30000, cancel);
                        Dictionary<string, object> meta = ParseJsonObject(json);
                        System.Collections.IList siblings = ExtractSiblingsList(meta);
                        if (siblings == null || siblings.Count == 0)
                        {
                            AppendConsoleLine(repo, "[VERIFY] HF API returned empty or unreadable siblings list.");
                            errorCount++;
                            continue;
                        }
                        List<ManifestEntry> vEntries = new List<ManifestEntry>();
Dictionary<string, ManifestEntry> vCache = (verifyHashes && !deepVerify) ? BuildVerifiedCache(ReadManifest(destDir)) : new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
string vCommit = meta.ContainsKey("sha") ? Convert.ToString(meta["sha"]) : "";
foreach (object sibObj in siblings)
                        {
                            if (cancel.IsCancellationRequested) break;
                            Dictionary<string, object> sib = sibObj as Dictionary<string, object>;
                            if (sib == null || !sib.ContainsKey("rfilename")) continue;
                            string relPath = Convert.ToString(sib["rfilename"]);
                            if (string.IsNullOrEmpty(relPath)) continue;
                            bool isLfs;
                            string expectedHash;
                            long expectedSize;
                            ExtractBlobMeta(sib, out isLfs, out expectedHash, out expectedSize);
                            string hashLabel = isLfs ? "SHA-256" : "Git-SHA1";
                            string outFile = SafeCombineRelative(destDir, relPath);
                            if (!File.Exists(outFile))
                            {
                                missing++;
                                repoOk = false;
                                AppendConsoleLine(repo, "[VERIFY] MISSING: " + relPath);
                                continue;
                            }
                            long localSize = -1;
                            try { localSize = new FileInfo(outFile).Length; } catch { localSize = -1; }
                            if (expectedSize >= 0 && localSize != expectedSize)
                            {
                                sizeBad++;
                                repoOk = false;
                                AppendConsoleLine(repo, "[VERIFY] SIZE MISMATCH: " + relPath + " (" + localSize + " vs " + expectedSize + ")");
                                if (autoFix && localSize > expectedSize)
                                {
                                    try { RenameCorruptFile(outFile); } catch { }
                                }
                                continue;
                            }
                            bool fileOk = true;
string vLevel = "size";
long vHashedTicks = 0;
if (verifyHashes)
{
if (TryUseVerifiedCache(vCache, relPath, localSize, outFile, isLfs, expectedHash))
{
vLevel = "hash";
vHashedTicks = CachedHashedTicks(vCache, relPath);
vCacheHits++;
}
else
{
HashResult hr;
long vHBytes = 0;
double vHSec = 0;
try { hr = HashFileWithDiag(repo, outFile, relPath, expectedHash, isLfs, "Verifying", true, cancel, out vHBytes, out vHSec); }
catch (OperationCanceledException) { break; }
if (hr == HashResult.Verified || hr == HashResult.Mismatch) { vHashedCount++; vTotalHashedBytes += vHBytes; vTotalHashSec += vHSec; }
if (hr == HashResult.Mismatch)
{
hashBad++;
repoOk = false;
fileOk = false;
string actionNote = "";
if (autoFix)
{
try { RenameCorruptFile(outFile); actionNote = " (renamed to .corrupt)"; } catch { }
}
AppendConsoleLine(repo, "[VERIFY] " + hashLabel + " MISMATCH: " + relPath + actionNote);
}
else if (hr == HashResult.Missing)
{
missing++;
repoOk = false;
fileOk = false;
AppendConsoleLine(repo, "[VERIFY] MISSING (vanished while being hashed): " + relPath);
}
else if (hr == HashResult.Unsupported || hr == HashResult.NoHash)
{
AppendConsoleLine(repo, "[WARN] [VERIFY] " + relPath + ": " + hr + " (size-checked only).");
}
else if (hr == HashResult.Verified)
{
vLevel = "hash";
vHashedTicks = DateTime.UtcNow.Ticks;
}
}
}
if (fileOk)
{
AddManifestEntry(vEntries, relPath, outFile, isLfs, expectedHash, vLevel, vHashedTicks);
}
}
if (repoOk && !cancel.IsCancellationRequested && vEntries.Count > 0)
{
Dictionary<string, object> oldMan = ReadManifest(destDir);
string oldCommit = (oldMan != null && oldMan.ContainsKey("commit")) ? Convert.ToString(oldMan["commit"]) : "";
if (WriteManifest(repo, destDir, vCommit, vEntries, verifyHashes))
{
manifestsWritten++;
string shortOld = oldCommit.Length > 7 ? oldCommit.Substring(0, 7) : oldCommit;
string shortNew = vCommit.Length > 7 ? vCommit.Substring(0, 7) : vCommit;
if (oldMan == null)
{
AppendConsoleLine(repo, "[VERIFY] Manifest created (" + vEntries.Count + " files, commit " + shortNew + ").");
}
else if (oldCommit != vCommit)
{
AppendConsoleLine(repo, "[VERIFY] Manifest refreshed: commit " + shortOld + " -> " + shortNew + " (folder matches the newer listing).");
}
}
}
}
}
catch (Exception rex)
                {
                    errorCount++;
                    AppendConsoleLine(repo, "[VERIFY] API/IO error: " + rex.Message);
                    continue;
                }
                finally
                {
                    lock (activeProgLock)
                    {
                        if (activeDownloads.Remove(repo)) activeProgDirty = true;
                    }
                }
                if (cancel.IsCancellationRequested) break;
                if (repoOk)
                {
                    okCount++;
                    string vHashStats = "";
if (vHashedCount > 0) { double vMbps = vTotalHashSec > 0.001 ? (vTotalHashedBytes / (1024.0 * 1024.0)) / vTotalHashSec : 0; vHashStats = ", " + vHashedCount + " hashed (" + FormatBytes(vTotalHashedBytes) + " in " + vTotalHashSec.ToString("0.0") + "s, " + vMbps.ToString("0.0") + " MB/s)"; }
AppendConsoleLine(repo, "[VERIFY] OK (all files present" + (verifyHashes ? " and hashes match" : "") + (vCacheHits > 0 ? ", " + vCacheHits + " cached" : "") + vHashStats + ").");
                }
                else
                {
                    issueCount++;
                    badRepos.Add(repo);
                    string detail = (missing == -1) ? "folder missing" : (missing + " missing, " + sizeBad + " size bad, " + hashBad + " hash bad");
                    AppendConsoleLine(repo, "[VERIFY] ISSUES FOUND: " + detail);
                }
            }
            if (autoFix && badRepos.Count > 0)
            {
                List<string> curComp = ReadCleanLines(CompletedFile, false);
                HashSet<string> badSet = new HashSet<string>(badRepos, StringComparer.OrdinalIgnoreCase);
                List<string> kept = new List<string>();
                foreach (string c in curComp)
                {
                    if (!badSet.Contains(c)) kept.Add(c);
                }
                File.WriteAllLines(CompletedFile, kept.ToArray(), Encoding.UTF8);
                lock (runtimeRepoState)
                {
                    foreach (string br in badRepos) runtimeRepoState[br] = "Queued";
                }
                AppendConsoleLine("SYSTEM", "[VERIFY] Removed " + badRepos.Count + " repo(s) from completed.txt so Start Queue will repair them.");
            }
            string summary = (cancel.IsCancellationRequested ? "Verify stopped: " : "Verify complete: ") +
                okCount + " OK, " + issueCount + " with issues, " + errorCount + " unchecked (API/IO errors), " + manifestsWritten + " manifest(s) written.";
            AppendConsoleLine("SYSTEM", "[VERIFY] " + summary);
            bool verifyWasCancelled = cancel.IsCancellationRequested;
            string verifyBadgeText;
            Color verifyBadgeColor;
            if (verifyWasCancelled)
            {
                verifyBadgeText = "STOPPED";
                verifyBadgeColor = accentAmber;
            }
            else if (issueCount > 0)
            {
                verifyBadgeText = "ISSUES: " + issueCount + (errorCount > 0 ? " (+" + errorCount + " unchecked)" : "");
                verifyBadgeColor = accentAmber;
            }
            else if (errorCount > 0)
            {
                verifyBadgeText = "INCOMPLETE (" + errorCount + " unchecked)";
                verifyBadgeColor = accentAmber;
            }
            else
            {
                verifyBadgeText = "VERIFIED";
                verifyBadgeColor = accentGreen;
            }
            SafeBeginInvoke(new Action(delegate
            {
                SetQueueStateBadge(verifyBadgeText, verifyBadgeColor);
                InvalidateFolderScanCache();
                TriggerFolderScan(true);
                TriggerStatusRefresh();
                string uncheckedNote = (errorCount > 0 && !verifyWasCancelled)
                    ? "\n\n" + errorCount + " repo(s) could NOT be checked (API/network/IO errors) and were not verified. They remain in completed.txt. See the console log, then run Verify Past again."
                    : "";
                if (!IsClosingNow) MessageBox.Show(summary + uncheckedNote + (autoFix && badRepos.Count > 0 ? "\n\nFailed repos were removed from completed.txt. Click Start Queue to repair them." : ""),
                    "Verify Past Downloads", MessageBoxButtons.OK, (issueCount > 0 || errorCount > 0) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }));
        }
        catch (Exception ex)
        {
            AppendConsoleLine("SYSTEM", "[VERIFY] Fatal error: " + ex.Message);
            SafeBeginInvoke(new Action(delegate
            {
                SetQueueStateBadge("ERROR", accentRed);
            }));
        }
        finally
        {
            RemoveLockFile();
            isQueueRunning = false;
            SafeBeginInvoke(new Action(delegate
            {
                btnStartQueue.Enabled = true;
                btnStopQueue.Enabled = false;
                btnVerifyPast.Enabled = true;
            }));
        }
    });
}
private void ResetFailedStates()
{
int resetCount = 0;
List<string> toReset = new List<string>();
lock (runtimeRepoState)
{
foreach (KeyValuePair<string, string> kv in runtimeRepoState)
{
if (string.Equals(kv.Value, "Failed", StringComparison.OrdinalIgnoreCase) ||
    string.Equals(kv.Value, "Stopped", StringComparison.OrdinalIgnoreCase))
{
toReset.Add(kv.Key);
}
}
foreach (string r in toReset)
{
runtimeRepoState.Remove(r);
ClearAccessDenied(r);
resetCount++;
}
}
if (toReset.Count > 0)
{
lock (activeProgLock)
{
foreach (string r in toReset)
{
activeDownloads.Remove(r);
}
activeProgDirty = true;
}
}
if (!isQueueRunning)
{
RemoveLockFile();
}
AppendConsoleLine("SYSTEM", "[DEBUG] Reset " + resetCount + " failed/stopped repo state(s)." + (!isQueueRunning ? " Cleared stale lock file." : ""));
WriteSafeLog(Timestamp() + " INFO Reset " + resetCount + " failed/stopped repo state(s).", null);
TriggerStatusRefresh();
}
// ---------------------------------------------------------------------------------------------------------------
// Collapsible dashboard panes
// ---------------------------------------------------------------------------------------------------------------
private void MakeDashHeader(Label lbl, string key, string title)
{
    lbl.Tag = title;
    lbl.Height = Sc(24);
    lbl.TextAlign = ContentAlignment.MiddleLeft;
    lbl.Cursor = Cursors.Hand;
    string k = key;
    lbl.Click += delegate { ToggleDashPane(k); };
    lbl.MouseEnter += delegate { lbl.ForeColor = accentBlue; };
    lbl.MouseLeave += delegate { lbl.ForeColor = textPrimary; };
    if (key == "active") dashHdrActive = lbl;
    else if (key == "folders") dashHdrFolders = lbl;
    else dashHdrLog = lbl;
}

private void UpdateDashHeaders()
{
    SetDashHeaderText(dashHdrActive, dashCollapseActive);
    SetDashHeaderText(dashHdrFolders, dashCollapseFolders);
    SetDashHeaderText(dashHdrLog, dashCollapseLog);
}

private static void SetDashHeaderText(Label lbl, bool collapsed)
{
    if (lbl == null) return;
    string title = lbl.Tag as string ?? "";
    lbl.Text = (collapsed ? "\u25B6  " : "\u25BC  ") + title;
}

private void ToggleDashPane(string key)
{
    // Remember the user's splitter positions before the layout changes.
    if (dashSplitTop != null && !dashCollapseActive && !(dashCollapseFolders && dashCollapseLog)) dashTopSaved = dashSplitTop.SplitterDistance;
    if (dashSplitBottom != null && !dashCollapseFolders && !dashCollapseLog) dashBotSaved = dashSplitBottom.SplitterDistance;
    if (key == "active") dashCollapseActive = !dashCollapseActive;
    else if (key == "folders") dashCollapseFolders = !dashCollapseFolders;
    else if (key == "log") dashCollapseLog = !dashCollapseLog;
    List<string> names = new List<string>();
    if (dashCollapseActive) names.Add("active");
    if (dashCollapseFolders) names.Add("folders");
    if (dashCollapseLog) names.Add("log");
    settings.DashCollapsed = string.Join(",", names.ToArray());
    try { settings.Save(); } catch (Exception ex) { AppendConsoleLine("SYSTEM", "[WARN] Could not save pane state: " + ex.Message); }
    ApplyDashCollapse();
}

// A collapsed pane shrinks to its header; the others take the freed space. Expanded panes go back to the splitter
// positions the user had before.
private void ApplyDashCollapse()
{
    if (dashSplitTop == null || dashSplitBottom == null || dashApplying) return;
    dashApplying = true;
    try
    {
        UpdateDashHeaders();
        if (pnlActiveDownloads != null) pnlActiveDownloads.Visible = !dashCollapseActive;
        if (gridFolders != null) gridFolders.Visible = !dashCollapseFolders;
        if (txtRecentLog != null) txtRecentLog.Visible = !dashCollapseLog;

        int hdr = Sc(30);
        int sw = dashSplitTop.SplitterWidth;
        int topTotal = dashSplitTop.ClientSize.Height;
        if (topTotal <= 2 * hdr + 2 * sw + 20) return;
        bool bothBottom = dashCollapseFolders && dashCollapseLog;
        bool anyBottom = dashCollapseFolders || dashCollapseLog;

        // Top split: Panel1 = active downloads, Panel2 = folders + log.
        int topMin2 = anyBottom ? (hdr + sw + 70) : 140;
        int topDist;
        bool topFixed = true;
        dashSplitTop.Panel1MinSize = 0;
        dashSplitTop.Panel2MinSize = 0;
        if (dashCollapseActive)
        {
            topDist = hdr;
        }
        else if (bothBottom)
        {
            topDist = topTotal - sw - (2 * hdr + sw);
        }
        else
        {
            topFixed = false;
            topDist = dashTopSaved >= 0 ? dashTopSaved : dashSplitTop.SplitterDistance;
            topDist = Math.Max(60, Math.Min(topDist, topTotal - sw - topMin2));
            dashTopSaved = topDist;
        }
        dashSplitTop.SplitterDistance = topDist;
        dashSplitTop.IsSplitterFixed = topFixed;
        if (!topFixed)
        {
            dashSplitTop.Panel1MinSize = 60;
            dashSplitTop.Panel2MinSize = topMin2;
        }

        ApplyDashBottomCollapseCore(topTotal - topDist - sw, hdr, sw);
    }
    catch { }
    finally
    {
        dashApplying = false;
    }
}

private void ApplyDashBottomCollapse()
{
    if (dashSplitBottom == null || dashApplying) return;
    dashApplying = true;
    try
    {
        int hdr = Sc(30);
        int sw = dashSplitBottom.SplitterWidth;
        int botTotal = dashSplitBottom.ClientSize.Height;
        ApplyDashBottomCollapseCore(botTotal, hdr, sw);
    }
    catch { }
    finally
    {
        dashApplying = false;
    }
}

private void ApplyDashBottomCollapseCore(int botTotal, int hdr, int sw)
{
    if (dashSplitBottom == null || botTotal <= sw + 40) return;
    int botDist;
    bool botFixed = true;
    dashSplitBottom.Panel1MinSize = 0;
    dashSplitBottom.Panel2MinSize = 0;
    if (dashCollapseFolders)
    {
        botDist = hdr;
    }
    else if (dashCollapseLog)
    {
        botDist = botTotal - sw - hdr;
    }
    else
    {
        botFixed = false;
        botDist = dashBotSaved >= 0 ? dashBotSaved : dashSplitBottom.SplitterDistance;
        botDist = Math.Max(70, Math.Min(botDist, botTotal - sw - 70));
        dashBotSaved = botDist;
    }
    int maxBot = Math.Max(0, botTotal - sw);
    dashSplitBottom.SplitterDistance = Math.Max(0, Math.Min(botDist, maxBot));
    dashSplitBottom.IsSplitterFixed = botFixed;
    if (!botFixed)
    {
        dashSplitBottom.Panel1MinSize = 70;
        dashSplitBottom.Panel2MinSize = 70;
    }
}

// Scrolls a read-only log box to the last line at its leftmost column (the caret goes to the start of the last line).
// With word wrap on there is nothing to the right, so the caret goes to the very end instead.
private static void ScrollToBottomLeft(TextBox tb)
{
    if (tb == null || tb.IsDisposed) return;
    if (tb.WordWrap)
    {
        if (tb.IsHandleCreated)
        {
            SendMessage(tb.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero);
        }
        else
        {
            tb.SelectionStart = tb.TextLength;
            tb.SelectionLength = 0;
            tb.ScrollToCaret();
        }
        return;
    }
    int len = tb.TextLength;
    int pos = 0;
    if (len > 0)
    {
        string text = tb.Text;
        int lastNl = text.LastIndexOf('\n');
        pos = lastNl >= 0 ? lastNl + 1 : 0;
    }
    tb.SelectionStart = pos;
    tb.SelectionLength = 0;
    tb.ScrollToCaret();
}

private void RenderConsoleOutput()
{
if (txtConsoleOut == null || txtConsoleOut.IsDisposed) return;
bool fullRebuild;
string[] fullLines = null;
string[] newLines = null;
lock (consoleLock)
{
fullRebuild = consoleNeedsFullRebuild;
if (fullRebuild)
{
fullLines = consoleBuffer.ToArray();
consoleNeedsFullRebuild = false;
consolePendingLines.Clear();
}
else if (consolePendingLines.Count > 0)
{
newLines = consolePendingLines.ToArray();
consolePendingLines.Clear();
}
}
bool autoScroll = chkConsoleAutoScroll != null && chkConsoleAutoScroll.Checked;
if (fullRebuild)
{
txtConsoleOut.Text = string.Join(Environment.NewLine, fullLines);
if (autoScroll) ScrollToBottomLeft(txtConsoleOut);
}
else if (newLines != null && newLines.Length > 0)
{
string chunk = string.Join(Environment.NewLine, newLines);
if (txtConsoleOut.TextLength > 0)
{
chunk = Environment.NewLine + chunk;
}
if (autoScroll)
{
txtConsoleOut.AppendText(chunk);
ScrollToBottomLeft(txtConsoleOut);
}
else
{
int savedSelStart = txtConsoleOut.SelectionStart;
int savedSelLen = txtConsoleOut.SelectionLength;
txtConsoleOut.AppendText(chunk);
if (savedSelStart <= txtConsoleOut.TextLength)
{
txtConsoleOut.SelectionStart = savedSelStart;
txtConsoleOut.SelectionLength = Math.Min(savedSelLen, Math.Max(0, txtConsoleOut.TextLength - savedSelStart));
}
}
}
}
private void RenderActiveDownloadBars()
{
if (pnlActiveDownloads == null || pnlActiveDownloads.IsDisposed) return;
List<ActiveDownloadProgress> snapshot;
lock (activeProgLock)
{
snapshot = activeDownloads.Values.OrderBy(x => x.Repo, StringComparer.OrdinalIgnoreCase).ToList();
}
HashSet<string> activeKeys = new HashSet<string>(snapshot.Select(x => x.Repo), StringComparer.OrdinalIgnoreCase);

pnlActiveDownloads.SuspendLayout();
// Remove & dispose finished rows only
foreach (string staleKey in activeRowControls.Keys.Where(k => !activeKeys.Contains(k)).ToList())
{
ActiveRowWidgets old = activeRowControls[staleKey];
activeRowControls.Remove(staleKey);
pnlActiveDownloads.Controls.Remove(old.Container);
old.Container.Dispose();
}

if (snapshot.Count == 0)
{
if (lblActiveIdle == null || lblActiveIdle.IsDisposed)
{
lblActiveIdle = new Label();
lblActiveIdle.Text = "No active downloads running.";
lblActiveIdle.ForeColor = textMuted;
lblActiveIdle.AutoSize = true;
lblActiveIdle.Location = new Point(10, 10);
pnlActiveDownloads.Controls.Add(lblActiveIdle);
}
lblActiveIdle.Visible = true;
}
else
{
if (lblActiveIdle != null && !lblActiveIdle.IsDisposed) lblActiveIdle.Visible = false;
int y = 4;
int sidePad = 4;
int sbPad = pnlActiveDownloads.VerticalScroll.Visible ? (SystemInformation.VerticalScrollBarWidth + sidePad * 2 + 2) : (sidePad * 2);
int rowWidth = Math.Max(320, pnlActiveDownloads.ClientSize.Width - sbPad);
Font rowFont = (activeRowFont != null && !activeRowFont.Equals(null)) ? activeRowFont : Font;
foreach (ActiveDownloadProgress item in snapshot)
{
string filePart = string.IsNullOrEmpty(item.CurrentFile) ? "preparing..." : item.CurrentFile;
string speedPart = string.IsNullOrEmpty(item.SpeedAndSize) ? "" : (" • " + item.SpeedAndSize);
string labelText = string.Format("{0}  —  {1}  ({2}%{3})", item.Repo, filePart, item.Percent, speedPart);
int clampedPct = Math.Max(0, Math.Min(100, item.Percent));

ActiveRowWidgets w;
if (!activeRowControls.TryGetValue(item.Repo, out w))
{
Panel row = new Panel();
row.Height = 32;
row.Location = new Point(sidePad, y);
row.Width = rowWidth;
row.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

Label lblTop = new Label();
lblTop.ForeColor = textPrimary;
lblTop.Font = rowFont;
lblTop.AutoSize = true;
lblTop.Location = new Point(0, 0);

ProgressBar pb = new ProgressBar();
pb.Location = new Point(0, 17);
pb.Size = new Size(rowWidth, 12);
pb.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
pb.Minimum = 0;
pb.Maximum = 100;

row.Controls.Add(lblTop);
row.Controls.Add(pb);
pnlActiveDownloads.Controls.Add(row);
w = new ActiveRowWidgets { Container = row, TitleLabel = lblTop, Bar = pb };
activeRowControls[item.Repo] = w;
}
else
{
w.Container.Location = new Point(sidePad, y);
w.Container.Width = rowWidth;
}

if (w.TitleLabel.Text != labelText) w.TitleLabel.Text = labelText;
if (w.Bar.Value != clampedPct) w.Bar.Value = clampedPct;
y += 34;
}
}
pnlActiveDownloads.ResumeLayout();
}
// --- BROWSE & SEARCH HUGGING FACE ---
// ---------------------------------------------------------------------------------------------------------------
// Favorites bar, heart toggle, model card
// ---------------------------------------------------------------------------------------------------------------
private static readonly Regex OrgNameRegex = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$");

private static bool IsValidOrgName(string s)
{
    return !string.IsNullOrEmpty(s) && s.Length <= 96 && OrgNameRegex.IsMatch(s);
}

private static int IndexOfIgnoreCase(List<string> list, string value)
{
    for (int i = 0; i < list.Count; i++)
    {
        if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return i;
    }
    return -1;
}

private static string OrgOfRepo(string repoId)
{
    if (string.IsNullOrEmpty(repoId)) return "";
    int slash = repoId.IndexOf('/');
    return slash > 0 ? repoId.Substring(0, slash) : "";
}

private List<string> GetFavoriteOrgList()
{
    List<string> list = new List<string>();
    string raw = settings.FavoriteOrgs;
    if (raw != null) raw = raw.Trim();
    if (string.IsNullOrEmpty(raw))
    {
        list.AddRange(DefaultFavoriteOrgs);
        return list;
    }
    if (raw == "(none)") return list;
    foreach (string part in raw.Split(','))
    {
        string name = part.Trim();
        if (IsValidOrgName(name) && IndexOfIgnoreCase(list, name) < 0) list.Add(name);
    }
    return list;
}

private void SetFavoriteOrgList(List<string> list)
{
    settings.FavoriteOrgs = list.Count == 0 ? "(none)" : string.Join(",", list.ToArray());
    try { settings.Save(); } catch (Exception ex) { AppendConsoleLine("SYSTEM", "[WARN] Could not save favorites: " + ex.Message); }
    RebuildFavoriteBar();
    RefreshHeartColors();
}

private void ResetFavoriteOrgs()
{
    settings.FavoriteOrgs = "";
    try { settings.Save(); } catch (Exception ex) { AppendConsoleLine("SYSTEM", "[WARN] Could not save favorites: " + ex.Message); }
    RebuildFavoriteBar();
    RefreshHeartColors();
}

private Button MakeFavPill(string text, bool isAll)
{
    string captured = text;
    Button pill = new Button();
    pill.Text = text;
    pill.AutoSize = true;
    pill.Height = Sc(26);
    pill.FlatStyle = FlatStyle.Flat;
    pill.FlatAppearance.BorderColor = borderCol;
    pill.FlatAppearance.BorderSize = 1;
    pill.BackColor = bgCard;
    pill.ForeColor = textPrimary;
    pill.Font = new Font("Segoe UI", 8.25f);
    pill.Margin = new Padding(0, Sc(2), Sc(6), Sc(2));
    pill.Cursor = Cursors.Hand;
    pill.Click += delegate
    {
        txtHfAuthor.Text = isAll ? "" : captured;
        SearchHuggingFace();
    };
    if (!isAll)
    {
        ContextMenuStrip cm = new ContextMenuStrip();
        ToolStripMenuItem rm = new ToolStripMenuItem("Remove '" + text + "' from favorites");
        rm.Click += delegate
        {
            List<string> fav = GetFavoriteOrgList();
            int ix = IndexOfIgnoreCase(fav, captured);
            if (ix >= 0)
            {
                fav.RemoveAt(ix);
                SetFavoriteOrgList(fav);
            }
        };
        cm.Items.Add(rm);
        pill.ContextMenuStrip = cm;
    }
    return pill;
}

private void RebuildFavoriteBar()
{
    if (favStrip == null) return;
    favStrip.SuspendLayout();
    while (favStrip.Controls.Count > 0)
    {
        Control old = favStrip.Controls[0];
        favStrip.Controls.RemoveAt(0);
        try { old.Dispose(); } catch { }
    }
    favStrip.Controls.Add(MakeFavPill("All", true));
    foreach (string org in GetFavoriteOrgList())
    {
        favStrip.Controls.Add(MakeFavPill(org, false));
    }
    favStrip.ResumeLayout(true);
    favStrip.Left = 0;
    UpdateFavScroll();
}

private void UpdateFavScroll()
{
    if (favBar == null || favViewport == null || favStrip == null || favUpdating) return;
    favUpdating = true;
    try
    {
        int avail = favBar.ClientSize.Width - btnFavManage.Width;
        bool over = favStrip.Width > avail;
        if (btnFavLeft.Visible != over || btnFavRight.Visible != over)
        {
            btnFavLeft.Visible = over;
            btnFavRight.Visible = over;
            favBar.PerformLayout();
        }
        if (!over)
        {
            favStrip.Left = 0;
        }
        else
        {
            int minLeft = Math.Min(0, favViewport.ClientSize.Width - favStrip.Width);
            if (favStrip.Left < minLeft) favStrip.Left = minLeft;
            if (favStrip.Left > 0) favStrip.Left = 0;
            btnFavLeft.Enabled = favStrip.Left < 0;
            btnFavRight.Enabled = favStrip.Left > minLeft;
        }
    }
    finally
    {
        favUpdating = false;
    }
}

private void ScrollFavBar(int dir)
{
    if (favStrip == null || favViewport == null) return;
    int minLeft = Math.Min(0, favViewport.ClientSize.Width - favStrip.Width);
    int next = favStrip.Left - dir * Sc(160);
    if (next < minLeft) next = minLeft;
    if (next > 0) next = 0;
    favStrip.Left = next;
    UpdateFavScroll();
}

private void ShowFavoritesManager()
{
    using (Form dlg = new Form())
    {
        dlg.Text = "Manage Favorite Orgs";
        dlg.StartPosition = FormStartPosition.CenterParent;
        dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
        dlg.MaximizeBox = false;
        dlg.MinimizeBox = false;
        dlg.ShowInTaskbar = false;
        dlg.BackColor = bgDark;
        dlg.ForeColor = textPrimary;
        dlg.ClientSize = new Size(Sc(400), Sc(420));

        Label hint = new Label();
        hint.Text = "These appear as quick filters on the Browse tab. Changes apply immediately.";
        hint.ForeColor = textMuted;
        hint.Location = new Point(Sc(14), Sc(10));
        hint.Size = new Size(Sc(372), Sc(34));

        ListBox lst = new ListBox();
        lst.BackColor = bgInput;
        lst.ForeColor = textPrimary;
        lst.BorderStyle = BorderStyle.FixedSingle;
        lst.Location = new Point(Sc(14), Sc(48));
        lst.Size = new Size(Sc(260), Sc(280));

        Button btnUp = CreateStyledButton("Move Up", bgCard, 100, 30);
SetTip(btnUp, "Move the selected favorite org up in the bar.");
        btnUp.Location = new Point(Sc(284), Sc(48));
        Button btnDown = CreateStyledButton("Move Down", bgCard, 100, 30);
SetTip(btnDown, "Move the selected favorite org down in the bar.");
        btnDown.Location = new Point(Sc(284), Sc(84));
        Button btnRemove = CreateStyledButton("Remove", accentRed, 100, 30);
SetTip(btnRemove, "Remove the selected org from your favorites bar.");
        btnRemove.Location = new Point(Sc(284), Sc(120));
        Button btnDefaults = CreateStyledButton("Defaults", bgCard, 100, 30);
SetTip(btnDefaults, "Restore the default list of favorite Hugging Face orgs.");
        btnDefaults.Location = new Point(Sc(284), Sc(168));

        Label lblAdd = new Label();
        lblAdd.Text = "Add org:";
        lblAdd.ForeColor = textMuted;
        lblAdd.AutoSize = true;
        lblAdd.Location = new Point(Sc(14), Sc(344));
        TextBox txtAdd = new TextBox();
        txtAdd.BackColor = bgInput;
        txtAdd.ForeColor = textPrimary;
        txtAdd.BorderStyle = BorderStyle.FixedSingle;
        txtAdd.Location = new Point(Sc(78), Sc(341));
        txtAdd.Width = Sc(196);
        Button btnAdd = CreateStyledButton("Add", accentGreen, 100, 30);
SetTip(btnAdd, "Add the entered org name to your favorites bar.");
        btnAdd.Location = new Point(Sc(284), Sc(338));
        Button btnClose = CreateStyledButton("Close", bgCard, 100, 30);
        btnClose.Location = new Point(Sc(284), Sc(378));
        dlg.AcceptButton = btnAdd;
        dlg.CancelButton = btnClose;

        Action<int> reload = delegate(int selIdx)
        {
            lst.Items.Clear();
            foreach (string o in GetFavoriteOrgList()) lst.Items.Add(o);
            if (lst.Items.Count > 0)
            {
                if (selIdx < 0) selIdx = 0;
                if (selIdx >= lst.Items.Count) selIdx = lst.Items.Count - 1;
                lst.SelectedIndex = selIdx;
            }
        };
        reload(0);

        btnAdd.Click += delegate
        {
            string name = txtAdd.Text.Trim();
            if (!IsValidOrgName(name))
            {
                MessageBox.Show(dlg, "Use only letters, digits, '.', '_' and '-' (the organization or user name as it appears in the Hugging Face URL).",
                    "Invalid name", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            List<string> fav = GetFavoriteOrgList();
            int existing = IndexOfIgnoreCase(fav, name);
            if (existing < 0)
            {
                fav.Add(name);
                SetFavoriteOrgList(fav);
                existing = fav.Count - 1;
            }
            txtAdd.Clear();
            reload(existing);
        };
        btnRemove.Click += delegate
        {
            int ix = lst.SelectedIndex;
            if (ix < 0) return;
            List<string> fav = GetFavoriteOrgList();
            if (ix >= fav.Count) return;
            fav.RemoveAt(ix);
            SetFavoriteOrgList(fav);
            reload(ix);
        };
        btnUp.Click += delegate
        {
            int ix = lst.SelectedIndex;
            if (ix <= 0) return;
            List<string> fav = GetFavoriteOrgList();
            string tmp = fav[ix - 1]; fav[ix - 1] = fav[ix]; fav[ix] = tmp;
            SetFavoriteOrgList(fav);
            reload(ix - 1);
        };
        btnDown.Click += delegate
        {
            int ix = lst.SelectedIndex;
            List<string> fav = GetFavoriteOrgList();
            if (ix < 0 || ix >= fav.Count - 1) return;
            string tmp = fav[ix + 1]; fav[ix + 1] = fav[ix]; fav[ix] = tmp;
            SetFavoriteOrgList(fav);
            reload(ix + 1);
        };
        btnDefaults.Click += delegate
        {
            if (MessageBox.Show(dlg, "Replace your favorites with the built-in list?", "Reset favorites",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            ResetFavoriteOrgs();
            reload(0);
        };

        dlg.Controls.Add(hint);
        dlg.Controls.Add(lst);
        dlg.Controls.Add(btnUp);
        dlg.Controls.Add(btnDown);
        dlg.Controls.Add(btnRemove);
        dlg.Controls.Add(btnDefaults);
        dlg.Controls.Add(lblAdd);
        dlg.Controls.Add(txtAdd);
        dlg.Controls.Add(btnAdd);
        dlg.Controls.Add(btnClose);
        dlg.ShowDialog(this);
    }
}

private bool IsFavoriteOrg(string org)
{
    if (string.IsNullOrEmpty(org)) return false;
    return IndexOfIgnoreCase(GetFavoriteOrgList(), org) >= 0;
}

private void RefreshHeartColors()
{
    if (gridHfResults == null || !gridHfResults.Columns.Contains("Fav")) return;
    List<string> fav = GetFavoriteOrgList();
    Color on = accentRed;
    Color off = Color.FromArgb(88, 98, 120);
    foreach (DataGridViewRow row in gridHfResults.Rows)
    {
        string repo = Convert.ToString(row.Cells["RepoId"].Value);
        bool isFav = IndexOfIgnoreCase(fav, OrgOfRepo(repo)) >= 0;
        DataGridViewCell c = row.Cells["Fav"];
        c.Style.ForeColor = isFav ? on : off;
        c.Style.SelectionForeColor = isFav ? on : Color.FromArgb(170, 180, 200);
    }
    gridHfResults.Invalidate();
}

private void HfGridCellMouseEnter(object sender, DataGridViewCellEventArgs e)
{
    if (e.RowIndex < 0 || e.ColumnIndex < 0) { gridHfResults.Cursor = Cursors.Default; return; }
    string cn = gridHfResults.Columns[e.ColumnIndex].Name;
    gridHfResults.Cursor = (cn == "Fav" || cn == "Info") ? Cursors.Hand : Cursors.Default;
}

private void HfGridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
{
    if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
    if (gridHfResults.Columns[e.ColumnIndex].Name != "Info") return;
    e.PaintBackground(e.ClipBounds, true);
    int d = Math.Min(Sc(18), Math.Min(e.CellBounds.Width, e.CellBounds.Height) - 6);
    if (d < 8) d = 8;
    Rectangle r = new Rectangle(e.CellBounds.Left + (e.CellBounds.Width - d) / 2, e.CellBounds.Top + (e.CellBounds.Height - d) / 2, d, d);
    System.Drawing.Drawing2D.SmoothingMode oldMode = e.Graphics.SmoothingMode;
    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    using (Pen pen = new Pen(accentBlue, 1.6f))
    {
        e.Graphics.DrawEllipse(pen, r);
    }
    e.Graphics.SmoothingMode = oldMode;
    using (Font f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
    using (StringFormat sf = new StringFormat())
    {
        sf.Alignment = StringAlignment.Center;
        sf.LineAlignment = StringAlignment.Center;
        using (SolidBrush br = new SolidBrush(accentBlue))
        {
            e.Graphics.DrawString("i", f, br, new RectangleF(r.Left, r.Top, r.Width, r.Height), sf);
        }
    }
    e.Handled = true;
}

private void HfGridCellClick(object sender, DataGridViewCellEventArgs e)
{
    if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
    string cn = gridHfResults.Columns[e.ColumnIndex].Name;
    if (cn != "Fav" && cn != "Info") return;
    string repo = Convert.ToString(gridHfResults.Rows[e.RowIndex].Cells["RepoId"].Value);
    if (string.IsNullOrEmpty(repo)) return;
    if (cn == "Fav") ToggleFavoriteForRepo(repo);
    else ShowModelCard(repo);
}

private void ToggleFavoriteForRepo(string repoId)
{
    string org = OrgOfRepo(repoId);
    if (org.Length == 0)
    {
        lblHfStatus.Text = "'" + repoId + "' has no organization prefix, so it can't be added to the favorites bar.";
        return;
    }
    List<string> fav = GetFavoriteOrgList();
    int ix = IndexOfIgnoreCase(fav, org);
    if (ix >= 0)
    {
        fav.RemoveAt(ix);
        lblHfStatus.Text = "Removed '" + org + "' from favorites.";
    }
    else
    {
        fav.Add(org);
        lblHfStatus.Text = "Added '" + org + "' to favorites.";
    }
    SetFavoriteOrgList(fav);
}

// Downloads README.md (the model card) for a repo. The token goes only to Hugging Face hosts (GetResponseFollowingRedirects
// enforces that). Limited to 512 KB; cached for the session on success.
private string FetchModelCard(string repoId)
{
    lock (modelCardCache)
    {
        string cached;
        if (modelCardCache.TryGetValue(repoId, out cached)) return cached;
    }
    string uri = HfHost + "/" + EncodeRepoId(repoId) + "/resolve/main/README.md";
    string token = settings.GetEffectiveToken();
    HttpWebRequest req;
    string text;
    using (HttpWebResponse resp = GetResponseFollowingRedirects(uri, token, 0, 20000, 20000, CancellationToken.None, "SYSTEM", out req))
    using (Stream s = resp.GetResponseStream())
    {
        const int Limit = 524288;
        byte[] buf = new byte[Limit];
        int total = 0;
        bool truncated = false;
        while (true)
        {
            int n = s.Read(buf, total, Limit - total);
            if (n <= 0) break;
            total += n;
            if (total >= Limit) { truncated = true; break; }
        }
        text = Encoding.UTF8.GetString(buf, 0, total);
        if (truncated) text += "\n\n[Model card truncated at 512 KB. Use 'Open on Hugging Face' for the rest.]";
    }
    lock (modelCardCache) { modelCardCache[repoId] = text; }
    return text;
}

private static string StripFrontMatter(string md)
{
    if (md.Length > 0 && md[0] == '\ufeff') md = md.Substring(1);
    if (!md.StartsWith("---", StringComparison.Ordinal)) return md;
    string[] lines = md.Split('\n');
    if (lines[0].Trim() != "---") return md;
    for (int i = 1; i < lines.Length && i < 400; i++)
    {
        string l = lines[i].Trim();
        if (l == "---" || l == "...")
        {
            return string.Join("\n", lines, i + 1, lines.Length - i - 1);
        }
    }
    return md;
}

private static readonly Regex MdImage = new Regex(@"!\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
private static readonly Regex MdLink = new Regex(@"\[([^\]]+)\]\([^)]*\)", RegexOptions.Compiled);
private static readonly Regex MdHtmlTag = new Regex(@"<[^>]+>", RegexOptions.Compiled);
private static readonly Regex MdHeading = new Regex(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
private static readonly Regex MdBullet = new Regex(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);

private static string MdInline(string s)
{
    s = MdImage.Replace(s, delegate(Match m)
    {
        string alt = m.Groups[1].Value.Trim();
        return alt.Length > 0 ? "[image: " + alt + "]" : "";
    });
    s = MdLink.Replace(s, "$1");
    s = MdHtmlTag.Replace(s, "");
    s = s.Replace("**", "").Replace("__", "").Replace("`", "");
    return s;
}

private void RenderModelCard(RichTextBox rtb, string markdown, Font body, Font bold, Font code, Font[] heads)
{
    string md = StripFrontMatter(markdown.Replace("\r\n", "\n").Replace("\r", "\n"));
    string[] lines = md.Split('\n');
    bool inFence = false;
    int limit = Math.Min(lines.Length, 3000);
    Color codeCol = Color.FromArgb(180, 205, 160);
    Color headCol = Color.FromArgb(250, 252, 255);
    int blank = 0;
    rtb.Clear();
    for (int i = 0; i < limit; i++)
    {
        string line = lines[i].TrimEnd();
        string fenceTest = line.TrimStart();
        if (fenceTest.StartsWith("```", StringComparison.Ordinal) || fenceTest.StartsWith("~~~", StringComparison.Ordinal))
        {
            inFence = !inFence;
            continue;
        }
        if (inFence)
        {
            AppendRtf(rtb, "  " + line + "\n", code, codeCol);
            blank = 0;
            continue;
        }
        if (line.Trim().Length == 0)
        {
            blank++;
            if (blank <= 1) AppendRtf(rtb, "\n", body, textPrimary);
            continue;
        }
        blank = 0;
        Match h = MdHeading.Match(line);
        if (h.Success)
        {
            int level = h.Groups[1].Value.Length;
            AppendRtf(rtb, MdInline(h.Groups[2].Value) + "\n", heads[Math.Min(level, heads.Length) - 1], headCol);
            continue;
        }
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("|", StringComparison.Ordinal))
        {
            if (Regex.IsMatch(trimmed, @"^\|[\s:|-]+\|?$")) continue;
            AppendRtf(rtb, MdInline(trimmed) + "\n", code, textPrimary);
            continue;
        }
        if (trimmed.StartsWith(">", StringComparison.Ordinal))
        {
            AppendRtf(rtb, "  | " + MdInline(trimmed.TrimStart('>', ' ')) + "\n", body, textMuted);
            continue;
        }
        Match b = MdBullet.Match(line);
        if (b.Success)
        {
            AppendRtf(rtb, b.Groups[1].Value + "  \u2022 " + MdInline(b.Groups[2].Value) + "\n", body, textPrimary);
            continue;
        }
        string plain = MdInline(line);
        if (plain.Trim().Length == 0) continue;
        AppendRtf(rtb, plain + "\n", body, textPrimary);
    }
    if (lines.Length > limit)
    {
        AppendRtf(rtb, "\n[Showing the first " + limit + " lines. Use 'Open on Hugging Face' for the rest.]\n", bold, accentAmber);
    }
    rtb.SelectionStart = 0;
    rtb.SelectionLength = 0;
    rtb.ScrollToCaret();
}

private static void AppendRtf(RichTextBox rtb, string text, Font f, Color c)
{
    rtb.SelectionStart = rtb.TextLength;
    rtb.SelectionLength = 0;
    rtb.SelectionFont = f;
    rtb.SelectionColor = c;
    rtb.SelectedText = text;
}

private void ShowModelCard(string repoId)
{
    Form dlg = new Form();
    dlg.Text = "Model card - " + repoId;
    dlg.StartPosition = FormStartPosition.CenterParent;
    dlg.BackColor = bgDark;
    dlg.ForeColor = textPrimary;
    dlg.ClientSize = new Size(Sc(820), Sc(640));
    dlg.MinimumSize = new Size(Sc(480), Sc(360));
    dlg.ShowInTaskbar = false;

    Panel top = new Panel();
    top.Dock = DockStyle.Top;
    top.Height = Sc(42);
    top.Padding = new Padding(Sc(10), Sc(6), Sc(10), Sc(6));
    Button btnOpen = CreateStyledButton("Open on Hugging Face", accentBlue, 170, 28);
SetTip(btnOpen, "Open this model page in your default web browser.");
    btnOpen.Dock = DockStyle.Right;
    Label lblState = new Label();
    lblState.Dock = DockStyle.Fill;
    lblState.TextAlign = ContentAlignment.MiddleLeft;
    lblState.ForeColor = textMuted;
    lblState.Text = "Loading model card...";
    top.Controls.Add(lblState);
    top.Controls.Add(btnOpen);

    RichTextBox rtb = new RichTextBox();
    rtb.Dock = DockStyle.Fill;
    rtb.BackColor = bgCard;
    rtb.ForeColor = textPrimary;
    rtb.BorderStyle = BorderStyle.None;
    rtb.DetectUrls = false;
    rtb.WordWrap = true;
    rtb.Font = new Font("Segoe UI", 9.5f);

    dlg.Controls.Add(rtb);
    dlg.Controls.Add(top);

    Font body = new Font("Segoe UI", 9.5f);
    Font bold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
    Font code = new Font("Consolas", 9f);
    Font[] heads = new Font[] {
        new Font("Segoe UI", 16f, FontStyle.Bold), new Font("Segoe UI", 13.5f, FontStyle.Bold),
        new Font("Segoe UI", 12f, FontStyle.Bold), new Font("Segoe UI", 11f, FontStyle.Bold),
        new Font("Segoe UI", 10f, FontStyle.Bold), new Font("Segoe UI", 10f, FontStyle.Bold)
    };
    string pageUrl = HfHost + "/" + EncodeRepoId(repoId);
    btnOpen.Click += delegate
    {
        try { Process.Start(pageUrl); } catch (Exception ex) { AppendConsoleLine("SYSTEM", "[WARN] Could not open browser: " + ex.Message); }
    };
    dlg.FormClosed += delegate
    {
        body.Dispose(); bold.Dispose(); code.Dispose();
        foreach (Font hf in heads) hf.Dispose();
        rtb.Font.Dispose();
    };

    ThreadPool.QueueUserWorkItem(delegate
    {
        string text = null;
        string notice = null;
        try
        {
            text = FetchModelCard(repoId);
        }
        catch (WebException wex)
        {
            HttpWebResponse er = wex.Response as HttpWebResponse;
            int code2 = er != null ? (int)er.StatusCode : 0;
            if (code2 == 404) notice = "This repository has no model card (README.md).";
            else if (code2 == 401 || code2 == 403) notice = "Access denied (HTTP " + code2 + "): this repo is gated or private. Accept the terms at " + pageUrl + " (and make sure your token is set), then try again.";
            else notice = "Could not load the model card: " + wex.Message;
        }
        catch (Exception ex)
        {
            notice = "Could not load the model card: " + ex.Message;
        }
        try
        {
            dlg.BeginInvoke(new Action(delegate
            {
                if (dlg.IsDisposed) return;
                if (text != null)
                {
                    lblState.Text = "Rendered as simplified text (links, images and HTML are reduced). Use 'Open on Hugging Face' for the full page.";
                    RenderModelCard(rtb, text, body, bold, code, heads);
                }
                else
                {
                    lblState.Text = notice;
                    rtb.Clear();
                    AppendRtf(rtb, notice + "\n", body, accentAmber);
                }
                rtb.ReadOnly = true;
            }));
        }
        catch { }
    });
    dlg.Show(this);
}
private void SearchHuggingFace()
{
string q = txtHfQuery.Text.Trim();
string author = txtHfAuthor.Text.Trim();
string filter = cmbHfFilter.SelectedItem != null ? cmbHfFilter.SelectedItem.ToString() : "";
if (filter == "All Formats") filter = "";
string sortBy = cmbHfSort.SelectedItem != null ? cmbHfSort.SelectedItem.ToString() : "downloads";
string token = settings.GetEffectiveToken();
btnHfSearch.Enabled = false;
lblHfStatus.Text = "Searching Hugging Face API...";
Task.Run(delegate
{
try
{
List<string> qs = new List<string>();
if (!string.IsNullOrEmpty(q)) qs.Add("search=" + Uri.EscapeDataString(q));
if (!string.IsNullOrEmpty(author)) qs.Add("author=" + Uri.EscapeDataString(author));
if (!string.IsNullOrEmpty(filter)) qs.Add("filter=" + Uri.EscapeDataString(filter));
qs.Add("sort=" + Uri.EscapeDataString(sortBy));
qs.Add("direction=-1");
qs.Add("limit=50");
string apiUri = HfHost + "/api/models?" + string.Join("&", qs.ToArray());
string rawJson = HfApiGetString(apiUri, token, 25000, CancellationToken.None);
object[] items = ParseJsonArray(rawJson);
HashSet<string> completedSet = new HashSet<string>(ReadCleanLines(CompletedFile, false), StringComparer.OrdinalIgnoreCase);
HashSet<string> queuedSet = new HashSet<string>(ReadCleanLines(RepoListFile, true), StringComparer.OrdinalIgnoreCase);
SafeBeginInvoke(new Action(delegate
{
gridHfResults.Rows.Clear();
int count = 0;
if (items != null)
{
foreach (object obj in items)
{
Dictionary<string, object> m = obj as Dictionary<string, object>;
if (m == null || !m.ContainsKey("id")) continue;
string id = Convert.ToString(m["id"]);
string pipe = m.ContainsKey("pipeline_tag") && m["pipeline_tag"] != null ? Convert.ToString(m["pipeline_tag"]) : "";
bool gated = false;
if (m.ContainsKey("gated") && m["gated"] != null)
{
string gStr = Convert.ToString(m["gated"]);
gated = !string.IsNullOrEmpty(gStr) && !gStr.Equals("false", StringComparison.OrdinalIgnoreCase);
}
long dl = m.ContainsKey("downloads") && m["downloads"] != null ? Convert.ToInt64(m["downloads"]) : 0;
long likes = m.ContainsKey("likes") && m["likes"] != null ? Convert.ToInt64(m["likes"]) : 0;
string archState = "New";
if (completedSet.Contains(id)) archState = "Completed";
else if (queuedSet.Contains(id)) archState = "Queued";
int rIdx = gridHfResults.Rows.Add("\u2665", id, archState, pipe, gated ? "Gated" : "Open", dl.ToString("N0"), likes.ToString("N0"), "i");
if (archState == "Completed") gridHfResults.Rows[rIdx].Cells["ArchiveState"].Style.ForeColor = accentGreen;
else if (archState == "Queued") gridHfResults.Rows[rIdx].Cells["ArchiveState"].Style.ForeColor = accentBlue;
if (gated) gridHfResults.Rows[rIdx].Cells["Gated"].Style.ForeColor = accentAmber;
count++;
}
}
RefreshHeartColors();
lblHfStatus.Text = "Showing " + count + " repositories from Hugging Face.";
btnHfSearch.Enabled = true;
}));
}
catch (Exception ex)
{
SafeBeginInvoke(new Action(delegate
{
lblHfStatus.Text = "Search error: " + ex.Message;
btnHfSearch.Enabled = true;
}));
}
});
}
private void QueueSelectedSearchResults()
{
if (gridHfResults.SelectedRows.Count == 0) return;
List<string> picked = new List<string>();
foreach (DataGridViewRow row in gridHfResults.SelectedRows)
{
if (row.Cells["RepoId"].Value != null)
{
picked.Add(row.Cells["RepoId"].Value.ToString());
}
}
if (picked.Count == 0) return;
AppendReposToFile(picked);
foreach (DataGridViewRow row in gridHfResults.SelectedRows)
{
if (Convert.ToString(row.Cells["ArchiveState"].Value) != "Completed")
{
row.Cells["ArchiveState"].Value = "Queued";
row.Cells["ArchiveState"].Style.ForeColor = accentBlue;
}
}
lblHfStatus.Text = "Added " + picked.Count + " repo(s) to queue.";
TriggerStatusRefresh();
}
private void InspectSelectedSearchResult()
{
if (gridHfResults.SelectedRows.Count == 0) return;
string repoId = Convert.ToString(gridHfResults.SelectedRows[0].Cells["RepoId"].Value);
if (string.IsNullOrEmpty(repoId)) return;
string token = settings.GetEffectiveToken();
btnHfInspect.Enabled = false;
lblHfStatus.Text = "Fetching file manifest for " + repoId + "...";
Task.Run(delegate
{
try
{
string apiUri = HfHost + "/api/models/" + repoId + "?blobs=true";
string json = HfApiGetString(apiUri, token, 25000, CancellationToken.None);
Dictionary<string, object> meta = ParseJsonObject(json);
System.Collections.IList siblings = ExtractSiblingsList(meta);
List<Tuple<string, long>> files = new List<Tuple<string, long>>();
if (siblings != null)
{
foreach (object sObj in siblings)
{
Dictionary<string, object> s = sObj as Dictionary<string, object>;
if (s == null || !s.ContainsKey("rfilename")) continue;
string fname = Convert.ToString(s["rfilename"]);
long sz = s.ContainsKey("size") && s["size"] != null ? Convert.ToInt64(s["size"]) : 0;
if (s.ContainsKey("lfs") && s["lfs"] is Dictionary<string, object>)
{
Dictionary<string, object> lfs = (Dictionary<string, object>)s["lfs"];
if (lfs.ContainsKey("size") && lfs["size"] != null) sz = Convert.ToInt64(lfs["size"]);
}
files.Add(Tuple.Create(fname, sz));
}
}
SafeBeginInvoke(new Action(delegate
{
btnHfInspect.Enabled = true;
lblHfStatus.Text = "Loaded manifest for " + repoId + " (" + files.Count + " files).";
ShowRepoInspectorDialog(repoId, files);
}));
}
catch (Exception ex)
{
SafeBeginInvoke(new Action(delegate
{
btnHfInspect.Enabled = true;
lblHfStatus.Text = "Inspect failed: " + ex.Message;
}));
}
});
}
private void ShowRepoInspectorDialog(string repoId, List<Tuple<string, long>> files)
{
Form dlg = new Form();
dlg.Text = "Repository Manifest — " + repoId;
dlg.Size = new Size(780, 540);
dlg.StartPosition = FormStartPosition.CenterParent;
dlg.BackColor = bgDark;
dlg.ForeColor = textPrimary;
long totalBytes = files.Sum(f => f.Item2);
Label lblTop = new Label();
lblTop.Text = string.Format("{0}   |   {1} files   |   Total Size: {2}", repoId, files.Count, FormatBytes(totalBytes));
lblTop.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
lblTop.Dock = DockStyle.Top;
lblTop.Height = 36;
lblTop.Padding = new Padding(12, 10, 12, 4);
DataGridView g = CreateDarkGrid();
g.Columns.Add("File", "File Path");
g.Columns.Add("Size", "Size");
g.Columns["File"].FillWeight = 78;
g.Columns["Size"].FillWeight = 22;
g.Columns["Size"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
foreach (Tuple<string, long> f in files)
{
g.Rows.Add(f.Item1, FormatBytes(f.Item2));
}
Panel foot = new Panel();
foot.Dock = DockStyle.Bottom;
foot.Height = 48;
foot.BackColor = bgCard;
Button btnQueue = CreateStyledButton("+ Queue Full Repo", accentGreen, 145, 32);
SetTip(btnQueue, "Add this repository to repos.txt for full download.");
btnQueue.Margin = new Padding(0, 8, 8, 0);
btnQueue.Click += delegate
{
AppendReposToFile(new List<string> { repoId });
TriggerStatusRefresh();
dlg.Close();
};
Button btnClose = CreateStyledButton("Close", bgInput, 95, 32);
btnClose.Margin = new Padding(0, 8, 12, 0);
btnClose.Click += delegate { dlg.Close(); };
FlowLayoutPanel footRight = new FlowLayoutPanel();
footRight.Dock = DockStyle.Right;
footRight.AutoSize = true;
footRight.WrapContents = false;
footRight.Controls.Add(btnQueue);
footRight.Controls.Add(btnClose);
foot.Controls.Add(footRight);
dlg.Controls.Add(g);
dlg.Controls.Add(lblTop);
dlg.Controls.Add(foot);
HookUiLogging(dlg);
dlg.ShowDialog(this);
}
private static string FormatBytes(long bytes)
{
if (bytes <= 0) return "—";
string[] units = new string[] { "B", "KiB", "MiB", "GiB", "TiB" };
double val = bytes;
int idx = 0;
while (val >= 1024.0 && idx < units.Length - 1)
{
val /= 1024.0;
idx++;
}
return val.ToString(idx == 0 ? "0" : "0.00") + " " + units[idx];
}
// --- SETTINGS & QUEUE EXECUTION ---
private void SetQueueStateBadge(string text, Color back)
{
if (InvokeRequired)
{
SafeBeginInvoke(new Action(delegate { SetQueueStateBadge(text, back); }));
return;
}
lblQueueState.Text = text;
lblQueueState.BackColor = back;
}
private void BrowseTargetRoot()
{
using (FolderBrowserDialog fbd = new FolderBrowserDialog())
{
fbd.Description = "Select the AI Models root directory";
try
{
if (Directory.Exists(txtTargetRoot.Text)) fbd.SelectedPath = txtTargetRoot.Text;
}
catch { }
if (fbd.ShowDialog() == DialogResult.OK)
{
txtTargetRoot.Text = fbd.SelectedPath;
}
}
}
private void TestTargetPath()
{
string path = txtTargetRoot.Text.Trim();
if (string.IsNullOrEmpty(path)) return;
try
{
string rootCheck = GetShareRoot(path);
bool rootOk = Directory.Exists(rootCheck);
bool dirOk = Directory.Exists(path);
string msg = string.Format("Root ({0}): {1}\nTarget folder ({2}): {3}",
rootCheck, rootOk ? "Reachable" : "Unreachable",
path, dirOk ? "Exists" : "Does not exist yet (will be created)");
MessageBox.Show(msg, "Path Check", MessageBoxButtons.OK, rootOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
}
catch (Exception ex)
{
MessageBox.Show("Error checking path: " + ex.Message, "Path Check", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
private void SaveSettingsFromUi()
{
settings.TargetRoot = txtTargetRoot.Text.Trim();
settings.MaxParallel = (int)numMaxParallel.Value;
settings.ConnsPerRepo = (int)numConnsPerRepo.Value;
settings.MaxRetries = (int)numMaxRetries.Value;
settings.RetryDelaySeconds = (int)numRetryDelay.Value;
settings.ShareWaitAttempts = (int)numShareWait.Value;
settings.StatusRefreshSeconds = (int)numRefreshSec.Value;
settings.AutoRefreshStatus = chkAutoRefresh.Checked;
settings.VerifyHashes = chkVerifyHashes.Checked;
settings.LogRedirects = chkLogRedirects.Checked;
settings.SaveTokenLocally = chkSaveToken.Checked;
settings.ApiToken = txtToken.Text.Trim();
settings.Save();
lblShareBadge.Text = settings.TargetRoot;
refreshTimer.Interval = Math.Max(2000, settings.StatusRefreshSeconds * 1000);
UpdateToolDiagnostics();
TriggerStatusRefresh();
MessageBox.Show("Settings saved.", "HF Queue Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
private static string GetShareRoot(string path)
{
if (path.StartsWith(@"\\"))
{
string trimmed = path.TrimStart('\\');
string[] parts = trimmed.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
if (parts.Length >= 2)
{
return @"\\" + parts[0] + @"\" + parts[1];
}
}
string root = Path.GetPathRoot(path);
return string.IsNullOrEmpty(root) ? path : root;
}
private List<string> ReadCleanLines(string path, bool skipComments)
{
List<string> list = new List<string>();
if (!File.Exists(path)) return list;
foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
{
string t = raw.Trim();
if (string.IsNullOrEmpty(t)) continue;
if (skipComments && t.StartsWith("#")) continue;
list.Add(t);
}
return list;
}
private void WriteSafeLog(string line, string appendCompleted)
{
lock (fileLock)
{
try
{
if (!string.IsNullOrEmpty(line))
{
File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8);
lock (logLinesLock)
{
cachedLogLines.Add(line);
if (cachedLogLines.Count > 2000) cachedLogLines.RemoveAt(0);
}
}
if (!string.IsNullOrEmpty(appendCompleted))
{
List<string> existing = ReadCleanLines(CompletedFile, false);
if (!existing.Contains(appendCompleted, StringComparer.OrdinalIgnoreCase))
{
File.AppendAllText(CompletedFile, appendCompleted + Environment.NewLine, Encoding.UTF8);
}
}
}
catch { }
}
if (!string.IsNullOrEmpty(line))
{
SafeBeginInvoke(new Action(delegate
{
RenderRecentLog();
RenderFullLog();
}));
}
}
private bool AcquireLockFile()
{
    try
    {
        if (ownsQueueSemaphore && queueSemaphore != null) return true;
        bool createdNew;
        try
        {
            queueSemaphore = new Semaphore(1, 1, "Global\\HFQueueManager", out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            queueSemaphore = new Semaphore(1, 1, "Local\\HFQueueManager", out createdNew);
        }
        bool acquired = queueSemaphore.WaitOne(0, false);
        if (!acquired)
        {
            try { queueSemaphore.Dispose(); } catch { }
            queueSemaphore = null;
            string extra = "";
            try { if (File.Exists(lockFilePath)) extra = " (info: " + File.ReadAllText(lockFilePath).Trim() + ")"; } catch { }
            MessageBox.Show("Queue is already running in another instance" + extra + ".", "Already Running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        ownsQueueSemaphore = true;
        try { File.WriteAllText(lockFilePath, "PID=" + Process.GetCurrentProcess().Id + " v" + Program.AppVersion + " started=" + DateTime.Now.ToString("s")); } catch { }
        return true;
    }
    catch (Exception ex)
    {
        try { if (queueSemaphore != null) { queueSemaphore.Dispose(); queueSemaphore = null; } } catch { }
        ownsQueueSemaphore = false;
        MessageBox.Show("Could not acquire single-instance lock: " + ex.Message, "Lock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
    }
}
private void RemoveLockFile()
{
    try
    {
        if (ownsQueueSemaphore && queueSemaphore != null)
        {
            try { queueSemaphore.Release(); } catch { }
            try { queueSemaphore.Dispose(); } catch { }
            queueSemaphore = null;
            ownsQueueSemaphore = false;
            if (File.Exists(lockFilePath)) File.Delete(lockFilePath);
        }
    }
    catch { }
}
private void StartQueue()
{
if (isQueueRunning) return;
ResolveTools();
if (!AcquireLockFile()) return;
isQueueRunning = true;
btnStartQueue.Enabled = false;
btnStopQueue.Enabled = true;
ReplaceQueueCts();
CancellationToken token = queueCts.Token;
string effectiveToken = settings.GetEffectiveToken();
AppSettings runCfg = settings;
SetQueueStateBadge("STARTING...", accentAmber);
Task.Run(delegate
{
SemaphoreSlim sem = null;
List<Task> workers = new List<Task>();
int faultedWorkers = 0;
try
{
string shareRoot = GetShareRoot(runCfg.TargetRoot);
bool ready = false;
for (int i = 0; i < runCfg.ShareWaitAttempts; i++)
{
if (token.IsCancellationRequested) break;
if (Directory.Exists(shareRoot))
{
ready = true;
break;
}
SetQueueStateBadge("WAIT SHARE " + (i + 1), accentAmber);
token.WaitHandle.WaitOne(5000);
}
if (!ready)
{
if (!token.IsCancellationRequested)
{
WriteSafeLog(Timestamp() + " ERROR Share unreachable: " + shareRoot, null);
SetQueueStateBadge("SHARE ERROR", accentRed);
}
return;
}
Directory.CreateDirectory(runCfg.TargetRoot);
if (!File.Exists(CompletedFile)) File.WriteAllText(CompletedFile, "", Encoding.UTF8);
if (!File.Exists(RepoListFile)) File.WriteAllText(RepoListFile, "", Encoding.UTF8);
List<string> completed = ReadCleanLines(CompletedFile, false);
List<string> allRepos = ReadCleanLines(RepoListFile, true);
Dictionary<string, string> orgMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
foreach (string dir in Directory.GetDirectories(runCfg.TargetRoot))
{
string name = Path.GetFileName(dir);
if (IsReservedRootName(name)) continue;
if (!orgMap.ContainsKey(name)) orgMap[name] = name;
}
List<RepoWorkItem> pending = new List<RepoWorkItem>();
foreach (string repo in allRepos)
{
string destDir;
string orgName;
string[] parts = repo.Split(new char[] { '/' }, 2);
if (parts.Length == 2)
{
if (!orgMap.ContainsKey(parts[0]))
{
string newOrgPath = Path.Combine(runCfg.TargetRoot, parts[0]);
Directory.CreateDirectory(newOrgPath);
orgMap[parts[0]] = parts[0];
}
orgName = orgMap[parts[0]];
destDir = Path.Combine(Path.Combine(runCfg.TargetRoot, orgName), parts[1]);
}
else
{
orgName = repo;
destDir = Path.Combine(runCfg.TargetRoot, repo.Replace("/", "_"));
}
string legacyDir = Path.Combine(runCfg.TargetRoot, repo.Replace("/", "_"));
if (!string.Equals(legacyDir, destDir, StringComparison.OrdinalIgnoreCase) &&
Directory.Exists(legacyDir) && !Directory.Exists(destDir))
{
try { Directory.Move(legacyDir, destDir); } catch { }
}
if (!completed.Contains(repo, StringComparer.OrdinalIgnoreCase))
{
pending.Add(new RepoWorkItem { Repo = repo, DestDir = destDir, OrgFolder = orgName });
}
}
if (pending.Count == 0)
{
WriteSafeLog(Timestamp() + " INFO No pending repos left in queue.", null);
SetQueueStateBadge("ALL DONE", accentGreen);
return;
}
SetQueueStateBadge("RUNNING (" + runCfg.MaxParallel + ")", accentBlue);
WriteSafeLog(Timestamp() + " INFO Queued " + pending.Count + " repos across " + runCfg.MaxParallel + " parallel workers.", null);
AppendConsoleLine("SYSTEM", "[DEBUG] === Queue Start v" + Program.AppVersion + " ===");
AppendConsoleLine("SYSTEM", "[DEBUG] TargetRoot=" + runCfg.TargetRoot + " | Pending=" + pending.Count + " | MaxParallel=" + runCfg.MaxParallel + " | Conns=" + runCfg.ConnsPerRepo + " | Retries=" + runCfg.MaxRetries + " | Delay=" + runCfg.RetryDelaySeconds + "s | VerifyHashes=" + runCfg.VerifyHashes);
AppendConsoleLine("SYSTEM", "[DEBUG] curl=" + (string.IsNullOrEmpty(curlPath) ? "NOT FOUND (using native HTTP)" : curlPath) + " | Token=" + (string.IsNullOrEmpty(effectiveToken) ? "MISSING" : "SET (len=" + effectiveToken.Length + ")"));
AppendConsoleLine("SYSTEM", "[DEBUG] Console log file: " + GetConsoleLog().CurrentLocalPath + " (mirrored to <TargetRoot>\\" + GetConsoleLog().RemoteFolderName + ")");
sem = new SemaphoreSlim(runCfg.MaxParallel, runCfg.MaxParallel);
HashSet<string> startedRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
int dispatchedCount = 0;
while (dispatchedCount < pending.Count)
{
if (token.IsCancellationRequested) break;
try
{
sem.Wait(token);
}
catch (OperationCanceledException)
{
SetQueueStateBadge("STOPPING...", accentAmber);
break;
}
if (token.IsCancellationRequested)
{
try { sem.Release(); } catch { }
SetQueueStateBadge("STOPPING...", accentAmber);
break;
}
// Choose the repo only now that a worker slot is free, so moving a repo up or down while the queue runs takes effect.
RepoWorkItem captured = PickNextPending(pending, startedRepos);
if (captured == null)
{
try { sem.Release(); } catch { }
break;
}
startedRepos.Add(captured.Repo);
dispatchedCount++;
Task t = Task.Run(delegate
{
Interlocked.Increment(ref inAppActiveWorkers);
try
{
ProcessRepo(captured, runCfg, effectiveToken, token);
}
catch (OperationCanceledException) { }
catch (Exception wex)
{
Interlocked.Increment(ref faultedWorkers);
WriteSafeLog(Timestamp() + " ERROR Worker faulted (" + captured.Repo + "): " + wex.Message, null);
}
finally
{
Interlocked.Decrement(ref inAppActiveWorkers);
try { sem.Release(); } catch { }
}
});
workers.Add(t);
}
if (token.IsCancellationRequested)
{
SetQueueStateBadge("STOPPING...", accentAmber);
}
try { Task.WaitAll(workers.ToArray()); }
catch (AggregateException aex)
{
foreach (Exception inner in aex.Flatten().InnerExceptions)
{
if (inner is OperationCanceledException) continue;
Interlocked.Increment(ref faultedWorkers);
WriteSafeLog(Timestamp() + " ERROR Worker aggregate exception: " + inner.Message, null);
}
}
InvalidateFolderScanCache();
int failedRepos = 0;
lock (runtimeRepoState)
{
foreach (RepoWorkItem pi in pending)
{
string st;
if (runtimeRepoState.TryGetValue(pi.Repo, out st) && st == "Failed")
{
failedRepos++;
}
}
}
if (token.IsCancellationRequested)
{
SetQueueStateBadge("STOPPED", accentAmber);
}
else if (faultedWorkers > 0)
{
SetQueueStateBadge("ERROR (" + faultedWorkers + ")", accentRed);
}
else if (failedRepos > 0)
{
SetQueueStateBadge("COMPLETE (" + failedRepos + " failed)", accentAmber);
}
else
{
SetQueueStateBadge("COMPLETE", accentGreen);
}
}
catch (OperationCanceledException)
{
SetQueueStateBadge("STOPPED", accentAmber);
}
catch (Exception ex)
{
WriteSafeLog(Timestamp() + " ERROR Queue exception: " + ex.Message, null);
SetQueueStateBadge("ERROR", accentRed);
}
finally
{
if (workers.Count > 0 && token.IsCancellationRequested)
{
try { SetQueueStateBadge("STOPPING...", accentAmber); } catch { }
try { Task.WaitAll(workers.ToArray()); } catch { }
try { SetQueueStateBadge("STOPPED", accentAmber); } catch { }
}
else if (workers.Count > 0)
{
try { Task.WaitAll(workers.ToArray()); } catch { }
}
if (sem != null)
{
try { sem.Dispose(); } catch { }
}
lock (activeProgLock)
{
activeDownloads.Clear();
activeProgDirty = true;
}
RemoveLockFile();
isQueueRunning = false;
SafeBeginInvoke(new Action(delegate
{
btnStartQueue.Enabled = true;
btnStopQueue.Enabled = false;
TriggerStatusRefresh();
}));
}
});
}
private void ProcessRepo(RepoWorkItem item, AppSettings cfg, string apiToken, CancellationToken cancel)
{
if (cancel.IsCancellationRequested) return;
try { Directory.CreateDirectory(item.DestDir); } catch { }
ClearAccessDenied(item.Repo);
lock (runtimeRepoState) { runtimeRepoState[item.Repo] = "Downloading"; }
lock (activeProgLock)
{
activeDownloads[item.Repo] = new ActiveDownloadProgress { Repo = item.Repo, CurrentFile = "starting...", Percent = 0 };
activeProgDirty = true;
}
WriteSafeLog(Timestamp() + " START " + item.Repo, null);
bool success = false;
int attempt = 0;
while (!success && attempt < cfg.MaxRetries && !cancel.IsCancellationRequested)
{
attempt++;
AppendConsoleLine(item.Repo, "[DEBUG] Attempt " + attempt + "/" + cfg.MaxRetries + " starting (dest=" + item.DestDir + ")");
AppendConsoleLine(item.Repo, "[DEBUG] Built-in 307-safe engine (subfolders preserved)...");
DateTime tStart = DateTime.UtcNow;
bool fbOk = CompleteRepoWithCurl(item, apiToken, cfg.VerifyHashes, cancel);
double fbSec = (DateTime.UtcNow - tStart).TotalSeconds;
AppendConsoleLine(item.Repo, "[DEBUG] Built-in engine returned: " + fbOk + " in " + fbSec.ToString("F1") + "s");
if (fbOk)
{
success = true;
}
if (!success && IsAccessDenied(item.Repo))
{
AppendConsoleLine(item.Repo, "[DEBUG] Not retrying: this will not fix itself in " + cfg.RetryDelaySeconds + "s.");
break;
}
if (!success && attempt < cfg.MaxRetries && !cancel.IsCancellationRequested)
{
AppendConsoleLine(item.Repo, "[DEBUG] Attempt " + attempt + "/" + cfg.MaxRetries + " failed; retrying in " + cfg.RetryDelaySeconds + "s...");
cancel.WaitHandle.WaitOne(cfg.RetryDelaySeconds * 1000);
}
}
ReleaseDiskReservation(item.Repo);
lock (activeProgLock)
{
activeDownloads.Remove(item.Repo);
activeProgDirty = true;
}
if (success)
{
lock (runtimeRepoState) { runtimeRepoState[item.Repo] = "Completed"; }
WriteSafeLog(Timestamp() + " SUCCESS " + item.Repo, item.Repo);
MarkOrgScanDirty(item.Repo);
}
else if (cancel.IsCancellationRequested)
{
lock (runtimeRepoState) { runtimeRepoState[item.Repo] = "Stopped"; }
WriteSafeLog(Timestamp() + " INFO STOPPED " + item.Repo, null);
}
else
{
lock (runtimeRepoState) { runtimeRepoState[item.Repo] = "Failed"; }
WriteSafeLog(Timestamp() + " FAILED " + item.Repo, null);
}
}
private static string SafeCombineRelative(string baseDir, string relPath)
{
string normRel = relPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
string baseFull = Path.GetFullPath(baseDir);
if (!baseFull.EndsWith(Path.DirectorySeparatorChar.ToString()))
{
baseFull += Path.DirectorySeparatorChar;
}
string combined = Path.GetFullPath(Path.Combine(baseFull, normRel));
if (!combined.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
{
throw new InvalidOperationException("Blocked unsafe relative path: " + relPath);
}
return combined;
}
private static string EncodeRepoPath(string relPath)
{
string[] parts = relPath.Split('/');
for (int i = 0; i < parts.Length; i++)
{
parts[i] = Uri.EscapeDataString(parts[i]);
}
return string.Join("/", parts);
}
// ---- JSON fallback parser ------------------------------------------------------------------------------------
// JavaScriptSerializer can throw ArgumentNullException ("type") from Activator.CreateInstance on some Hugging Face responses
// (seen with facebook/opt-125m). This small parser returns the same shapes (Dictionary<string,object>, ArrayList, string,
// long/double, bool, null) and is used only when the built-in serializer fails.
private sealed class MiniJson
{
private readonly string s;
private int i;
private MiniJson(string text) { s = text; }
public static object Parse(string text)
{
MiniJson p = new MiniJson(text);
p.Ws();
object v = p.Value(0);
p.Ws();
if (p.i != p.s.Length) throw new FormatException("Unexpected trailing JSON content at " + p.i);
return v;
}
private void Ws() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
private object Value(int depth)
{
if (depth > 200) throw new FormatException("JSON nesting too deep");
if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
char c = s[i];
if (c == '{')
{
i++;
Dictionary<string, object> d = new Dictionary<string, object>();
Ws();
if (i < s.Length && s[i] == '}') { i++; return d; }
while (true)
{
Ws();
string k = Str();
Ws();
if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' at " + i);
i++;
Ws();
d[k] = Value(depth + 1);
Ws();
if (i >= s.Length) throw new FormatException("Unterminated object");
if (s[i] == ',') { i++; continue; }
if (s[i] == '}') { i++; return d; }
throw new FormatException("Expected ',' or '}' at " + i);
}
}
if (c == '[')
{
i++;
System.Collections.ArrayList a = new System.Collections.ArrayList();
Ws();
if (i < s.Length && s[i] == ']') { i++; return a; }
while (true)
{
Ws();
a.Add(Value(depth + 1));
Ws();
if (i >= s.Length) throw new FormatException("Unterminated array");
if (s[i] == ',') { i++; continue; }
if (s[i] == ']') { i++; return a; }
throw new FormatException("Expected ',' or ']' at " + i);
}
}
if (c == '"') return Str();
if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
int st = i;
while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
if (st == i) throw new FormatException("Unexpected character '" + c + "' at " + i);
string num = s.Substring(st, i - st);
long l;
if (long.TryParse(num, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out l)) return l;
return double.Parse(num, System.Globalization.CultureInfo.InvariantCulture);
}
private string Str()
{
if (i >= s.Length || s[i] != '"') throw new FormatException("Expected string at " + i);
i++;
StringBuilder sb = new StringBuilder();
while (i < s.Length)
{
char c = s[i++];
if (c == '"') return sb.ToString();
if (c != '\\') { sb.Append(c); continue; }
if (i >= s.Length) break;
char e = s[i++];
switch (e)
{
case 'n': sb.Append('\n'); break;
case 'r': sb.Append('\r'); break;
case 't': sb.Append('\t'); break;
case 'b': sb.Append('\b'); break;
case 'f': sb.Append('\f'); break;
case 'u':
if (i + 4 > s.Length) throw new FormatException("Bad \\u escape");
sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16));
i += 4;
break;
default: sb.Append(e); break;
}
}
throw new FormatException("Unterminated string");
}
}
private static Dictionary<string, object> ParseJsonObject(string json)
{
try
{
JavaScriptSerializer ser = new JavaScriptSerializer();
ser.MaxJsonLength = int.MaxValue;
return ser.Deserialize<Dictionary<string, object>>(json);
}
catch (Exception)
{
return MiniJson.Parse(json) as Dictionary<string, object>;
}
}
private static object[] ParseJsonArray(string json)
{
try
{
JavaScriptSerializer ser = new JavaScriptSerializer();
ser.MaxJsonLength = int.MaxValue;
return ser.Deserialize<object[]>(json);
}
catch (Exception)
{
System.Collections.ArrayList list = MiniJson.Parse(json) as System.Collections.ArrayList;
return list == null ? null : list.ToArray();
}
}
// ---- A1/A2: per-repo manifest (.hfqm.json) ------------------------------------------------------------------
// Written into a repo's folder after every file has been checked. It records the commit the file list came from and, per file,
// its size, expected hash and how it was checked ("hash" = hash verified, "size" = size only). "commitConfirmed" is true only
// when every file was hash-verified, which means the folder's content really matches that commit.
private class ManifestEntry
{
public string Path;
public long Size;
public long MtimeTicks;
public long HashedTicks;
public string HashType;
public string Hash;
public string Level;
}
private static void AddManifestEntry(List<ManifestEntry> list, string relPath, string file, bool isLfs, string expectedHash, string level, long hashedTicks)
{
long size = -1;
long mtimeTicks = 0;
try
{
FileInfo fi = new FileInfo(file);
if (fi.Exists)
{
size = fi.Length;
mtimeTicks = fi.LastWriteTimeUtc.Ticks;
}
}
catch { size = -1; mtimeTicks = 0; }
ManifestEntry e = new ManifestEntry();
e.Path = relPath.Replace('\\', '/');
e.Size = size;
e.MtimeTicks = mtimeTicks;
e.HashedTicks = (level == "hash") ? (hashedTicks > 0 ? hashedTicks : DateTime.UtcNow.Ticks) : 0;
e.HashType = isLfs ? "sha256" : "git-sha1";
e.Hash = expectedHash ?? "";
e.Level = level;
list.Add(e);
}
// A cached "verified" entry is trusted only while it is younger than this. After that the file is hashed again.
private const long CacheMaxAgeTicks = 90L * 24L * 3600L * TimeSpan.TicksPerSecond;
private static long CachedHashedTicks(Dictionary<string, ManifestEntry> cache, string relPath)
{
    ManifestEntry ce;
    if (cache != null && cache.TryGetValue(relPath.Replace('\\', '/'), out ce)) return ce.HashedTicks;
    return 0;
}
private static Dictionary<string, ManifestEntry> BuildVerifiedCache(Dictionary<string, object> manifest)
{
Dictionary<string, ManifestEntry> cache = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
if (manifest == null || !manifest.ContainsKey("files")) return cache;
System.Collections.IList files = manifest["files"] as System.Collections.IList;
if (files == null) return cache;
long manifestTicks = 0;
if (manifest.ContainsKey("verifiedUtc") && manifest["verifiedUtc"] != null)
{
DateTime vt;
if (DateTime.TryParse(Convert.ToString(manifest["verifiedUtc"]), System.Globalization.CultureInfo.InvariantCulture,
    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out vt)) manifestTicks = vt.Ticks;
}
long nowTicks = DateTime.UtcNow.Ticks;
foreach (object itemObj in files)
{
Dictionary<string, object> d = itemObj as Dictionary<string, object>;
if (d == null || !d.ContainsKey("path")) continue;
string p = Convert.ToString(d["path"]);
if (string.IsNullOrEmpty(p)) continue;
string level = d.ContainsKey("verified") ? Convert.ToString(d["verified"]) : "";
if (level != "hash") continue;
long sz = -1;
if (d.ContainsKey("size") && d["size"] != null) { long.TryParse(Convert.ToString(d["size"]), out sz); }
long mt = 0;
if (d.ContainsKey("mtimeUtcTicks") && d["mtimeUtcTicks"] != null) { long.TryParse(Convert.ToString(d["mtimeUtcTicks"]), out mt); }
if (sz < 0 || mt <= 0) continue;
long ht = 0;
if (d.ContainsKey("hashedUtcTicks") && d["hashedUtcTicks"] != null) { long.TryParse(Convert.ToString(d["hashedUtcTicks"]), out ht); }
if (ht <= 0) ht = manifestTicks;
if (ht <= 0 || (nowTicks - ht) > CacheMaxAgeTicks) continue;
ManifestEntry e = new ManifestEntry();
e.Path = p.Replace('\\', '/');
e.Size = sz;
e.MtimeTicks = mt;
e.HashedTicks = ht;
e.HashType = d.ContainsKey("hashType") ? Convert.ToString(d["hashType"]) : "";
e.Hash = d.ContainsKey("hash") ? Convert.ToString(d["hash"]) : "";
e.Level = level;
if (!string.IsNullOrEmpty(e.Hash))
{
cache[e.Path] = e;
}
}
return cache;
}
private static bool TryUseVerifiedCache(Dictionary<string, ManifestEntry> cache, string relPath, long localSize, string outFile, bool isLfs, string expectedHash)
{
if (cache == null || cache.Count == 0 || string.IsNullOrEmpty(expectedHash)) return false;
string key = relPath.Replace('\\', '/');
ManifestEntry e;
if (!cache.TryGetValue(key, out e)) return false;
string expectedType = isLfs ? "sha256" : "git-sha1";
if (!string.Equals(e.HashType, expectedType, StringComparison.OrdinalIgnoreCase)) return false;
if (!string.Equals(e.Hash, expectedHash, StringComparison.OrdinalIgnoreCase)) return false;
if (e.Size != localSize) return false;
try
{
long curTicks = new FileInfo(outFile).LastWriteTimeUtc.Ticks;
return curTicks == e.MtimeTicks;
}
catch { return false; }
}
private static string ManifestFilePath(string destDir)
{
return Path.Combine(destDir, ".hfqm.json");
}
private static string JsonEsc(string s)
{
if (s == null) return "";
StringBuilder sb = new StringBuilder();
foreach (char c in s)
{
if (c == '"') sb.Append("\\\"");
else if (c == '\\') sb.Append("\\\\");
else if (c == '\n') sb.Append("\\n");
else if (c == '\r') sb.Append("\\r");
else if (c == '\t') sb.Append("\\t");
else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
else sb.Append(c);
}
return sb.ToString();
}
private bool WriteManifest(string repo, string destDir, string commit, List<ManifestEntry> entries, bool hashEnabled)
{
try
{
entries.Sort(delegate(ManifestEntry a, ManifestEntry b) { return string.CompareOrdinal(a.Path, b.Path); });
int hashed = 0;
foreach (ManifestEntry e in entries) { if (e.Level == "hash") hashed++; }
StringBuilder sb = new StringBuilder();
sb.Append("{\n");
sb.Append("  \"schema\": 1,\n");
sb.Append("  \"repo\": \"").Append(JsonEsc(repo)).Append("\",\n");
sb.Append("  \"commit\": \"").Append(JsonEsc(commit)).Append("\",\n");
sb.Append("  \"commitConfirmed\": ").Append((entries.Count > 0 && hashed == entries.Count) ? "true" : "false").Append(",\n");
sb.Append("  \"appVersion\": \"").Append(JsonEsc(Program.AppVersion)).Append("\",\n");
sb.Append("  \"verifiedUtc\": \"").Append(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)).Append("\",\n");
sb.Append("  \"hashVerifyEnabled\": ").Append(hashEnabled ? "true" : "false").Append(",\n");
sb.Append("  \"fileCount\": ").Append(entries.Count).Append(",\n");
sb.Append("  \"hashVerifiedCount\": ").Append(hashed).Append(",\n");
sb.Append("  \"files\": [\n");
for (int i = 0; i < entries.Count; i++)
{
ManifestEntry e = entries[i];
sb.Append("    {\"path\": \"").Append(JsonEsc(e.Path)).Append("\", \"size\": ").Append(e.Size)
  .Append(", \"mtimeUtcTicks\": ").Append(e.MtimeTicks)
  .Append(", \"hashedUtcTicks\": ").Append(e.Level == "hash" ? e.HashedTicks : 0L)
  .Append(", \"hashType\": \"").Append(e.HashType).Append("\", \"hash\": \"").Append(JsonEsc(e.Hash))
  .Append("\", \"verified\": \"").Append(e.Level).Append("\"}").Append(i < entries.Count - 1 ? "," : "").Append("\n");
}
sb.Append("  ]\n}\n");
string path = ManifestFilePath(destDir);
string tmp = path + ".tmp";
string bak = path + ".bak";
File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
if (File.Exists(path))
{
    try
    {
        File.Replace(tmp, path, bak, true);
        if (File.Exists(bak)) { try { File.Delete(bak); } catch { } }
    }
    catch
    {
        // Some SMB shares reject File.Replace; fall back to preserving .bak until the move succeeds.
        if (File.Exists(bak)) { try { File.Delete(bak); } catch { } }
        File.Move(path, bak);
        try
        {
            File.Move(tmp, path);
            if (File.Exists(bak)) { try { File.Delete(bak); } catch { } }
        }
        catch
        {
            if (!File.Exists(path) && File.Exists(bak)) { try { File.Move(bak, path); } catch { } }
            throw;
        }
    }
}
else
{
    File.Move(tmp, path);
}
return true;
}
catch (Exception ex)
{
AppendConsoleLine(repo, "[WARN] Could not write manifest: " + ex.Message);
return false;
}
}
private static Dictionary<string, object> ReadManifest(string destDir)
{
try
{
string p = ManifestFilePath(destDir);
if (!File.Exists(p)) return null;
return MiniJson.Parse(File.ReadAllText(p, Encoding.UTF8)) as Dictionary<string, object>;
}
catch { return null; }
}
private static System.Collections.IList ExtractSiblingsList(Dictionary<string, object> meta)
{
    if (meta == null || !meta.ContainsKey("siblings") || meta["siblings"] == null)
        return null;
    object raw = meta["siblings"];
    System.Collections.IList list = raw as System.Collections.IList;
    if (list != null) return list;
    System.Collections.IEnumerable en = raw as System.Collections.IEnumerable;
    if (en != null && !(raw is string))
    {
        System.Collections.ArrayList copy = new System.Collections.ArrayList();
        foreach (object o in en) copy.Add(o);
        return copy;
    }
    return null;
}
private static void ExtractBlobMeta(Dictionary<string, object> sib, out bool isLfs, out string expectedHash, out long expectedSize)
{
isLfs = false;
expectedHash = "";
expectedSize = -1;
if (sib.ContainsKey("size") && sib["size"] != null)
{
try { expectedSize = Convert.ToInt64(sib["size"]); } catch { expectedSize = -1; }
}
bool hasLfsObject = (sib.ContainsKey("lfs") && sib["lfs"] is Dictionary<string, object>);
if (hasLfsObject)
{
Dictionary<string, object> lfs = (Dictionary<string, object>)sib["lfs"];
isLfs = true;
string lfsHash = "";
if (lfs.ContainsKey("sha256") && lfs["sha256"] != null)
{
lfsHash = Convert.ToString(lfs["sha256"]).Trim();
}
if (string.IsNullOrEmpty(lfsHash) && lfs.ContainsKey("oid") && lfs["oid"] != null)
{
lfsHash = Convert.ToString(lfs["oid"]).Trim();
}
if (!string.IsNullOrEmpty(lfsHash))
{
expectedHash = lfsHash;
}
if (lfs.ContainsKey("size") && lfs["size"] != null)
{
try { expectedSize = Convert.ToInt64(lfs["size"]); } catch { }
}
}
else if (sib.ContainsKey("blobId") && sib["blobId"] != null)
{
expectedHash = Convert.ToString(sib["blobId"]).Trim();
}
}
private static string RenameCorruptFile(string filePath)
{
    if (!File.Exists(filePath)) return null;
    string stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
    string corruptPath = filePath + ".corrupt-" + stamp;
    int suffix = 1;
    while (File.Exists(corruptPath))
    {
        corruptPath = filePath + ".corrupt-" + stamp + "-" + suffix;
        suffix++;
    }
    File.Move(filePath, corruptPath);
    return corruptPath;
}
private static string EncodeRepoId(string repo)
{
    if (string.IsNullOrEmpty(repo)) return "";
    string[] parts = repo.Split('/');
    for (int i = 0; i < parts.Length; i++)
    {
        parts[i] = Uri.EscapeDataString(parts[i]);
    }
    return string.Join("/", parts);
}
private static readonly Regex RepoIdRegex = new Regex("^[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled);
private static HashResult VerifyFileHash(string filePath, string expectedHash, bool isLfs, CancellationToken cancel)
{
    return VerifyFileHash(filePath, expectedHash, isLfs, cancel, null);
}
private static HashResult VerifyFileHash(string filePath, string expectedHash, bool isLfs, CancellationToken cancel, Action<long, long, double> onProgress)
{
    if (!File.Exists(filePath)) return HashResult.Missing;
    if (string.IsNullOrWhiteSpace(expectedHash)) return HashResult.NoHash;
    expectedHash = expectedHash.Trim();
    // Case 1: LFS file -> 64-character raw SHA-256
    if (isLfs && expectedHash.Length == 64)
    {
        using (FileStream fs = File.OpenRead(filePath))
        using (SHA256 sha256 = SHA256.Create())
        {
            long totalLen = 0;
            try { totalLen = fs.Length; } catch { totalLen = 0; }
            long totalRead = 0;
            long lastReportMs = -500;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            byte[] buffer = new byte[1048576];
            int bytesRead;
            while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                sha256.TransformBlock(buffer, 0, bytesRead, null, 0);
                totalRead += bytesRead;
                if (onProgress != null)
                {
                    long elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs >= 500)
                    {
                        lastReportMs = elapsedMs;
                        try { onProgress(totalRead, totalLen, elapsedMs / 1000.0); } catch { }
                    }
                }
            }
            sha256.TransformFinalBlock(new byte[0], 0, 0);
            if (onProgress != null)
            {
                try { onProgress(totalRead, totalLen, sw.Elapsed.TotalSeconds); } catch { }
            }
            string actual = BitConverter.ToString(sha256.Hash).Replace("-", "");
            return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase) ? HashResult.Verified : HashResult.Mismatch;
        }
    }
    // Case 2: Non-LFS Git file -> 40-character Git Blob SHA-1 ("blob <size>\0" + raw bytes)
    if (!isLfs && expectedHash.Length == 40)
    {
        FileInfo fi = new FileInfo(filePath);
        byte[] header = Encoding.ASCII.GetBytes("blob " + fi.Length + "\0");
        using (FileStream fs = File.OpenRead(filePath))
        using (SHA1 sha1 = SHA1.Create())
        {
            long totalLen = 0;
            try { totalLen = fs.Length; } catch { totalLen = 0; }
            long totalRead = 0;
            long lastReportMs = -500;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            sha1.TransformBlock(header, 0, header.Length, null, 0);
            byte[] buffer = new byte[65536];
            int bytesRead;
            while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                sha1.TransformBlock(buffer, 0, bytesRead, null, 0);
                totalRead += bytesRead;
                if (onProgress != null)
                {
                    long elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs >= 500)
                    {
                        lastReportMs = elapsedMs;
                        try { onProgress(totalRead, totalLen, elapsedMs / 1000.0); } catch { }
                    }
                }
            }
            sha1.TransformFinalBlock(new byte[0], 0, 0);
            if (onProgress != null)
            {
                try { onProgress(totalRead, totalLen, sw.Elapsed.TotalSeconds); } catch { }
            }
            string actual = BitConverter.ToString(sha1.Hash).Replace("-", "");
            return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase) ? HashResult.Verified : HashResult.Mismatch;
        }
    }
    return HashResult.Unsupported;
}
private void UpdateHashProgress(string repo, string actionLabel, string relPath, long done, long total, double elapsedSec)
{
    double speed = elapsedSec > 0.05 ? (done / elapsedSec) : 0;
    int pct = total > 0 ? (int)Math.Min(100, Math.Round(100.0 * done / total)) : 0;
    string speedAndSize;
    if (total > 0)
    {
        string etaStr = speed > 1024 ? FormatEta((total - done) / speed) : "";
        speedAndSize = FormatBytes(done) + " / " + FormatBytes(total);
        if (speed > 0) speedAndSize += " \u2022 " + FormatBytes((long)speed) + "/s";
        if (!string.IsNullOrEmpty(etaStr)) speedAndSize += " \u2022 ETA " + etaStr;
    }
    else
    {
        speedAndSize = FormatBytes(done) + (speed > 0 ? " \u2022 " + FormatBytes((long)speed) + "/s" : "");
    }
    lock (activeProgLock)
    {
        activeDownloads[repo] = new ActiveDownloadProgress
        {
            Repo = repo,
            CurrentFile = actionLabel + " " + relPath,
            Percent = pct,
            SpeedAndSize = speedAndSize
        };
        activeProgDirty = true;
    }
}
private HashResult HashFileWithDiag(string repo, string filePath, string relPath, string expectedHash, bool isLfs, string phaseLabel, bool updateBar, CancellationToken cancel, out long bytesHashed, out double elapsedSec)
{
    bytesHashed = 0;
    elapsedSec = 0;
    long fileSize = 0;
    try { if (File.Exists(filePath)) fileSize = new FileInfo(filePath).Length; } catch { fileSize = 0; }
    string hashLabel = isLfs ? "SHA-256" : "Git-SHA1";
    const long logStartThreshold = 50L * 1024 * 1024;
    const long heartbeatSizeThreshold = 1024L * 1024 * 1024;
    if (fileSize >= logStartThreshold)
    {
        AppendConsoleLine(repo, "[DEBUG] " + phaseLabel + " (" + hashLabel + ") " + relPath + " (" + FormatBytes(fileSize) + ")...");
    }
    if (updateBar && fileSize > 0)
    {
        UpdateHashProgress(repo, phaseLabel == "Verifying" ? "verifying" : "hashing", relPath, 0, fileSize, 0);
    }
    long lastBytes = 0;
    long nextHeartbeatSec = 15;
    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
    HashResult hr = VerifyFileHash(filePath, expectedHash, isLfs, cancel, delegate(long done, long total, double elap)
    {
        lastBytes = done;
        if (updateBar)
        {
            UpdateHashProgress(repo, phaseLabel == "Verifying" ? "verifying" : "hashing", relPath, done, total, elap);
        }
        if (total >= heartbeatSizeThreshold && elap >= nextHeartbeatSec)
        {
            nextHeartbeatSec = ((long)elap / 15 + 1) * 15;
            double spd = elap > 0.05 ? done / elap : 0;
            int pct = total > 0 ? (int)Math.Min(100, Math.Round(100.0 * done / total)) : 0;
            string eta = spd > 1024 ? FormatEta((total - done) / spd) : "";
            AppendConsoleLine(repo, "[VERIFY] " + hashLabel + " " + relPath + ": " + FormatBytes(done) + " / " + FormatBytes(total) + " (" + pct + "%" + (spd > 0 ? ", " + FormatBytes((long)spd) + "/s" : "") + (!string.IsNullOrEmpty(eta) ? ", ETA " + eta : "") + ")");
        }
    });
    elapsedSec = sw.Elapsed.TotalSeconds;
    bytesHashed = lastBytes > 0 ? lastBytes : ((hr == HashResult.Verified || hr == HashResult.Mismatch) ? fileSize : 0);
    if ((hr == HashResult.Verified || hr == HashResult.Mismatch) && (fileSize >= logStartThreshold || elapsedSec >= 1.0))
    {
        double mbps = elapsedSec > 0.001 ? (bytesHashed / (1024.0 * 1024.0)) / elapsedSec : 0;
        AppendConsoleLine(repo, "[DEBUG] " + hashLabel + " " + hr + " in " + elapsedSec.ToString("0.0") + "s (" + mbps.ToString("0.0") + " MB/s): " + relPath);
    }
    return hr;
}
// ---- S1/S2: redirect handling and token scoping -------------------------------------------------------------
// The bearer token is sent only to Hugging Face's own hosts (never to the CDN a download redirects to), and never
// appears on a process command line. Redirects are followed manually so every hop can be checked.
private const int MaxRedirectHops = 10;
private static bool IsTrustedHfHost(Uri u)
{
if (u == null || u.Scheme != Uri.UriSchemeHttps) return false;
string h = u.Host.ToLowerInvariant();
return h == "huggingface.co" || h == "www.huggingface.co" || h == "hf.co";
}
// Host + path only: signed CDN URLs carry credentials in the query string, which must never reach the log.
private static string SafeUrlForLog(Uri u)
{
return u.Scheme + "://" + u.Host + u.AbsolutePath;
}
// ---- A9: HTTP retry with backoff ------------------------------------------------------------------------------
// Rate limits (429) and temporary server errors (502/503/504) are retried a few times before the file is failed. A Retry-After
// header (seconds or a date) is honored, up to a cap; otherwise the wait doubles each time with a little random jitter.
private const int MaxHttpRetries = 4;
private const int MaxRetryAfterSeconds = 120;
private static readonly Random backoffRandom = new Random();
private static bool IsRetryableStatus(int code)
{
return code == 429 || code == 502 || code == 503 || code == 504;
}
private static int ComputeBackoffSeconds(HttpWebResponse r, int attempt)
{
try
{
string ra = r == null ? null : r.Headers["Retry-After"];
if (!string.IsNullOrEmpty(ra))
{
int secs;
if (int.TryParse(ra.Trim(), out secs)) return Math.Min(MaxRetryAfterSeconds, Math.Max(1, secs));
DateTime when;
if (DateTime.TryParse(ra, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out when))
{
return Math.Min(MaxRetryAfterSeconds, Math.Max(1, (int)Math.Ceiling((when - DateTime.UtcNow).TotalSeconds)));
}
}
}
catch { }
int baseSecs = Math.Min(30, 2 << attempt);
int jitter;
lock (backoffRandom) { jitter = backoffRandom.Next(0, 1000); }
return baseSecs + (jitter >= 500 ? 1 : 0);
}
private HttpWebResponse GetResponseWithBackoff(Func<HttpWebRequest> create, CancellationToken cancel, string logPrefix, out HttpWebRequest usedReq)
{
for (int attempt = 0; ; attempt++)
{
HttpWebRequest req = create();
try
{
using (CancellationTokenRegistration ctr = cancel.Register(delegate { try { req.Abort(); } catch { } }))
{
HttpWebResponse resp = (HttpWebResponse)req.GetResponse();
usedReq = req;
return resp;
}
}
catch (WebException wex)
{
if (cancel.IsCancellationRequested) throw;
HttpWebResponse er = wex.Response as HttpWebResponse;
int code = er == null ? 0 : (int)er.StatusCode;
if (!IsRetryableStatus(code) || attempt >= MaxHttpRetries) throw;
int wait = ComputeBackoffSeconds(er, attempt);
string host = req.RequestUri.Host;
try { er.Close(); } catch { }
AppendConsoleLine(logPrefix, "[DEBUG] HTTP " + code + " from " + host + "; retrying in " + wait + "s (retry " + (attempt + 1) + "/" + MaxHttpRetries + ")");
if (cancel.WaitHandle.WaitOne(wait * 1000)) throw new WebException("Cancelled while waiting to retry.", WebExceptionStatus.RequestCanceled);
}
}
}
private HttpWebResponse GetResponseFollowingRedirects(string startUri, string token, long rangeFrom, int timeoutMs, int readWriteTimeoutMs, CancellationToken cancel, string logPrefix, out HttpWebRequest finalReq)
{
Uri current = new Uri(startUri);
for (int hop = 0; hop <= MaxRedirectHops; hop++)
{
Uri hopUri = current;
Func<HttpWebRequest> createHop = delegate
{
HttpWebRequest hr = (HttpWebRequest)WebRequest.Create(hopUri);
hr.Method = "GET";
hr.AllowAutoRedirect = false;
hr.Timeout = timeoutMs;
hr.ReadWriteTimeout = readWriteTimeoutMs;
hr.UserAgent = "HFQueueManager/" + Program.AppVersion;
if (IsTrustedHfHost(hopUri) && !string.IsNullOrEmpty(token))
{
hr.Headers["Authorization"] = "Bearer " + token;
}
if (rangeFrom > 0)
{
hr.AddRange(rangeFrom);
}
return hr;
};
HttpWebRequest req;
HttpWebResponse resp = GetResponseWithBackoff(createHop, cancel, logPrefix, out req);
int code = (int)resp.StatusCode;
if (code >= 300 && code < 400)
{
string loc = resp.Headers["Location"];
try { resp.Close(); } catch { }
if (string.IsNullOrEmpty(loc))
{
throw new WebException("HTTP " + code + " redirect without a Location header.");
}
Uri next = new Uri(current, loc);
if (next.Scheme != Uri.UriSchemeHttps)
{
throw new WebException("Refusing redirect to a non-HTTPS URL (" + next.Scheme + ").");
}
if (settings.LogRedirects) AppendConsoleLine(logPrefix, "[DEBUG] HTTP " + code + " -> " + SafeUrlForLog(next) + (IsTrustedHfHost(next) && !string.IsNullOrEmpty(token) ? " (token sent)" : " (no token)"));
current = next;
continue;
}
finalReq = req;
return resp;
}
throw new WebException("Too many redirects (more than " + MaxRedirectHops + ").");
}
private string HfApiGetString(string uri, string token, int timeoutMs, CancellationToken cancel)
{
HttpWebRequest finalReq;
using (HttpWebResponse resp = GetResponseFollowingRedirects(uri, token, 0, timeoutMs, timeoutMs, cancel, "SYSTEM", out finalReq))
using (CancellationTokenRegistration ctr = cancel.Register(delegate { try { finalReq.Abort(); } catch { } }))
using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
{
return sr.ReadToEnd();
}
}
// Decides how curl should fetch a file without ever exposing the token to a non-Hugging-Face host (older curl.exe builds
// forward custom Authorization headers across hosts). Follows redirects with HEAD requests while the URL is on a trusted
// host; as soon as the chain leaves it, hands curl that (pre-signed) URL with no token at all. If the URL never leaves a
// trusted host, curl gets it with the token supplied through a private header file.
private bool ResolveCurlTarget(string repoPrefix, string fileUri, string token, CancellationToken cancel, out string curlUrl, out bool sendToken)
{
curlUrl = fileUri;
sendToken = false;
try
{
Uri current = new Uri(fileUri);
string currentStr = fileUri;
for (int hop = 0; hop <= MaxRedirectHops; hop++)
{
if (!IsTrustedHfHost(current))
{
curlUrl = currentStr;
sendToken = false;
return true;
}
Uri headUri = current;
Func<HttpWebRequest> createHead = delegate
{
HttpWebRequest hr = (HttpWebRequest)WebRequest.Create(headUri);
hr.Method = "HEAD";
hr.AllowAutoRedirect = false;
hr.Timeout = 30000;
hr.UserAgent = "HFQueueManager/" + Program.AppVersion;
if (!string.IsNullOrEmpty(token))
{
hr.Headers["Authorization"] = "Bearer " + token;
}
return hr;
};
HttpWebRequest headReq;
HttpWebResponse resp = GetResponseWithBackoff(createHead, cancel, repoPrefix, out headReq);
using (resp)
{
int code = (int)resp.StatusCode;
if (code >= 300 && code < 400)
{
string loc = resp.Headers["Location"];
if (string.IsNullOrEmpty(loc)) return false;
Uri next = new Uri(current, loc);
if (next.Scheme != Uri.UriSchemeHttps) return false;
if (settings.LogRedirects) AppendConsoleLine(repoPrefix, "[DEBUG] HTTP " + code + " -> " + SafeUrlForLog(next) + (IsTrustedHfHost(next) ? "" : " (curl will fetch this URL without the token)"));
currentStr = loc.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? loc : next.AbsoluteUri;
current = next;
continue;
}
curlUrl = currentStr;
sendToken = !string.IsNullOrEmpty(token);
return true;
}
}
return false;
}
catch (Exception ex)
{
WebException resolveWex = ex as WebException;
HttpWebResponse resolveResp = resolveWex == null ? null : resolveWex.Response as HttpWebResponse;
if (resolveResp != null && ((int)resolveResp.StatusCode == 401 || (int)resolveResp.StatusCode == 403))
{
NoteAccessDenied(repoPrefix, (int)resolveResp.StatusCode);
}
else if (!cancel.IsCancellationRequested)
{
AppendConsoleLine(repoPrefix, "[DEBUG] Could not resolve download URL: " + ex.Message);
}
return false;
}
}
private static bool staleCurlHeaderFilesCleaned = false;
// Writes "Authorization: Bearer ..." to a private temp file for curl's -H @file. The caller deletes it right after the
// curl process exits; files orphaned by a crash or forced exit are swept (once per run) when the next one is written.
private static string WriteCurlHeaderFile(string token)
{
string dir = Path.GetTempPath();
if (!staleCurlHeaderFilesCleaned)
{
staleCurlHeaderFilesCleaned = true;
try
{
foreach (string old in Directory.GetFiles(dir, "hfqm_*.hdr"))
{
try { File.Delete(old); } catch { }
}
}
catch { }
}
string path = Path.Combine(dir, "hfqm_" + Guid.NewGuid().ToString("N") + ".hdr");
File.WriteAllText(path, "Authorization: Bearer " + token + "\r\n", new UTF8Encoding(false));
return path;
}
// ---- Access problems (gated or private repos, bad token) ---------------------------------------------------------
// HTTP 401/403 will not fix itself in 15 seconds, so these are not retried: one clear message, and the repo is marked Failed
// with the reason shown in the grid.
private readonly object diskCheckLock = new object();
// Set when a Move Top/Up/Down/Bottom happens while the repo grid is sorted by a column: the sort is dropped so the new queue order is visible.
private bool repoSortSuppressed = false;
private bool queueOrderDirty = false;
private List<string> pendingRepoOrder = null;
private long diskReservedBytes = 0;
private readonly Dictionary<string, long> repoDiskReserved = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
// Free-space checks run per repo, so repos that start together would each see the same free space. Each repo reserves the
// bytes it still needs (released when the repo finishes) and later checks include what the others have reserved.
private void ReserveDisk(string repo, long bytes)
{
    if (bytes <= 0 || string.IsNullOrEmpty(repo)) return;
    lock (repoDiskReserved)
    {
        long old;
        if (repoDiskReserved.TryGetValue(repo, out old)) Interlocked.Add(ref diskReservedBytes, -old);
        repoDiskReserved[repo] = bytes;
        Interlocked.Add(ref diskReservedBytes, bytes);
    }
}
private void ReleaseDiskReservation(string repo)
{
    if (string.IsNullOrEmpty(repo)) return;
    lock (repoDiskReserved)
    {
        long old;
        if (repoDiskReserved.TryGetValue(repo, out old))
        {
            repoDiskReserved.Remove(repo);
            Interlocked.Add(ref diskReservedBytes, -old);
        }
    }
}
// Not enough free space will not fix itself in 15 seconds: reuse the no-retry path used for access problems.
private void NoteLowDisk(string repo)
{
    if (string.IsNullOrEmpty(repo) || repo == "SYSTEM") return;
    lock (accessDeniedRepos) { accessDeniedRepos[repo] = -2; }
    lock (repoFailReason) { repoFailReason[repo] = "low disk space"; }
}
private readonly Dictionary<string, int> accessDeniedRepos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
private readonly Dictionary<string, string> repoFailReason = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
private void NoteAccessDenied(string repo, int code)
{
if (string.IsNullOrEmpty(repo) || repo == "SYSTEM") return;
lock (accessDeniedRepos)
{
if (accessDeniedRepos.ContainsKey(repo)) return;
accessDeniedRepos[repo] = code;
}
string reason = code == 401 ? "not authorized (check token)" : "access denied (gated or private)";
lock (repoFailReason) { repoFailReason[repo] = reason; }
if (code == 401)
{
AppendConsoleLine(repo, "[ERROR] Not authorized (HTTP 401): the token is missing, expired or invalid. Check the token in Settings, then use Reset Failed.");
}
else
{
AppendConsoleLine(repo, "[ERROR] Access denied (HTTP 403): this repo is gated or private. Accept the terms at https://huggingface.co/" + repo + " (signed in as the account that owns your token), then use Reset Failed. Not retrying.");
}
}
private bool IsAccessDenied(string repo)
{
lock (accessDeniedRepos) { return accessDeniedRepos.ContainsKey(repo); }
}
private void ClearAccessDenied(string repo)
{
lock (accessDeniedRepos) { accessDeniedRepos.Remove(repo); }
lock (repoFailReason) { repoFailReason.Remove(repo); }
}
private static bool IsRetryableCurlExit(int code)
{
// 6 host not resolved, 7 connect failed, 18 partial transfer, 28 timeout, 35 TLS connect, 52 empty reply, 55 send, 56 receive
return code == 6 || code == 7 || code == 18 || code == 28 || code == 35 || code == 52 || code == 55 || code == 56;
}
private bool DownloadFileNativeHttp(string repoPrefix, string fileUri, string outFile, string apiToken, bool resume, CancellationToken cancel)
{
try
{
long existingLen = 0;
if (resume && File.Exists(outFile))
{
try { existingLen = new FileInfo(outFile).Length; } catch { existingLen = 0; }
}
HttpWebRequest req;
using (HttpWebResponse resp = GetResponseFollowingRedirects(fileUri, apiToken, existingLen, 60000, 120000, cancel, repoPrefix, out req))
using (CancellationTokenRegistration ctr = cancel.Register(delegate { try { req.Abort(); } catch { } }))
{
bool isPartial = (resp.StatusCode == HttpStatusCode.PartialContent) && existingLen > 0;
if (existingLen > 0 && !isPartial)
{
AppendConsoleLine(repoPrefix, "[DEBUG] Server returned HTTP " + ((int)resp.StatusCode) + " to Range request for " + Path.GetFileName(outFile) + "; restarting from byte 0.");
}
FileMode mode = isPartial ? FileMode.Append : FileMode.Create;
using (Stream rs = resp.GetResponseStream())
using (FileStream fs = new FileStream(outFile, mode, FileAccess.Write, FileShare.None, 1048576))
{
byte[] buf = new byte[1048576];
int read;
while ((read = rs.Read(buf, 0, buf.Length)) > 0)
{
if (cancel.IsCancellationRequested) return false;
fs.Write(buf, 0, read);
}
}
}
return File.Exists(outFile);
}
catch (WebException wex)
{
HttpWebResponse hresp = wex.Response as HttpWebResponse;
if (hresp != null && ((int)hresp.StatusCode == 401 || (int)hresp.StatusCode == 403)) NoteAccessDenied(repoPrefix, (int)hresp.StatusCode);
if (hresp != null && hresp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && File.Exists(outFile))
{
AppendConsoleLine(repoPrefix, "[DEBUG] HTTP 416 for " + Path.GetFileName(outFile) + "; treating as already complete and verifying.");
return true;
}
string statusInfo = "";
if (hresp != null) statusInfo = " HTTP " + ((int)hresp.StatusCode) + " " + hresp.StatusDescription;
AppendConsoleLine(repoPrefix, "[DEBUG] Native HTTP failed for " + Path.GetFileName(outFile) + ":" + statusInfo + " " + wex.Message);
return false;
}
catch (Exception ex)
{
AppendConsoleLine(repoPrefix, "[DEBUG] Native HTTP error for " + Path.GetFileName(outFile) + ": " + ex.Message);
return false;
}
}
private static string FormatEta(double seconds)
{
if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 864000) return "";
TimeSpan ts = TimeSpan.FromSeconds(seconds);
if (ts.TotalHours >= 1) return ((int)ts.TotalHours) + "h " + ts.Minutes.ToString("00") + "m";
if (ts.TotalMinutes >= 1) return ts.Minutes + "m " + ts.Seconds.ToString("00") + "s";
return Math.Max(1, ts.Seconds) + "s";
}
private System.Threading.Timer StartPartProgressTimer(string repo, string displayFile, string partFile, long expectedSize)
{
long startBytes = 0;
try { if (File.Exists(partFile)) startBytes = new FileInfo(partFile).Length; } catch { startBytes = 0; }
DateTime startUtc = DateTime.UtcNow;
int busy = 0;
return new System.Threading.Timer(delegate
{
// A slow share can make one tick take longer than the period; never run two at once.
if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
try
{
if (!File.Exists(partFile)) return;
long curBytes = new FileInfo(partFile).Length;
double elapsed = Math.Max(0.2, (DateTime.UtcNow - startUtc).TotalSeconds);
long gained = Math.Max(0, curBytes - startBytes);
double speed = gained / elapsed;
int pct = 0;
string speedAndSize;
if (expectedSize > 0)
{
pct = (int)Math.Max(0, Math.Min(100, Math.Round(100.0 * curBytes / expectedSize)));
string etaStr = speed > 1024 ? FormatEta((expectedSize - curBytes) / speed) : "";
speedAndSize = FormatBytes(curBytes) + " / " + FormatBytes(expectedSize);
if (speed > 0) speedAndSize += " • " + FormatBytes((long)speed) + "/s";
if (!string.IsNullOrEmpty(etaStr)) speedAndSize += " • ETA " + etaStr;
}
else
{
speedAndSize = FormatBytes(curBytes) + (speed > 0 ? " • " + FormatBytes((long)speed) + "/s" : "");
}
lock (activeProgLock)
{
ActiveDownloadProgress prog;
// The row is created when the repo starts and removed when it ends. A callback that was already running when the
// timer was disposed must not bring it back.
if (!activeDownloads.TryGetValue(repo, out prog)) return;
prog.CurrentFile = displayFile;
prog.Percent = pct;
prog.SpeedAndSize = speedAndSize;
activeProgDirty = true;
}
}
catch { }
finally { Interlocked.Exchange(ref busy, 0); }
}, null, 500, 1000);
}
private bool CompleteRepoWithCurl(RepoWorkItem item, string apiToken, bool verifyHashes, CancellationToken cancel)
{
if (cancel.IsCancellationRequested) return false;
bool hasCurl = !string.IsNullOrEmpty(curlPath);
if (!hasCurl)
{
AppendConsoleLine(item.Repo, "[DEBUG] curl.exe not found; using built-in C# HttpWebRequest downloader (307-safe).");
}
try
{
string apiUri = HfHost + "/api/models/" + EncodeRepoId(item.Repo) + "?blobs=true";
string json = HfApiGetString(apiUri, apiToken, 30000, cancel);
Dictionary<string, object> meta = ParseJsonObject(json);
if (meta == null || !meta.ContainsKey("siblings"))
{
AppendConsoleLine(item.Repo, "HF API metadata missing siblings list.");
return false;
}
System.Collections.IList siblings = ExtractSiblingsList(meta);
if (siblings == null)
{
    string rawType = (meta["siblings"] == null) ? "null" : meta["siblings"].GetType().FullName;
    AppendConsoleLine(item.Repo, "[DEBUG] HF API siblings field could not be read as a list (type=" + rawType + ").");
    return false;
}
if (siblings.Count == 0)
{
    AppendConsoleLine(item.Repo, "[DEBUG] HF API returned 0 files in siblings list.");
    return false;
}
AppendConsoleLine(item.Repo, "Checking " + siblings.Count + " file(s) via ?blobs=true (hash verify: " + (verifyHashes ? "ON" : "OFF") + ")...");
bool allGood = true;
int idx = 0;
int skipped = 0;
int sizeOnly = 0;
int downloaded = 0;
int hashFailed = 0;
List<ManifestEntry> mEntries = new List<ManifestEntry>();
Dictionary<string, ManifestEntry> verifiedCache = verifyHashes ? BuildVerifiedCache(ReadManifest(item.DestDir)) : new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
int cacheHits = 0;
int hashedCount = 0;
long totalHashedBytes = 0;
double totalHashSec = 0;
string commitSha = meta.ContainsKey("sha") ? Convert.ToString(meta["sha"]) : "";
// Pin every file of this run to the commit the file list came from, so a repo updated mid-download can't mix versions.
string pinRef = "main";
if (commitSha != null && Regex.IsMatch(commitSha, "^[0-9a-f]{40}$"))
{
pinRef = commitSha;
AppendConsoleLine(item.Repo, "[DEBUG] Pinned to commit " + commitSha.Substring(0, 7) + ".");
}
long repoTotalBytes = 0;
long preflightNeededBytes = 0;
foreach (object sibObjPre in siblings)
{
Dictionary<string, object> sibPre = sibObjPre as Dictionary<string, object>;
if (sibPre == null || !sibPre.ContainsKey("rfilename")) continue;
string rpPre = Convert.ToString(sibPre["rfilename"]);
if (string.IsNullOrEmpty(rpPre)) continue;
bool lfsPre; string hPre; long szPre;
ExtractBlobMeta(sibPre, out lfsPre, out hPre, out szPre);
if (szPre <= 0) continue;
try
{
string ofPre = SafeCombineRelative(item.DestDir, rpPre);
if (File.Exists(ofPre))
{
long lsPre = new FileInfo(ofPre).Length;
if (lsPre == szPre) continue;
if (lsPre > 0 && lsPre < szPre) { preflightNeededBytes += (szPre - lsPre); continue; }
}
string pfPre = ofPre + ".part";
if (File.Exists(pfPre))
{
long psPre = new FileInfo(pfPre).Length;
if (psPre > 0 && psPre < szPre) { preflightNeededBytes += (szPre - psPre); continue; }
}
preflightNeededBytes += szPre;
}
catch { preflightNeededBytes += szPre; }
}
lock (diskCheckLock)
{
ReleaseDiskReservation(item.Repo);
if (preflightNeededBytes > 0)
{
ulong freeBytes;
if (TryGetFreeBytes(settings.TargetRoot, out freeBytes))
{
const ulong headroomBytes = 1073741824UL; // 1 GB safety buffer
long reservedOthers = Interlocked.Read(ref diskReservedBytes);
ulong required = (ulong)preflightNeededBytes + (ulong)reservedOthers + headroomBytes;
if (freeBytes < required)
{
double needGB = preflightNeededBytes / (1024.0 * 1024.0 * 1024.0);
double freeGB = freeBytes / (1024.0 * 1024.0 * 1024.0);
string msg = "Low disk space: need " + needGB.ToString("0.00") + " GB (+1.00 GB buffer" + (reservedOthers > 0 ? ", + " + (reservedOthers / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB reserved by other running repos" : "") + "), only " + freeGB.ToString("0.00") + " GB free. Not retrying; free some space, then use Reset Failed.";
AppendConsoleLine(item.Repo, "[WARN] " + msg);
NoteLowDisk(item.Repo);
return false;
}
ReserveDisk(item.Repo, preflightNeededBytes);
}
}
}
foreach (object sibObj in siblings)
{
idx++;
if (cancel.IsCancellationRequested) return false;
Dictionary<string, object> sib = sibObj as Dictionary<string, object>;
if (sib == null || !sib.ContainsKey("rfilename")) continue;
string relPath = Convert.ToString(sib["rfilename"]);
if (string.IsNullOrEmpty(relPath)) continue;
bool isLfs;
string expectedHash;
long expectedSize;
ExtractBlobMeta(sib, out isLfs, out expectedHash, out expectedSize);
if (expectedSize > 0) repoTotalBytes += expectedSize;
string hashLabel = isLfs ? "SHA-256" : "Git-SHA1";
string outFile = SafeCombineRelative(item.DestDir, relPath);
string partFile = outFile + ".part";
string corruptBackup = null;
bool existingHashOk = false;
long existingHashedTicks = 0;
bool needsDownload = !File.Exists(outFile);
bool canResume = false;
if (!needsDownload)
{
long localSize = -1;
try { localSize = new FileInfo(outFile).Length; } catch { localSize = -1; }
if (localSize == 0)
{
needsDownload = true;
}
else if (expectedSize >= 0 && localSize != expectedSize)
{
if (localSize > 0 && localSize < expectedSize)
{
if (!File.Exists(partFile))
{
try { File.Move(outFile, partFile); } catch { }
}
canResume = File.Exists(partFile);
needsDownload = true;
AppendConsoleLine(item.Repo, "Partial file " + relPath + " (" + localSize + "/" + expectedSize + " bytes); resuming via .part...");
}
else
{
try { corruptBackup = RenameCorruptFile(outFile); } catch { }
AppendConsoleLine(item.Repo, "Size mismatch on " + relPath + " (" + localSize + " vs " + expectedSize + "); moved aside for re-download.");
needsDownload = true;
}
}
else if (verifyHashes)
{
if (TryUseVerifiedCache(verifiedCache, relPath, localSize, outFile, isLfs, expectedHash))
{
existingHashOk = true;
existingHashedTicks = CachedHashedTicks(verifiedCache, relPath);
cacheHits++;
AppendConsoleLine(item.Repo, "[DEBUG] Verified cache hit for " + relPath + " (unchanged).");
}
else
{
HashResult hr;
long hBytes = 0;
double hSec = 0;
try { hr = HashFileWithDiag(item.Repo, outFile, relPath, expectedHash, isLfs, "Hashing", true, cancel, out hBytes, out hSec); }
catch (OperationCanceledException) { return false; }
if (hr == HashResult.Verified || hr == HashResult.Mismatch) { hashedCount++; totalHashedBytes += hBytes; totalHashSec += hSec; }
if (hr == HashResult.Mismatch)
{
hashFailed++;
try { corruptBackup = RenameCorruptFile(outFile); } catch { }
AppendConsoleLine(item.Repo, hashLabel + " mismatch on " + relPath + "; renamed to .corrupt backup & re-downloading...");
if (expectedSize > 0)
{
    lock (diskCheckLock)
    {
        ulong curFree;
        if (TryGetFreeBytes(item.DestDir, out curFree))
        {
            const ulong headroomBytes = 1073741824UL; // 1 GB safety buffer
            long reservedOthers = Interlocked.Read(ref diskReservedBytes);
            ulong needNow = (ulong)expectedSize + (ulong)reservedOthers + headroomBytes;
            if (curFree < needNow)
            {
                double needGB = expectedSize / (1024.0 * 1024.0 * 1024.0);
                double freeGB = curFree / (1024.0 * 1024.0 * 1024.0);
                AppendConsoleLine(item.Repo, "[WARN] Low disk space for replacement of " + relPath + ": need " + needGB.ToString("0.00") + " GB (+1.00 GB buffer" + (reservedOthers > 0 ? ", + " + (reservedOthers / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB reserved by other running repos" : "") + "), only " + freeGB.ToString("0.00") + " GB free. Not retrying; free some space, then use Reset Failed.");
                NoteLowDisk(item.Repo);
                return false;
            }
        }
    }
}
needsDownload = true;
}
else if (hr == HashResult.Missing)
{
AppendConsoleLine(item.Repo, "[WARN] " + relPath + " disappeared while being verified; re-downloading.");
needsDownload = true;
}
else if (hr == HashResult.Unsupported || hr == HashResult.NoHash)
{
sizeOnly++;
AppendConsoleLine(item.Repo, "[WARN] " + relPath + ": " + hr + " (size-checked only, not hash-verified).");
}
else if (hr == HashResult.Verified)
{
existingHashOk = true;
existingHashedTicks = DateTime.UtcNow.Ticks;
}
}
}
}
bool partAlreadyComplete = false;
if (needsDownload && File.Exists(partFile))
{
long pSize = -1;
try { pSize = new FileInfo(partFile).Length; } catch { pSize = -1; }
if (expectedSize >= 0 && pSize == expectedSize)
{
partAlreadyComplete = true;
AppendConsoleLine(item.Repo, "[DEBUG] Found complete .part for " + relPath + " (" + pSize + " bytes); skipping download and verifying.");
}
else if (pSize > 0 && (expectedSize < 0 || pSize < expectedSize))
{
canResume = true;
AppendConsoleLine(item.Repo, "Resuming .part for " + relPath + " (" + pSize + (expectedSize >= 0 ? "/" + expectedSize : "") + " bytes)...");
}
}
if (!needsDownload)
{
skipped++;
AddManifestEntry(mEntries, relPath, outFile, isLfs, expectedHash, existingHashOk ? "hash" : "size", existingHashedTicks);
continue;
}
string parentDir = Path.GetDirectoryName(outFile);
if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
{
Directory.CreateDirectory(parentDir);
}
bool fetched = partAlreadyComplete;
if (!fetched)
{
System.Threading.Timer partProgTimer = StartPartProgressTimer(item.Repo, relPath, partFile, expectedSize);
try
{
lock (activeProgLock)
{
activeDownloads[item.Repo] = new ActiveDownloadProgress
{
Repo = item.Repo,
CurrentFile = relPath + (hasCurl ? " (curl)" : " (native)"),
Percent = (int)Math.Round(100.0 * idx / siblings.Count)
};
activeProgDirty = true;
}
AppendConsoleLine(item.Repo, "[DEBUG] Fetching (" + idx + "/" + siblings.Count + "): " + relPath + (expectedSize >= 0 ? " (" + expectedSize.ToString("N0") + " bytes)" : ""));
string fileUri = HfHost + "/" + EncodeRepoId(item.Repo) + "/resolve/" + pinRef + "/" + EncodeRepoPath(relPath);
bool curlThisFile = hasCurl;
string curlUrl = fileUri;
bool curlSendToken = false;
if (curlThisFile && !ResolveCurlTarget(item.Repo, fileUri, apiToken, cancel, out curlUrl, out curlSendToken))
{
if (IsAccessDenied(item.Repo)) return false;
curlThisFile = false;
if (!cancel.IsCancellationRequested)
{
AppendConsoleLine(item.Repo, "[DEBUG] Could not pre-resolve the download URL for " + relPath + "; using native HTTP for this file.");
}
}
if (curlThisFile)
{
// A connection reset (exit 56 and similar) usually clears in seconds: retry curl with resume a couple of times before
// falling back to the single-stream built-in downloader.
int curlRetriesLeft = 2;
int code = -1;
while (true)
{
string headerFile = null;
try
{
StringBuilder args = new StringBuilder();
args.Append("-s -S -f ").Append(canResume ? "-C - " : "").Append("-L ");
if (curlSendToken)
{
// Token goes to curl through a private header file, never on the command line (readable by other processes).
// --max-redirs 0: if a trusted URL ever redirects after all, fail instead of letting an older curl forward the header.
headerFile = WriteCurlHeaderFile(apiToken);
args.Append("--max-redirs 0 -H ").Append(QuoteArg("@" + headerFile)).Append(" ");
}
args.Append(QuoteArg(curlUrl)).Append(" -o ").Append(QuoteArg(partFile));
code = RunExternalProcess(item.Repo, curlPath, args.ToString(), cancel);
}
finally
{
if (headerFile != null)
{
try { File.Delete(headerFile); } catch { }
}
}
if (code == 0 && File.Exists(partFile))
{
fetched = true;
break;
}
if (cancel.IsCancellationRequested)
{
AppendConsoleLine(item.Repo, "[DEBUG] curl stopped for " + relPath + " (cancelled).");
break;
}
if (curlRetriesLeft > 0 && IsRetryableCurlExit(code))
{
curlRetriesLeft--;
int waitSecs = (2 - curlRetriesLeft) * 3;
AppendConsoleLine(item.Repo, "[DEBUG] curl exit " + code + " (network) for " + relPath + "; retrying with resume in " + waitSecs + "s (" + curlRetriesLeft + " retr" + (curlRetriesLeft == 1 ? "y" : "ies") + " left).");
if (cancel.WaitHandle.WaitOne(waitSecs * 1000)) break;
long retryLen = -1;
try { retryLen = File.Exists(partFile) ? new FileInfo(partFile).Length : -1; } catch { retryLen = -1; }
if (expectedSize >= 0 && retryLen == expectedSize)
{
fetched = true;
break;
}
canResume = retryLen > 0;
string freshUrl;
bool freshSend;
if (ResolveCurlTarget(item.Repo, fileUri, apiToken, cancel, out freshUrl, out freshSend))
{
curlUrl = freshUrl;
curlSendToken = freshSend;
continue;
}
break;
}
AppendConsoleLine(item.Repo, "[DEBUG] curl failed (exit " + code + ") for " + relPath + "; trying native HTTP...");
break;
}
}
if (!fetched && !cancel.IsCancellationRequested)
{
long retryPartSize = 0;
try { if (File.Exists(partFile)) retryPartSize = new FileInfo(partFile).Length; } catch { retryPartSize = 0; }
bool nativeResume = (retryPartSize > 0 && (expectedSize < 0 || retryPartSize < expectedSize));
if (expectedSize >= 0 && retryPartSize == expectedSize)
{
AppendConsoleLine(item.Repo, "[DEBUG] .part already reached full size (" + retryPartSize + " bytes) before native fallback; proceeding to verify.");
fetched = true;
}
else
{
lock (activeProgLock)
{
activeDownloads[item.Repo] = new ActiveDownloadProgress
{
Repo = item.Repo,
CurrentFile = relPath + " (native)",
Percent = (int)Math.Round(100.0 * idx / siblings.Count)
};
activeProgDirty = true;
}
fetched = DownloadFileNativeHttp(item.Repo, fileUri, partFile, apiToken, nativeResume, cancel);
if (!fetched && IsAccessDenied(item.Repo)) return false;
}
}
}
finally
{
try { partProgTimer.Dispose(); } catch { }
}
}
if (!fetched)
{
if (cancel.IsCancellationRequested)
{
AppendConsoleLine(item.Repo, "Cancelled before " + relPath + " finished; the .part file is kept for resume.");
return false;
}
AppendConsoleLine(item.Repo, "Download failed for " + relPath);
allGood = false;
continue;
}
if (expectedSize >= 0)
{
long actualSize = -1;
try { actualSize = new FileInfo(partFile).Length; } catch { actualSize = -1; }
if (actualSize != expectedSize)
{
AppendConsoleLine(item.Repo, "Post-download size mismatch on " + relPath + " (" + actualSize + " vs " + expectedSize + "); keeping .part for inspection/retry.");
allGood = false;
continue;
}
}
bool verifiedOk = true;
bool hashVerified = false;
if (verifyHashes)
{
HashResult hr;
long pHBytes = 0;
double pHSec = 0;
try { hr = HashFileWithDiag(item.Repo, partFile, relPath, expectedHash, isLfs, "Verifying", true, cancel, out pHBytes, out pHSec); }
catch (OperationCanceledException) { return false; }
if (hr == HashResult.Verified || hr == HashResult.Mismatch) { hashedCount++; totalHashedBytes += pHBytes; totalHashSec += pHSec; }
if (hr == HashResult.Verified)
{
hashVerified = true;
}
else if (hr == HashResult.Mismatch)
{
hashFailed++;
verifiedOk = false;
try { File.Delete(partFile); } catch { }
AppendConsoleLine(item.Repo, "Post-download " + hashLabel + " mismatch on " + relPath + "; deleted bad .part (original backup kept if present).");
allGood = false;
}
else if (hr == HashResult.Missing)
{
verifiedOk = false;
allGood = false;
AppendConsoleLine(item.Repo, "Post-download verification could not find " + relPath + ".part (removed by something else?); will retry on the next attempt.");
}
else if (hr == HashResult.Unsupported || hr == HashResult.NoHash)
{
sizeOnly++;
AppendConsoleLine(item.Repo, "[WARN] " + relPath + ": " + hr + " after download (size-checked only).");
}
}
if (verifiedOk)
{
if (File.Exists(outFile))
{
try { if (corruptBackup == null) corruptBackup = RenameCorruptFile(outFile); else if (hashVerified) File.Delete(outFile); else RenameCorruptFile(outFile); } catch { }
}
File.Move(partFile, outFile);
if (hashVerified)
{
if (!string.IsNullOrEmpty(corruptBackup) && File.Exists(corruptBackup))
{
try { File.Delete(corruptBackup); } catch { }
}
try
{
string dirOfFile = Path.GetDirectoryName(outFile);
string baseFileName = Path.GetFileName(outFile);
if (!string.IsNullOrEmpty(dirOfFile) && !string.IsNullOrEmpty(baseFileName) && Directory.Exists(dirOfFile))
{
foreach (string staleBackup in Directory.GetFiles(dirOfFile, baseFileName + ".corrupt-*"))
{
try { File.Delete(staleBackup); } catch { }
}
}
}
catch { }
}
else if (!string.IsNullOrEmpty(corruptBackup))
{
AppendConsoleLine(item.Repo, "[WARN] Retained .corrupt-* backup for " + relPath + " (replacement not hash-verified).");
}
downloaded++;
AddManifestEntry(mEntries, relPath, outFile, isLfs, expectedHash, hashVerified ? "hash" : "size", DateTime.UtcNow.Ticks);
}
}
string hashSummary = "";
if (hashedCount > 0) { double avgMbps = totalHashSec > 0.001 ? (totalHashedBytes / (1024.0 * 1024.0)) / totalHashSec : 0; hashSummary = ", " + hashedCount + " hashed (" + FormatBytes(totalHashedBytes) + " in " + totalHashSec.ToString("0.0") + "s, " + avgMbps.ToString("0.0") + " MB/s)"; }
AppendConsoleLine(item.Repo, "Check complete: " + skipped + " ok" + (cacheHits > 0 ? " (" + cacheHits + " cached)" : "") + ", " + downloaded + " fetched" + hashSummary + ", " + sizeOnly + " size-checked only, " + hashFailed + " hash mismatch(es).");
if (repoTotalBytes > 0) RecordRepoSize(item.Repo, repoTotalBytes);
if (allGood && !cancel.IsCancellationRequested && mEntries.Count > 0)
{
if (WriteManifest(item.Repo, item.DestDir, commitSha, mEntries, verifyHashes))
{
AppendConsoleLine(item.Repo, "[DEBUG] Manifest written (.hfqm.json, " + mEntries.Count + " files).");
}
}
return allGood;
}
catch (Exception ex)
{
WebException apiWex = ex as WebException;
HttpWebResponse apiResp = apiWex == null ? null : apiWex.Response as HttpWebResponse;
if (apiResp != null && ((int)apiResp.StatusCode == 401 || (int)apiResp.StatusCode == 403))
{
NoteAccessDenied(item.Repo, (int)apiResp.StatusCode);
return false;
}
AppendConsoleLine(item.Repo, "curl/verify error: " + ex.Message);
// Diagnostics: exception type plus the first stack frames, so an unexpected exception can be traced to its origin.
string stackTop = "";
try
{
string[] frames = (ex.StackTrace ?? "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
for (int fi = 0; fi < frames.Length && fi < 4; fi++)
{
stackTop += (fi > 0 ? " | " : "") + frames[fi].Trim();
}
}
catch { }
AppendConsoleLine(item.Repo, "[DEBUG] " + ex.GetType().FullName + " at " + stackTop);
return false;
}
}
private int RunExternalProcess(string repoPrefix, string exePath, string arguments, CancellationToken cancel)
{
Process p = new Process();
try
{
p.StartInfo.FileName = exePath;
p.StartInfo.Arguments = arguments;
p.StartInfo.UseShellExecute = false;
p.StartInfo.CreateNoWindow = true;
p.StartInfo.RedirectStandardOutput = true;
p.StartInfo.RedirectStandardError = true;
p.StartInfo.EnvironmentVariables["PATH"] = GetExtendedPath();
if (!p.Start()) return -1;
lock (procLock) { activeProcesses.Add(p); }
p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
{
if (!string.IsNullOrEmpty(e.Data)) AppendConsoleLine(repoPrefix, e.Data);
};
p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
{
if (!string.IsNullOrEmpty(e.Data)) AppendConsoleLine(repoPrefix, e.Data);
};
p.BeginOutputReadLine();
p.BeginErrorReadLine();
while (!p.WaitForExit(400))
{
if (cancel.IsCancellationRequested)
{
TryKillProcess(p);
try { p.WaitForExit(3000); } catch { }
return -1;
}
}
return p.ExitCode;
}
catch (Exception ex)
{
AppendConsoleLine(repoPrefix, "Process error (" + Path.GetFileName(exePath) + "): " + ex.Message);
return -1;
}
finally
{
lock (procLock) { activeProcesses.Remove(p); }
try { p.Dispose(); } catch { }
}
}
// Runs are mutually exclusive (semaphore) and start on the UI thread, so the previous run has finished by now.
private CancellationTokenSource ReplaceQueueCts()
{
CancellationTokenSource old = queueCts;
queueCts = new CancellationTokenSource();
if (old != null)
{
try { old.Dispose(); } catch { }
}
return queueCts;
}
private bool IsClosingNow
{
get { return closeAfterStop || forceClose || IsDisposed; }
}
private void StopQueue()
{
try
{
CancellationTokenSource cts = queueCts;
if (cts != null && !cts.IsCancellationRequested)
{
LogUi("Stop requested: cancelling the running operation" + (IsClosingNow ? " (window is closing)" : ""));
cts.Cancel();
}
}
catch (ObjectDisposedException) { }
lock (procLock)
{
foreach (Process p in activeProcesses.ToList())
{
TryKillProcess(p);
}
}
SetQueueStateBadge("STOPPING...", accentAmber);
}
private static void TryKillProcess(Process p)
{
try
{
if (p != null && !p.HasExited) p.Kill();
}
catch { }
}
private static string QuoteArg(string s)
{
if (string.IsNullOrEmpty(s)) return "\"\"";
if (s.IndexOfAny(new char[] { ' ', '\t', '"' }) >= 0)
{
return "\"" + s.Replace("\"", "\\\"") + "\"";
}
return s;
}
private static string Timestamp()
{
return "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "]";
}
private void TriggerStatusRefresh()
{
if (isRefreshingStatus) return;
isRefreshingStatus = true;
string root = settings.TargetRoot;
Task.Run(delegate
{
try
{
List<string> repos = ReadCleanLines(Path.Combine(root, "repos.txt"), true);
List<string> completed = ReadCleanLines(Path.Combine(root, "completed.txt"), false);
HashSet<string> completedSet = new HashSet<string>(completed, StringComparer.OrdinalIgnoreCase);
List<string> logLines = new List<string>();
string logPath = Path.Combine(root, "download_history.log");
if (File.Exists(logPath))
{
try { logLines = File.ReadAllLines(logPath, Encoding.UTF8).ToList(); }
catch { }
}
Dictionary<string, string> orgDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
if (Directory.Exists(root))
{
try
{
foreach (string d in Directory.GetDirectories(root))
{
string name = Path.GetFileName(d);
if (IsReservedRootName(name)) continue;
if (!orgDirs.ContainsKey(name)) orgDirs[name] = d;
}
}
catch { }
}
var groups = repos.GroupBy(r => r.Split('/')[0].ToLowerInvariant()).OrderBy(g => g.Key);
List<FolderStat> folderStats = new List<FolderStat>();
double totalDiskGB = 0;
double totalBackupGB = 0;
int totalActiveFiles = 0;
DateTime scannedAt;
bool scanningNow;
int failingOrgs = 0;
lock (scanCacheLock)
{
scannedAt = lastScanCompletedLocal;
scanningNow = isScanningFolders;
foreach (KeyValuePair<string, OrgScanState> scanKv in orgScan)
{
if (scanKv.Value.RetryCount > 0) failingOrgs++;
}
}
foreach (var grp in groups)
{
string display = grp.First().Split('/')[0];
if (orgDirs.ContainsKey(grp.Key))
{
display = Path.GetFileName(orgDirs[grp.Key]);
}
int done = grp.Count(r => completedSet.Contains(r));
int activeFiles = 0;
double sizeGB = 0;
double backupGB = 0;
lock (scanCacheLock)
{
OrgScanState cachedState;
if (orgScan.TryGetValue(grp.Key, out cachedState) && cachedState.HasData)
{
sizeGB = cachedState.SizeGB;
backupGB = cachedState.BackupGB;
activeFiles = cachedState.ActiveFiles;
}
}
totalDiskGB += sizeGB;
totalBackupGB += backupGB;
totalActiveFiles += activeFiles;
folderStats.Add(new FolderStat
{
OrgFolder = display,
DoneCount = done,
TotalCount = grp.Count(),
ActiveFiles = activeFiles,
DiskSizeGB = sizeGB
});
}
TriggerFolderScan(false);
List<RepoStatusEntry> repoEntries = new List<RepoStatusEntry>();
foreach (string repo in repos)
{
string[] parts = repo.Split(new char[] { '/' }, 2);
string orgDisplay = parts[0];
string dest;
if (parts.Length == 2)
{
if (orgDirs.ContainsKey(parts[0])) orgDisplay = Path.GetFileName(orgDirs[parts[0]]);
dest = Path.Combine(Path.Combine(root, orgDisplay), parts[1]);
}
else
{
dest = Path.Combine(root, repo.Replace("/", "_"));
}
string status;
if (completedSet.Contains(repo))
{
status = "Completed";
}
else
{
lock (runtimeRepoState)
{
status = runtimeRepoState.ContainsKey(repo) ? runtimeRepoState[repo] : "Queued";
}
}
repoEntries.Add(new RepoStatusEntry
{
Repo = repo,
OrgFolder = orgDisplay,
Status = status,
DestDir = dest
});
}
SafeBeginInvoke(new Action(delegate
{
int displayWorkers = inAppActiveWorkers;
lblKpiWorkers.Text = displayWorkers.ToString();
lblKpiProgress.Text = completedSet.Intersect(repos, StringComparer.OrdinalIgnoreCase).Count() + " / " + repos.Count;
string scanTag = scanningNow ? " [scanning]" : (scannedAt != DateTime.MinValue ? (" [" + scannedAt.ToString("HH:mm:ss") + (failingOrgs > 0 ? ", " + failingOrgs + " org(s) retrying" : "") + "]") : "");
lblKpiDisk.Text = (totalBackupGB >= 0.01 ? (totalDiskGB.ToString("0.00") + " GB (+" + totalBackupGB.ToString("0.00") + " GB bak)") : (totalDiskGB.ToString("0.00") + " GB")) + scanTag;
lblKpiActiveFiles.Text = totalActiveFiles.ToString();
int pct = repos.Count > 0
? (int)Math.Round(100.0 * completedSet.Intersect(repos, StringComparer.OrdinalIgnoreCase).Count() / repos.Count)
: 0;
pct = Math.Max(0, Math.Min(100, pct));
progressOverall.Value = pct;
lblProgressCaption.Text = "Overall Progress: " + pct + "% (" + completedSet.Count + " entries in completed.txt)";
List<FolderStat> sortedStats = folderStats.OrderBy(x => x.OrgFolder, StringComparer.OrdinalIgnoreCase).ToList();
string selOrg = null;
int firstRow = -1;
try
{
if (gridFolders.SelectedRows.Count > 0 && gridFolders.SelectedRows[0].Cells[0].Value != null)
selOrg = gridFolders.SelectedRows[0].Cells[0].Value.ToString();
if (gridFolders.FirstDisplayedScrollingRowIndex >= 0)
firstRow = gridFolders.FirstDisplayedScrollingRowIndex;
}
catch { }
bool sameOrder = gridFolders.Rows.Count == sortedStats.Count;
if (sameOrder)
{
for (int i = 0; i < sortedStats.Count; i++)
{
object cv = gridFolders.Rows[i].Cells[0].Value;
if (cv == null || !string.Equals(cv.ToString(), sortedStats[i].OrgFolder, StringComparison.OrdinalIgnoreCase))
{
sameOrder = false;
break;
}
}
}
if (sameOrder)
{
for (int i = 0; i < sortedStats.Count; i++)
{
FolderStat fs = sortedStats[i];
DataGridViewRow row = gridFolders.Rows[i];
string compText = fs.DoneCount + " / " + fs.TotalCount;
string sizeText = fs.DiskSizeGB.ToString("0.00");
if (!object.Equals(row.Cells[1].Value, compText)) row.Cells[1].Value = compText;
if (!object.Equals(row.Cells[2].Value, fs.ActiveFiles)) row.Cells[2].Value = fs.ActiveFiles;
if (!object.Equals(row.Cells[3].Value, sizeText)) row.Cells[3].Value = sizeText;
}
}
else
{
gridFolders.SuspendLayout();
gridFolders.Rows.Clear();
int restoreIdx = -1;
for (int i = 0; i < sortedStats.Count; i++)
{
FolderStat fs = sortedStats[i];
int ri = gridFolders.Rows.Add(fs.OrgFolder, fs.DoneCount + " / " + fs.TotalCount, fs.ActiveFiles, fs.DiskSizeGB.ToString("0.00"));
if (selOrg != null && string.Equals(fs.OrgFolder, selOrg, StringComparison.OrdinalIgnoreCase)) restoreIdx = ri;
}
if (restoreIdx >= 0 && restoreIdx < gridFolders.Rows.Count)
{
gridFolders.ClearSelection();
gridFolders.Rows[restoreIdx].Selected = true;
}
if (firstRow >= 0 && firstRow < gridFolders.Rows.Count)
{
try { gridFolders.FirstDisplayedScrollingRowIndex = firstRow; } catch { }
}
gridFolders.ResumeLayout();
}
lock (logLinesLock) { cachedLogLines = logLines; }
cachedRepoEntries = repoEntries;
RenderRecentLog();
RenderFullLog();
RenderRepoGrid();
}));
}
catch { }
finally
{
isRefreshingStatus = false;
}
});
}
private void RenderRecentLog()
{
string[] snap = SnapshotLogLines();
int start = Math.Max(0, snap.Length - 10);
string nextText = string.Join(Environment.NewLine, snap.Skip(start).ToArray());
if (txtRecentLog.Text != nextText)
{
txtRecentLog.Text = nextText;
ScrollToBottomLeft(txtRecentLog);
}
}
private void RenderFullLog()
{
string mode = cmbLogFilter.SelectedItem != null ? cmbLogFilter.SelectedItem.ToString() : "All Entries";
string[] snapAll = SnapshotLogLines();
IEnumerable<string> filtered = snapAll;
if (mode == "START") filtered = snapAll.Where(l => l.Contains(" START "));
else if (mode == "SUCCESS") filtered = snapAll.Where(l => l.Contains(" SUCCESS "));
else if (mode == "FAILED") filtered = snapAll.Where(l => l.Contains(" FAILED "));
else if (mode == "INFO / ERROR") filtered = snapAll.Where(l => l.Contains(" INFO ") || l.Contains(" ERROR "));
string nextText = string.Join(Environment.NewLine, filtered.ToArray());
if (txtFullLog.Text != nextText)
{
txtFullLog.Text = nextText;
ScrollToBottomLeft(txtFullLog);
}
}
// ---- Params, sizes ------------------------------------------------------------------------------------------
// Parameter count parsed from the model name (125M, 3.8B, 8x7B). No API call. Context-length tags like 128k are ignored.
private static readonly Regex ParamsRegex = new Regex(@"(?<![A-Za-z0-9.])(\d+x)?(\d+(?:\.\d+)?)([MBT])(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
private static string ParseParamsFromName(string repo)
{
if (string.IsNullOrEmpty(repo)) return "-";
int slash = repo.IndexOf('/');
string model = slash >= 0 ? repo.Substring(slash + 1) : repo;
Match m = ParamsRegex.Match(model);
if (!m.Success) return "-";
return m.Groups[1].Value.ToLowerInvariant() + m.Groups[2].Value + m.Groups[3].Value.ToUpperInvariant();
}
private static double ParseParamsToSortKey(string repo)
{
    if (string.IsNullOrEmpty(repo)) return -1.0;
    int slash = repo.IndexOf('/');
    string model = slash >= 0 ? repo.Substring(slash + 1) : repo;
    Match m = ParamsRegex.Match(model);
    if (!m.Success) return -1.0;
    double mult = 1.0;
    string prefix = m.Groups[1].Value;
    if (!string.IsNullOrEmpty(prefix))
    {
        double pm;
        if (double.TryParse(prefix.TrimEnd('x', 'X'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pm) && pm > 0) mult = pm;
    }
    double val;
    if (!double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out val)) return -1.0;
    string unit = m.Groups[3].Value.ToUpperInvariant();
    double scale = unit == "T" ? 1e12 : (unit == "B" ? 1e9 : 1e6);
    return mult * val * scale;
}
private readonly Dictionary<string, string> repoParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
// Where each cached count came from (safetensors, name, base_model, tag). base_model and tag results are approximate.
private readonly Dictionary<string, string> repoParamSource = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
// Repos a fetch looked at and found no parameter count for. They are not asked again by Fetch Sizes (Fetch Selected asks again).
private readonly HashSet<string> repoParamsNone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
private static readonly Regex ExactParamTagRegex = new Regex(@"^(\d+x)?(\d+(?:\.\d+)?)([MBT])$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
private static string ParamsCachePath
{
    get { return Path.Combine(Path.GetDirectoryName(AppSettings.SettingsPath), "repo_params.txt"); }
}
// File format, one per line: <repo>|<label>|<source>. A label of "-" means "looked, found nothing". Older two-column lines
// (<repo>|<label>) are still read; their source is treated as exact.
private void LoadRepoParams()
{
    try
    {
        if (!File.Exists(ParamsCachePath)) return;
        foreach (string raw in File.ReadAllLines(ParamsCachePath, Encoding.UTF8))
        {
            string[] parts = raw.Split('|');
            if (parts.Length < 2) continue;
            string r = parts[0].Trim();
            string v = parts[1].Trim();
            string src = parts.Length >= 3 ? parts[2].Trim() : "name";
            if (string.IsNullOrEmpty(r) || string.IsNullOrEmpty(v)) continue;
            lock (repoParams)
            {
                if (v == "-") repoParamsNone.Add(r);
                else { repoParams[r] = v; repoParamSource[r] = src; }
            }
        }
    }
    catch { }
}
private void SaveRepoParams()
{
    try
    {
        List<string> lines = new List<string>();
        lock (repoParams)
        {
            foreach (KeyValuePair<string, string> kv in repoParams)
            {
                string src;
                if (!repoParamSource.TryGetValue(kv.Key, out src)) src = "name";
                lines.Add(kv.Key + "|" + kv.Value + "|" + src);
            }
            foreach (string none in repoParamsNone)
            {
                if (!repoParams.ContainsKey(none)) lines.Add(none + "|-|none");
            }
        }
        string dir = Path.GetDirectoryName(ParamsCachePath);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        File.WriteAllLines(ParamsCachePath, lines.ToArray(), Encoding.UTF8);
    }
    catch { }
}
// A count that came from the base model or a tag describes a related model, not necessarily this repo (an adapter, a merge, a
// quantized copy), so it is shown with a leading ~.
private static string FormatParamsDisplay(string label, string source)
{
    if (string.IsNullOrEmpty(label) || label == "-") return "-";
    if (string.Equals(source, "base_model", StringComparison.OrdinalIgnoreCase) || string.Equals(source, "tag", StringComparison.OrdinalIgnoreCase)) return "~" + label;
    return label;
}
private static string FormatParamCount(long total)
{
    if (total >= 1000000000000L) return (total / 1e12).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "T";
    if (total >= 1000000000L) return (total / 1e9).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "B";
    if (total >= 1000000L) return (total / 1e6).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "M";
    return "";
}
private static bool TryExtractParamsFromMeta(Dictionary<string, object> meta, string repo, out string paramLabel, out string paramSource)
{
    paramLabel = "";
    paramSource = "";
    // 1. Exact safetensors.total parameter count from HF API
    if (meta != null && meta.ContainsKey("safetensors") && meta["safetensors"] is Dictionary<string, object>)
    {
        Dictionary<string, object> st = (Dictionary<string, object>)meta["safetensors"];
        if (st.ContainsKey("total") && st["total"] != null)
        {
            long tot = 0;
            try { tot = Convert.ToInt64(st["total"]); } catch { tot = 0; }
            if (tot > 0)
            {
                string fmt = FormatParamCount(tot);
                if (!string.IsNullOrEmpty(fmt))
                {
                    paramLabel = fmt;
                    paramSource = "safetensors";
                    return true;
                }
            }
        }
    }
    // 2. Repo name regex (fast, exact if present)
    string fromName = ParseParamsFromName(repo);
    if (fromName != "-")
    {
        paramLabel = fromName;
        paramSource = "name";
        return true;
    }
    // 3. cardData.base_model (big win for GGUFs / quantized repos)
    if (meta != null && meta.ContainsKey("cardData") && meta["cardData"] is Dictionary<string, object>)
    {
        Dictionary<string, object> cd = (Dictionary<string, object>)meta["cardData"];
        if (cd.ContainsKey("base_model") && cd["base_model"] != null)
        {
            if (cd["base_model"] is string)
            {
                string bm = ParseParamsFromName(Convert.ToString(cd["base_model"]));
                if (bm != "-") { paramLabel = bm; paramSource = "base_model"; return true; }
            }
            else if (cd["base_model"] is System.Collections.IList)
            {
                foreach (object bmo in (System.Collections.IList)cd["base_model"])
                {
                    string bm = ParseParamsFromName(Convert.ToString(bmo));
                    if (bm != "-") { paramLabel = bm; paramSource = "base_model"; return true; }
                }
            }
        }
    }
    // 4. Exact parameter-size tags (e.g. "7b", "24b", "1.5b", "8x7b")
    if (meta != null && meta.ContainsKey("tags") && meta["tags"] is System.Collections.IList)
    {
        foreach (object to in (System.Collections.IList)meta["tags"])
        {
            string tag = Convert.ToString(to);
            if (string.IsNullOrEmpty(tag)) continue;
            Match m = ExactParamTagRegex.Match(tag.Trim());
            if (m.Success)
            {
                paramLabel = m.Groups[1].Value.ToLowerInvariant() + m.Groups[2].Value + m.Groups[3].Value.ToUpperInvariant();
                paramSource = "tag";
                return true;
            }
        }
    }
    return false;
}
private string GetEffectiveParamsLabel(string repo)
{
    string cached;
    string src;
    lock (repoParams)
    {
        if (!string.IsNullOrEmpty(repo) && repoParams.TryGetValue(repo, out cached) && !string.IsNullOrEmpty(cached))
        {
            if (!repoParamSource.TryGetValue(repo, out src)) src = "name";
            return FormatParamsDisplay(cached, src);
        }
    }
    return ParseParamsFromName(repo);
}
private double GetEffectiveParamsSortKey(string repo)
{
    string lbl = GetEffectiveParamsLabel(repo);
    if (string.IsNullOrEmpty(lbl) || lbl == "-") return -1.0;
    return ParseParamsToSortKey(lbl);
}
private readonly Dictionary<string, long> repoSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
private static string SizeCachePath
{
get { return Path.Combine(Path.GetDirectoryName(AppSettings.SettingsPath), "repo_sizes.txt"); }
}
private void LoadRepoSizes()
{
try
{
if (!File.Exists(SizeCachePath)) return;
foreach (string raw in File.ReadAllLines(SizeCachePath, Encoding.UTF8))
{
int bar = raw.LastIndexOf('|');
if (bar <= 0) continue;
long b;
if (long.TryParse(raw.Substring(bar + 1).Trim(), out b) && b > 0)
{
repoSizes[raw.Substring(0, bar).Trim()] = b;
}
}
}
catch { }
}
private void SaveRepoSizes()
{
try
{
List<string> lines = new List<string>();
lock (repoSizes)
{
foreach (KeyValuePair<string, long> kv in repoSizes) lines.Add(kv.Key + "|" + kv.Value);
}
string dir = Path.GetDirectoryName(SizeCachePath);
if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
File.WriteAllLines(SizeCachePath, lines.ToArray(), Encoding.UTF8);
}
catch { }
}
private void RecordRepoSize(string repo, long bytes)
{
if (string.IsNullOrEmpty(repo) || bytes <= 0) return;
lock (repoSizes) { repoSizes[repo] = bytes; }
SaveRepoSizes();
}
private bool isFetchingSizes = false;
private CancellationTokenSource sizeCts;
private void ToggleCheckUpdates()
{
if (updateCheckCts != null)
{
try { updateCheckCts.Cancel(); } catch { }
return;
}
string root = settings.TargetRoot;
string completedPath = CompletedFile;
string apiToken = settings.GetEffectiveToken();
updateCheckCts = new CancellationTokenSource();
CancellationToken cancel = updateCheckCts.Token;
btnCheckUpdates.Text = "Stop Check";
Task.Run(delegate
{
// completed.txt can live on a slow share: read it here, never on the UI thread.
List<string> completed = new List<string>();
try { completed = ReadCleanLines(completedPath, false); }
catch (Exception rex) { AppendConsoleLine("SYSTEM", "[UPDATE] Could not read completed.txt: " + rex.Message); }
if (completed.Count > 0)
{
AppendConsoleLine("SYSTEM", "[UPDATE] === Checking " + completed.Count + " completed repo(s) for upstream commit updates (read-only) ===");
}
int checkedCount = 0;
int outdated = 0;
int upToDate = 0;
int noManifest = 0;
int errors = 0;
List<string> outdatedList = new List<string>();
try
{
foreach (string repo in completed)
{
if (cancel.IsCancellationRequested) break;
if (!RepoIdRegex.IsMatch(repo)) continue;
string destDir = SafeCombineRelative(root, repo.Replace('/', Path.DirectorySeparatorChar));
Dictionary<string, object> man = ReadManifest(destDir);
string localCommit = (man != null && man.ContainsKey("commit")) ? Convert.ToString(man["commit"]) : "";
if (string.IsNullOrEmpty(localCommit) || !Regex.IsMatch(localCommit, "^[0-9a-f]{40}$"))
{
noManifest++;
continue;
}
try
{
string apiUri = HfHost + "/api/models/" + EncodeRepoId(repo);
string json = HfApiGetString(apiUri, apiToken, 20000, cancel);
Dictionary<string, object> meta = ParseJsonObject(json);
string upCommit = (meta != null && meta.ContainsKey("sha")) ? Convert.ToString(meta["sha"]) : "";
checkedCount++;
if (string.IsNullOrEmpty(upCommit))
{
errors++;
continue;
}
if (!string.Equals(localCommit, upCommit, StringComparison.OrdinalIgnoreCase))
{
outdated++;
outdatedList.Add(repo);
string lShort = localCommit.Substring(0, 7);
string uShort = upCommit.Length > 7 ? upCommit.Substring(0, 7) : upCommit;
AppendConsoleLine(repo, "[UPDATE] Newer commit available: local " + lShort + " -> upstream " + uShort);
}
else
{
upToDate++;
}
}
catch (OperationCanceledException) { break; }
catch (Exception ex)
{
errors++;
AppendConsoleLine(repo, "[UPDATE] Check failed: " + ex.Message);
}
if (cancel.WaitHandle.WaitOne(320)) break;
}
}
finally
{
CancellationTokenSource old = updateCheckCts;
updateCheckCts = null;
if (old != null) { try { old.Dispose(); } catch { } }
try { BeginInvoke(new Action(delegate { if (btnCheckUpdates != null && !btnCheckUpdates.IsDisposed) btnCheckUpdates.Text = "Check Updates"; })); } catch { }
}
string summary = completed.Count == 0 ? "No completed repos found in completed.txt." : "Checked " + checkedCount + " repo(s): " + upToDate + " up to date, " + outdated + " update(s) available, " + noManifest + " without manifest, " + errors + " error(s).";
AppendConsoleLine("SYSTEM", "[UPDATE] " + summary);
if (!IsClosingNow && !cancel.IsCancellationRequested)
{
try
{
BeginInvoke(new Action(delegate
{
string msg = summary;
if (outdatedList.Count > 0)
{
msg += "\n\nOutdated repos (logged to Console Output):\n" + string.Join("\n", outdatedList.Take(12).ToArray());
if (outdatedList.Count > 12) msg += "\n...and " + (outdatedList.Count - 12) + " more.";
}
MessageBox.Show(msg, "Check Updates", MessageBoxButtons.OK, outdated > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
}));
}
catch { }
}
});
}
// Sum of the file sizes recorded in a repo's .hfqm.json. A manifest is only written for a repo that finished and passed its checks.
private long TryGetManifestRepoSize(string destDir)
{
    if (string.IsNullOrEmpty(destDir) || !Directory.Exists(destDir)) return 0;
    try
    {
        Dictionary<string, object> man = ReadManifest(destDir);
        if (man != null && man.ContainsKey("files"))
        {
            System.Collections.IList flist = man["files"] as System.Collections.IList;
            if (flist != null)
            {
                long mTotal = 0;
                foreach (object fo in flist)
                {
                    Dictionary<string, object> fd = fo as Dictionary<string, object>;
                    if (fd == null || !fd.ContainsKey("size") || fd["size"] == null) continue;
                    long fsz;
                    try { fsz = Convert.ToInt64(fd["size"]); } catch { fsz = 0; }
                    if (fsz > 0) mTotal += fsz;
                }
                return mTotal;
            }
        }
    }
    catch { }
    return 0;
}
// Sum of the files on disk. Only call this for a repo that is marked Completed: for a half-downloaded repo it would be a partial number.
private long TryGetDiskRepoSize(string destDir)
{
    if (string.IsNullOrEmpty(destDir) || !Directory.Exists(destDir)) return 0;
    try
    {
        long dTotal = 0;
        foreach (FileInfo fi in new DirectoryInfo(destDir).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            string nm = fi.Name;
            if (nm.IndexOf(".corrupt-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (nm.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(nm, ".hfqm.json", StringComparison.OrdinalIgnoreCase)) continue;
            try { if (fi.Length > 0) dTotal += fi.Length; } catch { }
        }
        return dTotal;
    }
    catch { }
    return 0;
}
// The HTTP status of a failed API call, or 0 when the failure was not an HTTP response (timeout, no network, cancelled).
private static int HttpStatusOf(Exception ex)
{
    WebException wex = ex as WebException;
    if (wex == null) return 0;
    HttpWebResponse er = wex.Response as HttpWebResponse;
    return er != null ? (int)er.StatusCode : 0;
}
// Total size of a repo, from the most exact source that works. Order: the repo's own file list (api), the recursive tree listing
// (tree), the local manifest (manifest), the model's usedStorage field (usedStorage, approximate: it can include old revisions), and
// finally the files on disk (disk, only when the repo is Completed). Also reports the parameter count found in the same response.
private bool TryFetchRepoSize(string repo, string destDir, bool repoCompleted, string token, CancellationToken cancel, out long total, out string source, out string paramLabel, out string paramSource)
{
    total = 0;
    source = "";
    paramLabel = "";
    paramSource = "";
    string apiErr = null;
    bool denied = false;
    Dictionary<string, object> meta = null;
    try
    {
        string json = HfApiGetString(HfHost + "/api/models/" + EncodeRepoId(repo) + "?blobs=true", token, 25000, cancel);
        meta = ParseJsonObject(json);
        if (!TryExtractParamsFromMeta(meta, repo, out paramLabel, out paramSource) && meta != null) paramSource = "none";
        System.Collections.IList sibs = ExtractSiblingsList(meta);
        if (sibs != null)
        {
            foreach (object so in sibs)
            {
                Dictionary<string, object> sd = so as Dictionary<string, object>;
                if (sd == null) continue;
                bool lfsFlag;
                string hashText;
                long sz;
                ExtractBlobMeta(sd, out lfsFlag, out hashText, out sz);
                if (sz > 0) total += sz;
            }
        }
        if (total > 0) { source = "api"; return true; }
    }
    catch (Exception ex)
    {
        if (cancel.IsCancellationRequested) throw;
        apiErr = ex.Message;
        int code = HttpStatusOf(ex);
        // Access problems and missing repos fail the same way on every other call, so do not spend more requests on them.
        if (code == 401 || code == 403 || code == 404) denied = true;
    }
    // Recursive tree listing. Large repos are paginated (about 1000 entries per page) and this call reads only the first page, so a
    // listing that is that long may be incomplete and is not trusted.
    if (!denied && !cancel.IsCancellationRequested)
    {
        try
        {
            string treeJson = HfApiGetString(HfHost + "/api/models/" + EncodeRepoId(repo) + "/tree/main?recursive=true", token, 25000, cancel);
            System.Collections.IList treeArr = ParseJsonArray(treeJson);
            if (treeArr != null && treeArr.Count < 1000)
            {
                long tTotal = 0;
                foreach (object to in treeArr)
                {
                    Dictionary<string, object> td = to as Dictionary<string, object>;
                    if (td == null) continue;
                    string typ = td.ContainsKey("type") ? Convert.ToString(td["type"]) : "file";
                    if (!string.Equals(typ, "file", StringComparison.OrdinalIgnoreCase)) continue;
                    long fsz = 0;
                    if (td.ContainsKey("lfs") && td["lfs"] is Dictionary<string, object>)
                    {
                        Dictionary<string, object> lfs = (Dictionary<string, object>)td["lfs"];
                        if (lfs.ContainsKey("size") && lfs["size"] != null)
                        {
                            try { fsz = Convert.ToInt64(lfs["size"]); } catch { fsz = 0; }
                        }
                    }
                    if (fsz <= 0 && td.ContainsKey("size") && td["size"] != null)
                    {
                        try { fsz = Convert.ToInt64(td["size"]); } catch { fsz = 0; }
                    }
                    if (fsz > 0) tTotal += fsz;
                }
                if (tTotal > 0) { total = tTotal; source = "tree"; return true; }
            }
        }
        catch (Exception tex)
        {
            if (cancel.IsCancellationRequested) throw;
            if (string.IsNullOrEmpty(apiErr)) apiErr = tex.Message;
        }
    }
    long manifestBytes = TryGetManifestRepoSize(destDir);
    if (manifestBytes > 0) { total = manifestBytes; source = "manifest"; return true; }
    if (meta != null && meta.ContainsKey("usedStorage") && meta["usedStorage"] != null)
    {
        long us = 0;
        try { us = Convert.ToInt64(meta["usedStorage"]); } catch { us = 0; }
        if (us > 0) { total = us; source = "usedStorage"; return true; }
    }
    if (repoCompleted)
    {
        long diskBytes = TryGetDiskRepoSize(destDir);
        if (diskBytes > 0) { total = diskBytes; source = "disk"; return true; }
    }
    if (!string.IsNullOrEmpty(apiErr)) source = apiErr;
    return false;
}
private void ToggleFetchSizes(bool selectedOnly)
{
if (isFetchingSizes)
{
try { if (sizeCts != null) sizeCts.Cancel(); } catch { }
return;
}
Dictionary<string, string> destMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
HashSet<string> completedRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach (RepoStatusEntry e in cachedRepoEntries)
{
    destMap[e.Repo] = e.DestDir;
    if (string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)) completedRepos.Add(e.Repo);
}
List<string> targets = new List<string>();
if (selectedOnly)
{
targets.AddRange(GetSelectedRepos());
}
else
{
foreach (RepoStatusEntry e in cachedRepoEntries)
{
bool knownSize;
bool paramsSettled;
lock (repoSizes) { knownSize = repoSizes.ContainsKey(e.Repo); }
// Settled = a count is cached, the name already says it, or a previous fetch looked and found nothing (select the repo and
// press Fetch Selected to look again).
lock (repoParams) { paramsSettled = repoParams.ContainsKey(e.Repo) || repoParamsNone.Contains(e.Repo); }
if (!paramsSettled && ParseParamsFromName(e.Repo) != "-") paramsSettled = true;
if (!knownSize || !paramsSettled) targets.Add(e.Repo);
}
}
if (targets.Count == 0)
{
AppendConsoleLine("SYSTEM", "[SIZE] " + (selectedOnly ? "No repo selected." : "All repo sizes are already known."));
return;
}
isFetchingSizes = true;
sizeCts = new CancellationTokenSource();
CancellationTokenSource myCts = sizeCts;
btnFetchSizes.Text = "Stop Sizes";
string token = settings.GetEffectiveToken();
AppendConsoleLine("SYSTEM", "[SIZE] Fetching sizes for " + targets.Count + " repo(s) (api -> usedStorage -> tree -> manifest/disk, ~3/sec)...");
Task.Run(delegate
{
int done = 0;
int failed = 0;
int nApi = 0, nUsed = 0, nTree = 0, nManifest = 0, nDisk = 0, nParams = 0;
try
{
foreach (string repo in targets)
{
if (myCts.IsCancellationRequested) break;
try
{
string destDir = destMap.ContainsKey(repo) ? destMap[repo] : "";
long total;
string szSrc;
string pLabel;
string pSrc;
bool gotSize = TryFetchRepoSize(repo, destDir, completedRepos.Contains(repo), token, myCts.Token, out total, out szSrc, out pLabel, out pSrc);
if (!string.IsNullOrEmpty(pLabel))
{
lock (repoParams) { repoParams[repo] = pLabel; repoParamSource[repo] = pSrc; repoParamsNone.Remove(repo); }
if (pSrc != "name") { nParams++; AppendConsoleLine("SYSTEM", "[SIZE] " + repo + " params: " + FormatParamsDisplay(pLabel, pSrc) + " (via " + pSrc + ")"); }
}
else if (pSrc == "none")
{
// The API answered but no parameter count could be found: remember that, so Fetch Sizes does not ask again every time.
lock (repoParams) { if (!repoParams.ContainsKey(repo)) repoParamsNone.Add(repo); }
}
if (gotSize && total > 0)
{
lock (repoSizes) { repoSizes[repo] = total; }
done++;
if (szSrc == "api") nApi++;
else if (szSrc == "usedStorage") nUsed++;
else if (szSrc == "tree") nTree++;
else if (szSrc == "manifest") nManifest++;
else if (szSrc == "disk") nDisk++;
if (szSrc != "api") AppendConsoleLine("SYSTEM", "[SIZE] " + repo + ": " + FormatBytes(total) + " (via " + szSrc + ")");
}
else
{
failed++;
if (!string.IsNullOrEmpty(szSrc)) AppendConsoleLine("SYSTEM", "[SIZE] " + repo + ": " + szSrc);
}
}
catch (Exception ex)
{
if (myCts.IsCancellationRequested) break;
failed++;
AppendConsoleLine("SYSTEM", "[SIZE] " + repo + ": " + ex.Message);
}
if ((done + failed) % 10 == 0)
{
SaveRepoSizes();
SaveRepoParams();
SafeBeginInvoke(new Action(delegate { RenderRepoGrid(); }));
}
if (myCts.Token.WaitHandle.WaitOne(330)) break;
}
}
finally
{
SaveRepoSizes();
SaveRepoParams();
List<string> srcParts = new List<string>();
if (nApi > 0) srcParts.Add(nApi + " api");
if (nUsed > 0) srcParts.Add(nUsed + " usedStorage");
if (nTree > 0) srcParts.Add(nTree + " tree");
if (nManifest > 0) srcParts.Add(nManifest + " manifest");
if (nDisk > 0) srcParts.Add(nDisk + " disk");
string breakdown = srcParts.Count > 0 ? " (" + string.Join(", ", srcParts.ToArray()) + ")" : "";
string pNote = nParams > 0 ? ", " + nParams + " param(s) updated" : "";
AppendConsoleLine("SYSTEM", "[SIZE] " + (myCts.IsCancellationRequested ? "Stopped: " : "Finished: ") + done + " fetched" + breakdown + pNote + ", " + failed + " failed.");
isFetchingSizes = false;
SafeBeginInvoke(new Action(delegate
{
btnFetchSizes.Text = "Fetch Sizes";
RenderRepoGrid();
}));
}
});
}
// ---- Queue ordering --------------------------------------------------------------------------------------------
// The order of repos.txt is the download order. Moves rewrite repos.txt (comment lines stay where they are). A running queue
// chooses its next repo from this file each time a worker slot frees up, so a move takes effect immediately.
private void UpdateApplyOrderButton()
{
    if (btnApplyOrder == null) return;
    btnApplyOrder.Enabled = queueOrderDirty;
    btnApplyOrder.BackColor = queueOrderDirty ? accentGreen : bgCard;
    btnApplyOrder.Text = queueOrderDirty ? "Apply Order *" : "Apply Order";
}
private void MoveSelectedRepos(string how)
{
    List<string> selected = GetSelectedRepos();
    if (selected.Count == 0) return;
    HashSet<string> selSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);

    // Seed the staged order from the CURRENT displayed grid order so sorting before moving is preserved!
    List<string> visibleOrder = new List<string>();
    foreach (DataGridViewRow row in gridRepos.Rows)
    {
        object v = row.Cells["Repo"].Value;
        if (v != null && !string.IsNullOrEmpty(v.ToString())) visibleOrder.Add(v.ToString());
    }
    if (visibleOrder.Count == 0) return;

    List<bool> sel = new List<bool>();
    foreach (string it in visibleOrder) sel.Add(selSet.Contains(it));
    int n = visibleOrder.Count;
    if (how == "top" || how == "bottom")
    {
        List<string> picked = new List<string>();
        List<string> rest = new List<string>();
        for (int i = 0; i < n; i++) { if (sel[i]) picked.Add(visibleOrder[i]); else rest.Add(visibleOrder[i]); }
        visibleOrder = new List<string>();
        if (how == "top") { visibleOrder.AddRange(picked); visibleOrder.AddRange(rest); }
        else { visibleOrder.AddRange(rest); visibleOrder.AddRange(picked); }
    }
    else if (how == "up")
    {
        for (int i = 1; i < n; i++)
        {
            if (sel[i] && !sel[i - 1])
            {
                string ts = visibleOrder[i]; visibleOrder[i] = visibleOrder[i - 1]; visibleOrder[i - 1] = ts;
                bool tb = sel[i]; sel[i] = sel[i - 1]; sel[i - 1] = tb;
            }
        }
    }
    else if (how == "down")
    {
        for (int i = n - 2; i >= 0; i--)
        {
            if (sel[i] && !sel[i + 1])
            {
                string ts = visibleOrder[i]; visibleOrder[i] = visibleOrder[i + 1]; visibleOrder[i + 1] = ts;
                bool tb = sel[i]; sel[i] = sel[i + 1]; sel[i + 1] = tb;
            }
        }
    }

    // Splice the reordered visible list back into the full staged order (preserving any filtered-out repos).
    List<string> fullBase;
    if (pendingRepoOrder != null && pendingRepoOrder.Count > 0)
    {
        fullBase = new List<string>(pendingRepoOrder);
    }
    else
    {
        fullBase = new List<string>();
        foreach (RepoStatusEntry e in cachedRepoEntries) fullBase.Add(e.Repo);
    }
    HashSet<string> visSet = new HashSet<string>(visibleOrder, StringComparer.OrdinalIgnoreCase);
    List<string> newFull = new List<string>();
    int vi = 0;
    foreach (string r in fullBase)
    {
        if (visSet.Contains(r))
        {
            if (vi < visibleOrder.Count) newFull.Add(visibleOrder[vi++]);
        }
        else
        {
            newFull.Add(r);
        }
    }
    while (vi < visibleOrder.Count) newFull.Add(visibleOrder[vi++]);

    pendingRepoOrder = newFull;
    queueOrderDirty = true;
    repoSortSuppressed = true;
    UpdateApplyOrderButton();
    RenderRepoGrid();
}
private void ApplyPendingQueueOrder()
{
    if (!queueOrderDirty || pendingRepoOrder == null || pendingRepoOrder.Count == 0) return;
    try
    {
        int writtenCount = 0;
        lock (fileLock)
        {
            if (!File.Exists(RepoListFile)) return;
            List<string> lines = new List<string>(File.ReadAllLines(RepoListFile, Encoding.UTF8));
            List<int> pos = new List<int>();
            HashSet<string> fileRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> fileOrder = new List<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                string tl = lines[i].Trim();
                if (tl.Length == 0 || tl.StartsWith("#")) continue;
                pos.Add(i);
                fileRepos.Add(tl);
                fileOrder.Add(tl);
            }
            List<string> merged = new List<string>();
            HashSet<string> placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in pendingRepoOrder)
            {
                if (fileRepos.Contains(r) && placed.Add(r)) merged.Add(r);
            }
            foreach (string r in fileOrder)
            {
                if (placed.Add(r)) merged.Add(r);
            }
            for (int k = 0; k < pos.Count && k < merged.Count; k++) lines[pos[k]] = merged[k];
            File.WriteAllLines(RepoListFile, lines.ToArray(), Encoding.UTF8);
            writtenCount = merged.Count;
        }
        pendingRepoOrder = null;
        queueOrderDirty = false;
        repoSortSuppressed = false;
        foreach (DataGridViewColumn gridCol in gridRepos.Columns) gridCol.HeaderCell.SortGlyphDirection = SortOrder.None;
        UpdateApplyOrderButton();
        AppendConsoleLine("SYSTEM", "[QUEUE] Applied new queue order (" + writtenCount + " repos). Any running queue will switch on the next free worker slot.");
        TriggerStatusRefresh();
    }
    catch (Exception ex)
    {
        MessageBox.Show("Error applying queue order: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
private void RewriteQueueOrder(string mode)
{
    bool bySize = mode.StartsWith("size-", StringComparison.Ordinal);
    bool desc = mode.EndsWith("-desc", StringComparison.Ordinal);
    string label = (bySize ? "GB size" : "parameter size") + (desc ? " (largest first)" : " (smallest first)");
    try
    {
        int writtenCount = 0;
        lock (fileLock)
        {
            if (!File.Exists(RepoListFile)) return;
            List<string> lines = new List<string>(File.ReadAllLines(RepoListFile, Encoding.UTF8));
            List<int> pos = new List<int>();
            List<string> items = new List<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                string tl = lines[i].Trim();
                if (tl.Length == 0 || tl.StartsWith("#")) continue;
                pos.Add(i);
                items.Add(tl);
            }
            Dictionary<string, double> keys = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in items)
            {
                if (bySize)
                {
                    long sz;
                    bool ok;
                    lock (repoSizes) { ok = repoSizes.TryGetValue(r, out sz); }
                    keys[r] = (ok && sz > 0) ? (double)sz : -1.0;
                }
                else
                {
                    keys[r] = GetEffectiveParamsSortKey(r);
                }
            }
            items.Sort(delegate(string a, string b)
            {
                double ka = keys[a];
                double kb = keys[b];
                bool aKnown = ka >= 0;
                bool bKnown = kb >= 0;
                if (aKnown != bKnown) return aKnown ? -1 : 1; // unknowns always last
                int cmp = aKnown ? ka.CompareTo(kb) : 0;
                if (cmp != 0) return desc ? -cmp : cmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a, b);
            });
            for (int k = 0; k < pos.Count; k++) lines[pos[k]] = items[k];
            File.WriteAllLines(RepoListFile, lines.ToArray(), Encoding.UTF8);
            writtenCount = items.Count;
        }
        pendingRepoOrder = null;
        queueOrderDirty = false;
        repoSortSuppressed = false;
        foreach (DataGridViewColumn gridCol in gridRepos.Columns) gridCol.HeaderCell.SortGlyphDirection = SortOrder.None;
        UpdateApplyOrderButton();
        AppendConsoleLine("SYSTEM", "[QUEUE] Rewrote repos.txt order by " + label + " (" + writtenCount + " repos). Any running queue will switch on the next free worker slot.");
        TriggerStatusRefresh();
    }
    catch (Exception ex)
    {
        MessageBox.Show("Error rewriting queue order: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
// Next repo to start: the first not-yet-started pending repo in the CURRENT repos.txt order.
private RepoWorkItem PickNextPending(List<RepoWorkItem> pending, HashSet<string> started)
{
Dictionary<string, RepoWorkItem> map = new Dictionary<string, RepoWorkItem>(StringComparer.OrdinalIgnoreCase);
foreach (RepoWorkItem it in pending)
{
if (!started.Contains(it.Repo)) map[it.Repo] = it;
}
if (map.Count == 0) return null;
try
{
List<string> order;
lock (fileLock) { order = ReadCleanLines(RepoListFile, true); }
foreach (string r in order)
{
RepoWorkItem found;
if (map.TryGetValue(r, out found)) return found;
}
}
catch { }
foreach (RepoWorkItem it in pending)
{
if (!started.Contains(it.Repo)) return it;
}
return null;
}
private void RenderRepoGrid()
{
    string q = txtRepoFilter.Text.Trim();
    DataGridViewColumn sortCol = (repoSortSuppressed || queueOrderDirty) ? null : gridRepos.SortedColumn;
    SortOrder sortOrd = (repoSortSuppressed || queueOrderDirty) ? SortOrder.None : gridRepos.SortOrder;

    // Build filtered target list, honoring staged pendingRepoOrder while dirty.
    List<RepoStatusEntry> sourceList;
    if (queueOrderDirty && pendingRepoOrder != null && pendingRepoOrder.Count > 0)
    {
        Dictionary<string, RepoStatusEntry> byRepo = new Dictionary<string, RepoStatusEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (RepoStatusEntry e in cachedRepoEntries) byRepo[e.Repo] = e;
        sourceList = new List<RepoStatusEntry>();
        HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string r in pendingRepoOrder)
        {
            RepoStatusEntry found;
            if (byRepo.TryGetValue(r, out found) && added.Add(r)) sourceList.Add(found);
        }
        foreach (RepoStatusEntry e in cachedRepoEntries)
        {
            if (added.Add(e.Repo)) sourceList.Add(e);
        }
    }
    else
    {
        sourceList = new List<RepoStatusEntry>(cachedRepoEntries);
    }

    Dictionary<string, int> orderPos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    string nextQueuedRepo = null;
    for (int si = 0; si < sourceList.Count; si++)
    {
        RepoStatusEntry se = sourceList[si];
        if (!orderPos.ContainsKey(se.Repo)) orderPos[se.Repo] = si + 1;
        if (nextQueuedRepo == null && string.Equals(se.Status, "Queued", StringComparison.OrdinalIgnoreCase))
        {
            nextQueuedRepo = se.Repo;
        }
    }

    List<RepoStatusEntry> filtered = new List<RepoStatusEntry>();
    foreach (RepoStatusEntry e in sourceList)
    {
        if (!string.IsNullOrEmpty(q) &&
            e.Repo.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
            e.Status.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
        {
            continue;
        }
        filtered.Add(e);
    }

    // Fast in-place diff update: avoids clearing rows / resetting scroll while user scrolls or drags the thumb.
    bool canDiffInPlace = (sortCol == null || sortOrd == SortOrder.None) && gridRepos.Rows.Count == filtered.Count;
    if (canDiffInPlace)
    {
        for (int i = 0; i < filtered.Count; i++)
        {
            object rv = gridRepos.Rows[i].Cells["Repo"].Value;
            if (rv == null || !string.Equals(rv.ToString(), filtered[i].Repo, StringComparison.OrdinalIgnoreCase))
            {
                canDiffInPlace = false;
                break;
            }
        }
    }

    if (canDiffInPlace)
    {
        for (int i = 0; i < filtered.Count; i++)
        {
            RepoStatusEntry e = filtered[i];
            DataGridViewRow row = gridRepos.Rows[i];
            bool isNext = (nextQueuedRepo != null && string.Equals(e.Repo, nextQueuedRepo, StringComparison.OrdinalIgnoreCase));
            string ordStr = orderPos.ContainsKey(e.Repo) ? orderPos[e.Repo].ToString() : "-";
            string shownStatus = e.Status;
            if (isNext) shownStatus = "Queued (Next)";
            else if (e.Status == "Failed")
            {
                string why;
                lock (repoFailReason) { if (!repoFailReason.TryGetValue(e.Repo, out why)) why = null; }
                if (!string.IsNullOrEmpty(why)) shownStatus = "Failed - " + why;
            }
            long knownSize;
            bool haveSize;
            lock (repoSizes) { haveSize = repoSizes.TryGetValue(e.Repo, out knownSize); }
            string sizeStr = haveSize ? FormatBytes(knownSize) : "-";
            string paramsStr = GetEffectiveParamsLabel(e.Repo);
            if (!Equals(row.Cells["Order"].Value, ordStr)) row.Cells["Order"].Value = ordStr;
            if (!Equals(row.Cells["Org"].Value, e.OrgFolder)) row.Cells["Org"].Value = e.OrgFolder;
            if (!Equals(row.Cells["Status"].Value, shownStatus)) row.Cells["Status"].Value = shownStatus;
            if (!Equals(row.Cells["Params"].Value, paramsStr)) row.Cells["Params"].Value = paramsStr;
            if (!Equals(row.Cells["Size"].Value, sizeStr)) row.Cells["Size"].Value = sizeStr;
            if (!Equals(row.Cells["DestDir"].Value, e.DestDir)) row.Cells["DestDir"].Value = e.DestDir;
            Color statusCol = textPrimary;
            if (isNext) statusCol = accentAmber;
            else if (e.Status == "Completed") statusCol = accentGreen;
            else if (e.Status == "Downloading") statusCol = accentBlue;
            else if (e.Status == "Failed") statusCol = accentRed;
            else if (e.Status == "Stopped") statusCol = accentAmber;
            if (row.Cells["Status"].Style.ForeColor != statusCol) row.Cells["Status"].Style.ForeColor = statusCol;
            Color ordCol = isNext ? accentAmber : textMuted;
            if (row.Cells["Order"].Style.ForeColor != ordCol) row.Cells["Order"].Style.ForeColor = ordCol;
        }
        return;
    }

    // If a column sort is active and row count/membership matches, update cells in place without clearing!
    if (sortCol != null && sortOrd != SortOrder.None && gridRepos.Rows.Count == filtered.Count)
    {
        Dictionary<string, RepoStatusEntry> map = new Dictionary<string, RepoStatusEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (RepoStatusEntry e in filtered) map[e.Repo] = e;
        bool allMatch = true;
        for (int i = 0; i < gridRepos.Rows.Count; i++)
        {
            object rv = gridRepos.Rows[i].Cells["Repo"].Value;
            if (rv == null || !map.ContainsKey(rv.ToString())) { allMatch = false; break; }
        }
        if (allMatch)
        {
            for (int i = 0; i < gridRepos.Rows.Count; i++)
            {
                DataGridViewRow row = gridRepos.Rows[i];
                RepoStatusEntry e = map[row.Cells["Repo"].Value.ToString()];
                bool isNext = (nextQueuedRepo != null && string.Equals(e.Repo, nextQueuedRepo, StringComparison.OrdinalIgnoreCase));
                string ordStr = orderPos.ContainsKey(e.Repo) ? orderPos[e.Repo].ToString() : "-";
                string shownStatus = e.Status;
                if (isNext) shownStatus = "Queued (Next)";
                else if (e.Status == "Failed")
                {
                    string why;
                    lock (repoFailReason) { if (!repoFailReason.TryGetValue(e.Repo, out why)) why = null; }
                    if (!string.IsNullOrEmpty(why)) shownStatus = "Failed - " + why;
                }
                long knownSize;
                bool haveSize;
                lock (repoSizes) { haveSize = repoSizes.TryGetValue(e.Repo, out knownSize); }
                string sizeStr = haveSize ? FormatBytes(knownSize) : "-";
                string paramsStr = GetEffectiveParamsLabel(e.Repo);
                if (!Equals(row.Cells["Order"].Value, ordStr)) row.Cells["Order"].Value = ordStr;
                if (!Equals(row.Cells["Org"].Value, e.OrgFolder)) row.Cells["Org"].Value = e.OrgFolder;
                if (!Equals(row.Cells["Status"].Value, shownStatus)) row.Cells["Status"].Value = shownStatus;
                if (!Equals(row.Cells["Params"].Value, paramsStr)) row.Cells["Params"].Value = paramsStr;
                if (!Equals(row.Cells["Size"].Value, sizeStr)) row.Cells["Size"].Value = sizeStr;
                if (!Equals(row.Cells["DestDir"].Value, e.DestDir)) row.Cells["DestDir"].Value = e.DestDir;
                Color statusCol = textPrimary;
                if (isNext) statusCol = accentAmber;
                else if (e.Status == "Completed") statusCol = accentGreen;
                else if (e.Status == "Downloading") statusCol = accentBlue;
                else if (e.Status == "Failed") statusCol = accentRed;
                else if (e.Status == "Stopped") statusCol = accentAmber;
                if (row.Cells["Status"].Style.ForeColor != statusCol) row.Cells["Status"].Style.ForeColor = statusCol;
                Color ordCol = isNext ? accentAmber : textMuted;
                if (row.Cells["Order"].Style.ForeColor != ordCol) row.Cells["Order"].Style.ForeColor = ordCol;
            }
            return;
        }
    }

    // Full rebuild path (only when row count, filter, or order actually changed).
    HashSet<string> prevSelected = new HashSet<string>(GetSelectedRepos(), StringComparer.OrdinalIgnoreCase);
    int firstRow = -1;
    try { firstRow = gridRepos.FirstDisplayedScrollingRowIndex; } catch { firstRow = -1; }
    gridRepos.SuspendLayout();
    try
    {
        gridRepos.Rows.Clear();
        if (repoSortSuppressed || queueOrderDirty)
        {
            foreach (DataGridViewColumn gridCol in gridRepos.Columns) gridCol.HeaderCell.SortGlyphDirection = SortOrder.None;
        }
        foreach (RepoStatusEntry e in filtered)
        {
            bool isNext = (nextQueuedRepo != null && string.Equals(e.Repo, nextQueuedRepo, StringComparison.OrdinalIgnoreCase));
            string ordStr = orderPos.ContainsKey(e.Repo) ? orderPos[e.Repo].ToString() : "-";
            string shownStatus = e.Status;
            if (isNext) shownStatus = "Queued (Next)";
            else if (e.Status == "Failed")
            {
                string why;
                lock (repoFailReason) { if (!repoFailReason.TryGetValue(e.Repo, out why)) why = null; }
                if (!string.IsNullOrEmpty(why)) shownStatus = "Failed - " + why;
            }
            long knownSize;
            bool haveSize;
            lock (repoSizes) { haveSize = repoSizes.TryGetValue(e.Repo, out knownSize); }
            int idx = gridRepos.Rows.Add(ordStr, e.Repo, e.OrgFolder, shownStatus, GetEffectiveParamsLabel(e.Repo), haveSize ? FormatBytes(knownSize) : "-", e.DestDir);
            Color statusCol = textPrimary;
            if (isNext) statusCol = accentAmber;
            else if (e.Status == "Completed") statusCol = accentGreen;
            else if (e.Status == "Downloading") statusCol = accentBlue;
            else if (e.Status == "Failed") statusCol = accentRed;
            else if (e.Status == "Stopped") statusCol = accentAmber;
            gridRepos.Rows[idx].Cells["Status"].Style.ForeColor = statusCol;
            gridRepos.Rows[idx].Cells["Order"].Style.ForeColor = isNext ? accentAmber : textMuted;
        }
        if (sortCol != null && sortOrd != SortOrder.None)
        {
            System.ComponentModel.ListSortDirection dir = (sortOrd == SortOrder.Descending)
                ? System.ComponentModel.ListSortDirection.Descending
                : System.ComponentModel.ListSortDirection.Ascending;
            try { gridRepos.Sort(sortCol, dir); } catch { }
        }
        gridRepos.ClearSelection();
        if (prevSelected.Count > 0)
        {
            foreach (DataGridViewRow row in gridRepos.Rows)
            {
                object v = row.Cells["Repo"].Value;
                if (v != null && prevSelected.Contains(v.ToString())) row.Selected = true;
            }
        }
        if (firstRow >= 0 && firstRow < gridRepos.Rows.Count)
        {
            try { gridRepos.FirstDisplayedScrollingRowIndex = firstRow; } catch { }
        }
    }
    finally
    {
        gridRepos.ResumeLayout();
    }
}
private void AppendReposToFile(List<string> newRepos)
{
if (newRepos == null || newRepos.Count == 0) return;
try
{
lock (fileLock)
{
Directory.CreateDirectory(settings.TargetRoot);
List<string> existing = ReadCleanLines(RepoListFile, true);
HashSet<string> existingSet = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
List<string> toAppend = new List<string>();
int skippedInvalid = 0;
foreach (string r in newRepos)
{
string t = r.Trim();
if (string.IsNullOrEmpty(t) || t.StartsWith("#")) continue;
if (!RepoIdRegex.IsMatch(t))
{
skippedInvalid++;
AppendConsoleLine("SYSTEM", "[WARN] Skipped invalid repo ID: " + t);
continue;
}
if (!existingSet.Contains(t))
{
existingSet.Add(t);
toAppend.Add(t);
}
}
if (skippedInvalid > 0)
{
MessageBox.Show("Skipped " + skippedInvalid + " invalid repo ID(s). Expected format: owner/model (letters, digits, '.', '_', '-').", "Invalid Repo ID", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
if (toAppend.Count > 0)
{
File.AppendAllLines(RepoListFile, toAppend, Encoding.UTF8);
}
}
}
catch (Exception ex)
{
MessageBox.Show("Could not write to repos.txt: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
private void AddReposFromInput()
{
string raw = txtAddRepos.Text;
if (string.IsNullOrWhiteSpace(raw)) return;
List<string> newRepos = raw.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
.Select(x => x.Trim())
.Where(x => !string.IsNullOrEmpty(x) && !x.StartsWith("#"))
.ToList();
if (newRepos.Count == 0) return;
AppendReposToFile(newRepos);
txtAddRepos.Clear();
TriggerStatusRefresh();
}
private List<string> GetSelectedRepos()
{
List<string> list = new List<string>();
foreach (DataGridViewRow row in gridRepos.SelectedRows)
{
if (row.Cells["Repo"].Value != null)
{
list.Add(row.Cells["Repo"].Value.ToString());
}
}
return list;
}
private void RemoveSelectedRepos()
{
List<string> selected = GetSelectedRepos();
if (selected.Count == 0) return;
HashSet<string> selSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
try
{
lock (fileLock)
{
if (!File.Exists(RepoListFile)) return;
string[] all = File.ReadAllLines(RepoListFile, Encoding.UTF8);
List<string> kept = all.Where(l => !selSet.Contains(l.Trim())).ToList();
File.WriteAllLines(RepoListFile, kept, Encoding.UTF8);
}
TriggerStatusRefresh();
}
catch (Exception ex)
{
MessageBox.Show("Error removing repo(s): " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
private void UpdateSelectedRepoCompletion(bool markDone)
{
List<string> selected = GetSelectedRepos();
if (selected.Count == 0) return;
try
{
lock (fileLock)
{
Directory.CreateDirectory(settings.TargetRoot);
List<string> completed = ReadCleanLines(CompletedFile, false);
HashSet<string> compSet = new HashSet<string>(completed, StringComparer.OrdinalIgnoreCase);
if (markDone)
{
foreach (string r in selected) compSet.Add(r);
}
else
{
foreach (string r in selected) compSet.Remove(r);
}
File.WriteAllLines(CompletedFile, compSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(), Encoding.UTF8);
}
TriggerStatusRefresh();
}
catch (Exception ex)
{
MessageBox.Show("Error updating completed.txt: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
private void OpenSelectedRepoFolder()
{
if (gridRepos.SelectedRows.Count == 0) return;
string dest = Convert.ToString(gridRepos.SelectedRows[0].Cells["DestDir"].Value);
try
{
if (Directory.Exists(dest))
{
Process.Start("explorer.exe", dest);
}
else if (Directory.Exists(settings.TargetRoot))
{
Process.Start("explorer.exe", settings.TargetRoot);
}
else
{
MessageBox.Show("Folder does not exist yet:\n" + dest, "Open Folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
}
catch (Exception ex)
{
MessageBox.Show("Could not open folder: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
private void OpenLogFile()
{
try
{
if (File.Exists(LogFile))
{
Process.Start("notepad.exe", LogFile);
}
else
{
MessageBox.Show("Log file not found yet:\n" + LogFile, "Log File", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
}
catch (Exception ex)
{
MessageBox.Show("Could not open log file: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
}
}
}
