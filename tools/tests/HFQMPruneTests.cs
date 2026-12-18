// HF Queue Manager - log retention and sync regression harness (C# 5, framework only).
//
// Compiled TOGETHER with HFQueueManager.cs so it can reach the internal ConsoleLogService. It does not start the
// WinForms application. It uses reflection to call the real MirrorCycle method and checks the files it leaves behind.
//
// Build (Windows, from a COPY of the project, see docs/TEST_PLAN.md):
//   %WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe /nologo /target:exe /out:HFQMPruneTests.exe /main:HFQMTests.Runner ^
//       /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Security.dll ^
//       HFQueueManager.cs tools\tests\HFQMPruneTests.cs
//   HFQMPruneTests.exe
//
// Safety: every scenario works only inside a new folder  %TEMP%\HFQM_TEST_ONLY_<guid>  and deletes only that folder.
// It never touches your model archive, %APPDATA%\HFQueueManager or any real _hfqm_logs folder.
//
// Two kinds of property are tested, and both must hold:
//   SAFETY    - a segment is never deleted unless both copies are proven identical right now (P02, P08, P10, P11).
//   LIVENESS  - segments that ARE identical do age out in normal operation, also when they were verified in an earlier
//               cycle (P07), and a one-sided segment never blocks that (P09).
//
// Not compiled or run by the author of this file (written in a Linux sandbox without a C# compiler).
using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using HFQueueManager;

namespace HFQMTests
{
    public static class Runner
    {
        static int passed, failed;
        static readonly BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;

        static void Check(bool ok, string label)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + label);
            if (ok) passed++; else failed++;
        }

        static void Set(object o, string field, object value)
        {
            FieldInfo f = o.GetType().GetField(field, Priv);
            if (f == null) throw new Exception("Field missing: " + field);
            f.SetValue(o, value);
        }

        static void Call(object o, string method, params object[] arguments)
        {
            MethodInfo m = o.GetType().GetMethod(method, Priv);
            if (m == null) throw new Exception("Method missing: " + method);
            try { m.Invoke(o, arguments); }
            catch (TargetInvocationException e) { throw e.InnerException; }
        }

        // The app names the share folder after the PC with every character that is not a letter, digit, '-' or '_' replaced by '_'.
        static string HostDir()
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in Environment.MachineName)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else sb.Append('_');
            }
            return sb.Length == 0 ? "host" : sb.ToString();
        }

        static string RemoteFor(string shareRoot)
        {
            return Path.Combine(Path.Combine(shareRoot, "_hfqm_logs"), HostDir());
        }

        static string Stamp(int i) { return "console_debug_20261217-100000_" + i.ToString("00") + ".log"; }

        static byte[] Content(int i) { return Encoding.UTF8.GetBytes("segment=" + i.ToString("00") + "\r\n"); }

        // Identical segments 0..count-1 on both sides.
        static void Seed(string local, string remote, int count)
        {
            Directory.CreateDirectory(local);
            Directory.CreateDirectory(remote);
            for (int i = 0; i < count; i++)
            {
                byte[] b = Content(i);
                File.WriteAllBytes(Path.Combine(local, Stamp(i)), b);
                File.WriteAllBytes(Path.Combine(remote, Stamp(i)), b);
            }
        }

        static int CountSegments(string dir)
        {
            return Directory.Exists(dir) ? Directory.GetFiles(dir, "console_debug_*.log").Length : 0;
        }

        // cached = true records the first 'count' segments as already verified, as they are after the app has run for a while.
        static ConsoleLogService Service(string local, string shareRoot, bool cached, int count)
        {
            ConsoleLogService s = new ConsoleLogService(local, delegate { return shareRoot; }, delegate(string msg) { });
            Set(s, "lastRemoteRoot", shareRoot);
            Set(s, "startupDone", true);
            if (cached)
            {
                object state = s.GetType().GetField("synced", Priv).GetValue(s);
                Type st = s.GetType().GetNestedType("SegState", BindingFlags.NonPublic);
                MethodInfo add = state.GetType().GetMethod("Add");
                for (int i = 0; i < count; i++)
                {
                    object item = Activator.CreateInstance(st, true);
                    st.GetField("Len", BindingFlags.Public | BindingFlags.Instance).SetValue(item, (long)Content(i).Length);
                    st.GetField("Crc", BindingFlags.Public | BindingFlags.Instance).SetValue(item, (uint)0);
                    add.Invoke(state, new object[] { Stamp(i), item });
                }
            }
            return s;
        }

        static void Scenario(string label, Action<string> test)
        {
            string root = Path.Combine(Path.GetTempPath(), "HFQM_TEST_ONLY_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { test(root); }
            catch (Exception ex) { Check(false, label + " raised an exception: " + ex.Message); }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        static bool SameBytes(string a, string b)
        {
            if (!File.Exists(a) || !File.Exists(b)) return false;
            byte[] x = File.ReadAllBytes(a);
            byte[] y = File.ReadAllBytes(b);
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        public static int Main(string[] args)
        {
            // P01: full verification of 21 identical segments removes the oldest pair; 20 stay on each side.
            Scenario("P01", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                ConsoleLogService s = Service(local, share, false, 21);
                Call(s, "MirrorCycle", 2);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20 &&
                      !File.Exists(Path.Combine(local, Stamp(0))) && !File.Exists(Path.Combine(remote, Stamp(0))),
                      "P01 full verify prunes the oldest identical pair, 20 remain on each side");
            });

            // P02 (SAFETY): same length, different bytes in the oldest share copy, normal quick cycle: neither copy may be deleted.
            Scenario("P02", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                string victim = Path.Combine(remote, Stamp(0));
                byte[] b = File.ReadAllBytes(victim); b[0] ^= 0x7f; File.WriteAllBytes(victim, b);
                ConsoleLogService s = Service(local, share, true, 21);
                Call(s, "MirrorCycle", 0);
                Check(File.Exists(Path.Combine(local, Stamp(0))) && File.Exists(victim),
                      "P02 a same-length divergent old segment is NOT pruned");
            });

            // P03/P04: full verify repairs a divergent share copy and keeps the old share copy as .conflict-*.
            Scenario("P03", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 1);
                string name = Stamp(0);
                byte[] b = File.ReadAllBytes(Path.Combine(remote, name)); b[0] ^= 0x7f;
                File.WriteAllBytes(Path.Combine(remote, name), b);
                ConsoleLogService s = Service(local, share, true, 1);
                Call(s, "MirrorCycle", 2);
                Check(SameBytes(Path.Combine(local, name), Path.Combine(remote, name)), "P03 full verify repairs the divergent share copy");
                Check(Directory.GetFiles(remote, "*.conflict-*").Length == 1, "P04 the divergent share copy is preserved as a .conflict file");
            });

            // P05: share unreachable, 101 local segments: the documented hard cap of 100 applies.
            Scenario("P05", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "unreachable");
                Seed(local, Path.Combine(root, "unused"), 101);
                ConsoleLogService s = Service(local, share, false, 101);
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) <= 100, "P05 offline hard cap of 100 local segments is enforced (documented loss of the oldest unsynced history)");
            });

            // P06: outage, then reconnect. The backlog is mirrored before anything is pruned.
            Scenario("P06", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "shareInitiallyAbsent");
                string remote = RemoteFor(share);
                Seed(local, Path.Combine(root, "seedUnused"), 21);
                ConsoleLogService s = Service(local, share, false, 21);

                Call(s, "MirrorCycle", 0);
                Check(!Directory.Exists(remote) && CountSegments(local) == 21, "P06a an offline cycle keeps every local segment");

                Directory.CreateDirectory(share);
                Call(s, "MirrorCycle", 0);
                bool matching = CountSegments(local) == 20 && CountSegments(remote) == 20 &&
                                !File.Exists(Path.Combine(local, Stamp(0))) && !File.Exists(Path.Combine(remote, Stamp(0)));
                for (int i = 1; i < 21 && matching; i++)
                    matching = SameBytes(Path.Combine(local, Stamp(i)), Path.Combine(remote, Stamp(i)));
                Check(matching, "P06b reconnect mirrors the backlog, then prunes only the oldest verified pair");

                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20, "P06c a second cycle changes nothing (idempotent)");
            });

            // P07 (LIVENESS): the normal steady state. Segments were verified in an earlier cycle and are recorded, so the quick
            // path reads no bytes. Old identical segments must still age out. This failed in 3.0.12.
            Scenario("P07", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 22);
                ConsoleLogService s = Service(local, share, true, 22);
                Call(s, "MirrorCycle", 0);
                bool gone = !File.Exists(Path.Combine(local, Stamp(0))) && !File.Exists(Path.Combine(remote, Stamp(0))) &&
                            !File.Exists(Path.Combine(local, Stamp(1))) && !File.Exists(Path.Combine(remote, Stamp(1)));
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20 && gone,
                      "P07 steady state: 22 recorded identical segments, one quick cycle, the oldest two pairs are pruned");
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20, "P07b another quick cycle changes nothing");
            });

            // P08 (SAFETY): if the share copy of the oldest segment cannot be read, nothing is deleted - and no NEWER segment is
            // deleted in its place.
            Scenario("P08", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                string locked = Path.Combine(remote, Stamp(0));
                ConsoleLogService s = Service(local, share, true, 21);
                FileStream hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
                try
                {
                    Call(s, "MirrorCycle", 0);
                }
                finally { hold.Dispose(); }
                Check(File.Exists(Path.Combine(local, Stamp(0))) && File.Exists(locked) && CountSegments(local) == 21 && CountSegments(remote) == 21,
                      "P08 an unreadable old share copy blocks deletion; nothing newer is deleted instead");
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20, "P08b once the file is readable again the oldest pair is pruned");
            });

            // P10 (SAFETY): the share copy can be read but not deleted (a reader holds it open without delete sharing). The pair must stay
            // intact: no local-only deletion, no share-only orphan. Once the hold is released the pair is pruned.
            Scenario("P10", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                string held = Path.Combine(remote, Stamp(0));
                ConsoleLogService s = Service(local, share, true, 21);
                FileStream hold = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    Call(s, "MirrorCycle", 0);
                }
                finally { hold.Dispose(); }
                Check(File.Exists(Path.Combine(local, Stamp(0))) && File.Exists(held) && CountSegments(local) == 21 && CountSegments(remote) == 21,
                      "P10 a share copy that cannot be deleted keeps the local copy too (no half-pruned pair)");
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20, "P10b once the share copy is deletable the pair is pruned");
            });

            // P11 (SAFETY + EFFICIENCY): the share copy is deleted but the local copy is locked (readable, not deletable). The local file
            // must not be copied back to the share, and it is deleted as soon as the lock goes away.
            Scenario("P11", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                string held = Path.Combine(local, Stamp(0));
                ConsoleLogService s = Service(local, share, true, 21);
                FieldInfo pushed = s.GetType().GetField("pushedFilesTotal", Priv);
                FileStream hold = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read);
                long before;
                try
                {
                    Call(s, "MirrorCycle", 0);
                    before = (long)pushed.GetValue(s);
                    Call(s, "MirrorCycle", 0);
                    Call(s, "MirrorCycle", 0);
                    Check(File.Exists(held) && !File.Exists(Path.Combine(remote, Stamp(0))) && CountSegments(remote) == 20,
                          "P11 a locked local copy stays, and the share does not get the old segment back");
                    Check((long)pushed.GetValue(s) == before, "P11b the locked segment is not copied to the share again on later cycles");
                }
                finally { hold.Dispose(); }
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && CountSegments(remote) == 20 && !File.Exists(held), "P11c once the lock is gone the local copy is deleted");
            });

            // P09 (LIVENESS): a segment that exists only on the share never counts toward the limit and never blocks pruning.
            Scenario("P09", delegate(string root)
            {
                string local = Path.Combine(root, "local");
                string share = Path.Combine(root, "share");
                string remote = RemoteFor(share);
                Seed(local, remote, 21);
                string orphan = Path.Combine(remote, "console_debug_20261216-100000_00.log");
                File.WriteAllBytes(orphan, Encoding.UTF8.GetBytes("orphan\r\n"));
                ConsoleLogService s = Service(local, share, true, 21);
                Call(s, "MirrorCycle", 0);
                Check(CountSegments(local) == 20 && File.Exists(orphan) && !File.Exists(Path.Combine(remote, Stamp(0))),
                      "P09 a share-only segment is left alone and does not stop the oldest pair from being pruned");
            });

            Console.WriteLine("RESULT " + passed + " passed / " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
