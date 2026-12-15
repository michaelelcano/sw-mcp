// One driver at a time (2026-12-12, with serve-http): sw-mcp servers on one VM (local MCP clients over stdio, remote
// ones over serve-http, the CLI) share one SOLIDWORKS. Program.CallTool enters here before a tool runs and leaves when it returns, so
// two clients never drive SOLIDWORKS at once: the second gets BUSY, with what holds it, and nothing runs.
// - The lock is the named mutex Local\sw-mcp-driver (one per Windows session, the session the servers and SOLIDWORKS share). A
//   mutex belongs to the thread that took it, so one thread per process takes and releases it on request; when a process dies
//   holding it, Windows marks it abandoned and the next caller gets it.
// - Within one process, one call at a time too: serve-http answers each request on its own thread, and a second call while one runs
//   gets the same BUSY. The exception is a call made while this server's own late job is still running (the lock is kept for it,
//   below): that call goes on to Sw.Run, whose "still busy with the earlier call" text lists the dialog to answer.
// - A call that outlives its time limit leaves its job running on SOLIDWORKS; the lock is kept until that job ends, so no other
//   client starts work under it.
// - sw_status, sw_dialog, sw_guide and sw_api_docs never take it: they must work while another client is busy (sw_status shows a
//   late result, sw_dialog answers a dialog) or do not touch SOLIDWORKS.
// - The holder is written to %LOCALAPPDATA%\sw-mcp\driver.txt (pid, client, tool, start time) for the BUSY text.
// Built with the in-box .NET Framework compiler (C# 5).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace SwMcp
{
    static class Driver
    {
        static readonly HashSet<string> Free = new HashSet<string>(new string[] { "sw_status", "sw_dialog", "sw_guide", "sw_api_docs" });
        static readonly string HolderFile = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "driver.txt");
        const int WaitMs = 3000; // a call that just ended in another process usually releases within this

        class Cmd { public bool Take; public bool Ok; public ManualResetEventSlim Done = new ManualResetEventSlim(false); }
        static readonly BlockingCollection<Cmd> cmds = new BlockingCollection<Cmd>();
        static Thread owner;
        static readonly object o = new object();
        static int count;              // calls of this process inside the lock
        static volatile bool owned;    // this process holds the mutex (also while a late job finishes)

        public static bool Held { get { return owned; } }

        static void Own()
        {
            Mutex m = new Mutex(false, @"Local\sw-mcp-driver");
            foreach (Cmd c in cmds.GetConsumingEnumerable())
            {
                if (c.Take)
                {
                    try { c.Ok = m.WaitOne(WaitMs); }
                    catch (AbandonedMutexException) { c.Ok = true; Program.Log("driver lock: the previous holder exited without releasing it"); }
                }
                else { try { m.ReleaseMutex(); c.Ok = true; } catch (Exception e) { Program.Log("driver lock release failed: " + e.Message); } }
                c.Done.Set();
            }
        }

        static bool Send(bool take)
        {
            lock (cmds)
            {
                if (owner == null) { owner = new Thread(Own); owner.IsBackground = true; owner.Name = "driver lock"; owner.Start(); }
            }
            Cmd c = new Cmd(); c.Take = take; cmds.Add(c); c.Done.Wait(); return c.Ok;
        }

        // Null when the tool may run (call Leave afterwards with the same tool), else the BUSY text.
        public static string Enter(string tool, string client)
        {
            if (Free.Contains(tool)) return null;
            lock (o)
            {
                if (owned && count > 0) return Busy(tool); // another call of this server is running
                if (owned) { count++; return null; }        // only this server's own late job: Sw.Run reports it
                if (!Send(true)) return Busy(tool);
                owned = true; count = 1;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HolderFile));
                File.WriteAllText(HolderFile, "pid " + System.Diagnostics.Process.GetCurrentProcess().Id + ", " + client + ", " + tool + ", since " + DateTime.Now.ToString("HH:mm:ss"));
            }
            catch { }
            return null;
        }

        public static void Leave(string tool)
        {
            if (Free.Contains(tool)) return;
            lock (o)
            {
                if (count > 0) count--;
                if (count > 0 || !owned) return;
                if (Sw.JobRunning())
                {
                    // The call outlived its time limit: keep the lock until the job on SOLIDWORKS ends. One releaser at a time (review
                    // 2026-12-12: a second one released a lock this process no longer held and deleted another process's holder file).
                    if (releasing) return;
                    releasing = true;
                    Thread t = new Thread(ReleaseAfterJob); t.IsBackground = true; t.Name = "driver lock (late job)"; t.Start();
                    return;
                }
                Release();
            }
        }

        static bool releasing;   // inside lock (o): a ReleaseAfterJob thread is waiting
        static void ReleaseAfterJob()
        {
            while (true)
            {
                Thread.Sleep(1000);
                lock (o)
                {
                    if (!owned) { releasing = false; return; }
                    if (count > 0) { releasing = false; return; }   // a new call of this process took it over; its Leave releases
                    if (Sw.JobRunning()) continue;
                    releasing = false;
                    Release();
                    Program.Log("driver lock released after the late job ended");
                    return;
                }
            }
        }

        // Inside lock (o).
        static void Release()
        {
            owned = false;
            try { if (File.Exists(HolderFile)) File.Delete(HolderFile); } catch { }
            Send(false);
        }

        static string Busy(string tool)
        {
            string who = null;
            try { if (File.Exists(HolderFile)) who = File.ReadAllText(HolderFile).Trim(); } catch { }
            string text = "BUSY: another sw-mcp client is driving SOLIDWORKS (" + (string.IsNullOrEmpty(who) ? "holder not recorded" : who) +
                "). Nothing was run. Retry " + tool + " when it finishes; sw_status works meanwhile and shows what SOLIDWORKS is doing.";
            Program.Log("driver lock: refused " + tool + ", held by " + (who ?? "?"));
            return text;
        }
    }
}
