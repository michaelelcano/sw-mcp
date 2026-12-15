// K2 (docs/DESIGN.md): the light result every editing call ends with (sw_exec, sw_set_dimensions, sw_parameters writes, sw_session
// restore). In at most 30 lines: rebuild errors, new ones first; the checkpoint the call took (K1); D5a's "Changed:" lines; the volume,
// area and box change (box from body extreme points, a volume change within E2's floor is no change); then one 800 x 600 image of the
// changed area (after sw_exec: of the whole part, render "changed" for the changed area). Health, flex and fit never run here (4.10).
// P38 (2026-12-11, small plate): ViewZoomTo2 kept; this block 148 to 232 ms, the image 363 to 558 ms; the user's view comes back
// exactly and a clean part stays clean. Not yet timed on the dock rear block.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwMcp
{
    public static class Light
    {
        const int MaxChanged = 12, MaxProblems = 6, ImageW = 800, ImageH = 600;

        // What the last Result found, for Picture in the same call (every tool call runs on the one COM thread, one at a time).
        class State
        {
            public string Title, Reason;          // Reason: why there is no image (null when there is something to show)
            public List<string> Edited = new List<string>(), Changed = new List<string>();
            public string Sketch;                 // the one edited sketch: the image looks normal to it
        }
        static State last;

        // ------------------------------------------------------------ D5a snapshot, with the library's context set when nothing else set it
        public static SwLib.TrackSnap Deep(IModelDoc2 doc) { string err; return Deep(doc, out err); }
        public static SwLib.TrackSnap Deep(IModelDoc2 doc, out string err)
        {
            err = null; if (doc == null) return null;
            bool mine = SwLib.Ctx.App == null;
            if (mine) SwLib.Ctx.Init(Sw.App, doc, new StringBuilder());
            try { return SwLib.Track.Deep(doc); }
            catch (Exception e)
            {
                if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw;
                err = e.Message; Program.Log("Track.Deep failed: " + Sw.Describe(e)); return null;
            }
            finally { if (mine) SwLib.Ctx.Reset(); }
        }

        // The state before an edit: the snapshot D5b took at the start of this call (Changes.Taken) while its stamp still holds, else a
        // deep read. Saves the second Track.Deep of a tracked call.
        public static SwLib.TrackSnap Before(IModelDoc2 doc)
        {
            if (doc == null) return null;
            SwLib.TrackSnap t = null; try { t = Changes.Taken(doc); } catch { }
            if (t != null && t.Deep && t.SwPid == Sw.Pid && !string.IsNullOrEmpty(t.Stamp))
            {
                string stamp = null;
                try { stamp = SwLib.Track.Stamp(doc); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                if (stamp == t.Stamp) return t;
            }
            return Deep(doc);
        }

        static SwLib.TrackDiff Diff(SwLib.TrackSnap before, SwLib.TrackSnap after, out string err)
        {
            err = null;
            try { return SwLib.Track.Diff(before, after); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; err = e.Message; return null; }
        }

        // Two snapshots compared: null when they are the same, else at most max lines naming the differences.
        public static List<string> Differences(SwLib.TrackSnap a, SwLib.TrackSnap b, int max)
        {
            string err; SwLib.TrackDiff d = Diff(a, b, out err);
            if (d == null) return new List<string>(new string[] { "the snapshots could not be compared (" + err + ")" });
            return d.Empty ? null : d.Lines(max);
        }

        // ------------------------------------------------------------ the text block
        public static string Result(IModelDoc2 doc, Snap before, SwLib.TrackSnap deepBefore, List<string> changedFeatures)
        {
            return Result(doc, before, null, deepBefore, changedFeatures, null);
        }

        // after: the measured state when the caller has it (else taken here); changedFeatures: the features the call edited by name (a
        // dimension's owner, Ft.Edit's target), which the image zooms to; cp: the checkpoint the call took (K1). When the call changed
        // nothing (D5a's snapshots equal, geometry, equations and configuration as before) the checkpoint is taken back, so calls that
        // only read do not push real checkpoints out of the last 20.
        public static string Result(IModelDoc2 doc, Snap before, Snap after, SwLib.TrackSnap deepBefore, List<string> changedFeatures, CheckpointTaken cp)
        {
            last = null;
            string cpLine = cp != null && cp.Refusal == null ? cp.Line : null;
            string cpHead = cpLine != null ? cpLine + "\n" : "";
            if (doc == null) return cpHead + Measure.Delta(before, null);
            Stopwatch clock = Stopwatch.StartNew();
            if (after == null) after = Measure.Take(doc);
            if (before == null || after == null || before.Title != after.Title) return cpHead + Measure.Delta(before, after);
            List<string> o = new List<string>();

            // rebuild errors, new ones first
            List<string> fresh = new List<string>(), old = new List<string>(); HashSet<string> bp = new HashSet<string>(before.Problems);
            foreach (string p in after.Problems) { if (bp.Contains(p)) old.Add(p); else fresh.Add(p); }
            if (fresh.Count > 0) o.Add("NEW REBUILD PROBLEMS: " + Few(fresh, MaxProblems));
            if (old.Count > 0) o.Add("Rebuild problems (already present before): " + Few(old, MaxProblems));
            if (fresh.Count == 0 && old.Count == 0) o.Add("Rebuild problems: none.");
            int cpAt = o.Count; // the checkpoint line goes here once it is known whether the call changed anything

            // D5a: what changed, by name
            SwLib.TrackDiff diff = null; string trackErr = null;
            if (deepBefore != null)
            {
                SwLib.TrackSnap now = Deep(doc, out trackErr);
                if (now != null) diff = Diff(deepBefore, now, out trackErr);
            }
            List<string> changedNames = new List<string>(), sketchLines = new List<string>();
            if (diff != null)
            {
                if (diff.Empty) o.Add("Changed: nothing (features, dimensions, equations and sketches as before).");
                else
                {
                    List<string> lines = diff.Lines(MaxChanged) ?? new List<string>();
                    int shown = 0;
                    foreach (string l in lines)
                    {
                        if (shown == MaxChanged) { o.Add("Changed: ... " + (lines.Count - shown) + " more (sw_changes lists them all)."); break; }
                        o.Add(l.StartsWith("Changed:", StringComparison.Ordinal) ? l : "Changed: " + l); shown++;
                    }
                }
                try { changedNames = diff.FeatureNamesChanged() ?? new List<string>(); } catch { }
                try { sketchLines = diff.SketchLines() ?? new List<string>(); } catch { }
            }
            else if (deepBefore != null) o.Add("Changed: not read (" + (trackErr ?? "no snapshot") + ").");

            bool geometry;
            o.Add(Measure.Change(before, after, true, out geometry));
            bool unchanged = diff != null && diff.Empty && !geometry && EquationsSame(before, after) && before.Config == after.Config;
            if (cpLine != null)
            {
                if (unchanged && cp.File != null) { Session.DropCheckpoint(cp); o.Insert(cpAt, "No checkpoint kept: nothing changed."); }
                else o.Insert(cpAt, cpLine);
            }
            o.Add(Measure.NowLine(after));
            string loose = Measure.NewLooseSketches(before, after); if (loose != null) o.Add(loose);
            if (after.Dirty && !before.Dirty) o.Add("The document now has unsaved changes.");

            State s = new State(); s.Title = after.Title;
            if (changedFeatures != null) foreach (string f in changedFeatures) if (!string.IsNullOrEmpty(f) && !s.Edited.Contains(f)) s.Edited.Add(f);
            s.Changed = changedNames;
            if (s.Edited.Count == 1 && IsSketch(doc, s.Edited[0])) s.Sketch = s.Edited[0];
            else if (s.Edited.Count == 0 && sketchLines.Count == 1) { string sk = Quoted(sketchLines[0]); if (sk != null && IsSketch(doc, sk)) s.Sketch = sk; }
            if (!geometry && changedNames.Count == 0 && sketchLines.Count == 0)
                s.Reason = after.Type != 1 ? "only parts get an image" : diff != null && diff.Empty && EquationsSame(before, after) ? "nothing in the model changed" : "only equations or values that move nothing changed";
            else if (after.Type != 1) s.Reason = "only parts get an image";
            last = s;
            Program.Log("light result " + clock.ElapsedMilliseconds + " ms");
            return string.Join("\n", o.ToArray());
        }

        static bool EquationsSame(Snap b, Snap a) { return Measure.EquationChange(b.Equations, a.Equations) == null; }

        static string Few(List<string> l, int max)
        {
            if (l.Count <= max) return string.Join("; ", l.ToArray());
            return string.Join("; ", l.GetRange(0, max).ToArray()) + "; and " + (l.Count - max) + " more";
        }

        // 'Hole profile' from "sketch 'Hole profile' edited: ...".
        static string Quoted(string line)
        {
            int i = line.IndexOf('\''); if (i < 0) return null; int j = line.IndexOf('\'', i + 1); if (j <= i + 1) return null;
            return line.Substring(i + 1, j - i - 1);
        }

        static IFeature FeatureNamed(IModelDoc2 doc, string name)
        {
            IFeature hit = null;
            Measure.Walk(doc, delegate(IFeature f, int depth) { if (hit == null && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) hit = f; });
            return hit;
        }

        static bool IsSketch(IModelDoc2 doc, string name)
        {
            IFeature f = FeatureNamed(doc, name); if (f == null) return false;
            string t = ""; try { t = f.GetTypeName2(); } catch { }
            return t == "ProfileFeature";
        }

        // ------------------------------------------------------------ the image
        // render: "changed" (default, also true) gives one image of the changed area; false gives none (DESIGN M8).
        // render "changed": the picture zooms to the changed area rather than the whole part (sw_exec).
        // "EditRebuild3 returned false." is worth a line only when the rebuild left a problem that was not there before: a part that
        // already carries a warning returns false on every rebuild (reported from the Presence Pro corner mount, 2026-12-14).
        public static string RebuildNote(bool ok, Snap before, Snap after)
        {
            if (ok || after == null) return "";
            if (before != null) { bool fresh = false; foreach (string p in after.Problems) if (!before.Problems.Contains(p)) { fresh = true; break; } if (!fresh) return ""; }
            return "EditRebuild3 returned false.\n";
        }

        public static bool ChangedOnly(Dictionary<string, object> a)
        {
            object o; if (a == null || !a.TryGetValue("render", out o) || !(o is string)) return false;
            return ((string)o).Trim().ToLowerInvariant() == "changed";
        }

        public static bool Wanted(Dictionary<string, object> a)
        {
            object o; if (a == null || !a.TryGetValue("render", out o) || o == null) return true;
            if (o is bool) return (bool)o;
            string s = Convert.ToString(o, CultureInfo.InvariantCulture).Trim().ToLowerInvariant();
            return !(s == "false" || s == "none" || s == "no" || s == "0");
        }

        // Adds the image (and one line saying what it shows) to r, from what Result found for doc in this call.
        public static void Picture(ToolResult r, IModelDoc2 doc, Dictionary<string, object> a) { Picture(r, doc, a, false); }

        // whole: frame every visible solid body, and what the call changed where it reaches outside them (sw_exec: the first changed
        // feature of a build script is often its first sketch, and a picture zoomed to it showed almost nothing). render "changed" keeps
        // the zoom to the changed area. An edited sketch is still looked at normal to its plane.
        public static void Picture(ToolResult r, IModelDoc2 doc, Dictionary<string, object> a, bool whole)
        {
            State s = last; last = null;
            if (!Wanted(a) || s == null || doc == null) return;
            string title = ""; try { title = doc.GetTitle(); } catch { }
            if (title != s.Title) return;
            if (s.Reason != null) { r.Text("No image: " + s.Reason + "."); return; }
            if (whole && ChangedOnly(a)) whole = false;
            List<string> targets = new List<string>();
            if (s.Edited.Count > 0) targets.AddRange(s.Edited);
            else if (s.Changed.Count > 0) targets.Add(s.Changed[0]);
            string note; byte[] png = null;
            try { png = Shoot(doc, targets, s.Sketch, whole, out note); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; note = "the image failed: " + Sw.Describe(e); }
            if (png == null) { r.Text("No image: " + note); return; }
            r.Text(note); r.Image(png, "image/png");
        }

        static double[] Union(double[] u, double[] b)
        {
            if (b == null || b.Length < 6) return u;
            if (u == null) { u = new double[6]; Array.Copy(b, u, 6); return u; }
            for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], Math.Min(b[i], b[i + 3])); u[i + 3] = Math.Max(u[i + 3], Math.Max(b[i], b[i + 3])); }
            return u;
        }

        // The box (metres) of a feature's faces; for a sketch, of the faces of the features made from it.
        static double[] FeatureBox(IFeature f)
        {
            List<IFeature> fs = new List<IFeature>(); string t = ""; try { t = f.GetTypeName2(); } catch { }
            if (t == "ProfileFeature" || t == "3DProfileFeature")
            {
                object[] ch = null; try { ch = f.GetChildren() as object[]; } catch { }
                if (ch != null) foreach (object o in ch) { IFeature c = o as IFeature; if (c != null) fs.Add(c); }
                // P33: GetChildren is null for an unused sketch: zoom to the sketch itself (Tools.SketchExtent gives mm)
                if (fs.Count == 0)
                {
                    double[] e = Tools.SketchExtent(f); if (e == null) return null;
                    double[] m = new double[6]; for (int i = 0; i < 6; i++) m[i] = e[i] / 1000.0; return m;
                }
            }
            else fs.Add(f);
            double[] u = null;
            foreach (IFeature x in fs)
            {
                object[] faces = null; try { faces = x.GetFaces() as object[]; } catch { }
                if (faces == null) continue;
                foreach (object o in faces) { double[] b = null; try { b = ((IFace2)o).GetBox() as double[]; } catch { } u = Union(u, b); }
            }
            return u;
        }

        // The zoom box: 30 % larger than the changed faces' box, and never smaller across than 30 % of the part, so the change is shown
        // with the part around it.
        static double[] Grow(double[] b, double[] part)
        {
            double size = 0; if (part != null) size = Math.Max(part[3] - part[0], Math.Max(part[4] - part[1], part[5] - part[2]));
            double[] r = new double[6];
            for (int i = 0; i < 3; i++)
            {
                double c = (b[i] + b[i + 3]) / 2, h = Math.Abs(b[i + 3] - b[i]) / 2 * 1.3;
                h = Math.Max(h, Math.Max(0.15 * size, 0.001));
                r[i] = c - h; r[i + 3] = c + h;
            }
            return r;
        }

        // The view normal to a planar sketch: the rotation of its model-to-sketch transform as the view orientation (P38: the same matrix
        // as SOLIDWORKS' Normal To, 1 0 0 / 0 0 1 / 0 -1 0 for a sketch on a +Y face).
        static bool NormalTo(IModelDoc2 doc, IModelView mv, IFeature sketch)
        {
            if (mv == null || sketch == null) return false;
            ISketch sk = sketch.GetSpecificFeature2() as ISketch; if (sk == null) return false;
            try { if (sk.Is3D()) return false; } catch { }
            MathTransform t = sk.ModelToSketchTransform; if (t == null) return false;
            double[] d = t.ArrayData as double[]; if (d == null || d.Length < 13) return false;
            double[] r = new double[16]; for (int i = 0; i < 9; i++) r[i] = d[i]; r[12] = 1;
            IMathUtility mu = Sw.App.GetMathUtility() as IMathUtility; if (mu == null) return false;
            MathTransform rot = mu.CreateTransform(r) as MathTransform; if (rot == null) return false;
            mv.Orientation3 = rot;
            return true;
        }

        // Renders like sw_render does (white background, no shadows, no view animation; reference geometry hidden only when the document
        // already has unsaved changes, so a clean document stays clean), then puts the user's view and the options back.
        static byte[] Shoot(IModelDoc2 doc, List<string> targets, string sketchName, bool whole, out string note)
        {
            ISldWorks app = Sw.App; Stopwatch clock = Stopwatch.StartNew();
            double[] box = null; List<string> used = new List<string>(); IFeature sketch = null;
            foreach (string n in targets)
            {
                IFeature f = FeatureNamed(doc, n); if (f == null) continue;
                double[] fb = FeatureBox(f); if (fb != null) { box = Union(box, fb); used.Add(f.Name); }
            }
            if (sketchName != null) sketch = FeatureNamed(doc, sketchName);
            double[] part = null;
            try { object[] solids = ((IPartDoc)doc).GetBodies2(0, true) as object[]; double[] mm = Measure.BodyBox(solids); if (mm != null) { part = new double[6]; for (int i = 0; i < 6; i++) part[i] = mm[i] / 1000.0; } } catch { }
            if (part == null && !(whole && box != null)) { note = "the part has no solid body to show."; return null; }
            // whole: the part's box and the changed features' box together, 30 % larger; else the changed area (at least 30 % of the part)
            double[] all = whole ? Union(Union(null, part), box) : null;
            double[] zoom = whole ? Grow(all, all) : Grow(box ?? part, part);

            bool dirtyBefore = doc.GetSaveFlag();
            IModelView mv = doc.ActiveView as IModelView; object orient = null, trans = null; double scale = 0;
            try { if (mv != null) { scale = mv.Scale2; trans = mv.Translation3; orient = mv.Orientation3; } } catch { }
            int oldAppearance = -1, oldColor = -1; bool oldHide = false, hideSet = false, shadowSet = false, normal = false; double oldAnim = -1;
            string tmp = Path.Combine(Path.GetTempPath(), "sw-mcp-light-" + Guid.NewGuid().ToString("N") + ".bmp");
            Bitmap cell = null; string empty = "";
            try
            {
                try { oldAppearance = app.GetUserPreferenceIntegerValue(305); oldColor = app.GetUserPreferenceIntegerValue(99); Prefs.Remember("i", 305, oldAppearance.ToString(CultureInfo.InvariantCulture)); Prefs.Remember("i", 99, oldColor.ToString(CultureInfo.InvariantCulture)); app.SetUserPreferenceIntegerValue(305, 0); app.SetUserPreferenceIntegerValue(99, 0xFFFFFF); } catch { }
                // toggle 198 hides sketches too (Render.cs, D7): not for the picture of a sketch no feature uses yet (P33: a new rough sketch)
                bool bareSketch = false; if (sketch != null) { try { object[] ch = sketch.GetChildren() as object[]; bareSketch = ch == null || ch.Length == 0; } catch { } }
                if (dirtyBefore && !bareSketch) { try { oldHide = doc.GetUserPreferenceToggle(198); if (!oldHide) { doc.SetUserPreferenceToggle(198, true); hideSet = true; } } catch { } }
                try { if (app.GetUserPreferenceToggle(131)) { Prefs.Remember("t", 131, "1"); app.SetUserPreferenceToggle(131, false); shadowSet = true; } } catch { }
                try { double v = app.GetUserPreferenceDoubleValue(38); if (v != 0) { Prefs.Remember("d", 38, v.ToString("R", CultureInfo.InvariantCulture)); app.SetUserPreferenceDoubleValue(38, 0); oldAnim = v; } } catch { }
                if (sketch != null) { try { normal = NormalTo(doc, mv, sketch); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; normal = false; } }
                if (!normal) doc.ShowNamedView2("", 7); // iso
                doc.ViewZoomTo2(zoom[0], zoom[1], zoom[2], zoom[3], zoom[4], zoom[5]);
                // SaveBMP keeps the vertical field of view and spans the whole window width: render wide and cut out the middle.
                double aspect = 3.0, cx = 0.5;
                try { int[] vb = mv.GetVisibleBox() as int[]; if (vb != null && vb.Length == 4 && vb[3] > vb[1]) { aspect = (vb[2] + 1.0) / (vb[3] - vb[1]); cx = (vb[0] + vb[2]) / 2.0 / (vb[2] + 1.0); } } catch { }
                int imgH = (int)(ImageH * 1.3), imgW = Math.Min(7200, (int)(imgH * aspect));
                if (File.Exists(tmp)) File.Delete(tmp);
                if (!doc.SaveBMP(tmp, imgW, imgH) || !File.Exists(tmp)) { note = "SaveBMP failed."; return null; }
                using (Bitmap raw = new Bitmap(tmp))
                {
                    float cw = (float)(raw.Height * ((double)ImageW / ImageH));
                    RectangleF crop = new RectangleF((float)(cx * raw.Width - cw / 2), 0, cw, raw.Height);
                    cell = new Bitmap(ImageW, ImageH, PixelFormat.Format24bppRgb);
                    using (Graphics g = Graphics.FromImage(cell))
                    {
                        g.Clear(raw.GetPixel(0, 0)); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        float k = ImageW / crop.Width; g.DrawImage(raw, new RectangleF(-crop.X * k, -crop.Y * k, raw.Width * k, raw.Height * k));
                    }
                }
                if (Shots.Ink(cell) < 0.05) empty = " EMPTY PICTURE: nothing of the model is visible in it.";
            }
            finally
            {
                try { if (hideSet) doc.SetUserPreferenceToggle(198, oldHide); } catch { }
                if (shadowSet) Prefs.PutBack(app, "t", 131, "1");
                if (oldAnim >= 0) Prefs.PutBack(app, "d", 38, oldAnim.ToString("R", CultureInfo.InvariantCulture));
                if (oldAppearance >= 0) { Prefs.PutBack(app, "i", 305, oldAppearance.ToString(CultureInfo.InvariantCulture)); Prefs.PutBack(app, "i", 99, oldColor.ToString(CultureInfo.InvariantCulture)); }
                try { if (mv != null) { if (orient != null) mv.Orientation3 = (MathTransform)orient; if (scale > 0) mv.Scale2 = scale; if (trans != null) mv.Translation3 = (MathVector)trans; doc.GraphicsRedraw2(); } } catch { }
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            byte[] png; try { png = Shots.Png(cell); } finally { cell.Dispose(); }
            string framed = whole ? "the whole part (every visible solid body, and what changed where it lies outside them; render \"changed\" zooms to the change)"
                : used.Count > 0 ? "'" + string.Join("', '", used.ToArray()) + "'" : "the whole part";
            note = "Image: " + (normal ? "normal to sketch '" + sketch.Name + "'" : "iso view") + ", zoomed to " + framed +
                " with a 30 % margin, " + ImageW + " x " + ImageH + "; the user's view is put back." + empty +
                (!dirtyBefore && doc.GetSaveFlag() ? " Rendering marked the document as changed (view settings only)." : "");
            Program.Log("light image " + clock.ElapsedMilliseconds + " ms");
            return png;
        }

        // ------------------------------------------------------------ rebuild errors without What's Wrong
        // "Show errors every rebuild" (swShowErrorsEveryRebuild, 77 on 2027 SP0) may open What's Wrong after a failing rebuild, which
        // would block the call. P38: with it on and this guard in force, a failing sw_set_dimensions rebuild opened no dialog (no run
        // without the guard). Exec, sw_set_dimensions and sw_parameters call it, so a script always reads the option as off; the user's
        // value is in pref-restore.txt while a call runs. The id is read from the installed enum by name, so a version without the
        // option simply skips this.
        static int showErrorsId = -2;
        public static int ShowErrorsToggle
        {
            get
            {
                if (showErrorsId == -2) { showErrorsId = -1; try { showErrorsId = (int)Enum.Parse(typeof(swUserPreferenceToggle_e), "swShowErrorsEveryRebuild"); } catch { } }
                return showErrorsId;
            }
        }
        // Turns the option off when it is on and returns its id (to give back to ErrorsBack), else -1. Recorded in pref-restore.txt first.
        public static int ErrorsOff(ISldWorks app)
        {
            int id = ShowErrorsToggle; if (id < 0 || app == null) return -1;
            try { if (app.GetUserPreferenceToggle(id)) { Prefs.Remember("t", id, "1"); app.SetUserPreferenceToggle(id, false); return id; } } catch { }
            return -1;
        }
        public static void ErrorsBack(ISldWorks app, int id) { if (id >= 0 && app != null) Prefs.PutBack(app, "t", id, "1"); }
    }
}
