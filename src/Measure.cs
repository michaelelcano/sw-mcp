// Measured state of the active document: what every mutating tool reports before and after.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwMcp
{
    public class Snap
    {
        public string Title = "", Path = "", Config = "";
        public int Type, Stamp, SolidBodies, SheetBodies, Faces, Components, Sheets, Views, DrawingDims;
        public bool Dirty, HasMass;
        public int LengthUnit;   // swLengthUnit_e of the document (0 = mm); -1 when it could not be read
        public double Volume, Area, Mass; // mm3, mm2, g
        public double[] Box;              // mm, 6 values
        public List<string> Features = new List<string>();   // "Name [Type]"
        public List<int> Ids = new List<int>();               // IFeature.GetID() of each entry in Features (0 if unreadable)
        public List<string> Problems = new List<string>();   // rebuild errors and warnings
        public List<string> LooseSketches = new List<string>(); // sketches that are not fully defined
        public List<string> LooseKeys = new List<string>();     // per LooseSketches entry: "#<id> <status>" (the name when the id is unreadable)
        public int SketchCount;
        public List<string> Equations;                        // equation texts in order (parts and assemblies); null if unreadable
        public bool EqLinked; public string EqFile;           // IEquationMgr.LinkToFile and FilePath (Par.Link; the rollback puts them back)
    }

    public static class Measure
    {
        public static string N(double v) { return v.ToString(Math.Abs(v) >= 100 ? "0.##" : "0.####", CultureInfo.InvariantCulture); }
        public static string TypeName(int t) { return t == 1 ? "part" : t == 2 ? "assembly" : t == 3 ? "drawing" : "type " + t; }
        // one spelling with D5a's "UNDER DEFINED" (PROBES P1 rerun: a new sketch read both ways in one result)
        static readonly string[] Constraint = { "?", "unknown", "UNDER DEFINED", "fully defined", "OVER DEFINED", "NO SOLUTION", "INVALID SOLUTION", "autosolve off" };
        public static string ConstraintName(int s) { return s >= 0 && s < Constraint.Length ? Constraint[s] : "status " + s; }
        public static string ErrorName(int code)
        {
            string n = Enum.GetName(typeof(swFeatureError_e), code); return n == null ? "error " + code : n.Replace("swFeatureError", "");
        }

        public static bool Hidden(string type)
        {
            return type.EndsWith("Folder") || type == "DetailCabinet" || type == "AmbientLight" || type == "DirectionLight" || type == "SpotLight" || type == "PointLight"
                || type == "HistoryFolder" || type == "SensorFolder" || type == "MaterialFolder" || type == "EnvFolder" || type == "InkMarkupFolder";
        }

        public delegate void Visit(IFeature f, int depth);
        public static void Walk(IModelDoc2 doc, Visit v)
        {
            HashSet<int> seen = new HashSet<int>();
            IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000) { WalkOne(f, 0, v, seen); f = f.GetNextFeature() as IFeature; }
        }
        static void WalkOne(IFeature f, int depth, Visit v, HashSet<int> seen)
        {
            int id = 0; try { id = f.GetID(); } catch { }
            if (id != 0 && !seen.Add(id)) return;
            v(f, depth);
            IFeature s = f.GetFirstSubFeature() as IFeature; int guard = 0;
            while (s != null && guard++ < 5000) { WalkOne(s, depth + 1, v, seen); s = s.GetNextSubFeature() as IFeature; }
        }

        public static Snap Take(IModelDoc2 doc)
        {
            if (doc == null) return null;
            Snap s = new Snap();
            s.Title = doc.GetTitle(); s.Path = doc.GetPathName(); s.Type = doc.GetType(); s.Dirty = doc.GetSaveFlag();
            try { s.Stamp = doc.GetUpdateStamp(); } catch { }
            try { s.LengthUnit = doc.Extension.GetUserPreferenceInteger((int)SolidWorks.Interop.swconst.swUserPreferenceIntegerValue_e.swUnitsLinear, 0); } catch { s.LengthUnit = -1; }
            try { IConfiguration c = doc.ConfigurationManager.ActiveConfiguration; if (c != null) s.Config = c.Name; } catch { }

            // R24: a sketch kept as drawn (Rough.Keep, custom property swmcp_rough:<name>) is under defined on purpose: not listed as loose
            // (PROBES P35: right after Rough.Keep the result said "Sketches not fully defined (new): Rough rib")
            HashSet<string> rough = s.Type == 1 ? SwLib.Rules.RoughSketches(doc) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Walk(doc, delegate(IFeature f, int depth)
            {
                string type = f.GetTypeName2();
                if (Hidden(type)) return;
                s.Features.Add(f.Name + " [" + type + "]");
                int id = 0; try { id = f.GetID(); } catch { } s.Ids.Add(id);
                if (type == "ProfileFeature" || type == "3DProfileFeature")
                {
                    s.SketchCount++;
                    try { ISketch sk = f.GetSpecificFeature2() as ISketch; if (sk != null) { int st = sk.GetConstrainedStatus(); if (st != 3 && !rough.Contains(f.Name)) { s.LooseSketches.Add(f.Name + " " + ConstraintName(st)); s.LooseKeys.Add((id != 0 ? "#" + id.ToString(CultureInfo.InvariantCulture) : f.Name) + " " + ConstraintName(st)); } } } catch { }
                }
            });

            try
            {
                object feats, codes, warns;
                if (doc.Extension.GetWhatsWrongCount() > 0 && doc.Extension.GetWhatsWrong(out feats, out codes, out warns))
                {
                    object[] fa = feats as object[]; int[] ca = codes as int[]; bool[] wa = warns as bool[];
                    for (int i = 0; fa != null && i < fa.Length; i++)
                    {
                        IFeature f = fa[i] as IFeature;
                        s.Problems.Add((wa != null && i < wa.Length && wa[i] ? "warning " : "ERROR ") + (f != null ? f.Name : "?") + ": " + (ca != null && i < ca.Length ? ErrorName(ca[i]) : "?"));
                    }
                }
            }
            catch { }

            if (s.Type == 1)
            {
                IPartDoc p = (IPartDoc)doc;
                object[] solids = p.GetBodies2(0, true) as object[]; object[] sheets = p.GetBodies2(1, true) as object[];
                s.SolidBodies = solids == null ? 0 : solids.Length; s.SheetBodies = sheets == null ? 0 : sheets.Length;
                if (solids != null) foreach (object o in solids) { try { s.Faces += ((IBody2)o).GetFaceCount(); } catch { } }
                if (s.SolidBodies > 0) s.Box = BodyBox(solids);
                if (s.SolidBodies > 0 && s.Box == null) { try { double[] b = p.GetPartBox(true) as double[]; if (b != null && b.Length == 6) { s.Box = new double[6]; for (int i = 0; i < 6; i++) s.Box[i] = b[i] * 1000.0; } } catch { } }
            }
            else if (s.Type == 2) { try { s.Components = ((IAssemblyDoc)doc).GetComponentCount(false); } catch { } }
            if (s.Type == 1 || s.Type == 2) s.Equations = Equations(doc);
            if (s.Type == 1 || s.Type == 2) { try { IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em != null) { s.EqLinked = em.LinkToFile; s.EqFile = em.FilePath; } } catch { } }
            else if (s.Type == 3)
            {
                try
                {
                    IDrawingDoc d = (IDrawingDoc)doc; s.Sheets = d.GetSheetCount();
                    string[] names = d.GetSheetNames() as string[];
                    if (names != null) foreach (string n in names)
                    {
                        ISheet sh = d.get_Sheet(n); object[] vs = sh == null ? null : sh.GetViews() as object[];
                        if (vs != null) foreach (object o in vs) { s.Views++; try { s.DrawingDims += ((IView)o).GetDisplayDimensionCount(); } catch { } }
                    }
                }
                catch { }
            }
            if ((s.Type == 1 && s.SolidBodies > 0) || (s.Type == 2 && s.Components > 0))
            {
                try
                {
                    IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2;
                    if (m != null) { m.UseSystemUnits = true; s.Volume = m.Volume * 1e9; s.Area = m.SurfaceArea * 1e6; s.Mass = m.Mass * 1000.0; s.HasMass = true; }
                }
                catch { }
            }
            return s;
        }

        // [x0, y0, z0, x1, y1, z1] in mm of the given solid bodies: the union of each body's six extreme points (exact; DESIGN K2, I2), or of
        // GetBodyBox for a body whose extreme points cannot be read; null when no body gives a box. IPartDoc.GetPartBox is approximate
        // and counts visible sketches (the user's rough sketch stays visible until adopted), so Take uses it only when this gives nothing.
        public static double[] BodyBox(object[] solids)
        {
            if (solids == null || solids.Length == 0) return null;
            double[] u = null;
            foreach (object o in solids)
            {
                IBody2 b = o as IBody2; if (b == null) continue;
                double[] e = new double[6]; bool exact = true;
                for (int i = 0; i < 3 && exact; i++)
                    for (int sg = 0; sg < 2 && exact; sg++)
                    {
                        double[] dir = new double[3]; dir[i] = sg == 0 ? -1 : 1; double x, y, z; bool got;
                        try { got = b.GetExtremePoint(dir[0], dir[1], dir[2], out x, out y, out z); } catch { got = false; x = y = z = 0; }
                        if (!got) { exact = false; break; }
                        double[] pt = { x * 1000.0, y * 1000.0, z * 1000.0 }; e[sg == 0 ? i : i + 3] = pt[i];
                    }
                if (!exact)
                {
                    double[] bb = null; try { bb = b.GetBodyBox() as double[]; } catch { }
                    if (bb == null || bb.Length < 6) continue;
                    for (int i = 0; i < 6; i++) e[i] = bb[i] * 1000.0;
                }
                if (u == null) { u = e; continue; }
                for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], e[i]); u[i + 3] = Math.Max(u[i + 3], e[i + 3]); }
            }
            return u;
        }

        // E2's tolerance floor for a volume (mm3) or an area (mm2): below it a difference is measurement noise, not a change (DESIGN E2, K2).
        public static double Floor(double v) { return Math.Max(0.02, 2.5e-6 * Math.Abs(v)); }

        public static List<string> Equations(IModelDoc2 doc)
        {
            try
            {
                IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return null;
                List<string> r = new List<string>(); int n = em.GetCount();
                for (int i = 0; i < n; i++) r.Add(em.get_Equation(i) ?? "");
                return r;
            }
            catch { return null; }
        }

        // "2 added, 1 changed, 0 removed" between two equation lists, or null when they are the same.
        // An equation as SOLIDWORKS means it: '"w"= 120mm' after a reopen is '"w" = 120mm' as written (2026-12-11, t11), so spacing
        // around the '=' and runs of blanks do not count as a change.
        public static string EqKey(string e)
        {
            if (e == null) return null; string l, r;
            if (!SwLib.Par.SplitEquation(e, out l, out r)) return System.Text.RegularExpressions.Regex.Replace(e.Trim(), @"\s+", " ");
            return "\"" + l + "\" = " + System.Text.RegularExpressions.Regex.Replace(r.Trim(), @"\s+", " ");
        }

        public static string EquationChange(List<string> b0, List<string> a0)
        {
            if (b0 == null || a0 == null) return null;
            List<string> b = b0.ConvertAll(EqKey), a = a0.ConvertAll(EqKey);
            List<string> rest = new List<string>(b); int added = 0;
            foreach (string e in a) if (!rest.Remove(e)) added++;
            if (added == 0 && rest.Count == 0) { for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return "equations reordered"; return null; }
            int changed = Math.Min(added, rest.Count);
            return "equations " + b.Count + " -> " + a.Count + " (" + (added - changed) + " added, " + changed + " changed, " + (rest.Count - changed) + " removed)";
        }

        public static string BoxText(double[] b)
        {
            if (b == null) return "none";
            return N(b[3] - b[0]) + " x " + N(b[4] - b[1]) + " x " + N(b[5] - b[2]) + " mm, from (" + N(b[0]) + ", " + N(b[1]) + ", " + N(b[2]) + ") to (" + N(b[3]) + ", " + N(b[4]) + ", " + N(b[5]) + ")";
        }

        public static string UnitName(int lengthUnit)
        {
            string n = Enum.GetName(typeof(SolidWorks.Interop.swconst.swLengthUnit_e), lengthUnit);
            return n == null ? "unit " + lengthUnit : n.StartsWith("sw", StringComparison.Ordinal) ? n.Substring(2).ToLowerInvariant() : n;
        }

        public static string Describe(Snap s)
        {
            if (s == null) return "No document is open.";
            StringBuilder sb = new StringBuilder();
            sb.Append(s.Title + " (" + TypeName(s.Type) + (s.Config != "" ? ", config " + s.Config : "") + ", " + (s.Dirty ? "unsaved changes" : string.IsNullOrEmpty(s.Path) ? "never saved" : "saved") + ")\n");
            if (s.Type == 1)
            {
                sb.Append("  bodies: " + s.SolidBodies + " solid" + (s.SheetBodies > 0 ? ", " + s.SheetBodies + " surface" : "") + ", " + s.Faces + " faces\n");
                if (s.HasMass) sb.Append("  volume " + N(s.Volume) + " mm3, surface " + N(s.Area) + " mm2, mass " + N(s.Mass) + " g\n");
                sb.Append("  bounding box: " + BoxText(s.Box) + "\n");
            }
            else if (s.Type == 2) { sb.Append("  components: " + s.Components + (s.HasMass ? ", mass " + N(s.Mass) + " g, volume " + N(s.Volume) + " mm3" : "") + "\n"); }
            else if (s.Type == 3) sb.Append("  sheets: " + s.Sheets + ", views: " + s.Views + ", dimensions shown: " + s.DrawingDims + "\n");
            if (s.Type != 3) sb.Append("  features: " + s.Features.Count + ", sketches: " + s.SketchCount + (s.LooseSketches.Count > 0 ? " (" + s.LooseSketches.Count + " not fully defined: " + string.Join("; ", s.LooseSketches.ToArray()) + ")" : s.SketchCount > 0 ? " (all fully defined)" : "") + "\n");
            sb.Append("  rebuild problems: " + (s.Problems.Count == 0 ? "none" : string.Join("; ", s.Problems.ToArray())) + "\n");
            if (s.Type != 3 && s.LengthUnit > 0)
                sb.Append("  UNITS: this document's length unit is " + UnitName(s.LengthUnit) + ", not mm. The library's parameters are written and read in mm (DESIGN Z1): on a document this server made, sw_session {\"action\": \"units_mm\"} sets MMGS; geometry does not move.\n");
            return sb.ToString();
        }

        static string Ch(string label, double b, double a, string unit)
        {
            if (Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(b))) return null;
            return label + " " + N(b) + " -> " + N(a) + " " + unit + " (" + (a >= b ? "+" : "") + N(a - b) + ")";
        }

        // What changed between two snapshots of the active document.
        public static string Delta(Snap b, Snap a) { return Delta(b, a, b != null && a != null && b.Title == a.Title); }
        public static string Delta(Snap b, Snap a, bool sameDocument)
        {
            if (a == null) return b == null ? "No document is open." : "No document is open now (was " + b.Title + ").";
            if (b == null || !sameDocument) return "Active document is now: " + Describe(a);
            bool geometry;
            StringBuilder sb = new StringBuilder();
            sb.Append(Change(b, a, false, out geometry));
            sb.Append("\n" + NowLine(a));
            List<string> newProblems = new List<string>(); HashSet<string> bp = new HashSet<string>(b.Problems);
            foreach (string p in a.Problems) if (!bp.Contains(p)) newProblems.Add(p);
            if (newProblems.Count > 0) sb.Append("\nNEW REBUILD PROBLEMS: " + string.Join("; ", newProblems.ToArray()));
            else if (a.Problems.Count > 0) sb.Append("\nRebuild problems (already present before): " + string.Join("; ", a.Problems.ToArray()));
            else sb.Append("\nRebuild problems: none.");
            string loose = NewLooseSketches(b, a); if (loose != null) sb.Append("\n" + loose);
            if (a.Dirty && !b.Dirty) sb.Append("\nThe document now has unsaved changes.");
            return sb.ToString();
        }

        // "Now: 1 solid bodies, volume ... mm3, bounding box ...; 12 features."
        public static string NowLine(Snap a)
        {
            return "Now: " + (a.Type == 1 ? a.SolidBodies + " solid bodies, " + (a.HasMass ? "volume " + N(a.Volume) + " mm3, " : "") + "bounding box " + BoxText(a.Box) : a.Type == 3 ? a.Sheets + " sheets, " + a.Views + " views, " + a.DrawingDims + " dimensions" : a.Components + " components") + (a.Type == 3 ? "." : "; " + a.Features.Count + " features.");
        }

        // "Sketches not fully defined (new): ..." or null.
        public static string NewLooseSketches(Snap b, Snap a)
        {
            if (a.Type == 3) return null;
            // by sketch id and status (P32: a renamed sketch is not a new one)
            HashSet<string> bl = new HashSet<string>(b.LooseKeys); List<string> newLoose = new List<string>();
            for (int i = 0; i < a.LooseSketches.Count && i < a.LooseKeys.Count; i++) if (!bl.Contains(a.LooseKeys[i])) newLoose.Add(a.LooseSketches[i]);
            return newLoose.Count > 0 ? "Sketches not fully defined (new): " + string.Join("; ", newLoose.ToArray()) : null;
        }

        // The "Measured change: ..." line. With floor (the light result, DESIGN K2), a volume or area difference within E2's floor is
        // noise and counts as no change. geometry: something other than equations, title or configuration changed (bodies, faces,
        // volume, area, box, components, sheets, views, features added or removed).
        public static string Change(Snap b, Snap a, bool floor, out bool geometry)
        {
            List<string> c = new List<string>();
            if (b.SolidBodies != a.SolidBodies) c.Add("solid bodies " + b.SolidBodies + " -> " + a.SolidBodies);
            if (b.SheetBodies != a.SheetBodies) c.Add("surface bodies " + b.SheetBodies + " -> " + a.SheetBodies);
            if (b.Faces != a.Faces) c.Add("faces " + b.Faces + " -> " + a.Faces);
            string x; double noise = 0;
            bool volSame = floor && Math.Abs(a.Volume - b.Volume) <= Floor(Math.Max(Math.Abs(a.Volume), Math.Abs(b.Volume)));
            bool areaSame = floor && Math.Abs(a.Area - b.Area) <= Floor(Math.Max(Math.Abs(a.Area), Math.Abs(b.Area)));
            if (volSame) noise = Math.Abs(a.Volume - b.Volume);
            if (!volSame && (x = Ch("volume", b.Volume, a.Volume, "mm3")) != null) c.Add(x);
            if (!areaSame && (x = Ch("surface", b.Area, a.Area, "mm2")) != null) c.Add(x);
            // mass follows the volume, except when the density changed (a material change shows with the volume unchanged)
            if ((x = Ch("mass", b.Mass, a.Mass, "g")) != null && (!volSame || Math.Abs(a.Mass - b.Mass) > 1e-5 * Math.Max(1, Math.Abs(b.Mass)))) c.Add(x);
            string bb = BoxText(b.Box), ab = BoxText(a.Box); if (bb != ab) c.Add("bounding box " + bb + " -> " + ab);
            if (b.Components != a.Components) c.Add("components " + b.Components + " -> " + a.Components);
            if (b.Sheets != a.Sheets) c.Add("sheets " + b.Sheets + " -> " + a.Sheets);
            if (b.Views != a.Views) c.Add("views " + b.Views + " -> " + a.Views);
            if (b.DrawingDims != a.DrawingDims) c.Add("dimensions shown " + b.DrawingDims + " -> " + a.DrawingDims);
            // features by IFeature.GetID (P32, P24, P35: it survives a rename), by "Name [Type]" only where the id is unreadable: a rename
            // is not a feature added and another removed. Change is only called on two snapshots of one document (Delta checks
            // sameDocument, Light.Result the title).
            List<string> added = new List<string>(), removed = new List<string>(), renamed = new List<string>();
            Dictionary<int, string> bi = IdMap(b), ai = IdMap(a);
            HashSet<string> bs = new HashSet<string>(b.Features), asx = new HashSet<string>(a.Features);
            for (int i = 0; i < a.Features.Count; i++)
            {
                int id = i < a.Ids.Count ? a.Ids[i] : 0; string was;
                if (id == 0) { if (!bs.Contains(a.Features[i])) added.Add(a.Features[i]); }
                else if (!bi.TryGetValue(id, out was)) added.Add(a.Features[i]);
                else if (was != a.Features[i]) renamed.Add(was + " -> " + a.Features[i]);
            }
            for (int i = 0; i < b.Features.Count; i++)
            {
                int id = i < b.Ids.Count ? b.Ids[i] : 0;
                if (id == 0 ? !asx.Contains(b.Features[i]) : !ai.ContainsKey(id)) removed.Add(b.Features[i]);
            }
            if (a.Type == 3) { added.Clear(); removed.Clear(); renamed.Clear(); }
            if (added.Count > 0) c.Add("features added: " + string.Join(", ", added.ToArray()));
            if (removed.Count > 0) c.Add("features removed: " + string.Join(", ", removed.ToArray()));
            geometry = c.Count > 0;
            // a rename alone is not geometry; the light result (floor) names renames in its Changed: lines already
            if (renamed.Count > 0 && !floor) c.Add("features renamed: " + string.Join(", ", renamed.ToArray()));
            if ((x = EquationChange(b.Equations, a.Equations)) != null) c.Add(x);
            if (b.Title != a.Title) c.Add("title " + b.Title + " -> " + a.Title);
            if (b.Config != a.Config) c.Add("configuration " + b.Config + " -> " + a.Config);
            if (c.Count > 0) return "Measured change: " + string.Join("; ", c.ToArray()) + ".";
            // a difference that rounds to "0" reads as under 0.0001 mm3 (P32: "within 0 mm3 of before")
            return noise > 0 ? "Measured change: none (volume within " + (N(noise) == "0" ? "0.0001" : N(noise)) + " mm3 of before, under the " + N(Floor(a.Volume)) + " mm3 floor; bodies, box and features as before)."
                : "Measured change: none (geometry, features and bodies are identical).";
        }

        // IFeature.GetID -> "Name [Type]" for the features whose id was read.
        static Dictionary<int, string> IdMap(Snap s)
        {
            Dictionary<int, string> r = new Dictionary<int, string>();
            for (int i = 0; i < s.Features.Count && i < s.Ids.Count; i++) if (s.Ids[i] != 0 && !r.ContainsKey(s.Ids[i])) r[s.Ids[i]] = s.Features[i];
            return r;
        }
    }
}
