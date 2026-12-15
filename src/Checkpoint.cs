// K1 checkpoints (docs/DESIGN.md K1, M8, M17; probe P37): sw_session actions checkpoint (optional label), checkpoints (list) and restore
// (name = number or label, default the latest), and the checkpoint every editing call takes first (AutoCheckpoint).
// A checkpoint is a copy save of the open part (IModelDocExtension.SaveAs3 with Silent, Copy and AvoidRebuildOnSave), so the document
// keeps its title, path and unsaved state. Files: <work>\checkpoints\<hash of the part's path>\<n>-<label>__<part file name>, with the
// D5a snapshot beside it as <n>-<label>__<part>.json, and index.txt (number, label, volume, how it was taken). The last 20 are kept.
// SOLIDWORKS opens one document per file name, so a checkpoint file is never opened: restore copies it over the part's own file.
// SOLIDWORKS undo is never used: after API edits EditUndo2(1) stepped back several edits and removed equations (observed 2026-12-10).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    // What a checkpoint did: Line goes into the result; Refusal is set when it was due but could not be written (the edit is refused).
    public class CheckpointTaken
    {
        public int Number;
        public string Line, Refusal, File, Folder;
    }

    public static partial class Session
    {
        public const int CheckpointsKept = 20;

        static partial void DoMore(string action, Dictionary<string, object> a, ref ToolResult r)
        {
            if (action == "checkpoint") r = CpNow(a);
            else if (action == "checkpoints") r = CpListAction(a);
            else if (action == "restore") r = CpRestore(a);
        }

        // ------------------------------------------------------------ automatic checkpoints (sw_exec, sw_set_dimensions, sw_parameters)
        // The checkpoint taken before an editing call. null when none is due: checkpoint false, not a part, a document this server did not
        // create or deliver, never saved, or (needFeatures: sw_exec) a part with no features yet. fromDisk: M17, a copy of the saved
        // file (Exec takes it before saving the user's open changes into that file). measured: the caller's Measure.Take, for the index.
        public static CheckpointTaken AutoCheckpoint(IModelDoc2 doc, Dictionary<string, object> a, string tool, string label, bool fromDisk, bool needFeatures)
        {
            return AutoCheckpoint(doc, a, tool, label, fromDisk, needFeatures, null, null);
        }
        // deep: the caller's Light.Deep of the same unchanged state, written beside the checkpoint instead of reading it again.
        public static CheckpointTaken AutoCheckpoint(IModelDoc2 doc, Dictionary<string, object> a, string tool, string label, bool fromDisk, bool needFeatures, Snap measured, SwLib.TrackSnap deep)
        {
            if (doc == null || !A.B(a, "checkpoint", true)) return null;
            if (doc.GetType() != 1 || !IsCreated(doc)) return null;
            string path = ""; try { path = doc.GetPathName(); } catch { }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (needFeatures && !CpHasFeatures(doc)) return null;
            CheckpointTaken r;
            string busy = CpBusy(Sw.App, doc);
            if (busy != null)
            {
                r = new CheckpointTaken();
                r.Refusal = "REFUSED: " + tool + " takes a checkpoint first, and " + busy + " Nothing was changed." +
                    (busy.StartsWith("a sketch", StringComparison.Ordinal) ? " If a script of this server left that sketch open, the script that closes it runs with checkpoint false." : "");
                return r;
            }
            try { return CpTake(Sw.App, doc, string.IsNullOrEmpty(label) ? "before " + tool : label, fromDisk, measured, deep); }
            catch (Exception e)
            {
                if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw;
                r = new CheckpointTaken(); r.Refusal = "The checkpoint before " + tool + " could not be written (" + Sw.Describe(e) + "), so nothing was changed. Pass checkpoint false to edit without one."; return r;
            }
        }

        // Takes back a checkpoint the call did not need (the edit changed nothing, or was undone): its files and its index line go, so the
        // next checkpoint gets its number.
        public static void DropCheckpoint(CheckpointTaken c)
        {
            if (c == null || c.Refusal != null || c.File == null) return;
            try { if (File.Exists(c.File)) File.Delete(c.File); } catch { }
            try { string j = Path.ChangeExtension(c.File, ".json"); if (File.Exists(j)) File.Delete(j); } catch { }
            try
            {
                string ix = Path.Combine(c.Folder, "index.txt"); if (!File.Exists(ix)) return;
                List<string> keep = new List<string>();
                foreach (string l in File.ReadAllLines(ix)) if (!l.StartsWith(c.Number.ToString(CultureInfo.InvariantCulture) + "\t", StringComparison.Ordinal)) keep.Add(l);
                File.WriteAllLines(ix, keep.ToArray());
            }
            catch { }
        }

        // ------------------------------------------------------------ the actions
        static ToolResult CpNow(Dictionary<string, object> a)
        {
            ISldWorks app = Sw.App; IModelDoc2 doc = app.ActiveDoc as IModelDoc2;
            string why = CpNotAllowed(doc, "checkpoint", "written"); if (why != null) return ToolResult.Error(why);
            string label = A.S(a, "label", "").Trim();
            if (Regex.IsMatch(label, @"^\d+$")) return ToolResult.Error("label must not be a number (restore takes a number as the checkpoint's number). Nothing was written.");
            if (label == "") label = "manual";
            string busy = CpBusy(app, doc); if (busy != null) return ToolResult.Error("REFUSED: " + busy + " Nothing was written.");
            // P37: under CommandInProgress, as every reading tool runs (sw_session has no guard of its own: the dock rear block's checkpoint
            // took 17.8 s without it against a 0.3 s copy save), and with the snapshot D5b already holds while its stamp holds.
            CheckpointTaken c;
            Sw.GuardEnter("sw_session checkpoint");
            try { c = CpTake(app, doc, label, false, null, Light.Before(doc)); }
            finally { Sw.GuardExit(); }
            if (c.Refusal != null) return ToolResult.Error(c.Refusal);
            int n = CpList(doc.GetPathName()).Count;
            return new ToolResult().Text(c.Line + "\n" + n + " checkpoint" + (n == 1 ? "" : "s") + " of " + doc.GetTitle() + " kept (the last " + CheckpointsKept + " are kept; sw_session checkpoints lists them).");
        }

        static ToolResult CpListAction(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.App.ActiveDoc as IModelDoc2;
            if (doc == null) return ToolResult.Error("No document is active.");
            string path = doc.GetPathName(), title = doc.GetTitle();
            List<CpEntry> all = path == "" ? new List<CpEntry>() : CpList(path);
            if (all.Count == 0)
                return new ToolResult().Text("No checkpoints of " + title + " yet. Editing calls (sw_exec on a part with features, sw_set_dimensions, sw_parameters changes) take one first on a saved part this server created or delivered (checkpoint false skips it); sw_session checkpoint takes one now.");
            StringBuilder sb = new StringBuilder("Checkpoints of " + title + " (" + path + "), oldest first; the last " + CheckpointsKept + " are kept:\n");
            foreach (CpEntry c in all)
                sb.Append("  " + c.N + "  " + c.Label + (c.HasVolume ? ", volume " + Measure.N(c.Volume) + " mm3" : "") + (c.FromDisk ? ", the saved file before open changes were saved into it" : "") + "\n");
            sb.Append("Go back to one with sw_session action restore, name its number or label (default the latest). Restore checkpoints the current state first, so a restore can be undone by another.");
            return new ToolResult().Text(sb.ToString());
        }

        static ToolResult CpRestore(Dictionary<string, object> a)
        {
            ISldWorks app = Sw.App; IModelDoc2 doc = app.ActiveDoc as IModelDoc2;
            string why = CpNotAllowed(doc, "restore", "restored"); if (why != null) return ToolResult.Error(why);
            string title = doc.GetTitle(), path = doc.GetPathName();
            string busy = CpBusy(app, doc); if (busy != null) return ToolResult.Error("REFUSED: " + busy + " Nothing was restored.");
            string twin = OtherWithTitle(app, doc);
            if (twin != null) return ToolResult.Error("REFUSED: " + twin + " is also open with the title '" + title + "', and SOLIDWORKS cannot open " + path + " again while it is, so a restore would leave it closed. Close that document first. Nothing was restored.");
            // Only a file this server made, or one in its work folder, is ever written over (DESIGN K1).
            if (!(Created.Contains(path) || InWorkDir(path))) return ToolResult.Error("REFUSED: restore writes the checkpoint over " + path + ", which is not a file this server created. Nothing was restored.");
            string mnote; string mwhy = MotionCloseGuard(app, doc, out mnote);   // the part is closed below: never with a motion study showing
            if (mwhy != null) return ToolResult.Error("REFUSED: " + mwhy + " Nothing was restored.");
            List<CpEntry> all = CpList(path);
            if (all.Count == 0) return ToolResult.Error("No checkpoints of " + title + ", so there is nothing to restore. Nothing was changed.");
            string want = A.S(a, "name", "").Trim();
            CpEntry cp = CpPick(all, want);
            if (cp == null)
            {
                List<string> names = new List<string>(); foreach (CpEntry c in all) names.Add(c.N + " (" + c.Label + ")");
                return ToolResult.Error("No checkpoint '" + want + "' of " + title + ". Its checkpoints: " + string.Join(", ", names.ToArray()) + ". Nothing was restored.");
            }

            // A change made in SOLIDWORKS since this server's own last call (D5b's snapshot) is the user's work: not thrown away unasked.
            // The reads before the close run under CommandInProgress, as every reading tool's do (P37: 3.3 s on the dock rear block without it).
            string head = null, headErr = null; bool discard = A.B(a, "discard_user_changes", false), userChanged;
            Snap before; SwLib.TrackSnap deepBefore; CheckpointTaken first;
            Sw.GuardEnter("sw_session restore");
            try
            {
                try { head = Changes.Head(doc); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; headErr = e.Message; }
                userChanged = !string.IsNullOrEmpty(head) && head.Trim() != "";
                if (userChanged && !discard)
                    return ToolResult.Error("REFUSED: " + title + " was changed in SOLIDWORKS since this server's last call on it, and restoring would throw those changes away:\n" + head.Trim() +
                        "\nNothing was restored. Pass discard_user_changes true only if the user asked for the restore anyway (the current state is checkpointed first either way).");
                before = Measure.Take(doc); deepBefore = Light.Before(doc);
                try { first = CpTake(app, doc, "before restore of " + cp.N, false, before, deepBefore); }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return ToolResult.Error("The checkpoint of the current state could not be written (" + Sw.Describe(e) + "). Nothing was restored."); }
            }
            finally { Sw.GuardExit(); }
            if (first.Refusal != null) return ToolResult.Error(first.Refusal + " Nothing was restored.");

            // Close discarding changes, copy the checkpoint over the file, open it again (Exec.RestoreFromFile does the same for 4.9 b).
            // By path: another open document may share the title.
            app.CloseDoc(path != "" ? path : title);
            foreach (IModelDoc2 d in OpenDocs(app))
            {
                string dp = ""; try { dp = d.GetPathName(); } catch { }
                if (string.Equals(dp, path, StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Error("NOT RESTORED: " + title + " did not close (an open assembly or drawing may use it), so checkpoint " + cp.N + " was not copied over its file. The document is as it was; its state is also checkpoint " + first.Number + ". Close what uses it and restore again.");
            }
            string copyErr = null;
            try { File.Copy(cp.File, path, true); } catch (Exception e) { copyErr = e.Message; }
            int err = 0, warn = 0; IModelDoc2 re = app.OpenDoc6(path, DocType(path), 1, "", ref err, ref warn);
            if (re == null)
                return ToolResult.Error("RESTORE INCOMPLETE: " + title + " was closed" + (copyErr == null ? " and checkpoint " + cp.N + " copied over " + path : "") + ", but opening it again failed (error " + err + "). Open it with sw_session open. The state before the restore is checkpoint " + first.Number + "." +
                    (copyErr != null ? " Copying the checkpoint failed too: " + copyErr + "." : ""));
            Activate(app, re.GetTitle()); Settle(re, 500, true);
            if (copyErr != null)
                return ToolResult.Error("NOT RESTORED: copying checkpoint " + cp.N + " over " + path + " failed (" + copyErr + "). " + title + " was reopened as saved; its unsaved state before this call is checkpoint " + first.Number + ".");

            // The reads after the reopen run under CommandInProgress too (the settle above ran with it off). One deep read of the reopened
            // part serves the D5b snapshot (Changes.Save reuses Track.Last while its stamp holds) and the comparison below (P37: the dock
            // rear block's restore read it three times without the flag, 60.9 s in all).
            Sw.GuardEnter("sw_session restore");
            try
            {
                SwLib.TrackSnap nowSnap = Light.Deep(re);
                try { Changes.Save(re); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; Program.Log("Changes.Save after restore failed: " + Sw.Describe(e)); }
                Snap after = Measure.Take(re);

                // Exactly the checkpoint? Its D5a snapshot against the reopened part, and the volume it recorded.
                string match; bool same = true;
                SwLib.TrackSnap cpSnap = null;
                if (File.Exists(cp.Json)) { try { cpSnap = SwLib.TrackSnap.FromJson(File.ReadAllText(cp.Json)); } catch (Exception e) { Program.Log("checkpoint snapshot unreadable: " + e.Message); } }
                if (cpSnap == null) match = "Checkpoint " + cp.N + " has no snapshot to compare with (" + (cp.FromDisk ? "it is a copy of the saved file" : "none was written") + ").";
                else
                {
                    List<string> d = nowSnap == null ? new List<string>(new string[] { "the reopened part could not be read" }) : Light.Differences(cpSnap, nowSnap, 6);
                    same = d == null;
                    match = same ? "It matches checkpoint " + cp.N + "'s snapshot exactly: feature ids and names, dimensions, equations and sketches." : "IT DIFFERS from checkpoint " + cp.N + "'s snapshot: " + string.Join("; ", d.ToArray());
                }
                if (cp.HasVolume)
                {
                    bool vs = Math.Abs(after.Volume - cp.Volume) <= Measure.Floor(cp.Volume); same = same && vs;
                    match += vs ? " Volume " + Measure.N(after.Volume) + " mm3, as at checkpoint " + cp.N + "." : " VOLUME " + Measure.N(after.Volume) + " mm3, but checkpoint " + cp.N + " recorded " + Measure.N(cp.Volume) + " mm3.";
                }
                StringBuilder sb = new StringBuilder();
                sb.Append("Restored checkpoint " + cp.N + " (" + cp.Label + ") of " + title + ": closed it discarding its changes, copied the checkpoint over " + path + " and opened it again.");
                if (userChanged) sb.Append(" The changes made in SOLIDWORKS were discarded on request (discard_user_changes); they are in checkpoint " + first.Number + ".");
                if (headErr != null) sb.Append(" (Changes made in SOLIDWORKS since this server's last call could not be checked: " + headErr + "; the state before the restore is checkpoint " + first.Number + ".)");
                sb.Append("\n" + match + "\n");
                sb.Append(Light.Result(re, before, after, deepBefore, null, first));
                ToolResult res = new ToolResult().Text(sb.ToString());
                res.IsError = !same;
                try { Light.Picture(res, re, a); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; res.Text("No image: " + Sw.Describe(e)); }
                return res;
            }
            finally { Sw.GuardExit(); }
        }

        // ------------------------------------------------------------ storage
        class CpEntry
        {
            public int N; public string Label = "", File, Json; public double Volume; public bool HasVolume, FromDisk;
        }

        // Why doc cannot have checkpoints, or null. Server-created and delivered parts that have been saved only (DESIGN K1).
        static string CpNotAllowed(IModelDoc2 doc, string action, string done)
        {
            if (doc == null) return "No document is active.";
            string title = doc.GetTitle(), path = ""; try { path = doc.GetPathName(); } catch { }
            if (!IsCreated(doc))
                return "REFUSED: sw_session " + action + " works on documents this server created or delivered; " + title + (path != "" ? " (" + path + ")" : "") + " is the user's own file, so nothing was " + done + ". " +
                    "Work on a copy: sw_session save_as with copy true into " + WorkDir + ".";
            if (doc.GetType() != 1) return "Checkpoints are kept for parts only: a copy of an assembly or drawing would not hold the documents it uses. Nothing was " + done + ".";
            if (path == "" || !File.Exists(path)) return title + " has never been saved, and a checkpoint is a copy of a saved part: save_as it into " + WorkDir + " first. Nothing was " + done + ".";
            return null;
        }

        // A sketch open for editing or a PropertyManager page (4.11): the user may be working in SOLIDWORKS. null when neither.
        static string CpBusy(ISldWorks app, IModelDoc2 doc)
        {
            try { if (OpenSketch.Of(doc) != null) return "a sketch is open for editing in " + doc.GetTitle() + " (the user may be drawing): it has to be closed in SOLIDWORKS first."; } catch { }
            try { int cmd; string pm; bool ui; app.GetRunningCommandInfo(out cmd, out pm, out ui); if (!string.IsNullOrEmpty(pm)) return "a PropertyManager page is open in SOLIDWORKS ('" + pm + "'): it has to be closed (OK or Cancel) first."; } catch { }
            return null;
        }

        // Features after the Origin: a new part from the template has none. A part whose tree has no Origin counts as having features.
        static bool CpHasFeatures(IModelDoc2 doc)
        {
            bool origin = false; IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2(); } catch { }
                if (origin && !Measure.Hidden(t)) return true;
                if (t == "OriginProfileFeature") origin = true;
                f = f.GetNextFeature() as IFeature;
            }
            return !origin;
        }

        static string CpFolder(string path)
        {
            byte[] h; using (SHA1 sha = SHA1.Create()) h = sha.ComputeHash(Encoding.UTF8.GetBytes(CreatedSet.Key(path)));
            StringBuilder sb = new StringBuilder(); for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return Path.Combine(WorkDir, "checkpoints", sb.ToString());
        }

        // Letters, digits and '-', other runs as one '_', at most 40 characters: never "__", which separates label and part name.
        static string CpSafe(string label)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in label ?? "")
            {
                if (sb.Length >= 40) break;
                if (char.IsLetterOrDigit(ch) || ch == '-') sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            string s = sb.ToString().Trim('_');
            return s == "" ? "checkpoint" : s;
        }

        static Dictionary<int, string[]> CpIndex(string dir)
        {
            Dictionary<int, string[]> r = new Dictionary<int, string[]>();
            try
            {
                string ix = Path.Combine(dir, "index.txt"); if (!File.Exists(ix)) return r;
                foreach (string l in File.ReadAllLines(ix)) { string[] p = l.Split('\t'); int n; if (p.Length >= 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) r[n] = p; }
            }
            catch { }
            return r;
        }

        static List<CpEntry> CpList(string path)
        {
            List<CpEntry> r = new List<CpEntry>(); string dir = CpFolder(path); if (!Directory.Exists(dir)) return r;
            Dictionary<int, string[]> index = CpIndex(dir);
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f), ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".json" || ext == ".txt") continue;
                Match m = Regex.Match(name, @"^(\d+)-(.*?)__"); if (!m.Success) continue;
                CpEntry c = new CpEntry(); c.N = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); c.File = f; c.Json = Path.ChangeExtension(f, ".json"); c.Label = m.Groups[2].Value;
                string[] ix;
                if (index.TryGetValue(c.N, out ix))
                {
                    c.Label = ix[1]; double v;
                    if (ix.Length > 2 && double.TryParse(ix[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { c.Volume = v; c.HasVolume = true; }
                    c.FromDisk = ix.Length > 3 && ix[3] == "file";
                }
                r.Add(c);
            }
            r.Sort(delegate(CpEntry x, CpEntry y) { return x.N.CompareTo(y.N); });
            return r;
        }

        // By number, else by label (the latest with it), else the latest when want is empty.
        static CpEntry CpPick(List<CpEntry> all, string want)
        {
            if (all.Count == 0) return null;
            if (want == "") return all[all.Count - 1];
            int n;
            if (int.TryParse(want, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { foreach (CpEntry c in all) if (c.N == n) return c; return null; }
            for (int i = all.Count - 1; i >= 0; i--) if (string.Equals(all[i].Label, want, StringComparison.OrdinalIgnoreCase)) return all[i];
            string safe = CpSafe(want);
            for (int i = all.Count - 1; i >= 0; i--) if (string.Equals(CpSafe(all[i].Label), safe, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        // Writes the next checkpoint of doc. fromDisk false: a copy save of the open part (P37), so title, path and unsaved state stay; if
        // that fails on a part with no unsaved changes, a copy of its file is the same thing. fromDisk true: a copy of the saved file (M17).
        static CheckpointTaken CpTake(ISldWorks app, IModelDoc2 doc, string label, bool fromDisk, Snap measured, SwLib.TrackSnap deep)
        {
            CheckpointTaken c = new CheckpointTaken(); Stopwatch clock = Stopwatch.StartNew();
            string path = doc.GetPathName(), title = doc.GetTitle(); bool dirty = doc.GetSaveFlag();
            string dir = CpFolder(path); c.Folder = dir;
            Directory.CreateDirectory(dir);
            try { File.WriteAllText(Path.Combine(dir, "source.txt"), path); } catch { }
            Dictionary<int, string[]> index = CpIndex(dir); int n = 0;
            foreach (int k in index.Keys) n = Math.Max(n, k);
            foreach (CpEntry e0 in CpList(path)) n = Math.Max(n, e0.N);
            n++;
            string file = Path.Combine(dir, n.ToString(CultureInfo.InvariantCulture) + "-" + CpSafe(label) + "__" + Path.GetFileName(path));
            string how;
            if (fromDisk) { File.Copy(path, file, true); how = "file"; }
            else
            {
                // SaveAs3 saves the active document (P37 lead): make doc the active one first.
                IModelDoc2 act = app.ActiveDoc as IModelDoc2;
                if (act == null || act.GetTitle() != title) Activate(app, title);
                int err = 0, warn = 0; bool ok = false; string fail = null;
                try { ok = doc.Extension.SaveAs3(file, 0, 1 | 2 | 8, null, null, ref err, ref warn); } // Silent, Copy, AvoidRebuildOnSave
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; fail = Sw.Describe(e); }
                string nowPath = ""; try { nowPath = doc.GetPathName(); } catch { }
                if (!string.Equals(nowPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    c.Refusal = "STOPPED: the copy save for checkpoint " + n + " made the open document " + title + " the checkpoint file (" + nowPath + "), so nothing was edited. Close it discarding changes and open " + path + " again.";
                    return c;
                }
                if (!ok || !File.Exists(file))
                {
                    if (fail == null) fail = "error " + err + ", warning " + warn;
                    if (dirty || !File.Exists(path)) { c.Refusal = "The checkpoint could not be written: the copy save of " + title + " failed (" + fail + "). Nothing was changed. Pass checkpoint false to edit without one."; return c; }
                    File.Copy(path, file, true); Program.Log("checkpoint " + n + ": copy save failed (" + fail + "), copied the saved file");
                }
                how = "memory";
            }
            if (!fromDisk)
            {
                SwLib.TrackSnap snap = deep ?? Light.Deep(doc);
                if (snap != null) { try { File.WriteAllText(Path.ChangeExtension(file, ".json"), snap.ToJson()); } catch (Exception e) { Program.Log("checkpoint snapshot not written: " + e.Message); } }
            }
            double vol = double.NaN;
            if (!fromDisk) { if (measured != null && measured.HasMass) vol = measured.Volume; else vol = CpVolume(doc); }
            string clean = (label ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            try { File.AppendAllText(Path.Combine(dir, "index.txt"), n.ToString(CultureInfo.InvariantCulture) + "\t" + clean + "\t" + (double.IsNaN(vol) ? "" : vol.ToString("R", CultureInfo.InvariantCulture)) + "\t" + how + "\r\n"); } catch { }
            CpPrune(path);
            c.Number = n; c.File = file;
            c.Line = "Checkpoint " + n + " (" + clean + ")" + (fromDisk ? ": the saved file as it was before the open changes were saved into it" : "") + "; sw_session restore name " + n + " goes back to it.";
            Program.Log("checkpoint " + n + " of " + title + " (" + how + ") " + clock.ElapsedMilliseconds + " ms, " + (File.Exists(file) ? new FileInfo(file).Length : 0) + " bytes");
            return c;
        }

        static double CpVolume(IModelDoc2 doc)
        {
            try
            {
                object[] solids = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (solids == null || solids.Length == 0) return double.NaN;
                IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2; if (m == null) return double.NaN;
                m.UseSystemUnits = true; return m.Volume * 1e9;
            }
            catch { return double.NaN; }
        }

        // The last CheckpointsKept per part stay; older files, their snapshots and their index lines go (M8). The newest keep theirs,
        // so numbering goes on from the highest.
        static void CpPrune(string path)
        {
            List<CpEntry> all = CpList(path); if (all.Count <= CheckpointsKept) return;
            HashSet<int> gone = new HashSet<int>();
            for (int i = 0; i < all.Count - CheckpointsKept; i++)
            {
                try { File.Delete(all[i].File); gone.Add(all[i].N); } catch { }
                try { if (File.Exists(all[i].Json)) File.Delete(all[i].Json); } catch { }
            }
            try
            {
                string ix = Path.Combine(CpFolder(path), "index.txt"); if (!File.Exists(ix)) return;
                List<string> keep = new List<string>();
                foreach (string l in File.ReadAllLines(ix)) { int n; string[] p = l.Split('\t'); if (!(p.Length >= 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && gone.Contains(n))) keep.Add(l); }
                File.WriteAllLines(ix, keep.ToArray());
            }
            catch { }
        }
    }
}
