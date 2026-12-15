// Cabinets (docs/DESIGN.md W1 and W5, probe P46): the panel master and the Save Bodies assembly step.
//
// A cabinet is ONE multibody part, the master. Its datums: the origin is the back, bottom, left corner; X is the width (left to
// right), Y the height (floor up), Z the depth (back to front, the front at z = cab_d). So the base plane facing X is the left outer
// side, the one facing Y the floor, the one facing Z the back (the wall). Every panel is its own body from its own fully defined
// sketch, located from those datums and sized by global variables (Cab.Start), so changing cab_h moves every panel.
//
// A body cannot be renamed and takes the name of the last feature that changed it (P46), so a panel is known by the feature that
// made it: the first of IBody2.GetFeatures(). What a body cannot carry (material, grain, edge banding) is a custom property of the
// part named swmcp_panel:<that feature's name>; the cut list (src/CutList.cs) reads it back.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // One solid body of the master and what its swmcp_panel property says.
    public class CabPanel
    {
        public string Name;          // the creating feature's name
        public IBody2 Body;
        public bool Recorded;        // the part has a swmcp_panel property for it (made by Cab.Panel)
        public string Material = ""; // free text
        public string Grain = "";    // "L" along the length, "W" across it, "" none
        public string Thin = "";     // the model axis of the thickness: "X", "Y" or "Z"
        public string Length = "";   // the model axis of the length L
        public string Band = "";     // banded edges by cabinet side: "front, top:0.5 PVC"
    }

    public static class Cab
    {
        public const string PropPrefix = "swmcp_panel:";
        static readonly string[] AxisNames = { "X", "Y", "Z" };
        static readonly string[] StartNames = { "from_left", "from_floor", "from_back" };
        static readonly string[] SizeNames = { "width", "height", "depth" };
        static readonly string[][] SideNames = { new string[] { "left", "right" }, new string[] { "bottom", "top" }, new string[] { "back", "front" } };

        // ------------------------------------------------------------------------------------------------ values
        sealed class V { public double Mm; public string Expr; public object Arg { get { return Expr != null ? (object)Expr : Mm; } } }

        // A number, or a parameter name / expression in mm. A string that is only a number counts as the number.
        static V Value(object v, string what)
        {
            V r = new V(); if (v == null) Ctx.Fail("Cab: a value is needed for " + what);
            string s = v as string;
            if (s != null)
            {
                string t = s.Trim(); double lit;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out lit)) r.Mm = lit;
                else { r.Expr = t; r.Mm = Par.Eval(Par.Rhs(t)); }
                return r;
            }
            try { r.Mm = Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { Ctx.Fail("Cab: " + what + " " + v + " is not a number, a parameter name or an expression"); }
            return r;
        }

        // A document as the messages name it: its file name once it is saved (the window title may or may not show the extension).
        internal static string DocName(IModelDoc2 d)
        {
            string p = ""; try { p = d.GetPathName() ?? ""; } catch { }
            if (p != "") return Path.GetFileName(p);
            try { return d.GetTitle(); } catch { return "?"; }
        }

        internal static int AxisIndex(string a)
        {
            string t = (a ?? "").Trim().TrimStart('+').ToUpperInvariant();
            return t == "X" ? 0 : t == "Y" ? 1 : t == "Z" ? 2 : -1;
        }

        // A cabinet side ("left", "right", "bottom", "top", "back", "front") or a model axis ("+X", "-Z") as a unit vector; null if neither.
        internal static double[] SideDir(string side)
        {
            string t = (side ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < 3; i++)
                for (int k = 0; k < 2; k++)
                    if (t == SideNames[i][k]) { double[] d = new double[3]; d[i] = k == 0 ? -1 : 1; return d; }
            double sg = t.StartsWith("-", StringComparison.Ordinal) ? -1 : 1; int ax = AxisIndex(t.TrimStart('+', '-'));
            if (ax < 0) return null;
            double[] r = new double[3]; r[ax] = sg; return r;
        }

        static IModelDoc2 Part(string call) { return Part(call, false); }

        // write: the call changes the part, so it must be the script's own or one this server made (Ctx.WriteModel).
        static IModelDoc2 Part(string call, bool write)
        {
            IModelDoc2 doc = write ? Ctx.WriteModel(call) : Ctx.Model();
            if (doc == null || doc.GetType() != 1) Ctx.Fail(call + " works on the cabinet's master part; the active document is " + (doc == null ? "none" : "not a part (" + doc.GetTitle() + ")"));
            return doc;
        }

        static double[] PlaneXf(IFeature plane) { return ((MathTransform)((IRefPlane)plane.GetSpecificFeature2()).Transform).ArrayData as double[]; }

        // The base plane whose normal is model axis k (one of the first three planes of the tree, whatever the template calls them).
        static IFeature BasePlane(IModelDoc2 doc, int k)
        {
            int seen = 0; IFeature f = doc.FirstFeature() as IFeature;
            while (f != null && seen < 3)
            {
                if (f.GetTypeName2() == "RefPlane") { seen++; double[] t = PlaneXf(f); if (t != null && Math.Abs(t[6 + k]) > 0.99) return f; }
                f = f.GetNextFeature() as IFeature;
            }
            Ctx.Fail("Cab: the part has no base plane facing model " + AxisNames[k]); return null;
        }

        // ------------------------------------------------------------------------------------------------ the parameters
        // The cabinet's global variables, with the 32 mm system's usual values as defaults. Every one is a parameter: change it with
        // Par.Set or sw_parameters. pin_depth, hinge_bore and hinge_depth depend on the hardware: take them from its maker's sheet.
        public static void Start(double w = 600, double h = 720, double d = 560, double ply = 18, double back = 6, double toe = 100, double reveal = 2,
            double pitch = 32, double setback = 37, double first = 37, double last = 37, double pinD = 5, double pinDepth = 13,
            double hingeCupD = 35, double hingeBore = 5, double hingeDepth = 13, double hingeInset = 100)
        {
            Part("Cab.Start", true);
            double[] vals = { w, h, d, ply, back, toe, reveal, pitch, setback, first, last, pinD, pinDepth, hingeCupD, hingeBore, hingeDepth, hingeInset };
            string[] names = { "cab_w", "cab_h", "cab_d", "ply_t", "back_t", "toe_h", "reveal", "sys_pitch", "sys_setback", "sys_first", "sys_last", "pin_d", "pin_depth",
                "hinge_cup_d", "hinge_bore", "hinge_depth", "hinge_inset" };
            string[] notes = { "cabinet width, outside", "cabinet height, outside", "cabinet depth, outside, without the door", "sheet thickness of the carcass panels",
                "sheet thickness of the back", "toe kick height", "gap around a door or drawer front", "system hole pitch", "front row of system holes from the front edge",
                "first system hole from the panel's bottom edge", "least distance from the last system hole to the panel's top edge", "system hole diameter",
                "system hole depth (from the hardware maker's sheet)", "hinge cup diameter", "hinge boring distance: door edge to the cup's edge (from the hinge maker's sheet)",
                "hinge cup depth (from the hinge maker's sheet)", "hinge cup centre from the door's top and bottom edges" };
            for (int i = 0; i < vals.Length; i++) if (!(vals[i] > 0) && names[i] != "toe_h" && names[i] != "reveal") Ctx.Fail("Cab.Start: " + names[i] + " must be positive (" + Ctx.N(vals[i]) + ")");
            if (toe < 0 || reveal < 0) Ctx.Fail("Cab.Start: toe_h and reveal cannot be negative");
            if (pinD >= 2 * setback) Ctx.Fail("Cab.Start: a " + Ctx.N(pinD) + " mm system hole " + Ctx.N(setback) + " mm from the front edge breaks out of the edge; sys_setback must be more than half of pin_d");
            for (int i = 0; i < vals.Length; i++) Par.Set(names[i], vals[i], notes[i]);
            double n = Math.Floor((h - first - last) / pitch + 1e-9) + 1;
            Ctx.Print("Cabinet parameters set (17): cab_w " + Ctx.N(w) + ", cab_h " + Ctx.N(h) + ", cab_d " + Ctx.N(d) + ", ply_t " + Ctx.N(ply) + ", back_t " + Ctx.N(back) + ", toe_h " + Ctx.N(toe) +
                ", reveal " + Ctx.N(reveal) + "; system holes dia " + Ctx.N(pinD) + " x " + Ctx.N(pinDepth) + " deep on a " + Ctx.N(pitch) + " mm pitch, " + Ctx.N(setback) + " from the front edge, first at " + Ctx.N(first) +
                " (a full-height row has " + Ctx.N(n) + " holes); hinge cup dia " + Ctx.N(hingeCupD) + " x " + Ctx.N(hingeDepth) + " deep, boring distance " + Ctx.N(hingeBore) + ", " + Ctx.N(hingeInset) +
                " from the door's ends. Datums: origin at the back, bottom, left corner; X width (left to right), Y height (floor up), Z depth (back to front).");
        }

        // ------------------------------------------------------------------------------------------------ a panel
        // One panel: a box with its low corner at (x, y, z) from the datums and the sizes sizeX, sizeY, sizeZ along the model axes, each a
        // number, a parameter name or an expression in mm. thin names the axis of the sheet thickness ("X", "Y" or "Z"): the sketch goes
        // on the base plane facing that axis, or on a plane '<name> panel plane' offset from it by the start along that axis, and is extruded by
        // the thickness as a body of its own. A start on the datum is the number 0 (a relation); any other start and every size is a
        // dimension bound to its expression. material is free text; grain is "L" (along the length), "W" (across) or "none"; lengthAxis
        // names the model axis of the length L (default: the longer side as built); band lists the banded edges by cabinet side
        // ("front", "front, top", "front:0.5 PVC"). Returns the panel's feature, whose name is the panel's name from then on.
        public static IFeature Panel(string name, string thin, object x, object y, object z, object sizeX, object sizeY, object sizeZ,
            string material = "", string grain = "L", string lengthAxis = null, string band = "")
        {
            IModelDoc2 doc = Part("Cab.Panel", true);
            if (string.IsNullOrEmpty(name) || name.Trim() != name) Ctx.Fail("Cab.Panel: the panel needs a purpose name such as \"Side left\"");
            if (name.IndexOfAny(new char[] { ';', '=', '@', '"' }) >= 0) Ctx.Fail("Cab.Panel: the name '" + name + "' cannot hold ; = @ or a quote");
            int t = AxisIndex(thin); if (t < 0) Ctx.Fail("Cab.Panel '" + name + "': thin is the axis of the sheet thickness, \"X\", \"Y\" or \"Z\", not '" + thin + "'");
            V[] at = { Value(x, "x of '" + name + "'"), Value(y, "y of '" + name + "'"), Value(z, "z of '" + name + "'") };
            V[] size = { Value(sizeX, "sizeX of '" + name + "'"), Value(sizeY, "sizeY of '" + name + "'"), Value(sizeZ, "sizeZ of '" + name + "'") };
            for (int i = 0; i < 3; i++)
            {
                if (!(size[i].Mm > 1e-6)) Ctx.Fail("Cab.Panel '" + name + "': the size along " + AxisNames[i] + " must be positive (" + (size[i].Expr ?? "") + " = " + Ctx.N(size[i].Mm) + " mm)");
                if (at[i].Mm < -1e-9) Ctx.Fail("Cab.Panel '" + name + "': the start along " + AxisNames[i] + " is " + Ctx.N(at[i].Mm) + " mm; panels sit on the positive side of the datums (the origin is the back, bottom, left corner)");
                if (Math.Abs(at[i].Mm) <= 1e-9)
                {
                    if (at[i].Expr != null) Ctx.Fail("Cab.Panel '" + name + "': the start along " + AxisNames[i] + ", " + at[i].Expr + ", is 0 mm now, and SOLIDWORKS makes no 0 mm dimension. Pass the number 0 for a panel on the datum" +
                        " (a relation holds it there), or give the parameter a value above 0 first.");
                    at[i].Mm = 0;
                }
            }
            int u = (t + 1) % 3, v = (t + 2) % 3;
            int la = lengthAxis == null ? (size[u].Mm >= size[v].Mm ? u : v) : AxisIndex(lengthAxis);
            if (la < 0 || la == t) Ctx.Fail("Cab.Panel '" + name + "': lengthAxis is the model axis of the panel's length, \"" + AxisNames[u] + "\" or \"" + AxisNames[v] + "\" for a panel " + AxisNames[t] + " thick, not '" + lengthAxis + "'");
            string g = (grain ?? "").Trim().ToUpperInvariant(); if (g == "NONE" || g == "-") g = "";
            if (g != "" && g != "L" && g != "W") Ctx.Fail("Cab.Panel '" + name + "': grain is \"L\" (along the length), \"W\" (across it) or \"none\", not '" + grain + "'");
            string mat = (material ?? "").Trim(); if (mat.IndexOfAny(new char[] { ';', '=' }) >= 0) Ctx.Fail("Cab.Panel '" + name + "': the material text cannot hold ; or =");
            string bandText = BandText(name, band, t);
            Sk.CheckFeatureName(doc, name, "panel");
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");

            IFeature basePlane = BasePlane(doc, t); object where = basePlane; string onText = "'" + basePlane.Name + "'";
            if (at[t].Mm > 0)
            {
                string pn = name + " panel plane"; // not "<name> plane": a panel called Top would collide with the template's Top Plane
                IFeature pl = Ft.OffsetPlane(pn, basePlane, at[t].Arg);
                if (Math.Abs(PlaneXf(pl)[9 + t] * 1000 - at[t].Mm) > 0.001)
                {
                    Ft.Delete(pn); pl = Ft.OffsetPlane(pn, basePlane, at[t].Arg, true);
                    if (Math.Abs(PlaneXf(pl)[9 + t] * 1000 - at[t].Mm) > 0.001) Ctx.Fail("Cab.Panel '" + name + "': the plane '" + pn + "' is not " + Ctx.N(at[t].Mm) + " mm along " + AxisNames[t] + " from '" + basePlane.Name + "' on either side");
                }
                where = pl; onText = "'" + pn + "'";
            }

            double[] lo = { at[0].Mm, at[1].Mm, at[2].Mm }, hi = { at[0].Mm, at[1].Mm, at[2].Mm }; hi[u] += size[u].Mm; hi[v] += size[v].Mm;
            SkSketch s = Sk.Begin(where, name + " profile").For(Sk.Use.Boss);
            double[] p = s.FromModel(lo[0], lo[1], lo[2]), q = s.FromModel(hi[0], hi[1], hi[2]);
            SkRect r = s.CornerRect(p[0], p[1], q[0], q[1]);
            double[] ax0 = s.Xf.Axis(0), ax1 = s.Xf.Axis(1), nrm = s.Xf.Axis(2);
            int mx = Math.Abs(ax0[u]) > 0.5 ? u : v, my = mx == u ? v : u;       // the model axes along sketch x and sketch y
            bool px = ax0[mx] > 0, py = ax1[my] > 0;                             // whether they run the same way
            SkPoint corner = px ? (py ? r.BL : r.TL) : (py ? r.BR : r.TR);        // the panel's corner nearest the datums
            bool zx = at[mx].Mm == 0, zy = at[my].Mm == 0;
            if (zx && zy) s.Coincident(corner, s.Origin);
            else
            {
                if (zx) s.Vertical(corner, s.Origin); else Link(s.DistH(s.Origin, corner, StartNames[mx], at[mx].Mm), at[mx]);
                if (zy) s.Horizontal(corner, s.Origin); else Link(s.DistV(s.Origin, corner, StartNames[my], at[my].Mm), at[my]);
            }
            Link(s.Length(r.Bottom, SizeNames[mx], size[mx].Mm), size[mx]);
            Link(s.Length(r.Left, SizeNames[my], size[my].Mm), size[my]);
            s.Close();

            IFeature f = Ft.Extrude(name, name + " profile", Ft.Blind(size[t].Arg), nrm[t] < 0, false);
            IBody2 body = BodyOf(doc, name);
            if (body == null) Ctx.Fail("Cab.Panel '" + name + "': the extrude made no body of its own (no body's first feature is '" + name + "'); Ft.Delete(\"" + name + "\") and check that it does not start inside another panel");
            hi[t] += size[t].Mm; double[] bx = Bodies.Box(body);
            for (int i = 0; i < 3; i++)
                if (Math.Abs(bx[i] - lo[i]) > 0.01 || Math.Abs(bx[i + 3] - hi[i]) > 0.01)
                    Ctx.Fail("Cab.Panel '" + name + "' came out at " + Bodies.BoxText(body) + " mm instead of [" + Ctx.N(lo[0]) + ", " + Ctx.N(lo[1]) + ", " + Ctx.N(lo[2]) + ", " + Ctx.N(hi[0]) + ", " + Ctx.N(hi[1]) + ", " + Ctx.N(hi[2]) +
                        "]: its sketch solved on the other side of a datum, or the extrude ran the other way. Ft.Delete(\"" + name + "\") removes it with its sketch.");

            string val = "material=" + mat + "; grain=" + (g == "" ? "none" : g) + "; length=" + AxisNames[la] + "; thin=" + AxisNames[t] + "; band=" + bandText;
            int added = -1; try { added = doc.Extension.get_CustomPropertyManager("").Add3(PropPrefix + name, 30, val, 1); } catch { } // 30 text, 1 delete and add
            if (Prop(doc, PropPrefix + name) != val) Ctx.Fail("Cab.Panel '" + name + "' is built, but its record (custom property " + PropPrefix + name + ") was not stored (Add3 returned " + added + "); the cut list will show it without material, grain and banding");
            int count = Solids(doc).Count;
            List<string> linked = new List<string>(); for (int i = 0; i < 3; i++) { if (at[i].Expr != null) linked.Add(at[i].Expr); if (size[i].Expr != null) linked.Add(size[i].Expr); }
            Ctx.Print("Panel '" + name + "': " + Ctx.N(size[0].Mm) + " x " + Ctx.N(size[1].Mm) + " x " + Ctx.N(size[2].Mm) + " mm (X x Y x Z) from (" + Ctx.N(lo[0]) + ", " + Ctx.N(lo[1]) + ", " + Ctx.N(lo[2]) + "), " +
                Ctx.N(size[t].Mm) + " thick along " + AxisNames[t] + " on " + onText + "; body " + count + " of the part; " + (mat == "" ? "no material" : mat) + ", " +
                (g == "" ? "no grain" : "grain " + g) + ", length along " + AxisNames[la] + ", " + (bandText == "" ? "no banding" : "banded " + bandText) + "; " +
                (linked.Count == 0 ? "no size is linked to a parameter" : "linked to " + string.Join(", ", linked.Distinct().ToArray())) + ".");
            return f;
        }

        static void Link(SkDim d, V v) { if (v.Expr != null) d.Bind(v.Expr); }

        // "front, top:0.5 PVC" checked against the panel's thin axis and written the same way.
        static string BandText(string name, string band, int thin)
        {
            List<string> r = new List<string>();
            foreach (string raw in (band ?? "").Split(','))
            {
                string e = raw.Trim(); if (e == "") continue;
                if (e.IndexOfAny(new char[] { ';', '=' }) >= 0) Ctx.Fail("Cab.Panel '" + name + "': the banding text cannot hold ; or =");
                int c = e.IndexOf(':'); string side = (c >= 0 ? e.Substring(0, c) : e).Trim().ToLowerInvariant(), tape = c >= 0 ? e.Substring(c + 1).Trim() : "";
                int ax = -1; for (int i = 0; i < 3; i++) if (side == SideNames[i][0] || side == SideNames[i][1]) ax = i;
                if (ax < 0) Ctx.Fail("Cab.Panel '" + name + "': a banded edge is named by its cabinet side (left, right, bottom, top, back, front), not '" + side + "'");
                if (ax == thin) Ctx.Fail("Cab.Panel '" + name + "': '" + side + "' is a face of a panel " + AxisNames[thin] + " thick, not an edge; its edges are " +
                    string.Join(", ", Enumerable.Range(0, 3).Where(i => i != thin).SelectMany(i => SideNames[i]).ToArray()));
                if (r.Any(o => o == side || o.StartsWith(side + ":", StringComparison.Ordinal))) Ctx.Fail("Cab.Panel '" + name + "': the edge '" + side + "' is banded twice");
                r.Add(tape == "" ? side : side + ":" + tape);
            }
            return string.Join(", ", r.ToArray());
        }

        // ------------------------------------------------------------------------------------------------ reading the panels
        internal static List<IBody2> Solids(IModelDoc2 doc)
        {
            List<IBody2> r = new List<IBody2>(); object[] bs = null;
            try { IPartDoc p = doc as IPartDoc; if (p != null) bs = p.GetBodies2(0, true) as object[]; } catch { }
            if (bs != null) foreach (object o in bs) { IBody2 b = o as IBody2; if (b != null) r.Add(b); }
            return r;
        }

        // The name of the feature that made the body: the first of GetFeatures (P46); null when SOLIDWORKS gives none.
        internal static string PanelName(IBody2 b)
        {
            object[] fs = null; try { fs = b.GetFeatures() as object[]; } catch { }
            if (fs == null || fs.Length == 0) return null;
            IFeature f = fs[0] as IFeature; return f == null ? null : f.Name;
        }

        static IBody2 BodyOf(IModelDoc2 doc, string name)
        {
            foreach (IBody2 b in Solids(doc)) if (string.Equals(PanelName(b), name, StringComparison.OrdinalIgnoreCase)) return b;
            return null;
        }

        internal static string Prop(IModelDoc2 doc, string key)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); string[] names = pm.GetNames() as string[];
                if (names != null) foreach (string n in names)
                {
                    if (!string.Equals(n, key, StringComparison.OrdinalIgnoreCase)) continue;
                    string val, res; bool was; pm.Get5(n, false, out val, out res, out was); return val ?? "";
                }
            }
            catch { }
            return null;
        }

        // Every visible solid body with its panel name and record. Two bodies made by one feature (a mirror, a split) get " (2)", " (3)".
        internal static List<CabPanel> Read(IModelDoc2 doc)
        {
            List<CabPanel> r = new List<CabPanel>(); Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (IBody2 b in Solids(doc))
            {
                CabPanel p = new CabPanel(); p.Body = b; string n = PanelName(b); if (string.IsNullOrEmpty(n)) { try { n = b.Name; } catch { } }
                if (string.IsNullOrEmpty(n)) n = "body"; string val = Prop(doc, PropPrefix + n);
                int k; seen.TryGetValue(n, out k); seen[n] = k + 1; p.Name = k == 0 ? n : n + " (" + (k + 1) + ")";
                if (val != null)
                {
                    p.Recorded = true;
                    foreach (string part in val.Split(';'))
                    {
                        int e = part.IndexOf('='); if (e < 0) continue;
                        string key = part.Substring(0, e).Trim().ToLowerInvariant(), x = part.Substring(e + 1).Trim();
                        if (key == "material") p.Material = x; else if (key == "grain") p.Grain = x == "none" ? "" : x.ToUpperInvariant();
                        else if (key == "length") p.Length = x.ToUpperInvariant(); else if (key == "thin") p.Thin = x.ToUpperInvariant(); else if (key == "band") p.Band = x;
                    }
                }
                r.Add(p);
            }
            return r;
        }

        // The panel names of the active master, in tree order.
        public static List<string> Panels() { return Read(Part("Cab.Panels")).Select(p => p.Name).ToList(); }

        // The panel's body, by the name of the feature that made it (a later cut does not change that; the body's own name does change).
        public static IBody2 Body(string panel)
        {
            IModelDoc2 doc = Part("Cab.Body"); List<CabPanel> all = Read(doc);
            CabPanel hit = all.FirstOrDefault(p => string.Equals(p.Name, panel, StringComparison.OrdinalIgnoreCase));
            if (hit == null) Ctx.Fail("there is no panel '" + panel + "'; the part's bodies are " + (all.Count == 0 ? "none" : string.Join(", ", all.Select(p => "'" + p.Name + "'").ToArray())) + " (each named by the feature that made it)");
            return hit.Body;
        }

        // The panel's largest planar face looking toward a cabinet side ("left", "right", "bottom", "top", "back", "front") or a model
        // axis ("+X", "-Z"): Cab.Face("Side left", "right") is the left side's inside face.
        public static IFace2 Face(string panel, string side)
        {
            IBody2 b = Body(panel); double[] d = SideDir(side);
            if (d == null) Ctx.Fail("Cab.Face: the side is left, right, bottom, top, back or front (or a model axis such as \"-X\"), not '" + side + "'");
            IFace2 best = null; double area = 0; object[] fs = b.GetFaces() as object[];
            if (fs != null) foreach (object o in fs)
            {
                IFace2 f = (IFace2)o; ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) continue;
                double[] n = f.Normal as double[]; if (n == null || n[0] * d[0] + n[1] * d[1] + n[2] * d[2] < 0.999999) continue;
                double a = f.GetArea(); if (a > area) { area = a; best = f; }
            }
            if (best == null) Ctx.Fail("panel '" + panel + "' has no planar face looking " + side + " (model " + SkXf.AxisName(d) + ")");
            return best;
        }

        // The straight outer edge of that face on the cabinet side edgeSide: Cab.Edge("Side left", "right", "front") is the front edge of
        // the left side's inside face.
        public static IEdge Edge(string panel, string faceSide, string edgeSide)
        {
            IFace2 f = Face(panel, faceSide); double[] d = SideDir(edgeSide);
            if (d == null) Ctx.Fail("Cab.Edge: the edge's side is left, right, bottom, top, back or front (or a model axis), not '" + edgeSide + "'");
            IEdge best = null; double far = double.MinValue;
            foreach (IEdge e in Pick.OuterEdges(f))
            {
                ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { } if (cu == null || !cu.IsLine()) continue;
                double[] cp = e.GetCurveParams2() as double[]; if (cp == null || cp.Length < 6) continue;
                double dx = cp[3] - cp[0], dy = cp[4] - cp[1], dz = cp[5] - cp[2], len = Math.Sqrt(dx * dx + dy * dy + dz * dz); if (len < 1e-9) continue;
                if (Math.Abs(dx * d[0] + dy * d[1] + dz * d[2]) / len > 1e-6) continue; // not square to that side
                double pos = (cp[0] + cp[3]) / 2 * d[0] + (cp[1] + cp[4]) / 2 * d[1] + (cp[2] + cp[5]) / 2 * d[2];
                if (pos > far + 1e-9) { far = pos; best = e; }
            }
            if (best == null) Ctx.Fail("the " + faceSide + " face of panel '" + panel + "' has no straight outer edge on its " + edgeSide + " side (model " + SkXf.AxisName(d) + ")");
            return best;
        }

        // ------------------------------------------------------------------------------------------------ W5: parts and the assembly
        static string SafeFile(string panel)
        {
            StringBuilder b = new StringBuilder(); char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in panel) b.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            return b.ToString().Trim().TrimEnd('.');
        }

        static object Wrap(List<IBody2> xs)
        {
            DispatchWrapper[] w = new DispatchWrapper[xs.Count];
            for (int i = 0; i < xs.Count; i++) w[i] = new DispatchWrapper(xs[i]);
            return w; // a plain object[] of COM objects faults in SOLIDWORKS (P46)
        }

        static IFeature SaveBodiesFeature(IModelDoc2 doc)
        {
            IFeature f = doc.FirstFeature() as IFeature;
            while (f != null) { if (f.GetTypeName2() == "CreateAssemFeat") return f; f = f.GetNextFeature() as IFeature; }
            return null;
        }

        // Saves every body of the master as a part of its own (<folder>\<panel>.SLDPRT, each following its body) and makes the assembly
        // <folder>\<name>.SLDASM of them with the Save Bodies feature (PROBES P46). The components sit where their bodies are and are
        // fixed; the ones named in moving (doors, drawer fronts) are left floating for a mate. Each part gets the waiver
        // 'top-down: <master>' (R5: its geometry is an outside reference on purpose). The folder is a local one that exists; a file
        // already there is refused, or with overwrite true replaced when this server made it. The assembly is the active document
        // afterwards. Returns the assembly's path.
        public static string Assemble(string folder, string name, string[] moving = null, bool overwrite = false, string featureName = "Save panels")
        {
            IModelDoc2 doc = Part("Cab.Assemble", true); ISldWorks app = Ctx.App;
            string master = doc.GetPathName();
            if (string.IsNullOrEmpty(master)) Ctx.Fail("Cab.Assemble: save the master first (sw_session save_as): the parts refer to it by its file");
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            IFeature had = SaveBodiesFeature(doc);
            if (had != null) Ctx.Fail("Cab.Assemble: the master already saves its bodies with feature '" + had.Name + "'. The parts follow the master on their own: open the assembly and rebuild it. " +
                "To make them again, Ft.Delete(\"" + had.Name + "\") first.");
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder)) Ctx.Fail("Cab.Assemble: folder is a full local path such as C:\\...\\cabinet");
            if (folder.StartsWith("\\\\", StringComparison.Ordinal)) Ctx.Fail("Cab.Assemble: " + folder + " is a network path; SOLIDWORKS saves the parts to a local folder (copy or deliver them afterwards)");
            if (!Directory.Exists(folder)) Ctx.Fail("Cab.Assemble: the folder " + folder + " does not exist");
            if (string.Equals(Path.GetFullPath(folder).TrimEnd('\\', '/'), (Path.GetPathRoot(Path.GetFullPath(folder)) ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                Ctx.Fail("Cab.Assemble: " + folder + " is the root of a drive; give a folder of its own, such as a cabinet folder in the work or project folder");
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) Ctx.Fail("Cab.Assemble: name is the assembly's file name without its extension");
            Sk.CheckFeatureName(doc, featureName, "Save Bodies feature");
            List<CabPanel> panels = Read(doc);
            if (panels.Count < 2) Ctx.Fail("Cab.Assemble: the master has " + panels.Count + " solid bod" + (panels.Count == 1 ? "y" : "ies") + "; an assembly needs at least two panels (Cab.Panel)");
            HashSet<string> move = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (moving != null) foreach (string m in moving)
            {
                if (!panels.Any(p => string.Equals(p.Name, m, StringComparison.OrdinalIgnoreCase))) Ctx.Fail("Cab.Assemble: moving names a panel, and there is no panel '" + m + "' (" + string.Join(", ", panels.Select(p => p.Name).ToArray()) + ")");
                move.Add(m);
            }
            string asmPath = Path.Combine(folder, name + ".SLDASM"); List<string> paths = new List<string>(), all = new List<string>();
            foreach (CabPanel p in panels)
            {
                string path = Path.Combine(folder, SafeFile(p.Name) + ".SLDPRT");
                if (paths.Any(o => string.Equals(o, path, StringComparison.OrdinalIgnoreCase))) Ctx.Fail("Cab.Assemble: two panels would be saved as " + path + "; give the panels different names");
                if (string.Equals(Path.GetFileName(path), Path.GetFileName(master), StringComparison.OrdinalIgnoreCase)) Ctx.Fail("Cab.Assemble: panel '" + p.Name + "' would be saved under the master's own file name; rename the panel or the master");
                paths.Add(path);
            }
            all.AddRange(paths); all.Add(asmPath);
            foreach (string path in all)
            {
                if (!File.Exists(path)) continue;
                if (!overwrite) Ctx.Fail("Cab.Assemble: " + path + " exists. Pass overwrite: true to replace files this server made, or use another folder or name. Nothing was made.");
                if (!Par.ServerMade(path)) Ctx.Fail("Cab.Assemble: " + path + " exists and was not made by this server, so it is not replaced. Use another folder or name. Nothing was made.");
                if (app.GetOpenDocumentByName(path) != null) Ctx.Fail("Cab.Assemble: " + path + " is open in SOLIDWORKS; close it first (sw_session close). Nothing was made.");
            }
            // A file being replaced is moved aside first and deleted only once the new set is saved; after a failure it goes back where
            // nothing new was written, else it stays beside it under its .swmcp-old name, which is printed (audit 2026-12-14).
            Dictionary<string, string> aside = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in all) if (File.Exists(path))
            {
                string bak = path + ".swmcp-old-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                try { File.Move(path, bak); aside[path] = bak; }
                catch (Exception e) { PutBack(aside); Ctx.Fail("Cab.Assemble: " + path + " could not be replaced (" + e.Message + "). Nothing was made."); }
            }
            bool done = false;
            try
            {
                doc.ClearSelection2(true);
                IFeature f = doc.FeatureManager.CreateSaveBodyFeature(Wrap(panels.Select(p => p.Body).ToList()), paths.ToArray(), asmPath, false, false) as IFeature;
                if (f == null) Ctx.Fail("Cab.Assemble: SOLIDWORKS made no Save Bodies feature (CreateSaveBodyFeature returned nothing) for " + panels.Count + " bodies; the master is unchanged");
                f.Name = featureName; if (f.Name != featureName) Ctx.Fail(Sk.NameRefused(doc, f, featureName, "feature"));

                // The new parts: the waiver, saved, recorded as this server's, and their windows closed (the assembly keeps them loaded).
                string masterFile = Path.GetFileName(master); List<string> missing = new List<string>(), unsaved = new List<string>();
                foreach (string path in paths)
                {
                    IModelDoc2 pd = app.GetOpenDocumentByName(path) as IModelDoc2;
                    if (pd == null) { if (!File.Exists(path)) missing.Add(Path.GetFileName(path)); else Par.RecordMade(path); continue; }
                    IFeature stock = FirstBodyFeature(pd);
                    try { pd.Extension.get_CustomPropertyManager("").Add3("swmcp_waiver:" + (stock != null ? stock.Name : "part"), 30, "top-down: " + masterFile, 1); } catch { }
                    int e1 = 0, w1 = 0; bool ok = false; try { ok = pd.Save3(1, ref e1, ref w1); } catch { }
                    if (!ok || !File.Exists(path)) { unsaved.Add(Path.GetFileName(path) + " (error " + e1 + ")"); continue; }
                    Par.RecordMade(path);
                }
                if (missing.Count > 0) Ctx.Fail("Cab.Assemble: feature '" + featureName + "' was made, but SOLIDWORKS wrote no file for " + string.Join(", ", missing.ToArray()) + "; Ft.Delete(\"" + featureName + "\") and try again");

                IModelDoc2 asm = app.ActiveDoc as IModelDoc2;
                if (asm == null || asm.GetType() != 2)
                {
                    asm = app.GetOpenDocumentByName(asmPath) as IModelDoc2;
                    if (asm != null) { int ae = 0; app.ActivateDoc3(asm.GetTitle(), false, 1, ref ae); asm = app.ActiveDoc as IModelDoc2; } // 1: do not rebuild on activation
                }
                if (asm == null || asm.GetType() != 2) Ctx.Fail("Cab.Assemble: the parts were saved by feature '" + featureName + "', but no assembly is open after it; insert them into a new assembly with Asm.Insert, the first at the origin");
                // Save Bodies makes the assembly from the default assembly template, whatever its units (feet and inches on the first
                // install, t22 2026-12-14); the library reads and writes mm (DESIGN Z1), and this assembly is the library's own.
                string unitsNote = "";
                try
                {
                    int lin = asm.Extension.GetUserPreferenceInteger((int)SolidWorks.Interop.swconst.swUserPreferenceIntegerValue_e.swUnitsLinear, 0);
                    if (lin != (int)SolidWorks.Interop.swconst.swLengthUnit_e.swMM)
                    {
                        asm.Extension.SetUserPreferenceInteger((int)SolidWorks.Interop.swconst.swUserPreferenceIntegerValue_e.swUnitSystem, 0, (int)SolidWorks.Interop.swconst.swUnitSystem_e.swUnitSystem_MMGS);
                        int now = asm.Extension.GetUserPreferenceInteger((int)SolidWorks.Interop.swconst.swUserPreferenceIntegerValue_e.swUnitsLinear, 0);
                        unitsNote = now == (int)SolidWorks.Interop.swconst.swLengthUnit_e.swMM ? " The assembly was set to MMGS (the template's length unit was not mm)." : " WARNING: the assembly's length unit is not mm and setting MMGS did not take.";
                    }
                }
                catch { }
                IAssemblyDoc ad = (IAssemblyDoc)asm; object[] comps = ad.GetComponents(true) as object[]; List<string> fixedNames = new List<string>(), free = new List<string>();
                if (comps != null) foreach (object o in comps)
                {
                    IComponent2 c = o as IComponent2; if (c == null) continue;
                    string file = Path.GetFileNameWithoutExtension(c.GetPathName() ?? "");
                    CabPanel pan = panels.FirstOrDefault(p => string.Equals(SafeFile(p.Name), file, StringComparison.OrdinalIgnoreCase));
                    bool wantFree = pan != null && move.Contains(pan.Name), isFixed = c.IsFixed();
                    if (wantFree == isFixed)
                    {
                        asm.ClearSelection2(true);
                        if (c.Select4(false, null, false)) { if (wantFree) ad.UnfixComponent(); else ad.FixComponent(); }
                        asm.ClearSelection2(true);
                        if (c.IsFixed() == wantFree) Ctx.Fail("Cab.Assemble: component '" + c.Name2 + "' could not be " + (wantFree ? "freed" : "fixed") + " in the new assembly");
                    }
                    if (wantFree) free.Add(c.Name2); else fixedNames.Add(c.Name2);
                }
                if (fixedNames.Count + free.Count != panels.Count) Ctx.Fail("Cab.Assemble: the new assembly has " + (fixedNames.Count + free.Count) + " components for " + panels.Count + " panels; check it (sw_inspect components)");
                int e2 = 0, w2 = 0; bool saved = false;
                try { saved = string.IsNullOrEmpty(asm.GetPathName()) ? asm.Extension.SaveAs3(asmPath, 0, 1, null, null, ref e2, ref w2) : asm.Save3(1, ref e2, ref w2); } catch { }
                if (!saved || !File.Exists(asmPath)) Ctx.Fail("Cab.Assemble: the assembly was made but not saved to " + asmPath + " (error " + e2 + "); save it with sw_session save_as");
                Par.RecordMade(asmPath);
                foreach (string path in paths)
                {
                    IModelDoc2 pd = app.GetOpenDocumentByName(path) as IModelDoc2;
                    if (pd != null && !unsaved.Any(u => u.StartsWith(Path.GetFileName(path) + " ", StringComparison.OrdinalIgnoreCase))) { try { app.CloseDoc(pd.GetTitle()); } catch { } }
                }
                IModelDoc2 front = app.ActiveDoc as IModelDoc2;
                if (front == null || front.GetType() != 2) { int ae = 0; app.ActivateDoc3(asm.GetTitle(), false, 1, ref ae); }

                Ctx.Print("Assembly " + Path.GetFileName(asmPath) + " in " + folder + ": " + paths.Count + " parts saved from the bodies of " + masterFile + " by feature '" + featureName + "' (" +
                    string.Join(", ", paths.Select(x => Path.GetFileName(x)).ToArray()) + "), each with the waiver 'top-down: " + masterFile + "' (R5). " + fixedNames.Count + " components are fixed where their bodies are" +
                    (free.Count == 0 ? "" : "; floating for a mate: " + string.Join(", ", free.ToArray()) + " (for example Asm.Coincident(\"Door height\", Asm.Comp(\"" + free[0] + "\").Plane(\"Top Plane\"), \"Top Plane\"), then " +
                        "Asm.Close(allowFree: \"the door swings on its hinges\"))") +
                    ". The assembly is now the active document. Save the master (sw_session save on " + masterFile + ") so the parts' references hold; after a change to the master, Cab.Follows() on the assembly checks every part." +
                    (unsaved.Count > 0 ? " NOT SAVED with their waiver, left open: " + string.Join(", ", unsaved.ToArray()) + "." : "") + unitsNote);
                done = true; return asmPath;
            }
            finally { if (done) DropAside(aside); else PutBack(aside); }
        }

        // After a failed Cab.Assemble: each file moved aside goes back where no new file was written; one that cannot is named.
        static void PutBack(Dictionary<string, string> aside)
        {
            foreach (KeyValuePair<string, string> kv in aside)
            {
                bool back = false; try { if (!File.Exists(kv.Key)) { File.Move(kv.Value, kv.Key); back = true; } } catch { }
                if (!back) Ctx.Print("Cab.Assemble: the earlier " + Path.GetFileName(kv.Key) + " is kept as " + kv.Value + " (a new file is at its name, or it could not be moved back).");
            }
        }

        // After Cab.Assemble saved the new set: the earlier files go.
        static void DropAside(Dictionary<string, string> aside)
        {
            foreach (KeyValuePair<string, string> kv in aside)
            {
                try { File.Delete(kv.Value); } catch (Exception e) { Ctx.Print("Cab.Assemble: the earlier copy " + kv.Value + " could not be deleted (" + e.Message + "); delete it by hand."); }
            }
        }

        // The first feature of a part that owns a body's faces: the Stock feature of a part made by Save Bodies.
        static IFeature FirstBodyFeature(IModelDoc2 pd)
        {
            foreach (IBody2 b in Solids(pd))
            {
                object[] fs = null; try { fs = b.GetFeatures() as object[]; } catch { }
                if (fs != null && fs.Length > 0) { IFeature f = fs[0] as IFeature; if (f != null) return f; }
            }
            return null;
        }

        // On the cabinet's assembly: rebuilds it and checks every component against the body of the open master it was saved from
        // (volume and box; a floating component by volume and size only). master is the master's path or title; left out, it is the
        // document the script started on when that is a part. Returns the number of components checked.
        public static int Follows(string master = null)
        {
            IModelDoc2 asm = Ctx.Model(); ISldWorks app = Ctx.App;
            if (asm == null || asm.GetType() != 2) Ctx.Fail("Cab.Follows works on the cabinet's assembly; activate it first (sw_session activate)");
            IModelDoc2 m = master == null ? (Ctx.Doc != null && Ctx.Doc.GetType() == 1 ? Ctx.Doc : null) : app.GetOpenDocumentByName(master) as IModelDoc2;
            if (m == null || m.GetType() != 1) Ctx.Fail("Cab.Follows: " + (master == null ? "name the master: Cab.Follows(@\"<path of the master part>\")" : "the master '" + master + "' is not an open part; open it first (sw_session open)"));
            asm.ForceRebuild3(false);
            List<CabPanel> panels = Read(m); object[] comps = ((IAssemblyDoc)asm).GetComponents(true) as object[];
            List<string> bad = new List<string>(), loose = new List<string>(); int n = 0;
            if (comps != null) foreach (object o in comps)
            {
                IComponent2 c = o as IComponent2; if (c == null) continue;
                string file = Path.GetFileNameWithoutExtension(c.GetPathName() ?? "");
                CabPanel pan = panels.FirstOrDefault(p => string.Equals(SafeFile(p.Name), file, StringComparison.OrdinalIgnoreCase));
                if (pan == null) continue; // not one of the master's panels (hardware, say)
                n++; object info; object[] bs = null; try { bs = c.GetBodies3(0, out info) as object[]; } catch { }
                if (bs == null || bs.Length != 1) { bad.Add(c.Name2 + " (" + (bs == null ? "no body could be read; resolve the component" : bs.Length + " bodies") + ")"); continue; }
                IBody2 cb = (IBody2)bs[0]; double v1 = Bodies.Volume(cb), v0 = Bodies.Volume(pan.Body); double[] b1 = Bodies.Box(cb), b0 = Bodies.Box(pan.Body);
                bool isFixed = c.IsFixed(), same = Math.Abs(v1 - v0) <= 1e-6 * Math.Max(1, v0);
                if (isFixed) { for (int i = 0; i < 6; i++) if (Math.Abs(b1[i] - b0[i]) > 0.01) same = false; }
                else
                {
                    loose.Add(c.Name2);
                    double[] s1 = { b1[3] - b1[0], b1[4] - b1[1], b1[5] - b1[2] }, s0 = { b0[3] - b0[0], b0[4] - b0[1], b0[5] - b0[2] }; Array.Sort(s1); Array.Sort(s0);
                    for (int i = 0; i < 3; i++) if (Math.Abs(s1[i] - s0[i]) > 0.01) same = false;
                }
                if (!same) bad.Add(c.Name2 + " (" + Ctx.N(v1) + " mm3, box " + Bodies.BoxText(cb) + "; panel '" + pan.Name + "' is " + Ctx.N(v0) + " mm3, box " + Bodies.BoxText(pan.Body) + ")");
            }
            if (n == 0) Ctx.Fail("Cab.Follows: no component of " + DocName(asm) + " is a panel of " + DocName(m) + " (parts are matched to panels by file name)");
            if (bad.Count > 0) Ctx.Fail("assembly " + DocName(asm) + " does not follow " + DocName(m) + ": " + bad.Count + " of " + n + " components differ from their panels: " + string.Join("; ", bad.ToArray()) +
                ". Rebuild the master (it must be open and rebuilt after the change), then run Cab.Follows again; a part opened in its own window follows on its next rebuild.");
            Ctx.Print("Assembly " + DocName(asm) + " follows " + DocName(m) + ": after a rebuild, " + n + " of " + n + " components match their panel bodies in volume and box" +
                (loose.Count > 0 ? " (" + string.Join(", ", loose.ToArray()) + " floating: volume and size)" : "") + ".");
            return n;
        }
    }
}
