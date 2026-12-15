// Reading a sketch back in the library's vocabulary (docs/DESIGN.md D1, A6): entity ids as the Sk handles print them, relations by
// name, dimensions with their names, values, what they measure and their equation links. Used inside scripts (SkSketch.Report) and by
// sw-mcp.exe out of process (sw_inspect section sketch). Reads only: it never selects, opens or edits anything. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // ModelToSketchTransform as plain numbers: p_sketch = s * p_model * R + t (row vectors, metres), R orthonormal.
    public class SkXf
    {
        public readonly double[] A;
        public SkXf(ISketch sk)
        {
            MathTransform t = sk.ModelToSketchTransform as MathTransform; if (t == null) throw new __ScriptFail("the sketch has no transform");
            A = (double[])t.ArrayData;
        }
        double S { get { return A.Length > 12 && A[12] != 0 ? A[12] : 1.0; } }
        // A sketch point (mm) -> model point (mm).
        public double[] ToModel(double x, double y)
        {
            double v0 = (x / 1000.0 - A[9]) / S, v1 = (y / 1000.0 - A[10]) / S, v2 = (0 - A[11]) / S;
            double[] r = new double[3];
            for (int j = 0; j < 3; j++) r[j] = (v0 * A[3 * j] + v1 * A[3 * j + 1] + v2 * A[3 * j + 2]) * 1000.0;
            return r;
        }
        // A model point (mm) -> sketch point (mm); [2] is the distance off the sketch plane.
        public double[] FromModel(double x, double y, double z)
        {
            double[] p = { x / 1000.0, y / 1000.0, z / 1000.0 }; double[] r = new double[3];
            for (int k = 0; k < 3; k++) r[k] = (S * (p[0] * A[k] + p[1] * A[3 + k] + p[2] * A[6 + k]) + A[9 + k]) * 1000.0;
            return r;
        }
        // Model direction of the sketch's x axis (0), y axis (1) and normal (2).
        public double[] Axis(int k) { return new double[] { A[k], A[3 + k], A[6 + k] }; }
        public static string AxisName(double[] v)
        {
            string[] n = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(v[i]) - 1) < 1e-9) return (v[i] > 0 ? "+" : "-") + n[i];
            return "(" + Ctx.N(v[0]) + ", " + Ctx.N(v[1]) + ", " + Ctx.N(v[2]) + ")";
        }
        public string AxesText() { return "sketch x = model " + AxisName(Axis(0)) + ", sketch y = model " + AxisName(Axis(1)) + ", normal = model " + AxisName(Axis(2)) + "; mm"; }
    }

    public static class SkRead
    {
        public static string StatusName(int s)
        {
            switch (s)
            {
                case 2: return "UNDER DEFINED";
                case 3: return "FULLY DEFINED";
                case 4: return "OVER DEFINED";
                case 5: return "NO SOLUTION";
                case 6: return "INVALID SOLUTION";
                case 7: return "AUTOSOLVE OFF";
                default: return "STATUS UNKNOWN (" + s + ")";
            }
        }
        // ISketch.CheckFeatureUse's result (swSketchCheckFeatureStatus_e, read with sw_api_docs on this install), in plain words for the
        // results PROBES P13 and P34 saw, else the enum's own name. SOLIDWORKS fills the open and closed counts only when it returns 0
        // (P34), so a failing result is named, never counted.
        static readonly string[] CheckUseNames = { "OK", "EntXEnt", "EntXSelf", "EntUnspecBad", "ThreeEnts", "EmptySketch", "WrongOpen",
            "WrongManyContours", "ZeroLengthEnt", "ManyOpen", "NoOpen", "MixedContours", "CturXCtur", "DisjCturs", "OpenWantClosed",
            "ClosedWantOpen", "DoubleContainment", "MoreThanOneContour", "OneOpenContourExpected", "OneClosedContourExpected",
            "WantSingleOpenOrMultiClosedDisjoint", "NeedsAxis", "OpenOrUnclear", "ContourIntersectsCenterLine" };
        public static string CheckUseName(int r)
        {
            switch (r)
            {
                case 0: return "suits it";
                case 1: return "entities cross each other";
                case 4: return "three or more segments meet at one point";
                case 6: return "the profile is open";
                case 9: return "more than one open contour";
                case 11: return "open and closed contours mixed";
            }
            return r >= 0 && r < CheckUseNames.Length ? CheckUseNames[r] : r == -1 ? "UnknownError" : "result " + r;
        }
        static string EntityStatus(int s) { return s == 3 ? "" : s == 2 ? " [free]" : " [" + StatusName(s).ToLowerInvariant() + "]"; }

        static readonly Dictionary<int, string> RelNames = new Dictionary<int, string> {
            { 1, "distance" }, { 2, "angle" }, { 3, "radius" }, { 4, "horizontal" }, { 5, "vertical" }, { 6, "tangent" }, { 7, "parallel" },
            { 8, "perpendicular" }, { 9, "coincident" }, { 10, "concentric" }, { 11, "symmetric" }, { 12, "midpoint" }, { 13, "intersection" },
            { 14, "equal" }, { 15, "diameter" }, { 16, "offset edge" }, { 17, "FIXED" }, { 25, "horizontal points" }, { 26, "vertical points" },
            { 27, "collinear" }, { 28, "coradial" }, { 32, "convert entity" }, { 40, "pierce" }, { 42, "merged points" }, { 47, "sketch offset" },
            { 41, "double distance" }, { 44, "arc length" }, { 56, "intersection curve" }, { 57, "polygon" } };
        public static string RelName(int t) { string n; return RelNames.TryGetValue(t, out n) ? n : "relation type " + t; }
        // "horizontal" -> 4, as RelName prints them; also "relation type 57". -1 when unknown.
        public static int RelType(string kind)
        {
            string k = (kind ?? "").Trim().ToLowerInvariant(); if (k == "same length" || k == "equal length" || k == "equal radius") k = "equal"; if (k == "colinear") k = "collinear"; if (k == "fix") k = "fixed";
            foreach (KeyValuePair<int, string> kv in RelNames) if (kv.Value.ToLowerInvariant() == k) return kv.Key;
            int t; if (k.StartsWith("relation type ", StringComparison.Ordinal) && int.TryParse(k.Substring(14), out t)) return t;
            return -1;
        }

        public static string SegId(ISketchSegment s)
        {
            string p = "?";
            try
            {
                int t = s.GetType();
                if (t == 0) p = "L";
                else if (t == 1) { ISketchArc a = s as ISketchArc; p = a != null && a.IsCircle() == 1 ? "C" : "A"; }
                else if (t == 2) p = "E"; else if (t == 3) p = "S"; else if (t == 4) p = "T"; else if (t == 5) p = "B";
            }
            catch { }
            return p + Ctx.Ids(s.GetID());
        }
        public static string PtId(ISketchPoint p) { return "P" + Ctx.Ids(p.GetID()); }
        static string Xy(ISketchPoint p) { return "(" + Ctx.N(p.X * 1000) + ", " + Ctx.N(p.Y * 1000) + ")"; }

        // Equation links: short dimension name (lower case, "width@base profile") -> right-hand side.
        public static Dictionary<string, string> Links(IModelDoc2 doc)
        {
            Dictionary<string, string> r = new Dictionary<string, string>();
            IEquationMgr em = null; try { em = doc.GetEquationMgr() as IEquationMgr; } catch { }
            if (em == null) return r;
            int n = 0; try { n = em.GetCount(); } catch { }
            for (int i = 0; i < n; i++)
            {
                string q = null; try { q = em.get_Equation(i); } catch { }
                string lhs, rhs; if (q == null || !Par.SplitEquation(q, out lhs, out rhs)) continue;
                if (lhs.IndexOf('@') > 0) r[lhs.ToLowerInvariant()] = rhs;
            }
            return r;
        }

        // "width@Base profile@part.Part" -> "width@Base profile".
        public static string ShortName(string full)
        {
            if (full == null) return "";
            string[] p = full.Split('@'); return p.Length >= 3 ? p[0] + "@" + p[1] : full;
        }

        public static double DimValue(IDimension d, IDisplayDimension dd, out bool angle)
        {
            angle = false; int type = 0; try { type = d.GetType(); angle = type == 1 || (dd != null && dd.Type2 == 3); } catch { } // swDimensionParamType_e: 0 linear, 1 angular, 2 integer
            double v = double.NaN; try { v = ((double[])d.GetSystemValue3(1, null))[0]; } catch { }
            return type == 2 ? v : angle ? v * 180.0 / Math.PI : v * 1000.0;
        }

        // An entity outside the sketch: the origin, a plane, model geometry or another sketch's point.
        public static bool IsOutside(string id) { return id == "origin" || id.StartsWith("external", StringComparison.Ordinal) || id.StartsWith("plane", StringComparison.Ordinal) || id.StartsWith("axis", StringComparison.Ordinal) || id.StartsWith("model", StringComparison.Ordinal) || id.StartsWith("'", StringComparison.Ordinal); }

        // An entity of a relation or dimension. own: ids of the sketch's own points and segments; sketch: its feature name. Entities of
        // another sketch read "'Sketch name' L1.1", model geometry "model edge (L0.1)" / "model vertex (P0.2)" (PROBES P14: an edge or
        // vertex a face sketch refers to comes back as a sketch segment or point that belongs to no sketch).
        public static string EntityId(object e, HashSet<string> own, string sketch = null)
        {
            if (e == null) return "(none)";
            ISketchSegment s = e as ISketchSegment;
            if (s != null)
            {
                string id = SegId(s); if (own == null) return id;
                string other = null; try { other = OwnerName(s.GetSketch()); } catch { }
                if (other != null && sketch != null && !string.Equals(other, sketch, StringComparison.OrdinalIgnoreCase)) return "'" + other + "' " + id;
                return own.Contains(id) ? id : "model edge (" + id + ")";
            }
            ISketchPoint p = e as ISketchPoint;
            if (p != null)
            {
                string id = PtId(p); if (own != null && own.Contains(id)) return id;
                int t = -1; try { t = p.Type; } catch { }
                double z = 1; try { z = Math.Abs(p.X) + Math.Abs(p.Y) + Math.Abs(p.Z); } catch { }
                if (t == 8 || z < 1e-12) return "origin";
                if (own == null) return "external point " + id;
                string other = null; try { other = OwnerName(p.GetSketch()); } catch { }
                if (other != null && string.Equals(other, "Origin", StringComparison.OrdinalIgnoreCase)) return "origin";
                if (other != null && sketch != null && !string.Equals(other, sketch, StringComparison.OrdinalIgnoreCase)) return "'" + other + "' " + id;
                return "model vertex (" + id + ")";
            }
            IFeature f = e as IFeature; if (f != null) { try { return f.GetTypeName2() == "RefPlane" ? "plane '" + f.Name + "'" : "'" + f.Name + "'"; } catch { return "feature"; } }
            if (e is IEdge) return "model edge"; if (e is IVertex) return "model vertex"; if (e is IFace2) return "model face";
            return "other entity";
        }

        // A sketch dimension to a reference plane or axis reaches GetEntities as a hidden line of the sketch itself, just like one to a
        // model edge, so EntityId calls both "model edge (Lx.y)". The display dimension's annotation tells them apart: its attached
        // entities hold the plane or axis feature, or an IEdge (PROBES P76). Renames those ids in place, in order; ids stay as they are
        // when the annotation cannot be read.
        public static void DatumIds(IDisplayDimension dd, IList<string> ids)
        {
            if (dd == null || ids == null) return;
            List<string> datums = new List<string>();
            try
            {
                IAnnotation an = dd.GetAnnotation() as IAnnotation; object[] ae = an == null ? null : an.GetAttachedEntities3() as object[];
                if (ae != null) foreach (object o in ae)
                {
                    IFeature f = o as IFeature; if (f == null) { if (o is IEdge) datums.Add(null); continue; }
                    string t = f.GetTypeName2();
                    datums.Add(t == "RefPlane" ? "plane '" + f.Name + "'" : t == "RefAxis" ? "axis '" + f.Name + "'" : null);
                }
            }
            catch { return; }
            int k = 0;
            for (int i = 0; i < ids.Count && k < datums.Count; i++)
            {
                if (ids[i] == null || !ids[i].StartsWith("model edge (", StringComparison.Ordinal)) continue;
                if (datums[k] != null) ids[i] = datums[k];
                k++;
            }
        }

        static string OwnerName(object sketch) { try { IFeature f = sketch as IFeature; if (f != null) return f.Name; } catch { } return null; }

        // A relation by content (type and entity ids): COM identity of relation objects is not stable between two reads (PROBES P2).
        public static string RelKey(ISketchRelation r)
        {
            StringBuilder b = new StringBuilder(); b.Append(r.GetRelationType()).Append(':');
            object[] es = null; try { es = r.GetEntities() as object[]; } catch { }
            // A sketch point drawn at (0, 0) reads "origin" like the origin itself; the point's own id keeps two such relations apart
            // (two horizontal relations, origin to P1.1 and an arc centre at (0, 0) to P1.1, had one key and Missing's Prune deleted the
            // wrong one, PROBES P77b).
            if (es != null) foreach (object e in es)
            {
                string id = EntityId(e, null); ISketchPoint p = e as ISketchPoint;
                if (p != null && id == "origin") { try { id += "(" + PtId(p) + ")"; } catch { } }
                b.Append(id).Append(',');
            }
            return b.ToString();
        }

        // The whole read-back of one sketch feature. statusAlways: show every entity's own status, also when fully defined.
        public static List<string> Describe(IModelDoc2 doc, IFeature f, bool statusAlways)
        {
            List<string> o = new List<string>();
            ISketch sk = f.GetSpecificFeature2() as ISketch;
            if (sk == null) { o.Add("Sketch '" + f.Name + "': could not be read."); return o; }
            bool is3d = false; try { is3d = sk.Is3D(); } catch { }
            int st = 1; try { st = sk.GetConstrainedStatus(); } catch { }
            object[] segs = null; try { segs = sk.GetSketchSegments() as object[]; } catch { }
            object[] pts = null; try { pts = sk.GetSketchPoints2() as object[]; } catch { }
            object[] rels = null; try { rels = sk.RelationManager.GetRelations(0) as object[]; } catch { }
            HashSet<string> own = new HashSet<string>();
            if (pts != null) foreach (object po in pts) { try { own.Add(PtId((ISketchPoint)po)); } catch { } }
            if (segs != null) foreach (object so in segs) { try { own.Add(SegId((ISketchSegment)so)); } catch { } }
            // "P0.1 to P1.2" -> "L0.1" when the two points are the ends of one line (SOLIDWORKS stores a line's length that way)
            Dictionary<string, string> lineByEnds = new Dictionary<string, string>();
            if (segs != null) foreach (object so in segs)
            {
                try
                {
                    ISketchSegment s = so as ISketchSegment; if (s == null || s.GetType() != 0) continue; ISketchLine l = (ISketchLine)s;
                    string a = PtId((ISketchPoint)l.GetStartPoint2()), b = PtId((ISketchPoint)l.GetEndPoint2());
                    lineByEnds[a + " to " + b] = SegId(s); lineByEnds[b + " to " + a] = SegId(s);
                }
                catch { }
            }

            // relations that are dimensions -> what each dimension measures
            Dictionary<string, string> measured = new Dictionary<string, string>();
            List<ISketchRelation> plain = new List<ISketchRelation>();
            if (rels != null) foreach (object ro in rels)
            {
                ISketchRelation r = ro as ISketchRelation; if (r == null) continue;
                IDisplayDimension rdd = null; try { rdd = r.GetDisplayDimension() as IDisplayDimension; } catch { }
                if (rdd == null) { plain.Add(r); continue; }
                try
                {
                    IDimension rd = rdd.GetDimension2(0); object[] es = r.GetEntities() as object[]; List<string> ids = new List<string>();
                    if (es != null) foreach (object e in es) ids.Add(EntityId(e, own, f.Name));
                    DatumIds(rdd, ids);
                    measured[ShortName(rd.FullName).ToLowerInvariant()] = string.Join(" to ", ids.ToArray());
                }
                catch { }
            }
            HashSet<string> over = new HashSet<string>(), dangling = new HashSet<string>();
            try { object[] ov = sk.RelationManager.GetRelations(2) as object[]; if (ov != null) foreach (object x in ov) over.Add(RelKey((ISketchRelation)x)); } catch { }
            try { object[] dg = sk.RelationManager.GetRelations(1) as object[]; if (dg != null) foreach (object x in dg) dangling.Add(RelKey((ISketchRelation)x)); } catch { }

            // dimensions of the sketch feature
            Dictionary<string, string> links = Links(doc);
            List<string> dimLines = new List<string>(); bool tiedByDim = false;
            IDisplayDimension dd = null; try { dd = f.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
            int guard = 0;
            while (dd != null && guard++ < 5000)
            {
                try
                {
                    IDimension d = dd.GetDimension2(0);
                    if (d != null)
                    {
                        string sn = ShortName(d.FullName); bool ang; double v = DimValue(d, dd, out ang);
                        string what; measured.TryGetValue(sn.ToLowerInvariant(), out what);
                        if (what != null) foreach (string part in what.Split(new string[] { " to " }, StringSplitOptions.None)) if (IsOutside(part)) tiedByDim = true;
                        int ty = 0; try { ty = dd.Type2; } catch { }
                        string line; if (ty == 2 && what != null && lineByEnds.TryGetValue(what, out line)) what = line;
                        string kind = ty == 2 ? (what != null && what.IndexOf(" to ", StringComparison.Ordinal) < 0 ? "length of " : "distance ") : ty == 11 ? "horizontal distance " : ty == 12 ? "vertical distance " :
                            ty == 6 ? "diameter of " : ty == 5 ? "radius of " : ty == 3 ? "angle " : "";
                        string link; links.TryGetValue(sn.ToLowerInvariant(), out link);
                        int drv = 0; try { drv = d.DrivenState; } catch { }
                        string tail = link != null ? ", = " + link : drv == 1 ? ", reference (driven)" : "";
                        if (System.Text.RegularExpressions.Regex.IsMatch(sn, @"^(D|RD)\d+@")) tail += ", DEFAULT NAME";
                        dimLines.Add("    " + sn + " = " + Ctx.N(v) + (ang ? " deg" : " mm") + (what != null ? ", " + kind + what : "") + tail);
                    }
                }
                catch { }
                try { dd = f.GetNextDisplayDimension(dd) as IDisplayDimension; } catch { dd = null; }
            }

            string plane = "?"; List<string> users = new List<string>();
            try { object[] ps = f.GetParents() as object[]; if (ps != null) foreach (object x in ps) { IFeature pf = x as IFeature; if (pf == null) continue; plane = pf.GetTypeName2() == "RefPlane" ? pf.Name : "a face of " + pf.Name; break; } } catch { }
            try { object[] ch = f.GetChildren() as object[]; if (ch != null) foreach (object x in ch) { IFeature cf = x as IFeature; if (cf != null) users.Add(cf.Name + " [" + cf.GetTypeName2() + "]"); } } catch { }

            o.Add("Sketch '" + f.Name + "' (" + (is3d ? "3D" : "2D") + ", on " + plane + (users.Count > 0 ? ", used by " + string.Join(", ", users.ToArray()) : ", not used by a feature") + "): " +
                StatusName(st) + ", " + (segs == null ? 0 : segs.Length) + " segments, " + plain.Count + " relations, " + dimLines.Count + " dimensions.");
            if (!is3d) { try { o.Add("  " + new SkXf(sk).AxesText()); } catch { } }
            bool showSt = statusAlways || st != 3;

            o.Add("  entities:");
            HashSet<string> inSegs = new HashSet<string>();
            if (segs != null) foreach (object so in segs)
            {
                ISketchSegment s = so as ISketchSegment; if (s == null) continue;
                string line = "    " + SegId(s) + " ";
                try
                {
                    bool c = s.ConstructionGeometry, stDone = false; int t = s.GetType();
                    if (t == 0)
                    {
                        ISketchLine l = (ISketchLine)s; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
                        inSegs.Add(PtId(a)); inSegs.Add(PtId(b));
                        double len = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2)) * 1000;
                        line += (c ? "centerline " : "line ") + PtId(a) + " " + Xy(a) + (showSt ? EntityStatus(a.Status) : "") + " -> " + PtId(b) + " " + Xy(b) + (showSt ? EntityStatus(b.Status) : "") + ", length " + Ctx.N(len);
                    }
                    else if (t == 1)
                    {
                        ISketchArc a = (ISketchArc)s; ISketchPoint ctr = (ISketchPoint)a.GetCenterPoint2(); inSegs.Add(PtId(ctr)); double r = a.GetRadius() * 1000;
                        if (a.IsCircle() == 1) line += (c ? "construction " : "") + "circle center " + PtId(ctr) + " " + Xy(ctr) + (showSt ? EntityStatus(ctr.Status) : "") + ", diameter " + Ctx.N(2 * r);
                        else
                        {
                            ISketchPoint p1 = (ISketchPoint)a.GetStartPoint2(), p2 = (ISketchPoint)a.GetEndPoint2(); inSegs.Add(PtId(p1)); inSegs.Add(PtId(p2));
                            line += (c ? "construction " : "") + "arc center " + PtId(ctr) + " " + Xy(ctr) + ", radius " + Ctx.N(r) + (showSt ? EntityStatus(s.Status) : "") + ", from " + PtId(p1) + " " + Xy(p1) + (showSt ? EntityStatus(p1.Status) : "") + " to " + PtId(p2) + " " + Xy(p2) + (showSt ? EntityStatus(p2.Status) : "");
                            stDone = true;
                        }
                    }
                    else line += (t == 2 ? "ellipse" : t == 3 ? "spline" : t == 4 ? "text" : t == 5 ? "parabola" : "segment type " + t) + (c ? " (construction)" : "");
                    if (showSt && !stDone) line += EntityStatus(s.Status);   // an arc has its own after its radius (P33)
                }
                catch (Exception e) { line += "(unreadable: " + e.GetType().Name + ")"; }
                o.Add(line);
            }
            if (pts != null) foreach (object po in pts)
            {
                ISketchPoint p = po as ISketchPoint; if (p == null) continue; string id = PtId(p); if (inSegs.Contains(id)) continue;
                o.Add("    " + id + " point " + Xy(p) + (showSt ? EntityStatus(p.Status) : ""));
            }

            o.Add("  relations:");
            bool tied = tiedByDim;
            foreach (ISketchRelation r in plain)
            {
                try
                {
                    int t = r.GetRelationType(); object[] es = r.GetEntities() as object[]; List<string> ids = new List<string>();
                    if (es != null) foreach (object e in es) { string id = EntityId(e, own, f.Name); ids.Add(id); if (IsOutside(id)) tied = true; }
                    string k = RelKey(r);
                    o.Add("    " + RelName(t) + " " + string.Join(" ", ids.ToArray()) + (over.Contains(k) ? " [OVER DEFINING]" : "") + (dangling.Contains(k) ? " [DANGLING]" : ""));
                }
                catch { o.Add("    (unreadable relation)"); }
            }
            if (plain.Count == 0) o.Add("    (none)");
            o.Add("  dimensions:");
            o.AddRange(dimLines); if (dimLines.Count == 0) o.Add("    (none)");
            if (!tied) o.Add("  NOT TIED to the origin or model geometry: nothing fixes where this sketch sits.");
            string waiver = Waiver(doc, f.Name); if (waiver != null) o.Add("  waiver: " + waiver);
            return o;
        }

        // An accepted exception stored in the part (custom property swmcp_waiver:<sketch>), or null.
        public static string Waiver(IModelDoc2 doc, string sketch)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); if (pm == null) return null;
                string val, res; bool was; int r = pm.Get5("swmcp_waiver:" + sketch, false, out val, out res, out was);
                return string.IsNullOrEmpty(val) ? null : val;
            }
            catch { return null; }
        }
    }
}
