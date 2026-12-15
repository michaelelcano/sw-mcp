// D5a (docs/DESIGN.md): the deep snapshot of a part and the diff of two snapshots, written once in lib/ for sw-mcp.exe (the CHANGED IN
// SOLIDWORKS head and sw_changes of D5b, K2's Changed: lines, K1's checkpoints) and for scripts (Track.Deep(doc), Track.Diff(a, b).Lines(0)).
// It only reads: it never selects, opens, edits or rebuilds anything, and it does not use Ctx (the document is passed in), so the server
// calls it out of process with no script context. Scripts are compiled without System.Web.Extensions, so the JSON is written and read
// here by hand.
// Identity: a feature is its IFeature.GetID() (a rename is an id whose name changed, PROBES P32), a sketch entity its SkRead id (L1.2,
// P0.3), a relation its content. Sketch points compare to 1e-6 mm. Track.Stamp is a cheap gate only: the API help says update stamps
// miss some cross-feature effects, so a stamp that did not move proves nothing; the deep snapshot is the source of truth. C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // One feature of the tree (sub-features included, system folders left out).
    public sealed class TrackFeature
    {
        public int Id, Order, Depth, Error, Visible = -1;  // Depth: nesting under other features (a sketch an extrude absorbed is 1)
        public string Name = "", Type = "", Line, Stamp;   // Line: D2's line (Ft.Describe) for a feature that is not a sketch; Stamp: IFeature.GetUpdateStamp when readable
        public bool Suppressed, Warning;
    }

    // One dimension, under the feature or sketch it belongs to (its full name's second part).
    public sealed class TrackDim
    {
        public int OwnerId; public string Owner = "", Name = "", Unit = "", Link;
        public double Value; public bool Driven;
        public string Short { get { return Name + "@" + Owner; } }
        public string Text { get { return Short + " = " + Ctx.N(Value) + (Unit == "" ? "" : " " + Unit) + (Link != null ? " = " + Link : Driven ? " (driven)" : ""); } }
    }

    // One parameter (a global variable): its expression as written, comment dropped, and its value in document units.
    public sealed class TrackParam { public string Name = "", Expression = ""; public double Value; }

    // A sketch's fingerprint (P32): plane, users, every entity and point by id (points to 1e-6 mm), relations by content, dimensions,
    // status and contours.
    public sealed class SketchPrint
    {
        public int Id;
        public string Name = "", Plane = "", UsedBy = "", Status = "";
        public int Segments, OpenContours, ClosedContours;
        public bool Hidden, Rough, OpenForEditing, Is3D;
        public Dictionary<string, string> Entities = new Dictionary<string, string>();  // L1.2 -> "line P1.3 -> P1.4"
        public Dictionary<string, string> Points = new Dictionary<string, string>();    // P1.3 -> "12.5, 4" (sketch mm, 6 decimals)
        public List<string> Relations = new List<string>();                             // "coincident P1.3 origin", sorted
        public List<string> Dims = new List<string>();                                  // "leg_a = 60", the dimension's own name, sorted

        // The content only: name, visibility, the rough mark, the users and whether it is open are left out, so a kept rough sketch that
        // was renamed and hidden keeps its key (t18).
        public string Key()
        {
            StringBuilder b = new StringBuilder();
            b.Append(Is3D ? "3d|" : "2d|").Append(Plane).Append('|').Append(Status).Append('|');
            foreach (string k in Entities.Keys.OrderBy(x => x, StringComparer.Ordinal)) b.Append(k).Append('=').Append(Entities[k]).Append(';');
            b.Append('|');
            foreach (string k in Points.Keys.OrderBy(x => x, StringComparer.Ordinal)) b.Append(k).Append('=').Append(Points[k]).Append(';');
            b.Append('|'); foreach (string r in Relations) b.Append(r).Append(';');
            b.Append('|'); foreach (string d in Dims) b.Append(d).Append(';');
            return Track.Hash(b.ToString());
        }

        // "1 closed contour, 1 open chain"; "" when there is neither.
        public string ContourText()
        {
            List<string> p = new List<string>();
            if (ClosedContours > 0) p.Add(ClosedContours + (ClosedContours == 1 ? " closed contour" : " closed contours"));
            if (OpenContours > 0) p.Add(OpenContours + (OpenContours == 1 ? " open chain" : " open chains"));
            return string.Join(", ", p.ToArray());
        }

        // "on Front Plane: UNDER DEFINED, 2 segments, 1 open chain, not used by a feature"
        public string Summary()
        {
            string c = ContourText();
            return (Is3D ? "3D" : "on " + (Plane == "" ? "?" : Plane)) + ": " + Status + ", " + Segments + (Segments == 1 ? " segment" : " segments") + (c != "" ? ", " + c : "") +
                ", " + (UsedBy == "" ? "not used by a feature" : "used by " + UsedBy) + (Hidden ? ", hidden" : "") + (Rough ? ", kept as a rough sketch" : "") + (OpenForEditing ? ", OPEN FOR EDITING" : "");
        }
    }

    public sealed class TrackSnap
    {
        public string Title = "", Path = "", Key = "", Config = "", Stamp = "";
        public DateTime TakenUtc;
        public int SwPid, ServerPid, DocStamp, Type;
        public bool Dirty, Deep;                // Deep false: title, path and stamps only (a document that is not read in full)
        public int SolidBodies; public double Volume, Area; public double[] Box;  // mm3, mm2, mm (box from body extreme points)
        public long Ms;                         // how long Deep took
        public List<string> Equations = new List<string>();
        public List<TrackFeature> Features = new List<TrackFeature>();
        public List<TrackDim> Dims = new List<TrackDim>();
        public List<TrackParam> Params = new List<TrackParam>();
        public List<SketchPrint> Sketches = new List<SketchPrint>();

        public SketchPrint Sketch(string name) { return Sketches.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }
        public TrackFeature Feature(string name) { return Features.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }

        // ------------------------------------------------------------ JSON, by hand
        public string ToJson()
        {
            StringBuilder b = new StringBuilder();
            b.Append("{\"v\":1");
            TJson.P(b, "title", Title); TJson.P(b, "path", Path); TJson.P(b, "key", Key); TJson.P(b, "config", Config); TJson.P(b, "stamp", Stamp);
            TJson.P(b, "taken", TakenUtc.ToString("o", CultureInfo.InvariantCulture));
            TJson.P(b, "swPid", SwPid); TJson.P(b, "serverPid", ServerPid); TJson.P(b, "docStamp", DocStamp); TJson.P(b, "type", Type);
            TJson.P(b, "dirty", Dirty); TJson.P(b, "deep", Deep); TJson.P(b, "ms", Ms);
            TJson.P(b, "solids", SolidBodies); TJson.P(b, "volume", Volume); TJson.P(b, "area", Area);
            b.Append(",\"box\":"); if (Box == null) b.Append("null"); else { b.Append('['); for (int i = 0; i < Box.Length; i++) { if (i > 0) b.Append(','); TJson.Num(b, Box[i]); } b.Append(']'); }
            b.Append(",\"equations\":"); TJson.Strings(b, Equations);
            b.Append(",\"features\":[");
            for (int i = 0; i < Features.Count; i++)
            {
                TrackFeature f = Features[i]; if (i > 0) b.Append(',');
                b.Append("{\"id\":").Append(f.Id.ToString(CultureInfo.InvariantCulture));
                TJson.P(b, "name", f.Name); TJson.P(b, "type", f.Type); TJson.P(b, "order", f.Order); TJson.P(b, "depth", f.Depth); TJson.P(b, "sup", f.Suppressed);
                TJson.P(b, "err", f.Error); TJson.P(b, "warn", f.Warning); TJson.P(b, "vis", f.Visible); TJson.P(b, "line", f.Line); TJson.P(b, "fstamp", f.Stamp);
                b.Append('}');
            }
            b.Append("],\"dims\":[");
            for (int i = 0; i < Dims.Count; i++)
            {
                TrackDim d = Dims[i]; if (i > 0) b.Append(',');
                b.Append("{\"ownerId\":").Append(d.OwnerId.ToString(CultureInfo.InvariantCulture));
                TJson.P(b, "owner", d.Owner); TJson.P(b, "name", d.Name); TJson.P(b, "unit", d.Unit); TJson.P(b, "link", d.Link); TJson.P(b, "value", d.Value); TJson.P(b, "driven", d.Driven);
                b.Append('}');
            }
            b.Append("],\"params\":[");
            for (int i = 0; i < Params.Count; i++)
            {
                TrackParam p = Params[i]; if (i > 0) b.Append(',');
                b.Append("{\"name\":"); TJson.Str(b, p.Name); TJson.P(b, "expr", p.Expression); TJson.P(b, "value", p.Value); b.Append('}');
            }
            b.Append("],\"sketches\":[");
            for (int i = 0; i < Sketches.Count; i++)
            {
                SketchPrint s = Sketches[i]; if (i > 0) b.Append(',');
                b.Append("{\"id\":").Append(s.Id.ToString(CultureInfo.InvariantCulture));
                TJson.P(b, "name", s.Name); TJson.P(b, "plane", s.Plane); TJson.P(b, "usedBy", s.UsedBy); TJson.P(b, "status", s.Status);
                TJson.P(b, "segs", s.Segments); TJson.P(b, "open", s.OpenContours); TJson.P(b, "closed", s.ClosedContours);
                TJson.P(b, "hidden", s.Hidden); TJson.P(b, "rough", s.Rough); TJson.P(b, "editing", s.OpenForEditing); TJson.P(b, "is3d", s.Is3D);
                b.Append(",\"ents\":"); TJson.Map(b, s.Entities);
                b.Append(",\"pts\":"); TJson.Map(b, s.Points);
                b.Append(",\"rels\":"); TJson.Strings(b, s.Relations);
                b.Append(",\"dims\":"); TJson.Strings(b, s.Dims);
                b.Append('}');
            }
            b.Append("]}");
            return b.ToString();
        }

        // Null when the text is not a snapshot of this version.
        public static TrackSnap FromJson(string json)
        {
            Dictionary<string, object> o = TJson.Parse(json) as Dictionary<string, object>;
            if (o == null || TJson.I(o, "v") != 1) return null;
            TrackSnap s = new TrackSnap();
            s.Title = TJson.S(o, "title") ?? ""; s.Path = TJson.S(o, "path") ?? ""; s.Key = TJson.S(o, "key") ?? ""; s.Config = TJson.S(o, "config") ?? ""; s.Stamp = TJson.S(o, "stamp") ?? "";
            DateTime t; if (DateTime.TryParse(TJson.S(o, "taken") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) s.TakenUtc = t.ToUniversalTime();
            s.SwPid = TJson.I(o, "swPid"); s.ServerPid = TJson.I(o, "serverPid"); s.DocStamp = TJson.I(o, "docStamp"); s.Type = TJson.I(o, "type");
            s.Dirty = TJson.B(o, "dirty"); s.Deep = TJson.B(o, "deep"); s.Ms = (long)TJson.D(o, "ms");
            s.SolidBodies = TJson.I(o, "solids"); s.Volume = TJson.D(o, "volume"); s.Area = TJson.D(o, "area");
            List<object> box = TJson.L(o, "box"); if (box != null && box.Count == 6) { s.Box = new double[6]; for (int i = 0; i < 6; i++) s.Box[i] = TJson.ToD(box[i]); }
            s.Equations = TJson.Strs(o, "equations");
            foreach (object x in TJson.L(o, "features") ?? new List<object>())
            {
                Dictionary<string, object> m = x as Dictionary<string, object>; if (m == null) continue;
                TrackFeature f = new TrackFeature(); f.Id = TJson.I(m, "id"); f.Name = TJson.S(m, "name") ?? ""; f.Type = TJson.S(m, "type") ?? "";
                f.Order = TJson.I(m, "order"); f.Depth = TJson.I(m, "depth"); f.Suppressed = TJson.B(m, "sup"); f.Error = TJson.I(m, "err"); f.Warning = TJson.B(m, "warn");
                f.Visible = m.ContainsKey("vis") ? TJson.I(m, "vis") : -1; f.Line = TJson.S(m, "line"); f.Stamp = TJson.S(m, "fstamp");
                s.Features.Add(f);
            }
            foreach (object x in TJson.L(o, "dims") ?? new List<object>())
            {
                Dictionary<string, object> m = x as Dictionary<string, object>; if (m == null) continue;
                TrackDim d = new TrackDim(); d.OwnerId = TJson.I(m, "ownerId"); d.Owner = TJson.S(m, "owner") ?? ""; d.Name = TJson.S(m, "name") ?? ""; d.Unit = TJson.S(m, "unit") ?? "";
                d.Link = TJson.S(m, "link"); d.Value = TJson.D(m, "value"); d.Driven = TJson.B(m, "driven");
                s.Dims.Add(d);
            }
            foreach (object x in TJson.L(o, "params") ?? new List<object>())
            {
                Dictionary<string, object> m = x as Dictionary<string, object>; if (m == null) continue;
                TrackParam p = new TrackParam(); p.Name = TJson.S(m, "name") ?? ""; p.Expression = TJson.S(m, "expr") ?? ""; p.Value = TJson.D(m, "value");
                s.Params.Add(p);
            }
            foreach (object x in TJson.L(o, "sketches") ?? new List<object>())
            {
                Dictionary<string, object> m = x as Dictionary<string, object>; if (m == null) continue;
                SketchPrint k = new SketchPrint(); k.Id = TJson.I(m, "id"); k.Name = TJson.S(m, "name") ?? ""; k.Plane = TJson.S(m, "plane") ?? ""; k.UsedBy = TJson.S(m, "usedBy") ?? "";
                k.Status = TJson.S(m, "status") ?? ""; k.Segments = TJson.I(m, "segs"); k.OpenContours = TJson.I(m, "open"); k.ClosedContours = TJson.I(m, "closed");
                k.Hidden = TJson.B(m, "hidden"); k.Rough = TJson.B(m, "rough"); k.OpenForEditing = TJson.B(m, "editing"); k.Is3D = TJson.B(m, "is3d");
                Dictionary<string, object> ents = m.ContainsKey("ents") ? m["ents"] as Dictionary<string, object> : null;
                if (ents != null) foreach (KeyValuePair<string, object> kv in ents) k.Entities[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                Dictionary<string, object> pts = m.ContainsKey("pts") ? m["pts"] as Dictionary<string, object> : null;
                if (pts != null) foreach (KeyValuePair<string, object> kv in pts) k.Points[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                k.Relations = TJson.Strs(m, "rels"); k.Dims = TJson.Strs(m, "dims");
                s.Sketches.Add(k);
            }
            return s;
        }
    }

    // What changed between two snapshots, as lines in the house style ("leg_a@L profile 60 -> 70 mm", "added Fillet1 [Fillet]",
    // "sketch 'L profile' edited: deleted horizontal L1.3; is now UNDER DEFINED (was FULLY DEFINED)").
    public sealed class TrackDiff
    {
        internal List<string> Dim = new List<string>(), Added = new List<string>(), Sketch = new List<string>(), Renamed = new List<string>(), Deleted = new List<string>(),
            Moved = new List<string>(), Supp = new List<string>(), Redef = new List<string>(), Errors = new List<string>(), Other = new List<string>();
        internal List<string> Names = new List<string>();

        List<string> All()
        {
            List<string> r = new List<string>();
            r.AddRange(Dim); r.AddRange(Added); r.AddRange(Sketch); r.AddRange(Renamed); r.AddRange(Deleted); r.AddRange(Moved);
            r.AddRange(Supp); r.AddRange(Redef); r.AddRange(Errors); r.AddRange(Other);
            return r;
        }
        public bool Empty { get { return All().Count == 0; } }
        public int Count { get { return All().Count; } }
        // Every line when max <= 0; else at most max lines, the last of them "... N more (sw_changes lists them all)" when some were cut.
        public List<string> Lines(int max)
        {
            List<string> a = All();
            if (max <= 0 || a.Count <= max) return a;
            List<string> r = a.GetRange(0, Math.Max(0, max - 1));
            r.Add("... " + (a.Count - r.Count) + " more (sw_changes lists them all)");
            return r;
        }
        public List<string> DimensionLines() { return new List<string>(Dim); }
        // Features and sketches added, renamed (new name), redefined, suppressed or unsuppressed, with a new rebuild error, with changed
        // dimensions, and sketches edited: in tree order, for K2's zoom.
        public List<string> FeatureNamesChanged() { return new List<string>(Names); }
        public List<string> SketchLines() { return new List<string>(Sketch); }
    }

    public static class Track
    {
        public static TrackSnap Last;   // the last snapshot Deep took in this process (sw-mcp.exe reuses it at the end of a call)
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal sealed class Entry { public IFeature F; public int Id, Depth, Visible = -1; public string Name = "?", Type = ""; }

        // ------------------------------------------------------------ reading
        // The cheap stamp: document update stamp, configuration, the file's write time, every feature's id, name and type (and a sketch's
        // visibility: a hide does not move the document stamp), and the equations. Used only to skip a deep read when nothing moved.
        public static string Stamp(IModelDoc2 doc)
        {
            int ds = 0; try { ds = doc.GetUpdateStamp(); } catch { }
            return StampOf(ds, ConfigName(doc), FileTicks(doc), Walk(doc), Equations(doc));
        }

        static string StampOf(int docStamp, string config, long ticks, List<Entry> tree, List<string> eqs)
        {
            StringBuilder b = new StringBuilder();
            b.Append(config).Append('|').Append(ticks.ToString(Inv)).Append('|');
            foreach (Entry e in tree) b.Append(e.Id.ToString(Inv)).Append(':').Append(e.Name).Append(':').Append(e.Type).Append(':').Append(e.Visible.ToString(Inv)).Append(';');
            b.Append('|'); foreach (string q in eqs) b.Append(q).Append('\n');
            return docStamp.ToString(Inv) + "|" + tree.Count.ToString(Inv) + "|" + Hash(b.ToString());
        }

        public static TrackSnap Deep(IModelDoc2 doc)
        {
            if (doc == null) throw new ArgumentNullException("doc");
            Stopwatch clock = Stopwatch.StartNew();
            TrackSnap s = new TrackSnap(); s.Deep = true; s.TakenUtc = DateTime.UtcNow;
            try { s.Title = doc.GetTitle() ?? ""; } catch { }
            try { s.Path = doc.GetPathName() ?? ""; } catch { }
            try { s.Type = doc.GetType(); } catch { }
            try { s.Dirty = doc.GetSaveFlag(); } catch { }
            try { s.DocStamp = doc.GetUpdateStamp(); } catch { }
            try { if (Ctx.App != null) s.SwPid = Ctx.App.GetProcessID(); } catch { }
            try { s.ServerPid = Process.GetCurrentProcess().Id; } catch { }
            s.Config = ConfigName(doc);
            List<Entry> tree = Walk(doc);
            Dictionary<string, string> links = Links(doc);
            s.Equations = Equations(doc);
            s.Params = Params(doc);
            HashSet<string> rough = RoughNames(doc); string active = ActiveSketchName(doc);
            int order = 0;
            foreach (Entry e in tree)
            {
                TrackFeature t = new TrackFeature(); t.Id = e.Id; t.Name = e.Name; t.Type = e.Type; t.Order = order++; t.Depth = e.Depth; t.Visible = e.Visible;
                try { t.Suppressed = e.F.IsSuppressed(); } catch { }
                try { bool w; t.Error = e.F.GetErrorCode2(out w); t.Warning = w; } catch { }
                object us = Late(e.F, "GetUpdateStamp", false); if (us != null) t.Stamp = Convert.ToString(us, Inv);
                List<TrackDim> own = OwnDims(e.F, e.Id, e.Name, links); s.Dims.AddRange(own);
                if (IsSketch(e.Type)) s.Sketches.Add(SketchOf(doc, e.F, e.Id, e.Name, rough, active, e.Visible, own));
                else { try { t.Line = Ft.Describe(e.F, links, false); } catch (Exception x) { t.Line = "(not read: " + x.GetType().Name + ")"; } }
                s.Features.Add(t);
            }
            if (s.Type == 1) Bodies(doc, s);
            s.Stamp = StampOf(s.DocStamp, s.Config, FileTicks(doc), tree, s.Equations);
            s.Ms = clock.ElapsedMilliseconds;
            Last = s;
            return s;
        }

        // The fingerprint of one sketch feature, read on its own.
        public static SketchPrint Sketch(IModelDoc2 doc, IFeature sketchFeature)
        {
            int id = 0; try { id = sketchFeature.GetID(); } catch { }
            string name = "?"; try { name = sketchFeature.Name; } catch { }
            return SketchOf(doc, sketchFeature, id, name, RoughNames(doc), ActiveSketchName(doc), -1, OwnDims(sketchFeature, id, name, Links(doc)));
        }

        static List<Entry> Walk(IModelDoc2 doc)
        {
            List<Entry> r = new List<Entry>(); HashSet<int> seen = new HashSet<int>();
            IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000) { AddEntry(f, 0, r, seen); f = f.GetNextFeature() as IFeature; }
            return r;
        }
        // System folders (bodies, equations, lights, annotations) are left out and not entered; a user folder (FtrFolder) is left out
        // but its features are read at the folder's own depth.
        static void AddEntry(IFeature f, int depth, List<Entry> r, HashSet<int> seen)
        {
            int id = 0; try { id = f.GetID(); } catch { }
            if (id != 0 && !seen.Add(id)) return;
            Entry e = new Entry(); e.F = f; e.Id = id; e.Depth = depth;
            try { e.Name = f.Name; } catch { } try { e.Type = f.GetTypeName2() ?? ""; } catch { }
            bool hidden = Hidden(e.Type);
            if (!hidden) { if (IsSketch(e.Type)) e.Visible = VisibleOf(f); r.Add(e); }
            if (hidden && e.Type != "FtrFolder") return;
            IFeature c = null; try { c = f.GetFirstSubFeature() as IFeature; } catch { }
            int guard = 0;
            while (c != null && guard++ < 5000) { AddEntry(c, hidden ? depth : depth + 1, r, seen); try { c = c.GetNextSubFeature() as IFeature; } catch { c = null; } }
        }

        static bool Hidden(string type)
        {
            return type.EndsWith("Folder", StringComparison.Ordinal) || type == "DetailCabinet" || type == "AmbientLight" || type == "DirectionLight" || type == "SpotLight" || type == "PointLight";
        }
        static bool IsSketch(string type) { return type == "ProfileFeature" || type == "3DProfileFeature"; }

        static string ConfigName(IModelDoc2 doc) { try { IConfiguration c = doc.ConfigurationManager.ActiveConfiguration; return c == null ? "" : c.Name ?? ""; } catch { return ""; } }
        static long FileTicks(IModelDoc2 doc)
        {
            try { string p = doc.GetPathName(); return string.IsNullOrEmpty(p) || !System.IO.File.Exists(p) ? 0 : System.IO.File.GetLastWriteTimeUtc(p).Ticks; } catch { return 0; }
        }

        static List<string> Equations(IModelDoc2 doc)
        {
            List<string> r = new List<string>();
            try { IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return r; int n = em.GetCount(); for (int i = 0; i < n; i++) r.Add(em.get_Equation(i) ?? ""); } catch { }
            return r;
        }

        static string StripComment(string rhs)
        {
            bool q = false;
            for (int i = 0; i < rhs.Length; i++) { if (rhs[i] == '"') q = !q; else if (rhs[i] == '\'' && !q) return rhs.Substring(0, i).Trim(); }
            return rhs.Trim();
        }

        // Short dimension name ("depth@Plate", any case) -> its equation's right-hand side, comment dropped.
        static Dictionary<string, string> Links(IModelDoc2 doc)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string q in Equations(doc)) { string l, rhs; if (Par.SplitEquation(q, out l, out rhs) && l.IndexOf('@') > 0) r[l] = StripComment(rhs); }
            return r;
        }

        static List<TrackParam> Params(IModelDoc2 doc)
        {
            List<TrackParam> r = new List<TrackParam>();
            IEquationMgr em = null; try { em = doc.GetEquationMgr() as IEquationMgr; } catch { }
            if (em == null) return r;
            int n = 0; try { n = em.GetCount(); } catch { }
            for (int i = 0; i < n; i++)
            {
                try
                {
                    if (!em.get_GlobalVariable(i)) continue;
                    string l, rhs; if (!Par.SplitEquation(em.get_Equation(i), out l, out rhs) || l.StartsWith("__", StringComparison.Ordinal)) continue;
                    TrackParam p = new TrackParam(); p.Name = l; p.Expression = StripComment(rhs); p.Value = em.get_Value(i); r.Add(p);
                }
                catch { }
            }
            return r;
        }

        // The dimensions whose full name names this feature (an extrude also lists its sketch's dimensions; those stay with the sketch).
        static List<TrackDim> OwnDims(IFeature f, int id, string name, Dictionary<string, string> links)
        {
            List<TrackDim> r = new List<TrackDim>(); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object dd = null; try { dd = f.GetFirstDisplayDimension(); } catch { }
            int guard = 0;
            while (dd != null && guard++ < 5000)
            {
                try
                {
                    IDisplayDimension disp = (IDisplayDimension)dd; IDimension d = disp.GetDimension2(0);
                    string[] parts = d == null ? new string[0] : (d.FullName ?? "").Split('@');
                    if (parts.Length > 1 && string.Equals(parts[1], name, StringComparison.OrdinalIgnoreCase) && seen.Add(parts[0]))
                    {
                        TrackDim t = new TrackDim(); t.OwnerId = id; t.Owner = name; t.Name = parts[0];
                        bool ang; t.Value = SkRead.DimValue(d, disp, out ang);
                        int ty = 0; try { ty = d.GetType(); } catch { }
                        t.Unit = ang ? "deg" : ty == 2 ? "" : "mm";
                        string link; if (links.TryGetValue(t.Short, out link)) t.Link = link;
                        // a dimension linked to an equation also reads DrivenState 1 (PROBES P8): only an unlinked one is a reference dimension
                        int drv = 0; try { drv = d.DrivenState; } catch { } t.Driven = drv == 1 && t.Link == null;
                        r.Add(t);
                    }
                }
                catch { }
                try { dd = f.GetNextDisplayDimension(dd); } catch { dd = null; }
            }
            return r;
        }

        static HashSet<string> RoughNames(IModelDoc2 doc)
        {
            HashSet<string> r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); string[] n = pm == null ? null : pm.GetNames() as string[];
                if (n != null) foreach (string x in n) if (x.StartsWith("swmcp_rough:", StringComparison.OrdinalIgnoreCase)) r.Add(x.Substring(12));
            }
            catch { }
            return r;
        }

        static string ActiveSketchName(IModelDoc2 doc)
        {
            try { object sk = doc.SketchManager.ActiveSketch; IFeature f = sk as IFeature; return f == null ? null : f.Name; } catch { return null; }
        }

        static void Bodies(IModelDoc2 doc, TrackSnap s)
        {
            try
            {
                object[] solids = ((IPartDoc)doc).GetBodies2(0, true) as object[];
                s.SolidBodies = solids == null ? 0 : solids.Length;
                if (s.SolidBodies == 0) return;
                s.Box = BodyBox(solids);
                IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2;
                if (m != null) { m.UseSystemUnits = true; s.Volume = m.Volume * 1e9; s.Area = m.SurfaceArea * 1e6; }
            }
            catch { }
        }

        // The union of every body's six extreme points, mm (exact, unlike GetPartBox; K2).
        static double[] BodyBox(object[] solids)
        {
            double[] u = null;
            foreach (object o in solids)
            {
                IBody2 b = o as IBody2; if (b == null) continue;
                double[] e = new double[6]; bool ok = true;
                for (int i = 0; i < 3 && ok; i++)
                    for (int sg = 0; sg < 2 && ok; sg++)
                    {
                        double[] dir = new double[3]; dir[i] = sg == 0 ? -1 : 1; double x, y, z;
                        try { ok = b.GetExtremePoint(dir[0], dir[1], dir[2], out x, out y, out z); } catch { ok = false; x = y = z = 0; }
                        if (ok) { double[] pt = { x * 1000.0, y * 1000.0, z * 1000.0 }; e[sg == 0 ? i : i + 3] = pt[i]; }
                    }
                if (!ok) continue;
                if (u == null) { u = e; continue; }
                for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], e[i]); u[i + 3] = Math.Max(u[i + 3], e[i + 3]); }
            }
            return u;
        }

        static SketchPrint SketchOf(IModelDoc2 doc, IFeature f, int id, string name, HashSet<string> rough, string active, int visible, List<TrackDim> dims)
        {
            SketchPrint p = new SketchPrint(); p.Id = id; p.Name = name;
            ISketch sk = null; try { sk = f.GetSpecificFeature2() as ISketch; } catch { }
            if (sk == null) { p.Status = "NOT READABLE"; return p; }
            try { p.Is3D = sk.Is3D(); } catch { }
            int st = 1; try { st = sk.GetConstrainedStatus(); } catch { } p.Status = SkRead.StatusName(st);
            object[] segs = null; try { segs = sk.GetSketchSegments() as object[]; } catch { }
            object[] pts = null; try { pts = sk.GetSketchPoints2() as object[]; } catch { }
            HashSet<string> own = new HashSet<string>();
            if (pts != null) foreach (object po in pts)
            {
                ISketchPoint q = po as ISketchPoint; if (q == null) continue;
                try { string pid = SkRead.PtId(q); own.Add(pid); p.Points[pid] = Xy(q, p.Is3D); } catch { }
            }
            if (segs != null) foreach (object so in segs)
            {
                ISketchSegment s = so as ISketchSegment; if (s == null) continue;
                try { string sid = SkRead.SegId(s); own.Add(sid); p.Entities[sid] = SegText(s); } catch { }
            }
            p.Segments = segs == null ? 0 : segs.Length;
            int[] cc = ContourCounts(segs); p.OpenContours = cc[0]; p.ClosedContours = cc[1];

            object[] rels = null; try { rels = sk.RelationManager.GetRelations(0) as object[]; } catch { }
            if (rels != null) foreach (object ro in rels)
            {
                ISketchRelation r = ro as ISketchRelation; if (r == null) continue;
                try
                {
                    object rdd = null; try { rdd = r.GetDisplayDimension(); } catch { }
                    if (rdd != null) continue; // a dimension: it is kept with the dimensions
                    int t = r.GetRelationType(); object[] es = r.GetEntities() as object[]; List<string> ids = new List<string>();
                    if (es != null) foreach (object e in es) ids.Add(Outside(SkRead.EntityId(e, own, name)));
                    if (Unordered(t)) ids.Sort(StringComparer.Ordinal);
                    p.Relations.Add(SkRead.RelName(t) + (ids.Count > 0 ? " " + string.Join(" ", ids.ToArray()) : ""));
                }
                catch { p.Relations.Add("(unreadable relation)"); }
            }
            p.Relations.Sort(StringComparer.Ordinal);
            foreach (TrackDim d in dims) p.Dims.Add(d.Name + " = " + F6(d.Value));
            p.Dims.Sort(StringComparer.Ordinal);

            try
            {
                object[] ps = f.GetParents() as object[];
                if (ps != null) foreach (object x in ps)
                {
                    IFeature pf = x as IFeature; if (pf == null) continue; string pt = pf.GetTypeName2();
                    if (pt == "OriginProfileFeature") continue;
                    p.Plane = pt == "RefPlane" ? pf.Name : "a face of " + pf.Name; break;
                }
            }
            catch { }
            try
            {
                object[] ch = f.GetChildren() as object[]; List<IFeature> users = new List<IFeature>();
                if (ch != null) foreach (object x in ch) { IFeature cf = x as IFeature; if (cf != null) users.Add(cf); }
                p.UsedBy = string.Join(", ", users.OrderBy(x => { try { return x.GetID(); } catch { return int.MaxValue; } }).Select(x => "'" + x.Name + "'").ToArray());
            }
            catch { }
            p.Hidden = (visible >= 0 ? visible : VisibleOf(f)) == HideValue();
            p.Rough = rough.Contains(name);
            p.OpenForEditing = active != null && string.Equals(active, name, StringComparison.OrdinalIgnoreCase);
            return p;
        }

        // Model geometry and other outside entities by kind only: their ids are not stable across a rebuild (PROBES P14).
        static string Outside(string id)
        {
            if (id.StartsWith("model edge (", StringComparison.Ordinal)) return "model edge";
            if (id.StartsWith("model vertex (", StringComparison.Ordinal)) return "model vertex";
            if (id.StartsWith("external point ", StringComparison.Ordinal)) return "external point";
            return id;
        }
        // Relations whose entities have no order: tangent, parallel, perpendicular, coincident, concentric, equal, horizontal and
        // vertical points, collinear, coradial, merged points.
        static bool Unordered(int t) { return t == 6 || t == 7 || t == 8 || t == 9 || t == 10 || t == 14 || t == 25 || t == 26 || t == 27 || t == 28 || t == 42; }

        static string Xy(ISketchPoint q, bool z) { return F6(q.X * 1000) + ", " + F6(q.Y * 1000) + (z ? ", " + F6(q.Z * 1000) : ""); }
        internal static string F6(double v) { double r = Math.Round(v, 6); if (r == 0) r = 0; return r.ToString("0.######", Inv); }

        static string SegText(ISketchSegment s)
        {
            int t = s.GetType(); bool c = false; try { c = s.ConstructionGeometry; } catch { }
            string con = c ? " (construction)" : "";
            if (t == 0) { ISketchLine l = (ISketchLine)s; return (c ? "centerline " : "line ") + SkRead.PtId((ISketchPoint)l.GetStartPoint2()) + " -> " + SkRead.PtId((ISketchPoint)l.GetEndPoint2()); }
            if (t == 1)
            {
                ISketchArc a = (ISketchArc)s; string ctr = SkRead.PtId((ISketchPoint)a.GetCenterPoint2()); double r = a.GetRadius() * 1000;
                if (a.IsCircle() == 1) return "circle centre " + ctr + ", diameter " + F6(2 * r) + con;
                return "arc " + SkRead.PtId((ISketchPoint)a.GetStartPoint2()) + " -> " + SkRead.PtId((ISketchPoint)a.GetEndPoint2()) + ", centre " + ctr + ", radius " + F6(r) + con;
            }
            string kind = t == 2 ? "ellipse" : t == 3 ? "spline" : t == 4 ? "text" : t == 5 ? "parabola" : "segment type " + t;
            string len = ""; try { len = ", length " + F6(s.GetLength() * 1000); } catch { }
            return kind + len + con;
        }

        // {open chains, closed contours} of the sketch's own segments, construction left out, from the end-point graph (ends joined by
        // position to 1e-6 mm). A full circle (or closed ellipse or spline) is one closed contour. The rest are cut into chains at every
        // end shared by more than two segments, by the walk D8 prints (SkRough.Graph), as ISketch.GetSketchContours cuts them (PROBES
        // P34: a T-junction is 3 open contours, not 1), so sw_changes, D9 and sw_inspect sketch detail adopt give the same counts.
        static int[] ContourCounts(object[] segs)
        {
            int open = 0, closed = 0;
            Dictionary<string, RoughPoint> nodes = new Dictionary<string, RoughPoint>(); List<RoughSeg> chain = new List<RoughSeg>();
            if (segs != null) foreach (object so in segs)
            {
                ISketchSegment s = so as ISketchSegment; if (s == null) continue;
                try
                {
                    if (s.ConstructionGeometry) continue;
                    int t = s.GetType(); ISketchPoint a = null, b = null;
                    if (t == 4) continue; // text
                    if (t == 0) { ISketchLine l = (ISketchLine)s; a = l.GetStartPoint2() as ISketchPoint; b = l.GetEndPoint2() as ISketchPoint; }
                    else if (t == 1) { ISketchArc ar = (ISketchArc)s; if (ar.IsCircle() == 1) { closed++; continue; } a = ar.GetStartPoint2() as ISketchPoint; b = ar.GetEndPoint2() as ISketchPoint; }
                    else if (t == 3)
                    {
                        object[] sp = Late(s, "GetPoints2", false) as object[];
                        if (sp != null && sp.Length > 1) { a = sp[0] as ISketchPoint; b = sp[sp.Length - 1] as ISketchPoint; }
                    }
                    else { a = Late(s, "GetStartPoint2", false) as ISketchPoint; b = Late(s, "GetEndPoint2", false) as ISketchPoint; }
                    if (a == null || b == null) { if (t == 2) closed++; else open++; continue; } // an ellipse with no ends is whole
                    string ka = Xy(a, true), kb = Xy(b, true);
                    if (ka == kb) { closed++; continue; }
                    // the walk looks only at the two ends, so every open segment goes in as a "line"
                    RoughSeg g = new RoughSeg(); g.Kind = "line"; g.Order = chain.Count; g.Start = Node(nodes, ka); g.End = Node(nodes, kb); chain.Add(g);
                }
                catch { }
            }
            List<string> branches;
            foreach (RoughContour c in SkRough.Graph(chain, out branches)) { if (c.Closed) closed++; else open++; }
            return new int[] { open, closed };
        }
        // one graph node per position key: SkRough.Graph joins ends by RoughPoint.Id
        static RoughPoint Node(Dictionary<string, RoughPoint> nodes, string key)
        {
            RoughPoint p; if (!nodes.TryGetValue(key, out p)) { p = new RoughPoint(); p.Id = key; nodes[key] = p; }
            return p;
        }

        // IFeature.Visible as swVisibilityState_e (late bound, like GetUpdateStamp: P32 records both); -1 when unreadable.
        static int VisibleOf(IFeature f) { object v = Late(f, "Visible", true); try { return v == null ? -1 : Convert.ToInt32(v, Inv); } catch { return -1; } }
        static int hideValue = int.MinValue;
        static int HideValue()
        {
            if (hideValue != int.MinValue) return hideValue;
            int v = 1;
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst.swVisibilityState_e");
                if (t != null) v = Convert.ToInt32(Enum.Parse(t, "swVisibilityStateHide"), Inv);
            }
            catch { }
            hideValue = v; return v;
        }
        internal static string ErrorName(int code)
        {
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst.swFeatureError_e");
                string n = t == null ? null : Enum.GetName(t, code); if (n != null) return n.Replace("swFeatureError", "");
            }
            catch { }
            return "error " + code;
        }

        static object Late(object o, string member, bool property)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(member, property ? BindingFlags.GetProperty : BindingFlags.InvokeMethod, null, o, null); }
            catch { return null; }
        }

        // FNV-1a, 64 bit, as 16 hex digits.
        public static string Hash(string s)
        {
            ulong h = 14695981039346656037UL;
            unchecked { foreach (char c in s ?? "") { h ^= c; h *= 1099511628211UL; } }
            return h.ToString("x16", Inv);
        }

        // ------------------------------------------------------------ the diff
        public static TrackDiff Diff(TrackSnap before, TrackSnap after)
        {
            TrackDiff r = new TrackDiff();
            if (before == null || after == null || !before.Deep || !after.Deep) return r;
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, TrackFeature> bf = new Dictionary<int, TrackFeature>(), af = new Dictionary<int, TrackFeature>();
            foreach (TrackFeature f in before.Features) if (f.Id != 0 && !bf.ContainsKey(f.Id)) bf[f.Id] = f;
            foreach (TrackFeature f in after.Features) if (f.Id != 0 && !af.ContainsKey(f.Id)) af[f.Id] = f;
            Dictionary<string, string> renames = new Dictionary<string, string>();

            // dimensions, by owner id and own name; one that follows its unchanged equation link is not repeated (its parameter says it)
            bool anyValue = false; HashSet<int> sketchDimsMoved = new HashSet<int>();
            Dictionary<string, TrackDim> bd = new Dictionary<string, TrackDim>();
            foreach (TrackDim d in before.Dims) bd[DimKey(d)] = d;
            HashSet<string> seenDims = new HashSet<string>();
            foreach (TrackDim d in after.Dims)
            {
                string k = DimKey(d); seenDims.Add(k); TrackDim b;
                if (!bd.TryGetValue(k, out b)) { if (bf.ContainsKey(d.OwnerId)) { r.Dim.Add("new dimension " + d.Text); names.Add(d.Owner); } continue; }
                bool moved = Math.Abs(d.Value - b.Value) > 1e-7;
                if (moved) { anyValue = true; sketchDimsMoved.Add(d.OwnerId); }
                if (moved && !(d.Link != null && b.Link == d.Link)) { r.Dim.Add(d.Short + " " + Ctx.N(b.Value) + " -> " + Ctx.N(d.Value) + (d.Unit == "" ? "" : " " + d.Unit) + (d.Link != null ? " (= " + d.Link + ")" : "")); names.Add(d.Owner); }
                else if (moved) names.Add(d.Owner); // follows its unchanged link: no line (the parameter's says it), but K2's image zooms to its feature (P38)
                if (b.Link != d.Link)
                {
                    if (d.Link == null) r.Dim.Add(d.Short + " no longer linked (was = " + b.Link + ")");
                    else if (b.Link == null) r.Dim.Add(d.Short + " now = " + d.Link);
                    else r.Dim.Add(d.Short + " now = " + d.Link + " (was = " + b.Link + ")");
                    names.Add(d.Owner);
                }
                // a snapshot from before the fix above may carry Driven on a linked dimension: a link is never a reference dimension
                bool wasRef = b.Driven && b.Link == null, isRef = d.Driven && d.Link == null;
                if (wasRef != isRef) { r.Dim.Add(d.Short + (isRef ? " is now a reference (driven) dimension: it reports its size and no longer fixes it" : " is now a driving dimension")); names.Add(d.Owner); }
            }
            foreach (TrackDim b in before.Dims) if (!seenDims.Contains(DimKey(b)) && af.ContainsKey(b.OwnerId)) { r.Dim.Add("deleted dimension " + b.Short + " (was " + Ctx.N(b.Value) + (b.Unit == "" ? "" : " " + b.Unit) + ")"); names.Add(af[b.OwnerId].Name); }

            // parameters, by name
            Dictionary<string, TrackParam> bp = new Dictionary<string, TrackParam>(StringComparer.OrdinalIgnoreCase);
            foreach (TrackParam p in before.Params) bp[p.Name] = p;
            HashSet<string> seenPars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TrackParam p in after.Params)
            {
                seenPars.Add(p.Name); TrackParam b;
                if (!bp.TryGetValue(p.Name, out b)) { r.Dim.Add("new parameter " + p.Name + " = " + p.Expression); anyValue = true; continue; }
                if (Math.Abs(p.Value - b.Value) > 1e-9) anyValue = true;
                if (Norm(p.Expression) == Norm(b.Expression)) continue; // a value that follows an unchanged expression
                double ov, nv; string ou, nu;
                // "5" and "6mm" are both a length in document units: one unit written on either side is the unit of both
                if (Plain(b.Expression, out ov, out ou) && Plain(p.Expression, out nv, out nu) && (ou == nu || ou == "" || nu == "")) { string un = nu != "" ? nu : ou; r.Dim.Add(p.Name + " " + Ctx.N(ov) + " -> " + Ctx.N(nv) + (un == "" ? "" : " " + un)); }
                else r.Dim.Add(p.Name + " = " + b.Expression + " -> " + p.Expression + " (" + Ctx.N(b.Value) + " -> " + Ctx.N(p.Value) + ")");
            }
            foreach (TrackParam b in before.Params) if (!seenPars.Contains(b.Name)) { r.Dim.Add("deleted parameter " + b.Name + " (was " + b.Expression + ")"); anyValue = true; }

            // features, by id
            foreach (TrackFeature a in after.Features)
            {
                if (a.Id == 0) continue; TrackFeature b;
                if (!bf.TryGetValue(a.Id, out b)) { if (!IsSketch(a.Type)) { r.Added.Add("added " + a.Name + " [" + a.Type + "]"); names.Add(a.Name); } continue; }
                if (b.Name != a.Name) { r.Renamed.Add("renamed " + b.Name + " -> " + a.Name); renames[b.Name] = a.Name; names.Add(a.Name); }
                if (b.Suppressed != a.Suppressed) { r.Supp.Add((a.Suppressed ? "suppressed '" : "unsuppressed '") + a.Name + "'"); names.Add(a.Name); }
                if (b.Error != a.Error || b.Warning != a.Warning)
                {
                    if (a.Error == 0) r.Errors.Add("'" + a.Name + "' has no rebuild " + (b.Warning ? "warning" : "error") + " now (was " + ErrorName(b.Error) + ")");
                    else r.Errors.Add("'" + a.Name + "' now has a rebuild " + (a.Warning ? "warning" : "error") + ": " + ErrorName(a.Error));
                    names.Add(a.Name);
                }
            }
            foreach (TrackFeature b in before.Features)
                if (b.Id != 0 && !af.ContainsKey(b.Id)) r.Deleted.Add(IsSketch(b.Type) ? "deleted sketch '" + b.Name + "'" : "deleted " + b.Name + " [" + b.Type + "]");
            // redefined: D2's line differs once the feature's own dimension values are left out and renames applied
            foreach (TrackFeature a in after.Features)
            {
                TrackFeature b; if (a.Id == 0 || a.Line == null || !bf.TryGetValue(a.Id, out b) || b.Line == null) continue;
                if (a.Line.StartsWith("(not read", StringComparison.Ordinal) || b.Line.StartsWith("(not read", StringComparison.Ordinal)) continue;
                List<string> was = Structure(b.Line, b.Name, renames), now = Structure(a.Line, a.Name, null);
                List<string> gone = was.Where(x => !now.Contains(x)).ToList(), came = now.Where(x => !was.Contains(x)).ToList();
                if (gone.Count + came.Count == 0) continue;
                r.Redef.Add("redefined '" + a.Name + "': " + (gone.Count > 0 ? string.Join("; ", gone.ToArray()) : "(nothing)") + " -> " + (came.Count > 0 ? string.Join("; ", came.ToArray()) : "(nothing)"));
                names.Add(a.Name);
            }
            // reordered: the top-level features not on the longest run kept in the old order
            List<TrackFeature> common = after.Features.Where(x => x.Id != 0 && x.Depth == 0 && bf.ContainsKey(x.Id) && bf[x.Id].Depth == 0).ToList();
            HashSet<int> kept = Steady(common.Select(x => bf[x.Id].Order).ToList());
            for (int i = 0; i < common.Count; i++)
            {
                if (kept.Contains(i)) continue;
                TrackFeature prev = null; foreach (TrackFeature x in after.Features) { if (x.Id == common[i].Id) break; if (x.Depth == 0) prev = x; }
                r.Moved.Add("moved '" + common[i].Name + "' in the tree (now " + (prev == null ? "first" : "after '" + prev.Name + "'") + ")");
                names.Add(common[i].Name);
            }

            // sketches, by feature id
            Dictionary<int, SketchPrint> bs = new Dictionary<int, SketchPrint>();
            foreach (SketchPrint s in before.Sketches) if (s.Id != 0 && !bs.ContainsKey(s.Id)) bs[s.Id] = s;
            foreach (SketchPrint a in after.Sketches)
            {
                SketchPrint b;
                if (a.Id == 0) continue;
                if (!bs.TryGetValue(a.Id, out b))
                {
                    r.Sketch.Add("new sketch '" + a.Name + "' " + a.Summary() + (a.UsedBy == "" ? " (read it with sw_inspect sketch detail adopt)" : ""));
                    names.Add(a.Name); continue;
                }
                List<string> parts = SketchParts(b, a, sketchDimsMoved.Contains(a.Id), anyValue, renames);
                bool statusOnly = parts.Count == 0 && b.Status != a.Status;
                string status = b.Status != a.Status ? "is now " + a.Status + " (was " + b.Status + ")" : null;
                // Only its users changed (a feature, or another sketch that snapped to its points, now refers to it or no longer does): its
                // own content is as before (Key() leaves users out), so it is not called edited (PROBES P1 rerun, 2026-12-11).
                if (parts.Count == 1 && status == null && b.Hidden == a.Hidden && Renamed(b.UsedBy, renames) != a.UsedBy) { r.Sketch.Add("sketch '" + a.Name + "' " + parts[0]); names.Add(a.Name); continue; }
                if (b.Hidden != a.Hidden && parts.Count == 0 && status == null) { r.Sketch.Add((a.Hidden ? "hid sketch '" : "showed sketch '") + a.Name + "'"); continue; }
                if (b.Hidden != a.Hidden) parts.Add(a.Hidden ? "hidden" : "shown");
                if (statusOnly && b.Hidden == a.Hidden) { r.Sketch.Add("sketch '" + a.Name + "' " + status); names.Add(a.Name); continue; }
                if (status != null) parts.Add(status);
                if (parts.Count == 0) continue;
                r.Sketch.Add("sketch '" + a.Name + "' edited: " + string.Join("; ", parts.ToArray()));
                names.Add(a.Name);
            }

            if (before.Config != after.Config) r.Other.Add("active configuration '" + before.Config + "' -> '" + after.Config + "'");
            if (before.SolidBodies != after.SolidBodies) r.Other.Add("solid bodies " + before.SolidBodies + " -> " + after.SolidBodies);
            if (Math.Abs(after.Volume - before.Volume) > Math.Max(0.02, 2.5e-6 * Math.Abs(before.Volume))) r.Other.Add("volume " + Ctx.N(before.Volume) + " -> " + Ctx.N(after.Volume) + " mm3");

            foreach (TrackFeature f in after.Features) if (names.Contains(f.Name) && !r.Names.Contains(f.Name)) r.Names.Add(f.Name);
            return r;
        }

        static string DimKey(TrackDim d) { return (d.OwnerId != 0 ? d.OwnerId.ToString(Inv) : d.Owner.ToLowerInvariant()) + "|" + d.Name.ToLowerInvariant(); }
        static string Norm(string e) { return Regex.Replace((e ?? "").Trim(), @"\s+", " "); }
        static bool Plain(string e, out double v, out string unit)
        {
            Match m = Regex.Match(e ?? "", @"^\s*(-?\d+(?:\.\d+)?)\s*(mm|deg|cm|m|in)?\s*$", RegexOptions.CultureInvariant);
            v = 0; unit = m.Success ? m.Groups[2].Value : "";
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out v);
        }

        // D2's line as parts, without the feature's own dimension values ("depth@Plate = 6 mm = ...").
        static List<string> Structure(string line, string name, Dictionary<string, string> renames)
        {
            List<string> r = new List<string>();
            foreach (string part0 in line.Split(new string[] { "; " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string part = part0;
                if (part.IndexOf("@" + name + " = ", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (Regex.IsMatch(part, @"^\d+ dimensions?$")) continue;
                // where a plane or axis lies follows its dimensions and the features it is placed on: only its direction is structure
                if (part.StartsWith("plane through (", StringComparison.Ordinal)) { int nm = part.IndexOf("normal model", StringComparison.Ordinal); part = nm < 0 ? "plane" : "plane, " + part.Substring(nm); }
                else if (part.StartsWith("axis ", StringComparison.Ordinal)) part = "axis";
                if (renames != null) foreach (KeyValuePair<string, string> kv in renames)
                    part = part.Replace("'" + kv.Key + "'", "'" + kv.Value + "'").Replace("on " + kv.Key, "on " + kv.Value).Replace("face of " + kv.Key, "face of " + kv.Value);
                r.Add(part);
            }
            return r;
        }

        // Indexes of a longest increasing run in seq (the features that kept their order).
        static HashSet<int> Steady(List<int> seq)
        {
            int n = seq.Count; int[] tail = new int[n + 1], prev = new int[n]; int len = 0;
            for (int i = 0; i < n; i++)
            {
                int lo = 1, hi = len;
                while (lo <= hi) { int mid = (lo + hi) / 2; if (seq[tail[mid]] < seq[i]) lo = mid + 1; else hi = mid - 1; }
                prev[i] = lo > 1 ? tail[lo - 1] : -1; tail[lo] = i; if (lo > len) len = lo;
            }
            HashSet<int> r = new HashSet<int>(); int k = len > 0 ? tail[len] : -1;
            while (k >= 0) { r.Add(k); k = prev[k]; }
            return r;
        }

        // The edit parts of one sketch: entities added, deleted and changed, relations added and deleted, points moved, plane and users.
        // Moved points are listed when no dimension explains them: not when this sketch's own dimensions changed value, and not when the
        // sketch is otherwise unchanged while any dimension or parameter of the part changed (a sketch on a face moves with its feature).
        static List<string> SketchParts(SketchPrint b, SketchPrint a, bool ownDimsMoved, bool anyValue, Dictionary<string, string> renames)
        {
            List<string> parts = new List<string>();
            string bPlane = Renamed(b.Plane, renames), bUsed = Renamed(b.UsedBy, renames); // a renamed plane or user is reported once, as a rename
            List<string> added = a.Entities.Keys.Where(k => !b.Entities.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            List<string> gone = b.Entities.Keys.Where(k => !a.Entities.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (added.Count > 0) parts.Add("added " + string.Join(", ", added.ToArray()));
            if (gone.Count > 0) parts.Add("deleted " + string.Join(", ", gone.ToArray()));
            foreach (string k in a.Entities.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                string was; if (!b.Entities.TryGetValue(k, out was) || was == a.Entities[k]) continue;
                if (Show(was) == Show(a.Entities[k])) continue; // below 1e-4 mm: solver noise, not an edit
                if (ownDimsMoved && Regex.Replace(was, @"(diameter|radius|length) [-\d.]+", "$1") == Regex.Replace(a.Entities[k], @"(diameter|radius|length) [-\d.]+", "$1")) continue; // a size its dimension set
                parts.Add("changed " + k + " (" + Show(was) + " -> " + Show(a.Entities[k]) + ")");
            }
            List<string> relGone = Minus(b.Relations, a.Relations), relCame = Minus(a.Relations, b.Relations);
            foreach (string x in relGone) parts.Add("deleted " + x);
            foreach (string x in relCame) parts.Add("added " + x);
            bool structural = parts.Count > 0 || bPlane != a.Plane;
            List<string> moves = new List<string>();
            foreach (string k in a.Points.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                string was; if (!b.Points.TryGetValue(k, out was) || was == a.Points[k] || ShowXy(was) == ShowXy(a.Points[k])) continue;
                moves.Add("moved " + k + " (" + ShowXy(was) + ") -> (" + ShowXy(a.Points[k]) + ")");
            }
            if (moves.Count > 0)
            {
                if (ownDimsMoved) { if (structural) parts.Add(moves.Count + (moves.Count == 1 ? " point moved" : " points moved") + " with its dimensions"); }
                else if (structural || !anyValue)
                {
                    parts.AddRange(moves.Take(4));
                    if (moves.Count > 4) parts.Add((moves.Count - 4) + " more points moved");
                }
            }
            if (bPlane != a.Plane) parts.Add("now on " + (a.Plane == "" ? "?" : a.Plane) + " (was " + (b.Plane == "" ? "?" : b.Plane) + ")");
            if (bUsed != a.UsedBy) parts.Add(a.UsedBy == "" ? "no longer used by a feature (was used by " + b.UsedBy + ")" : "now used by " + a.UsedBy + (b.UsedBy == "" ? "" : " (was " + b.UsedBy + ")"));
            return parts;
        }

        // A plane or users text of the earlier snapshot with the features renamed since given their new names.
        static string Renamed(string s, Dictionary<string, string> renames)
        {
            if (string.IsNullOrEmpty(s) || renames == null) return s;
            foreach (KeyValuePair<string, string> kv in renames)
            {
                if (s == kv.Key) return kv.Value;
                s = s.Replace("'" + kv.Key + "'", "'" + kv.Value + "'");
                if (s == "a face of " + kv.Key) s = "a face of " + kv.Value;
            }
            return s;
        }

        static List<string> Minus(List<string> a, List<string> b)
        {
            List<string> rest = new List<string>(b), r = new List<string>();
            foreach (string x in a) if (!rest.Remove(x)) r.Add(x);
            return r;
        }
        static string ShowXy(string xy)
        {
            string[] p = xy.Split(new string[] { ", " }, StringSplitOptions.None); List<string> o = new List<string>();
            foreach (string x in p) { double v; o.Add(double.TryParse(x, NumberStyles.Float, Inv, out v) ? Ctx.N(v) : x); }
            return string.Join(", ", o.ToArray());
        }
        // An entity's text with its numbers at 4 decimals.
        static string Show(string text)
        {
            return Regex.Replace(text, @"-?\d+\.\d+", delegate(Match m) { double v; return double.TryParse(m.Value, NumberStyles.Float, Inv, out v) ? Ctx.N(v) : m.Value; });
        }
    }

    // A small JSON writer and reader for TrackSnap (scripts have no System.Web.Extensions).
    internal static class TJson
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static void Str(StringBuilder b, string s)
        {
            if (s == null) { b.Append("null"); return; }
            b.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default: if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4", Inv)); else b.Append(c); break;
                }
            }
            b.Append('"');
        }
        internal static void Num(StringBuilder b, double v) { if (double.IsNaN(v) || double.IsInfinity(v)) b.Append("null"); else b.Append(v.ToString("R", Inv)); }
        internal static void P(StringBuilder b, string k, string v) { b.Append(",\"").Append(k).Append("\":"); Str(b, v); }
        internal static void P(StringBuilder b, string k, int v) { b.Append(",\"").Append(k).Append("\":").Append(v.ToString(Inv)); }
        internal static void P(StringBuilder b, string k, long v) { b.Append(",\"").Append(k).Append("\":").Append(v.ToString(Inv)); }
        internal static void P(StringBuilder b, string k, bool v) { b.Append(",\"").Append(k).Append("\":").Append(v ? "true" : "false"); }
        internal static void P(StringBuilder b, string k, double v) { b.Append(",\"").Append(k).Append("\":"); Num(b, v); }
        internal static void Strings(StringBuilder b, List<string> l)
        {
            b.Append('['); for (int i = 0; l != null && i < l.Count; i++) { if (i > 0) b.Append(','); Str(b, l[i]); } b.Append(']');
        }
        internal static void Map(StringBuilder b, Dictionary<string, string> m)
        {
            b.Append('{'); bool first = true;
            foreach (KeyValuePair<string, string> kv in m) { if (!first) b.Append(','); first = false; Str(b, kv.Key); b.Append(':'); Str(b, kv.Value); }
            b.Append('}');
        }

        internal static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, Inv) : null; }
        internal static double ToD(object v) { if (v == null) return double.NaN; if (v is double) return (double)v; double d; return double.TryParse(Convert.ToString(v, Inv), NumberStyles.Float, Inv, out d) ? d : double.NaN; }
        internal static double D(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) ? ToD(v) : 0; }
        internal static int I(Dictionary<string, object> o, string k) { double d = D(o, k); return double.IsNaN(d) ? 0 : (int)Math.Round(d); }
        internal static bool B(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v is bool && (bool)v; }
        internal static List<object> L(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) ? v as List<object> : null; }
        internal static List<string> Strs(Dictionary<string, object> o, string k)
        {
            List<string> r = new List<string>(); List<object> l = L(o, k);
            if (l != null) foreach (object x in l) r.Add(x == null ? null : Convert.ToString(x, Inv));
            return r;
        }

        // Objects become Dictionary<string, object>, arrays List<object>, numbers double; throws FormatException on bad text.
        internal static object Parse(string s)
        {
            int i = 0; object v = Value(s, ref i); Ws(s, ref i);
            if (i != s.Length) throw new FormatException("text after the JSON value at " + i);
            return v;
        }
        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static object Value(string s, ref int i)
        {
            Ws(s, ref i); if (i >= s.Length) throw new FormatException("unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                Dictionary<string, object> o = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i); string k = Text(s, ref i); Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("':' expected at " + i);
                    i++; o[k] = Value(s, ref i); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return o; }
                    throw new FormatException("',' or '}' expected at " + i);
                }
            }
            if (c == '[')
            {
                List<object> l = new List<object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i)); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return l; }
                    throw new FormatException("',' or ']' expected at " + i);
                }
            }
            if (c == '"') return Text(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double d; if (i == st || !double.TryParse(s.Substring(st, i - st), NumberStyles.Float, Inv, out d)) throw new FormatException("bad value at " + st);
            return d;
        }
        static string Text(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("'\"' expected at " + i);
            i++; StringBuilder b = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return b.ToString();
                if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'u': if (i + 4 > s.Length) throw new FormatException("bad \\u escape"); b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, Inv)); i += 4; break;
                    default: b.Append(e); break;
                }
            }
            throw new FormatException("unterminated string");
        }
    }
}
