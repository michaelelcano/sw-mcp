// What is still free in an under-defined sketch (docs/DESIGN.md A8). The assistant chooses every relation and driving dimension; SOLIDWORKS never
// dimensions a sketch automatically (R17). When a sketch is under defined, s.Missing() (and Close(), on failure) says exactly which degrees
// of freedom are free, entity by entity, so the assistant can decide what each one means for the design.
//
// How: there is no API that reports the free degrees of freedom. The library adds trial dimensions (or, where the offset is zero, trial
// relations that the drawn geometry already satisfies, so nothing moves) and keeps each one SOLIDWORKS makes driving: a measurement that is
// already determined comes back driven (toggle 101, PROBES) and is deleted at once. It stops when the sketch is FULLY DEFINED; the kept
// trials are then a basis of the free motions, so their number is the exact count. Trial relations that turn out redundant are pruned,
// every trial is deleted, and the sketch is compared with a snapshot taken first (relations, dimensions, point positions): a difference
// fails the script, and sw_exec rolls the document back. Nothing the walk adds survives it. C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // One free degree of freedom: what moves, and what kind of decision holds it (Hint, never applied by the library).
    public class SkDof
    {
        public int N; public string Group; public string What; public string Hint;
        public override string ToString() { return N + ". " + What; }
    }

    public class SkFree
    {
        public string Sketch; public int Count; public bool Exact = true; public double Seconds; public string Note;
        public List<SkDof> Items = new List<SkDof>();
        public int In(string group) { return Items.Count(d => d.Group == group); }
        // "position 2, shape 3, size 4"
        public string Groups()
        {
            List<string> g = new List<string>();
            foreach (string k in new string[] { "position", "shape", "size" }) { int n = In(k); if (n > 0) g.Add(k + " " + n); }
            return string.Join(", ", g.ToArray());
        }
        public string Short() { return string.Join("; ", Items.Select(d => d.What).ToArray()); }
        public string Text()
        {
            StringBuilder b = new StringBuilder();
            if (Count == 0 && Exact) { b.Append("Missing in '" + Sketch + "': nothing; it is fully defined."); return b.ToString(); }
            if (Count == 0 && Note != null) { b.Append("Missing in '" + Sketch + "': not counted. " + Note); return b.ToString(); }
            b.Append("Missing in '" + Sketch + "': " + (Exact ? "" : "at least ") + Count + " degree" + (Count == 1 ? "" : "s") + " of freedom free (" + Groups() + ")");
            b.Append(". Found by trial dimensions and relations, all removed again; the sketch is as it was (" + Ctx.N(Seconds) + " s).");
            if (Note != null) b.Append(" " + Note);
            foreach (SkDof d in Items)
            {
                b.Append("\n  ").Append(d.N).Append(". [").Append(d.Group).Append("] ").Append(d.What);
                if (!string.IsNullOrEmpty(d.Hint)) b.Append("\n       intent? ").Append(d.Hint);
            }
            b.Append("\nEach line is a decision the sketch does not state yet. Choose the relation or named dimension that says what the design means " +
                     "(relations for zero, level, in line, tangent, equal, centred; dimensions for sizes and locations measured from a datum), add it, and Close again.");
            return b.ToString();
        }
    }

    public static partial class Sk
    {
        // Close() runs Missing() on an under-defined sketch for at most this long (seconds); a trial dimension costs about 1-1.5 s.
        public static double AnalysisBudgetS = 60;
        // Intent notes at Close (R7, R10, R19, R20, R22, R23) fail the script instead of printing, for tests and strict runs.
        public static bool StrictIntent = false;
        // Prints every trial Missing() makes and what SOLIDWORKS did with it (PROBES P28).
        public static bool TraceMissing = false;
        // How far a drawn size may be from the value a script states for it (expect, Bind) and still be taken as that value: half the
        // last decimal R23 treats as meaningful (3 decimals in mm, 2 in degrees). A wrong coordinate (meant 25, drew 20) still fails;
        // rounding in computed coordinates does not, and Close sets such a dimension to the exact value and says so. FromModel takes
        // LengthTol as the largest distance a model point may lie off the sketch plane.
        public static double LengthTol = 0.0005;
        public static double AngleTol = 0.005;
        internal static double Tol(bool angle) { return angle ? AngleTol : LengthTol; }
    }

    public partial class SkSketch
    {
        // Lists every free degree of freedom, with what kind of decision would hold each. Changes nothing in the sketch.
        public SkFree Missing() { Open(); SkFree f = FindFree(Sk.AnalysisBudgetS); Ctx.Print(f.Text()); return f; }

        sealed class Trial { public IDisplayDimension DD; public List<string> Keys; public string Sg; public int[] Expect; public object[] Ents; public SkDof Dof; }

        sealed class Walk
        {
            public SkSketch S; public DateTime Until; public List<Trial> Kept = new List<Trial>(); public SkFree Out;
            // trials already made (kept, driven or refused): a quantity once determined stays determined as more is added, so none is retried
            public HashSet<string> Dead = new HashSet<string>();
            public bool Done() { return S.S.GetConstrainedStatus() == 3; }
            public bool Late() { return DateTime.UtcNow > Until; }
        }

        internal SkFree FindFree(double budgetS)
        {
            Stopwatch sw = Stopwatch.StartNew();
            SkFree res = new SkFree(); res.Sketch = Name;
            int st0 = S.GetConstrainedStatus();
            if (st0 == 3) { res.Seconds = 0; return res; }
            if (st0 != 2) { res.Exact = false; res.Note = "The sketch is " + SkRead.StatusName(st0) + ": fix that first (R3); free degrees of freedom are only counted in an under-defined sketch."; return res; }
            string snap = Snapshot();
            Walk w = new Walk(); w.S = this; w.Out = res; w.Until = DateTime.UtcNow.AddSeconds(Math.Max(5, budgetS));
            Dictionary<string, double> pars = null; try { pars = Par.Globals(); } catch { pars = new Dictionary<string, double>(); }
            try
            {
                Raw raw = ReadRaw();
                foreach (Comp c in Components(raw))
                {
                    if (w.Done() || w.Late()) break;
                    WalkComp(w, raw, c, pars);
                }
                // anything left: every point still free, x then y
                for (int pass = 0; pass < 4 && !w.Done() && !w.Late(); pass++)
                {
                    bool progress = false; Raw now = ReadRaw();
                    foreach (RawPt p in now.Points)
                    {
                        if (w.Done() || w.Late()) break; if (p.P.Status == 3) continue;
                        progress |= TryPos(w, p, 0, "shape", PointWhat(now, p) + ": free horizontally", PointHint(now, p));
                        progress |= TryPos(w, p, 1, "shape", PointWhat(now, p) + ": free vertically", PointHint(now, p));
                    }
                    if (!progress) break;
                }
                Prune(w);
                res.Exact = w.Done();
                if (!res.Exact) res.Note = w.Late() ? "Stopped at the time budget (Sk.AnalysisBudgetS = " + Ctx.N(Sk.AnalysisBudgetS) + " s): more is free than listed; split the sketch, or run s.Missing() in its own sw_exec with a longer timeout_s." :
                    "Some freedom is in geometry the walk does not name (splines, ellipses): more is free than listed.";
            }
            finally
            {
                // put the sketch back exactly as it was, even when the walk failed half way
                for (int i = w.Kept.Count - 1; i >= 0; i--)
                {
                    Trial t = w.Kept[i];
                    if (t.DD != null) DeleteDim(t.DD); else if (t.Keys != null) DeleteKeys(t.Keys);
                }
                if (Sm.ActiveSketch != null) Sm.AddToDB = true;
            }
            int n = 0; foreach (Trial t in w.Kept) { t.Dof.N = ++n; res.Items.Add(t.Dof); }
            res.Count = n; res.Seconds = sw.Elapsed.TotalSeconds;
            string after = Snapshot();
            if (after != snap) Ctx.Fail("Missing could not put sketch '" + Name + "' back exactly as it was (" + SnapDiff(snap, after) + "); the script is stopped so sw_exec restores the document");
            return res;
        }

        // ------------------------------------------------ snapshot: relations, dimensions, points (10 nm), status
        string Snapshot()
        {
            List<string> lines = new List<string>();
            object[] rs = S.RelationManager.GetRelations(0) as object[]; if (rs != null) foreach (object o in rs) lines.Add("R " + SkRead.RelKey((ISketchRelation)o));
            foreach (IDisplayDimension dd in DisplayDims()) { string f = DimFull(dd); lines.Add("D " + (f ?? "?")); }
            object[] ps = S.GetSketchPoints2() as object[];
            if (ps != null) foreach (object o in ps) { ISketchPoint p = (ISketchPoint)o; lines.Add("P " + SkRead.PtId(p) + " " + Math.Round(p.X * 1e8) + " " + Math.Round(p.Y * 1e8)); }
            object[] ss = S.GetSketchSegments() as object[]; if (ss != null) foreach (object o in ss) lines.Add("S " + SkRead.SegId((ISketchSegment)o));
            lines.Sort(StringComparer.Ordinal); lines.Add("status " + S.GetConstrainedStatus());
            return string.Join("\n", lines.ToArray());
        }
        static string SnapDiff(string a, string b)
        {
            List<string> x = a.Split('\n').ToList(), y = b.Split('\n').ToList();
            List<string> gone = Minus(x, y), added = Minus(y, x);
            return (gone.Count > 0 ? "missing now: " + string.Join("; ", gone.Take(4).ToArray()) : "") + (gone.Count > 0 && added.Count > 0 ? "; " : "") + (added.Count > 0 ? "new: " + string.Join("; ", added.Take(4).ToArray()) : "");
        }

        // ------------------------------------------------ the sketch as SOLIDWORKS has it now
        sealed class RawPt { public ISketchPoint P; public string Id; public double X, Y; }
        sealed class RawSeg { public ISketchSegment G; public string Id; public int Type; public bool Construction; public RawPt A, B, C; public double R; }
        sealed class Raw { public List<RawPt> Points = new List<RawPt>(); public List<RawSeg> Segs = new List<RawSeg>(); public Dictionary<string, RawPt> ById = new Dictionary<string, RawPt>(); public HashSet<string> Own = new HashSet<string>(); }
        sealed class Comp { public List<RawSeg> Segs = new List<RawSeg>(); public List<RawPt> Points = new List<RawPt>(); public bool Tied; }

        Raw ReadRaw()
        {
            Raw r = new Raw();
            object[] ps = S.GetSketchPoints2() as object[];
            if (ps != null) foreach (object o in ps) { ISketchPoint p = (ISketchPoint)o; RawPt x = new RawPt(); x.P = p; x.Id = SkRead.PtId(p); x.X = p.X * 1000; x.Y = p.Y * 1000; r.Points.Add(x); r.ById[x.Id] = x; r.Own.Add(x.Id); }
            object[] ss = S.GetSketchSegments() as object[];
            if (ss != null) foreach (object o in ss)
            {
                ISketchSegment g = (ISketchSegment)o; RawSeg x = new RawSeg(); x.G = g; x.Id = SkRead.SegId(g); x.Type = g.GetType(); x.Construction = g.ConstructionGeometry; r.Own.Add(x.Id);
                try
                {
                    if (x.Type == 0) { ISketchLine l = (ISketchLine)g; x.A = PtOf(r, l.GetStartPoint2()); x.B = PtOf(r, l.GetEndPoint2()); }
                    else if (x.Type == 1)
                    {
                        ISketchArc a = (ISketchArc)g; x.C = PtOf(r, a.GetCenterPoint2()); x.R = a.GetRadius() * 1000;
                        if (a.IsCircle() != 1) { x.A = PtOf(r, a.GetStartPoint2()); x.B = PtOf(r, a.GetEndPoint2()); }
                    }
                }
                catch { }
                r.Segs.Add(x);
            }
            return r;
        }
        static RawPt PtOf(Raw r, object p) { ISketchPoint q = p as ISketchPoint; if (q == null) return null; RawPt x; return r.ById.TryGetValue(SkRead.PtId(q), out x) ? x : null; }
        static bool IsCircle(RawSeg s) { return s.Type == 1 && s.A == null; }
        static bool IsArc(RawSeg s) { return s.Type == 1 && s.A != null; }
        static List<RawPt> PtsOf(RawSeg s) { List<RawPt> l = new List<RawPt>(); foreach (RawPt p in new RawPt[] { s.A, s.B, s.C }) if (p != null) l.Add(p); return l; }

        // Groups of entities joined by segments, relations or dimensions; Tied when one of them involves the origin or model geometry.
        List<Comp> Components(Raw raw)
        {
            Dictionary<string, string> up = new Dictionary<string, string>();
            Func<string, string> root = null; root = id => { string p; if (!up.TryGetValue(id, out p) || p == id) return id; string r = root(p); up[id] = r; return r; };
            Action<string, string> join = (a, b) => { string ra = root(a), rb = root(b); if (ra != rb) up[ra] = rb; };
            Dictionary<string, string> segRep = new Dictionary<string, string>();
            foreach (RawPt p in raw.Points) up[p.Id] = p.Id;
            foreach (RawSeg s in raw.Segs)
            {
                List<RawPt> pts = PtsOf(s); if (pts.Count == 0) { up[s.Id] = s.Id; segRep[s.Id] = s.Id; continue; }
                segRep[s.Id] = pts[0].Id; foreach (RawPt p in pts) join(pts[0].Id, p.Id);
            }
            HashSet<string> tiedIds = new HashSet<string>();
            object[] rs = S.RelationManager.GetRelations(0) as object[];
            if (rs != null) foreach (object o in rs)
            {
                object[] es = null; try { es = ((ISketchRelation)o).GetEntities() as object[]; } catch { }
                if (es == null) continue; List<string> mine = new List<string>(); bool outside = false;
                foreach (object e in es)
                {
                    string id = SkRead.EntityId(e, raw.Own, Name);
                    if (SkRead.IsOutside(id)) { outside = true; continue; }
                    string rep; if (segRep.TryGetValue(id, out rep)) mine.Add(rep); else if (up.ContainsKey(id)) mine.Add(id);
                }
                for (int i = 1; i < mine.Count; i++) join(mine[0], mine[i]);
                if (outside) foreach (string m in mine) tiedIds.Add(m);
            }
            Dictionary<string, Comp> byRoot = new Dictionary<string, Comp>(); List<Comp> order = new List<Comp>();
            // creation order: the library's own segment list first, then whatever else SOLIDWORKS has
            List<string> segOrder = Segs.Select(x => x.Id).Where(id => raw.Segs.Any(s => s.Id == id)).ToList();
            foreach (RawSeg s in raw.Segs) if (!segOrder.Contains(s.Id)) segOrder.Add(s.Id);
            foreach (string sid in segOrder)
            {
                RawSeg s = raw.Segs.First(x => x.Id == sid); string r = root(segRep[s.Id]); Comp c;
                if (!byRoot.TryGetValue(r, out c)) { c = new Comp(); byRoot[r] = c; order.Add(c); }
                c.Segs.Add(s);
            }
            foreach (RawPt p in raw.Points)
            {
                string r = root(p.Id); Comp c;
                if (!byRoot.TryGetValue(r, out c)) { c = new Comp(); byRoot[r] = c; order.Add(c); }
                c.Points.Add(p);
            }
            foreach (string t in tiedIds) { Comp c; if (byRoot.TryGetValue(root(t), out c)) c.Tied = true; }
            return order;
        }

        string CompName(Comp c)
        {
            List<string> ids = c.Segs.Where(s => !s.Construction).Select(s => s.Id).ToList(); ids.AddRange(c.Segs.Where(s => s.Construction).Select(s => s.Id + " (construction)"));
            if (ids.Count == 0) return "point " + string.Join(", ", c.Points.Select(p => p.Id).ToArray());
            return (ids.Count == 1 ? "" : "the group ") + string.Join(", ", ids.Take(5).ToArray()) + (ids.Count > 5 ? " and " + (ids.Count - 5) + " more" : "");
        }

        // ------------------------------------------------ the walk for one group
        void WalkComp(Walk w, Raw raw, Comp c, Dictionary<string, double> pars)
        {
            if (c.Segs.Count > 0 && c.Segs.All(SegPinned) && c.Points.All(p => p.P.Status == 3)) return;
            string name = CompName(c);
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (RawSeg s in c.Segs.Where(s => !s.Construction)) foreach (RawPt p in PtsOf(s)) { double r = IsCircle(s) ? s.R : 0; x0 = Math.Min(x0, p.X - r); x1 = Math.Max(x1, p.X + r); y0 = Math.Min(y0, p.Y - r); y1 = Math.Max(y1, p.Y + r); }
            bool face = On != null && On.StartsWith("a face", StringComparison.Ordinal);
            if (!c.Tied)
            {
                // the whole group can slide: anchor it where a designer would (a circle's centre, else the first point drawn)
                RawSeg first = c.Segs.FirstOrDefault(s => !s.Construction) ?? c.Segs.FirstOrDefault();
                RawPt anchor = first == null ? c.Points.FirstOrDefault() : (IsCircle(first) ? first.C : (first.A ?? first.C));
                if (anchor != null)
                {
                    string where = anchor.Id + " (" + Ctx.N(anchor.X) + ", " + Ctx.N(anchor.Y) + ")";
                    TryPos(w, anchor, 0, "position", name + " is tied to nothing: it slides horizontally (" + where + " is " + Offset(anchor.X - Origin.X, "right of", "left of", "in line with") + " the origin)", LocateHint(0, anchor, x0, x1, face));
                    TryPos(w, anchor, 1, "position", name + " slides vertically (" + where + " is " + Offset(anchor.Y - Origin.Y, "above", "below", "level with") + " the origin)", LocateHint(1, anchor, y0, y1, face));
                }
                TryTurn(w, c, name, name + " turns");
            }
            else if (!c.Points.Any(p => p.P.Status == 3))
            {
                // tied, but no point of it is pinned: it can still turn about its tie (a slot held only by its midpoint)
                TryTurn(w, c, name, name + " turns about what ties it");
            }
            // then each segment from the end that is already pinned: a line's length and direction, an arc's radius, centre and sweep, a
            // circle's diameter and centre (the order a designer describes a profile in: where it starts, how long, how it turns)
            for (int pass = 0; pass < 4 * c.Segs.Count + 2 * c.Points.Count + 8 && !w.Done() && !w.Late(); pass++)
            {
                Raw now = ReadRaw(); bool progress = false;
                if (Sk.TraceMissing) Ctx.Print("  pass " + pass + ": " + string.Join(", ", c.Segs.Select(x => { RawSeg y = now.Segs.FirstOrDefault(z => z.Id == x.Id); return y == null ? x.Id + " gone" :
                    y.Id + " " + y.G.Status + " [" + string.Join(" ", PtsOf(y).Select(q => q.Id + ":" + q.P.Status).ToArray()) + "]"; }).ToArray()));
                foreach (RawSeg s0 in c.Segs.OrderBy(x => x.Construction ? 1 : 0))
                {
                    if (w.Done() || w.Late()) return;
                    RawSeg s = now.Segs.FirstOrDefault(x => x.Id == s0.Id); if (s == null || SegPinned(s)) continue;
                    progress |= WalkSeg(w, now, s, pars);
                    if (progress) break; // re-read: what is pinned has changed
                }
                if (progress) continue;
                // nothing starts from a pinned point: pin the first free point of the group from the origin
                RawPt free = null; foreach (RawPt p0 in c.Points) { RawPt p; if (now.ById.TryGetValue(p0.Id, out p) && p.P.Status != 3) { free = p; break; } }
                if (free == null) break;
                bool anyPinned = c.Points.Any(p0 => { RawPt p; return now.ById.TryGetValue(p0.Id, out p) && p.P.Status == 3; });
                string grp = anyPinned ? "shape" : "position", what = (anyPinned ? "" : name + " can still slide: ") + PointWhat(now, free), hint = anyPinned ? PointHint(now, free) : LocateHint(0, free, x0, x1, face);
                bool kx = TryPos(w, free, 0, grp, what + ": free horizontally", hint);
                if (!anyPinned) hint = LocateHint(1, free, y0, y1, face);
                bool ky = TryPos(w, free, 1, grp, what + ": free vertically", hint);
                if (!kx && !ky) break;
            }
        }

        // The group's rotation: the direction of its first line (a relation when it is horizontal or vertical now).
        bool TryTurn(Walk w, Comp c, string name, string head)
        {
            RawSeg line = c.Segs.FirstOrDefault(s => s.Type == 0 && !s.Construction && s.A != null) ?? c.Segs.FirstOrDefault(s => s.Type == 0 && s.A != null);
            if (line == null || w.Done() || w.Late()) return false;
            double dx = line.B.X - line.A.X, dy = line.B.Y - line.A.Y;
            string what = head + ": nothing holds the direction of " + line.Id;
            string hint = "is " + name + " square to the sketch, or parallel to an edge, by intent? s.Horizontal / s.Vertical on its axis or an edge, s.Parallel(<line>, s.Ref(edge)); a tilt that is a design value is s.Angle(<line>, <datum line>, \"..._ang\")";
            if (Math.Abs(dy) < 1e-7) return TryRel(w, "sgHORIZONTAL2D", new int[] { 4 }, "position", what + " (it is horizontal now)", hint, line.G);
            if (Math.Abs(dx) < 1e-7) return TryRel(w, "sgVERTICAL2D", new int[] { 5 }, "position", what + " (it is vertical now)", hint, line.G);
            return TryAlong(w, line.A, line.B, Math.Abs(dx) >= Math.Abs(dy) ? 1 : 0, "position", what, hint);
        }

        static bool Pinned(RawPt p) { return p != null && p.P.Status == 3; }
        // A segment's own Status is 3 as soon as its shape is fixed (a line's direction, an arc's centre and radius) while its end points
        // can still move (t16, 2026-12-11): it is pinned only when its points are too.
        static bool SegPinned(RawSeg s) { return s.G.Status == 3 && PtsOf(s).All(Pinned); }

        // One step on one segment; true when a trial was kept.
        bool WalkSeg(Walk w, Raw now, RawSeg s, Dictionary<string, double> pars)
        {
            string helper = s.Construction ? "helper " : "";
            if (IsCircle(s))
            {
                bool k = TryDim(w, 3, new object[] { s.G }, Near(s.C, s.R), "size", helper + s.Id + " diameter is free (" + Ctx.N(2 * s.R) + " mm now)", SizeHint(s, 2 * s.R, "circle", pars));
                if (k) return true;
                if (Pinned(s.C)) return false;
                string what = helper + s.Id + " centre " + s.C.Id + " (" + Ctx.N(s.C.X) + ", " + Ctx.N(s.C.Y) + ")", hint = PointHint(now, s.C);
                return TryPos(w, s.C, 0, "position", what + ": free horizontally", hint) | TryPos(w, s.C, 1, "position", what + ": free vertically", hint);
            }
            if (s.A == null || s.B == null) return false;
            RawPt a = s.A, b = s.B;
            if (!Pinned(a) && Pinned(b)) { RawPt t = a; a = b; b = t; }
            if (!Pinned(a)) return false;
            if (s.Type == 0)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (TryDim(w, 0, new object[] { s.G }, Near(Mid(a, b), 0), "size", helper + s.Id + " length is free (" + Ctx.N(len) + " mm now)", SizeHint(s, len, "line", pars))) return true;
                if (Pinned(b)) return false;
                string what = helper + s.Id + " direction is free: it turns about " + a.Id + " (" + Ctx.N(a.X) + ", " + Ctx.N(a.Y) + ")";
                string hint = "is " + s.Id + " horizontal, vertical, parallel, perpendicular or collinear with something by intent? a relation; a slope that is a design value: s.Angle(" + s.Id + ", <datum line>, \"..._ang\")";
                if (Math.Abs(dy) < 1e-7) return TryRel(w, "sgHORIZONTAL2D", new int[] { 4 }, "shape", what + " (horizontal now)", hint, s.G);
                if (Math.Abs(dx) < 1e-7) return TryRel(w, "sgVERTICAL2D", new int[] { 5 }, "shape", what + " (vertical now)", hint, s.G);
                return TryAlong(w, a, b, Math.Abs(dx) >= Math.Abs(dy) ? 1 : 0, "shape", what, hint);
            }
            if (!IsArc(s)) return false;
            if (TryDim(w, 4, new object[] { s.G }, Near(Mid(a, b), 0), "size", helper + s.Id + " radius is free (" + Ctx.N(s.R) + " mm now)", SizeHint(s, s.R, "arc", pars))) return true;
            RawSeg before = now.Segs.FirstOrDefault(x => x != s && !x.Construction && (x.A == a || x.B == a));
            RawSeg after = now.Segs.FirstOrDefault(x => x != s && !x.Construction && (x.A == b || x.B == b));
            if (!Pinned(s.C))
            {
                // the centre swings about the pinned end: the sensitive direction is across the radius
                double rx = s.C.X - a.X, ry = s.C.Y - a.Y;
                string what = helper + s.Id + " centre " + s.C.Id + " (" + Ctx.N(s.C.X) + ", " + Ctx.N(s.C.Y) + ") swings about its end " + a.Id + " (" + Ctx.N(a.X) + ", " + Ctx.N(a.Y) + ")";
                string hint = (before != null ? "does " + s.Id + " leave " + before.Id + " smoothly? s.Tangent(" + before.Id + ", " + s.Id + "); " : "") + "concentric with another arc or a model circle? s.Concentric; otherwise its centre is located from a datum";
                return TryAlong(w, a, s.C, Math.Abs(ry) >= Math.Abs(rx) ? 0 : 1, "shape", what, hint);
            }
            if (!Pinned(b))
            {
                // the far end slides along the arc: the sensitive direction is the tangent there
                double ex = b.X - s.C.X, ey = b.Y - s.C.Y; int axis = Math.Abs(ey) >= Math.Abs(ex) ? 0 : 1;
                string what = helper + s.Id + " sweep: its end " + b.Id + " (" + Ctx.N(b.X) + ", " + Ctx.N(b.Y) + ") slides along the arc; nothing says where it stops";
                string hint = (after != null ? "does " + s.Id + " run smoothly into " + after.Id + "? s.Tangent(" + s.Id + ", " + after.Id + "); " : "") +
                    "a half or quarter round? s.Horizontal / s.Vertical(" + s.Id + ".Center, <end>); a sweep that is a design value is an angle; never dimension to the tangent point (it moves with the radius)";
                return TryAlong(w, a, b, axis, "shape", what, hint);
            }
            return false;
        }

        static double[] Mid(RawPt a, RawPt b) { return new double[] { (a.X + b.X) / 2, (a.Y + b.Y) / 2 }; }
        static double[] Near(RawPt p, double r) { return new double[] { p.X + r, p.Y + r }; }
        static double[] Near(double[] p, double r) { return new double[] { p[0] + r, p[1] + r }; }

        // The offset of q from p along x (axis 0) or y: a dimension, or the in-line relation when it is zero.
        bool TryAlong(Walk w, RawPt p, RawPt q, int axis, string group, string what, string hint)
        {
            double d = axis == 0 ? q.X - p.X : q.Y - p.Y;
            if (Math.Abs(d) > 1e-7) return TryDim(w, axis == 0 ? 1 : 2, new object[] { p.P, q.P }, Mid(p, q), group, what, hint);
            return axis == 0 ? TryRel(w, "sgVERTICALPOINTS2D", new int[] { 26 }, group, what, hint, p.P, q.P) : TryRel(w, "sgHORIZONTALPOINTS2D", new int[] { 25 }, group, what, hint, p.P, q.P);
        }

        static string Offset(double d, string pos, string neg, string zero)
        {
            if (Math.Abs(d) < 1e-7) return zero; return Ctx.N(Math.Abs(d)) + " mm " + (d > 0 ? pos : neg);
        }

        // ------------------------------------------------ trials
        void SelectRaw(object[] ents)
        {
            Doc.ClearSelection2(true);
            foreach (object e in ents)
            {
                bool ok;
                if (e is string && (string)e == "origin") ok = Doc.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0);
                else if (e is ISketchPoint) ok = ((ISketchPoint)e).Select4(true, null);
                else if (e is ISketchSegment) ok = ((ISketchSegment)e).Select4(true, null);
                else ok = false;
                if (!ok) Ctx.Fail("Missing: could not select a trial entity");
            }
        }

        // kind: 0 aligned or length, 1 horizontal, 2 vertical, 3 diameter, 4 radius. Kept when SOLIDWORKS makes it driving.
        static string TrialKey(string head, object[] ents)
        {
            StringBuilder b = new StringBuilder(head);
            foreach (object e in ents) b.Append(' ').Append(e is ISketchPoint ? SkRead.PtId((ISketchPoint)e) : e is ISketchSegment ? SkRead.SegId((ISketchSegment)e) : (e as string ?? "?"));
            return b.ToString();
        }

        bool TryDim(Walk w, int kind, object[] ents, double[] at, string group, string what, string hint)
        {
            if (w.Done() || w.Late()) return false;
            string key = TrialKey("dim" + kind, ents); if (w.Dead.Contains(key)) { if (Sk.TraceMissing) Ctx.Print("  trial " + key + ": skipped (tried before)"); return false; }
            double cx = at[0] + 3, cy = at[1] + 3;
            if (Sm.AddToDB) Sm.AddToDB = false;
            IDisplayDimension dd = null;
            try
            {
                SelectRaw(ents);
                double[] q = Xf.ToModel(cx, cy); double x = Ctx.M(q[0]), y = Ctx.M(q[1]), z = Ctx.M(q[2]);
                object o = kind == 1 ? Doc.AddHorizontalDimension2(x, y, z) : kind == 2 ? Doc.AddVerticalDimension2(x, y, z) : kind == 3 ? Doc.AddDiameterDimension2(x, y, z) :
                    kind == 4 ? Doc.AddRadialDimension2(x, y, z) : Doc.AddDimension2(x, y, z);
                Doc.ClearSelection2(true); dd = o as IDisplayDimension;
            }
            finally { if (Sm.ActiveSketch != null) Sm.AddToDB = true; }
            if (dd == null) { w.Dead.Add(key); if (Sk.TraceMissing) Ctx.Print("  trial " + key + ": no dimension created"); return false; }
            IDimension d = null; try { d = dd.GetDimension2(0); } catch { }
            int stAfter = S.GetConstrainedStatus();
            if (Sk.TraceMissing) Ctx.Print("  trial " + key + ": driven " + (d == null ? "?" : d.DrivenState.ToString()) + ", status " + stAfter + (d == null ? "" : ", value " + Ctx.N(d.GetSystemValue2("") * 1000)));
            if (d == null || d.DrivenState == 1 || stAfter >= 4) { DeleteDim(dd); w.Dead.Add(key); return false; }
            w.Dead.Add(key);
            Trial t = new Trial(); t.DD = dd; t.Dof = new SkDof(); t.Dof.Group = group; t.Dof.What = what; t.Dof.Hint = hint; w.Kept.Add(t); return true;
        }

        // A relation the drawn geometry already satisfies (zero offsets, horizontal or vertical lines): kept unless SOLIDWORKS refuses it or
        // it over-defines; Prune() later drops the ones that were redundant.
        bool TryRel(Walk w, string sg, int[] expect, string group, string what, string hint, params object[] ents)
        {
            if (w.Done() || w.Late()) return false;
            string key = TrialKey(sg, ents); if (w.Dead.Contains(key)) { if (Sk.TraceMissing) Ctx.Print("  trial " + key + ": skipped (tried before)"); return false; }
            List<string> before = Keys(); SelectRaw(ents); Doc.SketchAddConstraints(sg); Doc.ClearSelection2(true);
            List<string> added = Minus(Keys(), before);
            if (Sk.TraceMissing) Ctx.Print("  trial " + key + ": added " + string.Join(", ", added.ToArray()) + ", status " + S.GetConstrainedStatus());
            if (added.Count == 0) { w.Dead.Add(key); return false; }
            if (!added.Any(k => expect.Any(t => k.StartsWith(t + ":", StringComparison.Ordinal))) || S.GetConstrainedStatus() >= 4) { DeleteKeys(added); w.Dead.Add(key); return false; }
            w.Dead.Add(key);
            Trial tr = new Trial(); tr.Keys = added; tr.Sg = sg; tr.Expect = expect; tr.Ents = ents; tr.Dof = new SkDof(); tr.Dof.Group = group; tr.Dof.What = what; tr.Dof.Hint = hint; w.Kept.Add(tr); return true;
        }

        // A point's position along x (axis 0) or y: a dimension from the origin, or, when it is in line with the origin, the relation that
        // keeps it there.
        bool TryPos(Walk w, RawPt p, int axis, string group, string what, string hint)
        {
            if (w.Done() || w.Late()) return false;
            double d = axis == 0 ? p.X - Origin.X : p.Y - Origin.Y;
            if (Math.Abs(d) > 1e-7) return TryDim(w, axis == 0 ? 1 : 2, new object[] { "origin", p.P }, new double[] { (p.X + Origin.X) / 2, (p.Y + Origin.Y) / 2 }, group, what, hint);
            return axis == 0 ? TryRel(w, "sgVERTICALPOINTS2D", new int[] { 26 }, group, what, hint, "origin", p.P) : TryRel(w, "sgHORIZONTALPOINTS2D", new int[] { 25 }, group, what, hint, "origin", p.P);
        }

        // Relation trials SOLIDWORKS accepted although they removed nothing (a redundant relation is accepted silently): with the sketch fully
        // defined, a relation whose removal leaves it fully defined was not needed.
        void Prune(Walk w)
        {
            if (!w.Done()) return;
            for (int i = w.Kept.Count - 1; i >= 0; i--)
            {
                Trial t = w.Kept[i]; if (t.Keys == null) continue;
                DeleteKeys(t.Keys);
                if (S.GetConstrainedStatus() == 3) { w.Kept.RemoveAt(i); continue; }
                List<string> before = Keys(); SelectRaw(t.Ents); Doc.SketchAddConstraints(t.Sg); Doc.ClearSelection2(true);
                t.Keys = Minus(Keys(), before);
                if (t.Keys.Count == 0) Ctx.Fail("Missing: could not put back the trial relation for " + t.Dof.What);
            }
        }

        // ------------------------------------------------ words: what a point is, and what decision might hold it
        string PointWhat(Raw r, RawPt p)
        {
            string at = p.Id + " (" + Ctx.N(p.X) + ", " + Ctx.N(p.Y) + ")";
            List<string> roles = new List<string>();
            foreach (RawSeg s in r.Segs)
            {
                if (s.C == p) roles.Add("the centre of " + s.Id);
                else if (s.A == p || s.B == p) roles.Add((IsArc(s) ? "an end of arc " : "an end of ") + s.Id);
            }
            return roles.Count == 0 ? "point " + at : at + ", " + string.Join(" and ", roles.Take(3).ToArray());
        }

        string PointHint(Raw r, RawPt p)
        {
            RawSeg arcEnd = r.Segs.FirstOrDefault(s => IsArc(s) && (s.A == p || s.B == p));
            RawSeg centreOf = r.Segs.FirstOrDefault(s => s.C == p);
            List<RawSeg> lineEnds = r.Segs.Where(s => s.Type == 0 && (s.A == p || s.B == p)).ToList();
            if (arcEnd != null)
            {
                RawSeg other = r.Segs.FirstOrDefault(s => s != arcEnd && (s.A == p || s.B == p));
                return "does " + arcEnd.Id + " run smoothly into " + (other == null ? "its neighbour" : other.Id) + "? s.Tangent; is it a half or quarter round? s.Horizontal / s.Vertical(<centre>, <end>); " +
                       "a sweep angle that is a design value is an angle to a datum line; do not dimension to a tangent point (it moves with the radius)";
            }
            if (centreOf != null && IsCircle(centreOf))
                return "where does this hole or round belong? on the origin (s.Coincident), concentric with another (s.Concentric), in a row with another centre (s.Horizontal / s.Vertical(c1.Center, c2.Center)), " +
                       "symmetric about a centre line, or located from the datum it works against (origin, centre line, model edge) with DistH / DistV / Dist";
            if (centreOf != null) return "is " + centreOf.Id + " concentric with another arc or a model circle, or level with one of its ends? otherwise locate the centre from a datum";
            if (lineEnds.Count > 0)
            {
                string ids = string.Join(" / ", lineEnds.Select(s => s.Id).ToArray());
                return "is " + ids + " horizontal, vertical, parallel, perpendicular or collinear with something by intent (a relation), or does this end sit on another entity (s.Coincident)? " +
                       "if it is a size or location, dimension it from the datum the design measures from";
            }
            return "relate it (on a line or circle, symmetric about a centre line) or locate it from a datum";
        }

        string LocateHint(int axis, RawPt anchor, double lo, double hi, bool face)
        {
            double o = axis == 0 ? Origin.X : Origin.Y, a = axis == 0 ? anchor.X : anchor.Y;
            string dir = axis == 0 ? "vertical" : "horizontal", h = axis == 0 ? "DistH" : "DistV";
            string s;
            if (lo < hi && Math.Abs((lo + hi) / 2 - o) < 1e-6) s = "it is centred on the origin's " + dir + " axis: if that is the intent, hold it centred (s.Midpoint(s.Origin, <line across it>), a CenterRect centre on the origin, or s.Symmetric about a centre line), not a dimension to one side";
            else if (Math.Abs(a - o) < 1e-7) s = anchor.Id + " is in line with the origin: s." + (axis == 0 ? "Vertical" : "Horizontal") + "(s.Origin, " + anchor.Id + ") if it stays there by intent, or s.Coincident(" + anchor.Id + ", s.Origin) for a corner on the origin";
            else s = "locate it from the datum the design measures from: s.Coincident(<point>, s.Origin) if a corner or centre sits on the origin, else s." + h + "(s.Origin, <the point or edge that matters>, \"name\") (the mating edge or centre line, not an arbitrary corner)";
            if (face) s += "; on a face, a model edge is often the datum: s.Dist(<point>, s.Ref(edge), \"name\")";
            return s;
        }

        string SizeHint(RawSeg s, double v, string kind, Dictionary<string, double> pars)
        {
            string eq = null;
            if (pars != null) foreach (KeyValuePair<string, double> kv in pars) if (Math.Abs(kv.Value - v) < 1e-6) { eq = kv.Key; break; }
            string h;
            if (kind == "line") h = "a size: dimension what the design states (an overall width or height between opposite edges with s.Dist(edgeA, edgeB, \"name\"), or " + s.Id + "'s own length), or s.Equal(" + s.Id + ", <a line of the same size by intent>)";
            else if (kind == "arc") h = "s.Rad(" + s.Id + ", \"..._r\"), or s.Equal(" + s.Id + ", <an arc of the same size by intent>); a corner round is better as a Fillet feature (R10)";
            else h = "s.Dia(" + s.Id + ", \"..._d\") (holes are specified by diameter), or s.Equal(" + s.Id + ", <the matching holes>)";
            if (s.Construction) h = "a helper: give it a meaning (a bolt circle, a pattern frame, an axis) and size that, or tie it to the profile; " + h;
            if (eq != null) h += "; it equals parameter '" + eq + "' (" + Ctx.N(v) + "): .Bind(\"" + eq + "\") if it is that size by intent";
            return h;
        }
    }
}
