// Reading a feature back as one line (docs/DESIGN.md D2, PROBES P19): its sketch and plane, end condition and direction, and its own
// dimensions with names, values and parameter links, for sw_inspect "features" and, later, the outline (D4). C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        // Short dimension name ("depth@Plate") -> the right-hand side of its equation, comment dropped.
        public static Dictionary<string, string> DimLinks()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IEquationMgr m = Ctx.Model().GetEquationMgr(); int n = m == null ? 0 : m.GetCount();
            for (int i = 0; i < n; i++)
            {
                string l, rhs; if (!Par.SplitEquation(m.get_Equation(i), out l, out rhs) || l.IndexOf('@') < 0) continue;
                r[l] = StripComment(rhs);
            }
            return r;
        }

        static string StripComment(string rhs)
        {
            bool q = false;
            for (int i = 0; i < rhs.Length; i++) { if (rhs[i] == '"') q = !q; else if (rhs[i] == '\'' && !q) return rhs.Substring(0, i).Trim(); }
            return rhs.Trim();
        }

        static string ShortDim(string full) { string[] p = full.Split('@'); return p.Length >= 2 ? p[0] + "@" + p[1] : full; }

        static string OwnDimText(OwnDim d, Dictionary<string, string> links)
        {
            string sn = ShortDim(d.D.FullName), link; int drv = 0; try { drv = d.D.DrivenState; } catch { }
            string unit = d.Kind == 0 ? " mm" : d.Kind == 1 ? " deg" : "";
            return sn + " = " + Ctx.N(d.V) + unit + (links != null && links.TryGetValue(sn, out link) ? " = " + link : drv == 1 ? " (reference)" : "");
        }

        static string SketchPlace(IFeature sk)
        {
            foreach (IFeature p in Related(sk, false))
            {
                string t = p.GetTypeName2(); if (t == "OriginProfileFeature") continue;
                return t == "RefPlane" ? p.Name : "a face of " + p.Name;
            }
            return "?";
        }

        static string ExtrudeText(IExtrudeFeatureData2 x)
        {
            int e1 = x.GetEndCondition(true); string t = EndName(e1);
            if (x.BothDirections) { int e2 = x.GetEndCondition(false); t = e1 == 1 && e2 == 1 ? EndName(9) : t + ", direction 2 " + EndName(e2); }
            if (x.ReverseDirection) t += ", reversed";
            try { if (x.GetDraftWhileExtruding(true)) t += ", draft " + Ctx.N(x.GetDraftAngle(true) * 180 / Math.PI) + " deg" + (x.GetDraftOutward(true) ? " outward" : ""); } catch { }
            try { if (x.IsThinFeature()) t += ", thin"; } catch { }
            return t;
        }

        static string RevolveText(IRevolveFeatureData2 x)
        {
            string t; switch (x.Type) { case 1: t = "mid plane"; break; case 2: t = "two directions"; break; default: t = "one direction"; break; }
            if (x.ReverseDirection) t += ", reversed";
            try { if (x.IsThinFeature()) t += ", thin"; } catch { }
            return t;
        }

        // SOLIDWORKS returns parents and children in no stable order; feature ids grow with creation, which is tree order unless
        // features were reordered.
        static List<IFeature> TreeOrder(IEnumerable<IFeature> fs)
        {
            return fs.OrderBy(x => { try { return x.GetID(); } catch { return int.MaxValue; } }).ToList();
        }

        static string Edges(int n) { return n <= 0 ? null : n + (n == 1 ? " edge" : " edges"); }

        // One line after "name [type]": what the feature is made from and how. Parents and children with depends.
        public static string Describe(IFeature f, Dictionary<string, string> links = null, bool depends = false)
        {
            if (links == null) links = DimLinks();
            string type = f.GetTypeName2(); List<string> parts = new List<string>();
            if (type == "ProfileFeature" || type == "3DProfileFeature")
            {
                int st = 0; try { st = ((ISketch)f.GetSpecificFeature2()).GetConstrainedStatus(); } catch { }
                parts.Add((type == "3DProfileFeature" ? "3D" : "on " + SketchPlace(f)) + ", " + SkRead.StatusName(st));
                List<IFeature> users = TreeOrder(Related(f, true));
                parts.Add(users.Count == 0 ? "not used by a feature" : "used by " + Names(users));
            }
            else
            {
                IFeature sk = Related(f, false).FirstOrDefault(p => p.GetTypeName2() == "ProfileFeature" || p.GetTypeName2() == "3DProfileFeature");
                if (sk != null) parts.Add("sketch '" + sk.Name + "' on " + SketchPlace(sk));
                string how = null;
                try
                {
                    object def = type == "RefPlane" || type == "RefAxis" ? null : f.GetDefinition();
                    IExtrudeFeatureData2 ex = def as IExtrudeFeatureData2; IRevolveFeatureData2 rv = def as IRevolveFeatureData2;
                    ISimpleFilletFeatureData2 fi = def as ISimpleFilletFeatureData2; IChamferFeatureData2 ch = def as IChamferFeatureData2;
                    if (ex != null) how = ExtrudeText(ex);
                    else if (rv != null) how = RevolveText(rv);
                    else if (fi != null) how = Edges(fi.GetEdgeCount());
                    else if (ch != null) how = Edges(ch.GetEdgeCount());
                }
                catch { }
                if (type == "RefPlane") how = PlaneText(f);
                if (type == "RefAxis") { try { how = "axis " + AxisWhere(((IRefAxis)f.GetSpecificFeature2()).GetRefAxisParams() as double[]); } catch { } }
                if (!string.IsNullOrEmpty(how)) parts.Add(how);
            }
            List<OwnDim> dims = Dims(f);
            if (type == "ProfileFeature" || type == "3DProfileFeature") { if (dims.Count > 0) parts.Add(dims.Count + (dims.Count == 1 ? " dimension" : " dimensions")); }
            else foreach (OwnDim d in dims) parts.Add(OwnDimText(d, links));
            if (depends && type != "ProfileFeature" && type != "3DProfileFeature")
            {
                List<IFeature> ps = TreeOrder(Related(f, false).Where(p => p.GetTypeName2() != "OriginProfileFeature")), cs = TreeOrder(Related(f, true));
                if (ps.Count > 0) parts.Add("uses " + Names(ps));
                if (cs.Count > 0) parts.Add("used by " + Names(cs));
            }
            return string.Join("; ", parts.Where(x => !string.IsNullOrEmpty(x)).ToArray());
        }
    }
}
