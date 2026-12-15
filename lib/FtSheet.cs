// Sheet metal (docs/DESIGN.md N1 to N4, R26, R27; Phase 5). DESIGN names this file lib/Sm.cs. It holds two things:
// - Ft.BaseFlange, Ft.EdgeFlange, Ft.SketchedBend and Ft.EditFlange, on the Ft contract: the purpose name first, numbers or parameter
//   names / expressions (then linked), the feature's own dimensions named, one printed line, a failure that says what to do;
// - Sm: sm_t, sm_r and sm_k written into every Sheet-Metal feature (Sync; 4.5: pushed into the feature data, never linked by an
//   equation), Sm.SetIn (Par.SetIn once Par is partial), the R26 / R27 check, the bend list (N4) and the flat-pattern DXF with its
//   own layers (N3).
// First written on 2026-12-11, before P39 to P42 ran. Every sheet-metal interop member is reached
// late bound through IDispatch (Sm.Call, Sm.Get, Sm.Put and their Try forms), so a wrong name or argument list fails the call that
// uses it, naming the probe that settles it, and never the compile of every script and of sw-mcp.exe. Each such line carries
// "UNCONFIRMED (P4x)"; when the probe's result is in PROBES.md the line becomes a typed call or its candidate list shrinks to the one
// that worked. Typed calls are only members that other lib and src files already compile against (GetDefinition, ModifyDefinition,
// SetSuppression2, IsSuppressed, GetParents, ExportToDWG2, CheckFeatureUse, IsBendLine, GetBendLineDirection, GetExtremePoint, ...).
// Lengths in mm and angles in degrees at the surface; metres and radians in the API. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // Where a flange or a sketched bend sits against its edge or bend line: Ft.MaterialInside, Ft.MaterialOutside, Ft.BendOutside, and
    // Ft.BendCentreline (sketched bends only).
    public class FtBendPosition
    {
        internal string Text; internal string[] Names; internal bool SketchedOnly;
        public override string ToString() { return Text; }
    }

    // Where a flange length is measured from: Ft.OuterSharp or Ft.InnerSharp.
    public class FtLengthFrom
    {
        internal string Text; internal string[] Names;
        public override string ToString() { return Text; }
    }

    public static partial class Ft
    {
        // swSketchCheckFeature_SHEETMETAL_BASEFLANGE (sw_api_docs): one contour, open or closed.
        const int SmUseBaseFlange = 22;
        const int SmBaseFlangeDef = 34, SmSketchBendDef = 35;   // swFeatureNameID_e.swFmBaseFlange, swFmSketchBend (PROBES P39, P39b)
        // Selection marks for the flange edges, the bend-line sketch and the fixed face. UNCONFIRMED (P39): 0 is a guess; the probe
        // tries 0, 1, 2 and 4 and prints which one made the feature.
        const int MarkFlangeEdge = 0, MarkBendSketch = 0, MarkFixedFace = 0;
        static readonly Regex DefaultSheetMetal = new Regex(@"^Sheet-Metal\d+$", RegexOptions.CultureInvariant);
        static readonly Regex DefaultFlatPattern = new Regex(@"^Flat-Pattern\d+$", RegexOptions.CultureInvariant);

        // Positions (swFlangePositionTypes_e) and length references (swFlangeDimTypes_e). UNCONFIRMED (P39): the enum and member names;
        // P39 dumps enum:*Flange* and enum:*Position*. No number is guessed: a name not in the interop fails the call that uses it.
        public static FtBendPosition MaterialInside { get { return BendPos("material inside", false, "MaterialInside"); } }
        public static FtBendPosition MaterialOutside { get { return BendPos("material outside", false, "MaterialOutside"); } }
        public static FtBendPosition BendOutside { get { return BendPos("bend outside", false, "BendOutside"); } }
        public static FtBendPosition BendCentreline { get { return BendPos("bend centreline", true, "BendCenterLine", "BendCenterline", "BendCentreLine"); } }
        public static FtLengthFrom OuterSharp { get { return LengthFrom("from the outer virtual sharp", "OuterVirtualSharp"); } }
        public static FtLengthFrom InnerSharp { get { return LengthFrom("from the inner virtual sharp", "InnerVirtualSharp"); } }

        static FtBendPosition BendPos(string text, bool sketchedOnly, params string[] keys)
        {
            FtBendPosition p = new FtBendPosition(); p.Text = text; p.SketchedOnly = sketchedOnly; List<string> n = new List<string>();
            foreach (string k in keys) { n.Add("swFlangePositionTypes_e.swFlangePositionType" + k); n.Add("swSketchBendPositionTypes_e.swSketchBendPositionType" + k); }
            p.Names = n.ToArray(); return p;
        }

        static FtLengthFrom LengthFrom(string text, string key)
        {
            FtLengthFrom f = new FtLengthFrom(); f.Text = text;
            f.Names = new string[] { "swFlangeDimTypes_e.swFlangeDimType" + key, "swFlangeDimTypes_e.swFlangeDim" + key };
            return f;
        }

        // Ft's volume for Sm (Volume is private to Ft).
        internal static double VolumeOf(IModelDoc2 doc) { return Volume(doc); }

        // The display dimensions of the features and of their sub-features (a flange's profile sketch), each keeping its owner in FullName.
        static List<OwnDim> SheetDims(params IFeature[] fs)
        {
            List<OwnDim> r = new List<OwnDim>();
            foreach (IFeature f in fs)
            {
                if (f == null) continue; r.AddRange(Dims(f));
                IFeature s = f.GetFirstSubFeature() as IFeature;
                while (s != null) { r.AddRange(Dims(s)); s = s.GetNextSubFeature() as IFeature; }
            }
            return r;
        }

        static string DimList(List<OwnDim> dims)
        {
            return dims.Count == 0 ? "none" : string.Join(", ", dims.Select(x => x.D.FullName.Split('@')[0] + "@" + Owner(x) + " = " + Ctx.N(x.V) + " (" + KindName(x.Kind) + ")").ToArray());
        }

        static string Owner(OwnDim d) { string[] p = d.D.FullName.Split('@'); return p.Length > 1 ? p[1] : "?"; }

        // Names the untaken dimension of this kind and value (preferring one whose SOLIDWORKS name contains prefer), on whichever of the
        // feature and its sub-features owns it, and links it when expr is given. Not found: fails when must, else null.
        static string NameIn(IFeature f, List<OwnDim> dims, int kind, double value, string name, string expr, bool must, string prefer)
        {
            Func<OwnDim, bool> fits = x => !x.Taken && x.Kind == kind && Math.Abs(x.V - value) < 1e-6 * Math.Max(1, Math.Abs(value));
            OwnDim hit = prefer == null ? null : dims.FirstOrDefault(x => fits(x) && x.D.Name.IndexOf(prefer, StringComparison.OrdinalIgnoreCase) >= 0);
            if (hit == null) hit = dims.FirstOrDefault(fits);
            if (hit == null)
            {
                if (must) Ctx.Fail("the " + KindName(kind) + " dimension " + Ctx.N(value) + " of '" + f.Name + "' was not found; its dimensions and its sub-features' are: " + DimList(dims));
                return null;
            }
            hit.Taken = true; string owner = Owner(hit); hit.D.Name = name; string full = name + "@" + owner;
            if (expr != null) Par.Bind(full, expr);
            return full + (expr != null ? " = " + Par.Rhs(expr) : "");
        }

        // The Sheet-Metal and Flat-Pattern features SOLIDWORKS adds with the first base flange get purpose names (R14's Phase 5 names).
        static List<string> RenameAuto(IModelDoc2 doc)
        {
            List<string> r = new List<string>();
            foreach (IFeature f in Sm.OfType(doc, Sm.TypeSheetMetal)) if (DefaultSheetMetal.IsMatch(f.Name)) r.Add(RenameTo(doc, f, "Sheet metal"));
            foreach (IFeature f in Sm.OfType(doc, Sm.TypeFlat)) if (DefaultFlatPattern.IsMatch(f.Name)) r.Add(RenameTo(doc, f, "Flat pattern"));
            return r;
        }

        static string RenameTo(IModelDoc2 doc, IFeature f, string want)
        {
            string was = f.Name, n = want; for (int i = 2; Sk.Feature(doc, n) != null; i++) n = want + " " + i;
            f.Name = n; return was + " -> '" + f.Name + "'";
        }

        // A flange's own profile sketch (a sub-feature) gets the flange's name + " profile". UNCONFIRMED (P39): that the edge flange keeps
        // its profile as a ProfileFeature sub-feature.
        static string NameProfile(IModelDoc2 doc, IFeature f, string want)
        {
            IFeature s = f.GetFirstSubFeature() as IFeature;
            while (s != null)
            {
                if (s.GetTypeName2() == "ProfileFeature") { if (Sk.DefaultFeatureName.IsMatch(s.Name)) RenameTo(doc, s, want); return s.Name; }
                s = s.GetNextSubFeature() as IFeature;
            }
            return null;
        }

        static string RadiusText(double rr, string rexpr, string radius)
        {
            return double.IsNaN(rr) ? "bend radius " + radius + " (from the Sheet-Metal feature)" : "own bend radius " + Ctx.N(rr) + " mm" + (rexpr != null ? " = " + Par.Rhs(rexpr) : "") + " (R27 waiver)";
        }

        // ---------------------------------------------------------------- N1 base flange

        // A plate from a closed profile, or a formed section from an open one (depth: a number, a parameter, Ft.Blind or Ft.MidPlane).
        // Thickness, bend radius and K-factor come from parameters (R27) and are pushed into the Sheet-Metal feature, never linked;
        // reverse puts the thickness on the other side of the sketch.
        public static IFeature BaseFlange(string name, object sketch, string thickness = "sm_t", string radius = "sm_r", string kFactor = "sm_k", object depth = null, bool reverse = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.BaseFlange"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "base flange");
            IFeature skf = SketchOf(doc, sketch); ISketch sk = skf.GetSpecificFeature2() as ISketch;
            if (sk == null) Ctx.Fail("could not read the sketch '" + skf.Name + "'");
            int open = 0, closed = 0, use = sk.CheckFeatureUse(SmUseBaseFlange, ref open, ref closed);
            if (use != 0) Ctx.Fail("sketch '" + skf.Name + "' cannot make a base flange (CheckFeatureUse " + use + ": " + SkRead.CheckUseName(use) + "): it takes one contour, open or closed, with no crossings (R4)");
            if (open + closed != 1) Ctx.Fail("a base flange takes one contour; '" + skf.Name + "' has " + open + " open and " + closed + " closed. One profile per base flange (R9)");
            double t = Sm.ParValue(thickness, "thickness"), r = Sm.ParValue(radius, "bend radius"), k = Sm.ParValue(kFactor, "K-factor");
            Sm.CheckValues(t, r, k);
            double dv = 0; string dexpr = null; bool mid = false;
            if (closed == 1 && depth != null) Ctx.Fail("'" + skf.Name + "' is a closed profile, which makes a plate " + Ctx.N(t) + " mm thick (" + thickness + "): leave depth out");
            if (open == 1)
            {
                if (depth == null) Ctx.Fail("'" + skf.Name + "' is an open profile, which makes a formed section: give its depth (a number, a parameter, Ft.Blind(...) or Ft.MidPlane(...))");
                FtEnd e = depth as FtEnd;
                if (e != null) { if (e.T != 0 && e.T != 6) Ctx.Fail("a base flange's depth is Ft.Blind or Ft.MidPlane, not " + e.Text); mid = e.T == 6; dv = Val(e.Depth, "base flange depth", out dexpr); }
                else dv = Val(depth, "base flange depth", out dexpr);
                if (!(dv > 0)) Ctx.Fail("the base flange depth must be positive (" + Ctx.N(dv) + ")");
            }
            double before = Volume(doc);
            IFeatureManager fm = doc.FeatureManager;
            doc.ClearSelection2(true);
            if (!skf.Select2(false, 0)) Ctx.Fail("could not select the sketch '" + skf.Name + "'");
            // PROBES P39, P39c: the definition route, typed (late bound, AccessSelections and Initialize fail). The K-factor goes in at
            // creation through Initialize's custom bend allowance: KFactor set on the definition is ignored, and the part's K cannot be
            // changed afterwards (Sm.Sync then writes each bend's own allowance).
            IBaseFlangeFeatureData d = fm.CreateDefinition(SmBaseFlangeDef) as IBaseFlangeFeatureData;
            if (d == null) Ctx.Fail("IFeatureManager.CreateDefinition(base flange) returned null: is Sheet Metal available on this seat?");
            CustomBendAllowance cba = fm.CreateCustomBendAllowance(); cba.Type = Sm.KType(); cba.KFactor = k;
            d.Initialize(false, true, cba, false, 1, true, 0.5, 0.0001, 0.0001);
            d.OverrideDefaultSheetMetalParameters = true; d.Thickness = Ctx.M(t); d.BendRadius = Ctx.M(r);
            if (open == 1) { d.D1OffsetType = mid ? 6 : 0; d.D1OffsetDistance = Ctx.M(dv); }   // swEndConditions_e: blind 0 (PROBES P39); mid plane 6 UNCONFIRMED at creation
            if (reverse) d.ReverseThickness = !d.ReverseThickness;
            IFeature f = fm.CreateFeature(d) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "base flange", "IFeatureManager.CreateFeature returned null with no error");
            List<string> auto = RenameAuto(doc);
            // R27: the Sheet-Metal feature holds thickness, radius and K from the base flange.
            IFeature smf = Sm.SheetOf(doc);
            double[] v = Sm.Values(smf);
            if (!Sm.Same(v, t, r, k)) Ctx.Fail("'" + smf.Name + "' reads " + Sm.ValuesText(v[0], v[1], v[2], null, null, null) + " after the base flange, not " + Sm.ValuesText(t, r, k, thickness, radius, kFactor) + " (R27)" + Undo(doc, f));
            // Own dimensions. The depth of a formed section is linked; thickness and radius are named, never linked (4.5, R27).
            // PROBES P39: no display dimension holds thickness or radius; a formed section's depth is D2@<base flange>.
            List<OwnDim> dims = SheetDims(f, smf);
            string dn = open == 1 ? NameIn(f, dims, 0, dv, "depth", dexpr, true, null) : null;
            NameIn(f, dims, 0, t, "thickness", null, false, "Thick");
            NameIn(f, dims, 0, r, "bend_r", null, false, null);
            Rebuilt(doc, f);
            double after = Volume(doc); Changed(before, after, "base flange '" + name + "'");
            Ctx.Print("Base flange '" + name + "' [" + f.GetTypeName2() + "] from '" + skf.Name + "' (" + (closed == 1 ? "closed: a plate" : "open: a formed section, " + (mid ? "mid plane " : "") + "depth " + Ctx.N(dv) + " mm" + (dn != null ? " (" + dn + ")" : "")) +
                (reverse ? ", thickness reversed" : "") + "): " + Sm.ValuesText(t, r, k, thickness, radius, kFactor) + "; in '" + smf.Name + "'" + (auto.Count > 0 ? " (" + string.Join(", ", auto.ToArray()) + ")" : "") + "; " + Delta(before, after) + ".");
            return f;
        }

        // ---------------------------------------------------------------- N2 edge flange and sketched bend

        // A flange on one model edge of the sheet (PROBES P39e: one edge per flange on this seat). length: how far it stands out, from the
        // outer virtual sharp (default; 90 deg only for now) or, with lengthFrom: Ft.InnerSharp, from the face the edge is on. angle
        // defaults to 90. The profile is drawn in the sketch SOLIDWORKS makes on the edge (IModelDoc2.InsertSketchForEdgeFlange), fully
        // defined: its corners on the edge's ends and its height named "flange_len" and linked (outer: length - sm_t). radius: a bend
        // radius of its own, only with radiusWhy (R27, stored like a waiver). Edges go stale after a rebuild: pick them again.
        public static IFeature EdgeFlange(string name, object edges, object length, object angle = null, FtBendPosition position = null, FtLengthFrom lengthFrom = null, object radius = null, string radiusWhy = null)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.EdgeFlange"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "edge flange");
            if (Sm.OfType(doc, Sm.TypeSheetMetal).Count == 0) Ctx.Fail("this part has no sheet metal yet: Ft.BaseFlange first");
            List<object> es = EdgeList(edges, "an edge flange");
            if (es.Count != 1) Ctx.Fail("one edge per edge flange (PROBES P39e: the several-edge call returns null on this seat): make one flange per edge");
            IEdge edge = es[0] as IEdge;
            if (edge == null) Ctx.Fail("an edge flange takes a model edge (Pick.EdgeAt, Pick.OuterEdges(face)), not " + es[0].GetType().Name);
            string lexpr, aexpr = null; double len = Val(length, "flange length", out lexpr);
            double ang = angle == null ? 90 : Val(angle, "flange angle", out aexpr);
            if (!(len > 0)) Ctx.Fail("the flange length must be positive (" + Ctx.N(len) + ")");
            if (!(ang > 0 && ang < 180)) Ctx.Fail("a flange angle is above 0 and below 180 degrees (" + Ctx.N(ang) + ")");
            if (position == null) position = MaterialInside;
            if (position.SketchedOnly) Ctx.Fail("an edge flange sits material inside, material outside or bend outside; bend centreline is for sketched bends");
            if (lengthFrom == null) lengthFrom = OuterSharp;
            bool outer = lengthFrom.Text == OuterSharp.Text;
            if (outer && Math.Abs(ang - 90) > 1e-9) Ctx.Fail("a length from the outer virtual sharp works at 90 deg only for now: give the height above the face the edge is on, with lengthFrom: Ft.InnerSharp");
            double rr = double.NaN; string rexpr = null;
            if (radius != null)
            {
                if (string.IsNullOrEmpty(radiusWhy)) Ctx.Fail("a bend radius of its own needs a reason (R27): add radiusWhy: \"<why this bend differs from sm_r>\", or leave radius out so the flange takes sm_r");
                rr = Val(radius, "flange bend radius", out rexpr); if (!(rr > 0)) Ctx.Fail("the bend radius must be positive (" + Ctx.N(rr) + ")");
            }
            IFeature smf = Sm.SheetOf(doc); double t = Sm.Values(smf)[0];
            double h = outer ? len - t : len;
            if (!(h > 0)) Ctx.Fail("a flange " + Ctx.N(len) + " mm from the outer virtual sharp is not taller than the sheet (" + Ctx.N(t) + " mm)");
            int pos = Sm.EnumOf("flange position " + position.Text, "P39", position.Names);
            int fromType = Sm.EnumOf("flange length " + lengthFrom.Text, "P39", lengthFrom.Names);
            // The edge's ends and its thickness face, read before anything changes: the profile goes on the side away from the sheet.
            IVertex v1 = edge.GetStartVertex() as IVertex, v2 = edge.GetEndVertex() as IVertex;
            if (v1 == null || v2 == null) Ctx.Fail("the flange edge has no end vertices: pick a straight edge of the sheet's rim");
            double[] p1 = Mm((double[])v1.GetPoint()), p2 = Mm((double[])v2.GetPoint());
            double el = Math.Sqrt(Sq(p2[0] - p1[0]) + Sq(p2[1] - p1[1]) + Sq(p2[2] - p1[2]));
            IFace2 thin = ThinFace(edge, el, t);
            double[] tb = (double[])thin.GetBox(); double[] tc = { (tb[0] + tb[3]) * 500, (tb[1] + tb[4]) * 500, (tb[2] + tb[5]) * 500 };
            string on = Pick.Describe(edge);
            double before = Volume(doc); IFeatureManager fm = doc.FeatureManager;
            List<string> top0 = TopNames(doc);
            doc.ClearSelection2(true);
            IFeature pf = doc.InsertSketchForEdgeFlange(edge, ang * Math.PI / 180.0, false) as IFeature;   // PROBES P39c: an empty sketch, not left open
            if (doc.SketchManager.ActiveSketch != null) doc.SketchManager.InsertSketch(true);
            if (pf == null) Ctx.Fail("IModelDoc2.InsertSketchForEdgeFlange returned null for the " + on);
            string pn = name + " profile"; for (int i = 2; Sk.Feature(doc, pn) != null; i++) pn = name + " profile " + i;
            pf.Name = pn;
            SkSketch s = Sk.Edit(pn);
            double[] a = s.FromModel(p1[0], p1[1], p1[2]), b = s.FromModel(p2[0], p2[1], p2[2]), c = s.FromModel(tc[0], tc[1], tc[2]);
            if (Math.Abs(a[1] - b[1]) > 1e-6) Ctx.Fail("the " + on + " does not run along the x axis of the profile sketch SOLIDWORKS made for it (sketch y " + Ctx.N(a[1]) + " and " + Ctx.N(b[1]) + "), as it did on every install tried (PROBES P39d), so the flange's side cannot be told; nothing was made from it");
            double side = c[1] - a[1];
            if (Math.Abs(side) < 1e-6) Ctx.Fail("could not tell which side of the " + on + " the sheet is on");
            double y2 = a[1] + (side > 0 ? -h : h);
            SkRect rect = s.CornerRect(Math.Min(a[0], b[0]), a[1], Math.Max(a[0], b[0]), y2);
            SkPoint[] corners = { rect.BL, rect.BR, rect.TR, rect.TL };
            s.Coincident(NearestOf(corners, a), s.Ref(v1)); s.Coincident(NearestOf(corners, b), s.Ref(v2));
            string hexpr = outer ? "(" + (lexpr != null ? Par.Rhs(lexpr) : Ctx.N(len)) + ") - " + Par.Rhs("sm_t") : lexpr;
            if (outer) Sm.ParValue("sm_t", "thickness");
            SkDim hd = s.Length(rect.Left, "flange_len", h);
            if (hexpr != null) hd.Bind(hexpr);
            s.Close();
            pf = Sk.Feature(doc, pn);
            IEdge e2 = Pick.EdgeAt((p1[0] + p2[0]) / 2, (p1[1] + p2[1]) / 2, (p1[2] + p2[2]) / 2);
            doc.ClearSelection2(true);
            int opts = 128 | (radius == null ? 1 : 0);   // swInsertEdgeFlangeUseDefaultRelief, swInsertEdgeFlangeUseDefaultRadius
            // PROBES P39e: the single-edge call, typed; InsertSheetMetalEdgeFlange2 and the definition route return null on this seat.
            IFeature f = fm.InsertSheetMetalEdgeFlange((Edge)e2, (Feature)pf, opts, ang * Math.PI / 180.0, radius == null ? 0 : Ctx.M(rr), pos, Ctx.M(h), 0, 0.5, 0.0001, 0.0001, fromType, null) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "edge flange", "IFeatureManager.InsertSheetMetalEdgeFlange returned null: the profile '" + pn + "' is kept for a look");
            // The flange takes the profile under a default name (Sketch9 in t19a): give it back its purpose name.
            if (Sk.Feature(doc, pn) == null)
            {
                object[] ps = f.GetParents() as object[];
                if (ps != null) foreach (object o in ps) { IFeature q = o as IFeature; if (q != null && q.GetTypeName2() == "ProfileFeature" && Sk.DefaultFeatureName.IsMatch(q.Name)) { q.Name = pn; break; } }
            }
            List<string> extra = TopNames(doc).Where(x => !top0.Contains(x) && x != name && x != pn).ToList();
            List<OwnDim> dims = SheetDims(f);
            string an = NameIn(f, dims, 1, ang, "angle", aexpr, aexpr != null, null);
            if (radius != null) { NameIn(f, dims, 0, rr, "bend_r", rexpr, rexpr != null, null); Sm.Waive(doc, name, "bend radius " + Ctx.N(rr) + " mm instead of sm_r: " + radiusWhy); }
            string kt = Sm.MatchK(doc, f);
            Rebuilt(doc, f);
            double after = Volume(doc); Changed(before, after, "edge flange '" + name + "'");
            Ctx.Print("Edge flange '" + name + "' [" + f.GetTypeName2() + "] on " + on + ": " + Ctx.N(ang) + " deg" + (an != null ? " (" + an + ")" : "") +
                ", length " + Ctx.N(len) + " mm (flange_len@" + pn + (hexpr != null ? " = " + Par.Rhs(hexpr) : "") + ") " + lengthFrom.Text + ", " + position.Text + ", " + RadiusText(rr, rexpr, "sm_r") +
                (kt != null ? ", " + kt : "") + "; profile '" + pn + "'" + (extra.Count > 0 ? " (SOLIDWORKS also added " + string.Join(", ", extra.Select(x => "'" + x + "'").ToArray()) + ")" : "") + "; " + Delta(before, after) + ".");
            return f;
        }

        static double Sq(double x) { return x * x; }
        static double[] Mm(double[] m) { return new double[] { m[0] * 1000, m[1] * 1000, m[2] * 1000 }; }
        static SkPoint NearestOf(SkPoint[] ps, double[] at)
        {
            SkPoint best = null; double bd = double.MaxValue;
            foreach (SkPoint q in ps) { double dd = Sq(q.X - at[0]) + Sq(q.Y - at[1]); if (dd < bd) { bd = dd; best = q; } }
            return best;
        }
        static List<string> TopNames(IModelDoc2 doc)
        {
            List<string> r = new List<string>(); IFeature f = doc.FirstFeature() as IFeature;
            while (f != null) { r.Add(f.Name); f = f.GetNextFeature() as IFeature; }
            return r;
        }
        // The face beside a rim edge that is the sheet's thickness: as wide as t.
        static IFace2 ThinFace(IEdge e, double lenMm, double t)
        {
            object[] adj = e.GetTwoAdjacentFaces2() as object[]; IFace2 best = null; double bd = double.MaxValue;
            if (adj != null) foreach (object o in adj) { IFace2 fc = o as IFace2; if (fc == null) continue; double w = fc.GetArea() * 1e6 / lenMm, dd = Math.Abs(w - t); if (dd < bd) { bd = dd; best = fc; } }
            if (best == null || bd > 0.05 * t) Ctx.Fail("the edge is not on the rim of the sheet: neither face beside it is " + Ctx.N(t) + " mm wide (pick an edge where the sheet's thickness face meets its top or bottom face)");
            return best;
        }

        // Bends the sheet along a fully defined one-line sketch drawn on face. fixedFace: the side that stays put, as a model point in
        // mm on face (new double[] { x, y, z }) or another face of that side. angle as a number or parameter (named "angle", linked).
        // flipSide bends the other way. radius: a radius of its own, only with radiusWhy (R27).
        public static IFeature SketchedBend(string name, object face, object lineSketch, object angle, FtBendPosition position = null, object fixedFace = null, bool flipSide = false, object radius = null, string radiusWhy = null)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.SketchedBend"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "sketched bend");
            if (Sm.OfType(doc, Sm.TypeSheetMetal).Count == 0) Ctx.Fail("this part has no sheet metal yet: Ft.BaseFlange first");
            IFace2 on = face as IFace2; if (on == null) Ctx.Fail("face: the planar face the bend line is drawn on (Pick.Face, Pick.FaceAt)");
            IFeature skf = SketchOf(doc, lineSketch); ISketch sk = skf.GetSpecificFeature2() as ISketch;
            if (sk == null) Ctx.Fail("could not read the sketch '" + skf.Name + "'");
            int lines = 0, other = 0; object[] segs = sk.GetSketchSegments() as object[];
            if (segs != null) foreach (object o in segs) { ISketchSegment g = (ISketchSegment)o; if (g.ConstructionGeometry) continue; if (g.GetType() == 0) lines++; else other++; }
            if (lines != 1 || other != 0) Ctx.Fail("a sketched bend takes a sketch of one line (construction lines are fine); '" + skf.Name + "' has " + lines + " lines and " + other + " other segments");
            if (sk.GetConstrainedStatus() != 3) Ctx.Fail("the bend line sketch '" + skf.Name + "' is not fully defined: locate the line from a datum edge (bend1_x) (R1)");
            SkXf xf = new SkXf(sk); double[] n = xf.Axis(2), fn = on.Normal as double[];
            ISurface su = on.GetSurface() as ISurface;
            if (fn == null || su == null || !su.IsPlane() || Math.Abs(n[0] * fn[0] + n[1] * fn[1] + n[2] * fn[2]) < 1 - 1e-9) Ctx.Fail("the bend line sketch '" + skf.Name + "' does not lie on the " + Pick.Describe(on));
            double[] pp = su.PlaneParams as double[];
            if (Math.Abs(xf.FromModel(pp[3] * 1000, pp[4] * 1000, pp[5] * 1000)[2]) > 1e-4) Ctx.Fail("the bend line sketch '" + skf.Name + "' is parallel to the " + Pick.Describe(on) + " but not on it");
            string aexpr; double ang = Val(angle, "bend angle", out aexpr);
            if (!(ang > 0 && ang <= 180)) Ctx.Fail("a bend angle is above 0 and at most 180 degrees (" + Ctx.N(ang) + ")");
            if (position == null) position = BendCentreline;
            double rr = double.NaN; string rexpr = null;
            if (radius != null)
            {
                if (string.IsNullOrEmpty(radiusWhy)) Ctx.Fail("a bend radius of its own needs a reason (R27): add radiusWhy: \"<why>\", or leave radius out so the bend takes sm_r");
                rr = Val(radius, "bend radius", out rexpr); if (!(rr > 0)) Ctx.Fail("the bend radius must be positive (" + Ctx.N(rr) + ")");
            }
            if (fixedFace == null) Ctx.Fail("fixedFace: the side that stays put, as a model point in mm on the face (new double[] { x, y, z }) or a face of that side");
            double[] fp = fixedFace as double[]; IFace2 ff = fixedFace as IFace2;
            if (fp == null && ff == null) Ctx.Fail("fixedFace must be new double[] { x, y, z } (mm) or a face, not " + fixedFace.GetType().Name);
            if (fp != null && fp.Length != 3) Ctx.Fail("fixedFace as a point is new double[] { x, y, z } in mm");
            int pos = Sm.EnumOf("bend position " + position.Text, "P39", position.Names);
            if (fp == null)
            {
                double[] bx = (double[])ff.GetBox(); double[] q = ff.GetClosestPointOn((bx[0] + bx[3]) / 2, (bx[1] + bx[4]) / 2, (bx[2] + bx[5]) / 2) as double[];
                if (q == null) Ctx.Fail("could not find a point on the fixed face");
                fp = new double[] { q[0] * 1000, q[1] * 1000, q[2] * 1000 };
            }
            else ff = Pick.FaceAt(fp[0], fp[1], fp[2]);   // fails when the point is on no face
            string fixedText = "fixed side at (" + Ctx.N(fp[0]) + ", " + Ctx.N(fp[1]) + ", " + Ctx.N(fp[2]) + ")";
            double before = Volume(doc); IFeatureManager fm = doc.FeatureManager;
            // PROBES P39b: the bend sketch selected (mark 0), the fixed side as a point through SetFixedFace, typed. PROBES P41b/P41c:
            // once any cut comes before the bend, CreateFeature returns null unless the fixed face is selected too (appended).
            doc.ClearSelection2(true);
            if (!skf.Select2(false, 0)) Ctx.Fail("could not select the sketch '" + skf.Name + "'");
            ISketchedBendFeatureData d = fm.CreateDefinition(SmSketchBendDef) as ISketchedBendFeatureData;
            if (d == null) Ctx.Fail("IFeatureManager.CreateDefinition(sketched bend) returned null");
            d.SetFixedFace(Ctx.M(fp[0]), Ctx.M(fp[1]), Ctx.M(fp[2]), null);
            if (!((IEntity)ff).Select4(true, null)) Ctx.Fail("could not select the fixed face at (" + Ctx.N(fp[0]) + ", " + Ctx.N(fp[1]) + ", " + Ctx.N(fp[2]) + ")");
            d.BendAngle = ang * Math.PI / 180.0; d.PositionType = pos;
            if (flipSide) d.ReverseDirection = true;   // UNCONFIRMED (P39f)
            if (radius != null) { d.UseDefaultBendRadius = false; d.BendRadius = Ctx.M(rr); } else d.UseDefaultBendRadius = true;
            IFeature f = fm.CreateFeature(d) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "sketched bend", "IFeatureManager.CreateFeature returned null: is the fixed point on the sheet's face, beside the line?");
            List<OwnDim> dims = SheetDims(f);
            string an = NameIn(f, dims, 1, ang, "angle", aexpr, aexpr != null, null);
            if (radius != null) { NameIn(f, dims, 0, rr, "bend_r", rexpr, rexpr != null, null); Sm.Waive(doc, name, "bend radius " + Ctx.N(rr) + " mm instead of sm_r: " + radiusWhy); }
            string kt = Sm.MatchK(doc, f);
            Rebuilt(doc, f);
            double after = Volume(doc);   // bending keeps the sheet: the volume moves only through the K-factor, so no Changed() here
            Ctx.Print("Sketched bend '" + name + "' [" + f.GetTypeName2() + "] on line '" + skf.Name + "': " + Ctx.N(ang) + " deg" + (an != null ? " (" + an + ")" : "") + ", " + position.Text +
                (flipSide ? ", other side" : "") + ", " + fixedText + ", " + RadiusText(rr, rexpr, "sm_r") + (kt != null ? ", " + kt : "") + "; " + Delta(before, after) + ".");
            return f;
        }

        // Changes an edge flange's length, angle or position, or a sketched bend's angle or position (DESIGN N2). Ft.Edit (lib/FtEdit.cs) is
        // meant to send EdgeFlange and SketchBend features here; until it does, call this. A length or angle given as a parameter name
        // or expression is linked, a number is set and the link (if any) refused as Ft.Edit does.
        public static IFeature EditFlange(string name, object length = null, object angle = null, FtBendPosition position = null)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.EditFlange"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name); string type = f.GetTypeName2();
            bool edge = type == Sm.TypeEdgeFlange, bend = Sm.SketchBendTypes.Contains(type);
            if (!edge && !bend) Ctx.Fail("'" + name + "' is a " + type + ": Ft.EditFlange edits edge flanges and sketched bends (Ft.Edit the rest)");
            if (bend && length != null) Ctx.Fail("a sketched bend has no length: pass angle or position");
            if (length == null && angle == null && position == null) Ctx.Fail("nothing to change in '" + name + "': pass " + (edge ? "length, angle or position" : "angle or position"));
            if (position != null && edge && position.SketchedOnly) Ctx.Fail("an edge flange sits material inside, material outside or bend outside");
            double before = Volume(doc); List<string> did = new List<string>();
            if (length != null) did.Add(SetOwnIn(doc, f, "flange_len", length, 0));   // the profile's height: from the face the edge is on
            if (angle != null) did.Add(SetOwnIn(doc, f, "angle", angle, 1));
            if (position != null)
            {
                int pos = Sm.EnumOf("position " + position.Text, "P39", position.Names);
                object d = f.GetDefinition(); if (d == null) Ctx.Fail("could not read the definition of '" + name + "'");
                Sm.Put(d, "P39", pos, "PositionType", "FlangePositionType", "FlangePosition", "BendPosition");   // UNCONFIRMED (P39)
                Modify(doc, f, d); did.Add("position " + position.Text);
            }
            double after = Volume(doc);
            Ctx.Print("Edited '" + name + "' [" + type + "]: " + string.Join("; ", did.ToArray()) + "; " + Delta(before, after) + ".");
            return f;
        }

        // SetOwn on the feature, or on the sub-feature (its profile sketch) that owns the named dimension. UNCONFIRMED (P39): which owns it.
        static string SetOwnIn(IModelDoc2 doc, IFeature f, string dimName, object v, int kind)
        {
            if (doc.Parameter(dimName + "@" + f.Name) != null) return SetOwn(doc, f, dimName, v, kind);
            IFeature s = f.GetFirstSubFeature() as IFeature;
            while (s != null) { if (doc.Parameter(dimName + "@" + s.Name) != null) return SetOwn(doc, s, dimName, v, kind); s = s.GetNextSubFeature() as IFeature; }
            object[] ps = f.GetParents() as object[];   // an edge flange's profile sketch is its parent, not a sub-feature
            if (ps != null) foreach (object o in ps) { IFeature q = o as IFeature; if (q != null && doc.Parameter(dimName + "@" + q.Name) != null) return SetOwn(doc, q, dimName, v, kind); }
            Ctx.Fail("'" + f.Name + "' has no dimension named " + dimName + " (Ft.EdgeFlange and Ft.SketchedBend name them); its dimensions: " + DimList(SheetDims(f)));
            return null;
        }
    }

    // ---------------------------------------------------------------- results

    // One bend of the flat (N4), in fold order. Direction is seen from the flat's fixed face and matches the DXF layers.
    public class SmBend
    {
        public int Order; public string Id, Feature, Direction;
        public double Angle, Radius, K, Allowance, Deduction, LineLength, ToEdgeA, ToEdgeB;
        public bool KPlaceholder, RPlaceholder;
        public double[] A, B;            // bend-line ends in the flat sketch's plane (sketch x, y; mm): what the DXF is matched against
        public double[] ModelA, ModelB;  // the same in model coordinates (mm)
        public string Line()
        {
            return "Bend " + Order + " '" + Feature + "'" + (Id != null && Id != Feature ? " (" + Id + ")" : "") + ": " + (double.IsNaN(Angle) ? "angle ?" : Ctx.N(Angle) + " deg") + " " + Direction +
                ", inside r " + Ctx.N(Radius) + " mm" + (RPlaceholder ? " (placeholder)" : "") + ", K " + Ctx.N(K) + (KPlaceholder ? " (placeholder)" : "") +
                ": BA " + Ctx.N(Allowance) + " mm, BD " + Ctx.N(Deduction) + " mm; bend line " + Ctx.N(LineLength) + " mm; to the outer edges " + Ctx.N(ToEdgeA) + " mm and " + Ctx.N(ToEdgeB) + " mm";
        }
    }

    // A hole or cut-out in the flat, for R26.
    public class SmHole
    {
        public double[] C; public double D; public double ToBend = double.NaN; public int NearBend;   // D 0: not round; ToBend: edge to the nearest bend line
    }

    public class SmFlat
    {
        public List<SmBend> Bends = new List<SmBend>(); public List<SmHole> Holes = new List<SmHole>();
        public double Width, Height, Thickness, K; public double MinX, MinY, MaxX, MaxY;   // the flat's box in the flat sketch's plane (mm)
        public bool Refolded; public string FlatFeature;
        public string Line() { return "Flat " + Ctx.N(Width) + " x " + Ctx.N(Height) + " mm, thickness " + Ctx.N(Thickness) + " mm, " + Bends.Count + (Bends.Count == 1 ? " bend" : " bends"); }
    }

    public class SmDxf
    {
        public string Path, Units, Matched; public double Width, Height, MinX, MinY;
        public int BendUp, BendDown, Cut, Expected;
        public Dictionary<string, int> Layers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<string> Text = new List<string>();
    }

    // ---------------------------------------------------------------- Sm

    public static class Sm
    {
        // R26 rules of thumb (DESIGN R26): a hole or cut-out at least HoleToBend * t + r from a bend line; plasma-cut holes at least
        // PlasmaHole * t in diameter (smaller ones are drilled). M10: K 0.44 for air-bent mild steel until a coupon bend calibrates it.
        public const double HoleToBend = 2.5, PlasmaHole = 1.5, KPlaceholder = 0.44;

        // IFeature.GetTypeName2 names, PROBES P39 and P39b.
        internal const string TypeSheetMetal = "SheetMetal", TypeFlat = "FlatPattern", TypeBaseFlange = "SMBaseFlange", TypeEdgeFlange = "EdgeFlange";
        internal static readonly string[] SketchBendTypes = { "SM3dBend" };   // PROBES P39b: Ft.SketchedBend's feature
        internal const string TypeBaseBend = "SketchBend";                         // PROBES P39: a formed base flange's own bends (BaseBend1, sub-features)
        internal static readonly string[] BendTypes = { "UiBend", "OneBend" };   // the flat pattern's sub-features, one per bend (P41)

        // ------------------------------------------------ late binding (every sheet-metal member until P39 to P42 confirm it)

        static string Inner(Exception e)
        {
            TargetInvocationException t = e as TargetInvocationException; Exception x = t != null && t.InnerException != null ? t.InnerException : e;
            return x.GetType().Name + ": " + x.Message;
        }

        internal static object TryCall(object o, string member, out string err, params object[] args)
        {
            err = null; if (o == null) { err = "has no object to call"; return null; }
            try { return o.GetType().InvokeMember(member, BindingFlags.InvokeMethod, null, o, args); }
            catch (Exception e) { err = "failed (" + Inner(e) + ")"; return null; }
        }

        // A method through IDispatch; a missing member or a COM error fails, naming the probe that recorded the member.
        internal static object Call(object o, string member, string probe, params object[] args)
        {
            string err; object r = TryCall(o, member, out err, args);
            if (err != null) Ctx.Fail(member + " " + err + " (" + ApiDiffers(probe) + ")");
            return r;
        }

        // The first of the properties that reads, or null.
        internal static object TryGet(object o, params string[] names)
        {
            if (o == null) return null;
            foreach (string n in names) { try { return o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null); } catch { } }
            return null;
        }

        internal static object Get(object o, string probe, params string[] names)
        {
            object v = TryGet(o, names);
            if (v == null) Ctx.Fail("none of " + string.Join(", ", names) + " reads on this object (" + ApiDiffers(probe) + ")");
            return v;
        }

        // Sets the first of the properties that takes the value; its name, or null.
        internal static string TryPut(object o, object value, params string[] names)
        {
            if (o == null) return null;
            foreach (string n in names) { try { o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, new object[] { value }); return n; } catch { } }
            return null;
        }

        internal static string Put(object o, string probe, object value, params string[] names)
        {
            string n = TryPut(o, value, names);
            if (n == null) Ctx.Fail("none of " + string.Join(", ", names) + " takes " + Convert.ToString(value, CultureInfo.InvariantCulture) + " (" + ApiDiffers(probe) + ")");
            return n;
        }

        // An interop enum value by "type.member" name, the first candidate this interop has. No number is guessed.
        internal static int EnumOf(string what, string probe, params string[] candidates)
        {
            foreach (string c in candidates)
            {
                int dot = c.IndexOf('.'); if (dot < 0) continue;
                int v = Ft.FtEnum(c.Substring(0, dot), c.Substring(dot + 1), int.MinValue); if (v != int.MinValue) return v;
            }
            Ctx.Fail(what + ": none of " + string.Join(", ", candidates) + " is in this interop (" + ApiDiffers(probe) + ")"); return 0;
        }

        // Why a late-bound sheet-metal member failed: this install's SOLIDWORKS API is not the one the library was tried on.
        static string ApiDiffers(string probe)
        {
            return "this SOLIDWORKS version's API differs from the one the library was tried on, PROBES " + probe + "; use the feature's dialog in SOLIDWORKS, and report the version";
        }

        static double ToD(object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); }
        static int ToI(object o) { return Convert.ToInt32(o, CultureInfo.InvariantCulture); }

        // ------------------------------------------------ parameters (R27)

        // Writes "name" = <inches>in (M13; DESIGN calls it Par.SetIn: Par is not partial, so it lives here until it is). Par.Get still
        // answers in mm. PROBES P42: an MMGS part takes "0.25in" (get_Value 6.35, kept through sw_parameters and a reopen); "1/4in" is
        // taken but reads 0.00984 mm and "0.25 in" is refused, so the value is always written as a plain decimal.
        public static void SetIn(string name, double inches, string note = null)
        {
            if (double.IsNaN(inches) || double.IsInfinity(inches)) Ctx.Fail("SetIn needs a number of inches");
            string text = inches.ToString("R", CultureInfo.InvariantCulture) + "in";
            if (text.IndexOfAny(new[] { 'E', 'e' }) >= 0) Ctx.Fail("SetIn writes plain decimals only (" + text + "): give it in mm with Par.Set");
            Par.Expr(name, text, note);
            double mm = Par.Get(name);
            if (Math.Abs(mm - inches * 25.4) > 1e-6) Ctx.Fail("'" + name + "' = " + text + " reads " + Ctx.N(mm) + ", not " + Ctx.N(inches * 25.4) + " mm: write it in mm with the inch value in the note, Par.Set(\"" + name + "\", " + Ctx.N(inches * 25.4) + ", \"" + Ctx.N(inches) + " in\")");
            Ctx.Print("Parameter " + name + " = " + text + " (" + Ctx.N(mm) + " mm)" + (string.IsNullOrEmpty(note) ? "" : " '" + note) + ".");
        }

        internal static double ParValue(string name, string what)
        {
            if (string.IsNullOrEmpty(name)) Ctx.Fail("the " + what + " needs a parameter name (R27)");
            if (Par.Find(name) < 0) Ctx.Fail("there is no parameter '" + name + "' for the " + what + ": add it first, for example Sm.SetIn(\"sm_t\", 0.25, \"plate\"), Par.Expr(\"sm_r\", \"\\\"sm_t\\\"\", \"placeholder\"), Par.Expr(\"sm_k\", \"0.44\", \"placeholder\") (R27)");
            return Par.Get(name);
        }

        internal static void CheckValues(double t, double r, double k)
        {
            if (!(t > 0)) Ctx.Fail("the thickness must be positive (" + Ctx.N(t) + " mm)");
            if (!(r >= 0)) Ctx.Fail("the bend radius must not be negative (" + Ctx.N(r) + " mm)");
            if (!(k > 0 && k < 1)) Ctx.Fail("the K-factor is between 0 and 1 (" + Ctx.N(k) + "); air-bent mild steel is about 0.42 to 0.45");
        }

        // A parameter still carrying the M10 placeholder: no note, or a note that says placeholder; for the radius also sm_r = "sm_t".
        static bool Placeholder(string name, bool radius)
        {
            if (name == null) return false;
            ParInfo p = null; try { p = ParRead.Get(name); } catch (__ScriptFail) { }
            if (p == null) return false;
            if (string.IsNullOrEmpty(p.Note) || p.Note.IndexOf("placeholder", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return radius && p.Expression != null && p.Expression.Replace(" ", "") == "\"sm_t\"";
        }

        internal static string ValuesText(double t, double r, double k, string tn, string rn, string kn)
        {
            return "thickness " + Ctx.N(t) + " mm" + (tn != null ? " = " + tn : "") + ", bend radius " + Ctx.N(r) + " mm" + (rn != null ? " = " + rn + (Placeholder(rn, true) ? " (placeholder)" : "") : "") +
                ", K " + (double.IsNaN(k) ? "unread" : Ctx.N(k)) + (kn != null ? " = " + kn + (Placeholder(kn, false) ? " (placeholder)" : "") : "");
        }

        // ------------------------------------------------ the Sheet-Metal feature's values

        internal static List<IFeature> OfType(IModelDoc2 doc, params string[] types)
        {
            List<IFeature> r = new List<IFeature>(); IFeature f = doc.FirstFeature() as IFeature;
            while (f != null)
            {
                if (types.Contains(f.GetTypeName2())) r.Add(f);
                IFeature s = f.GetFirstSubFeature() as IFeature;
                while (s != null) { if (types.Contains(s.GetTypeName2())) r.Add(s); s = s.GetNextSubFeature() as IFeature; }
                f = f.GetNextFeature() as IFeature;
            }
            return r;
        }

        internal static IFeature SheetOf(IModelDoc2 doc)
        {
            List<IFeature> l = OfType(doc, TypeSheetMetal);
            if (l.Count == 0) Ctx.Fail("no Sheet-Metal feature (type " + TypeSheetMetal + ") in this part: is it sheet metal?");
            return l[l.Count - 1];
        }

        internal static IFeature FlatOf(IModelDoc2 doc)
        {
            List<IFeature> l = OfType(doc, TypeFlat);
            if (l.Count == 0) Ctx.Fail("no Flat-Pattern feature (type " + TypeFlat + ") in this part: is it sheet metal?");
            return l[l.Count - 1];
        }

        internal static int KType() { return Ft.FtEnum("swBendAllowanceTypes_e", "swBendAllowanceKFactor", 2); }   // PROBES P39: Type 2 = K-factor

        // Thickness (mm), bend radius (mm) and K of a Sheet-Metal feature, typed (PROBES P39b). K is NaN when the allowance is not a K-factor.
        internal static double[] Values(IFeature sm)
        {
            ISheetMetalFeatureData d = sm.GetDefinition() as ISheetMetalFeatureData; if (d == null) Ctx.Fail("could not read the definition of '" + sm.Name + "'");
            CustomBendAllowance c = d.GetCustomBendAllowance();
            return new double[] { d.Thickness * 1000, d.BendRadius * 1000, c != null && c.Type == KType() ? c.KFactor : double.NaN };
        }

        internal static bool Same(double[] v, double t, double r, double k)
        {
            return Math.Abs(v[0] - t) < 1e-6 && Math.Abs(v[1] - r) < 1e-6 && !double.IsNaN(v[2]) && Math.Abs(v[2] - k) < 1e-9;
        }

        // Thickness and bend radius live in the base flange, which overrides the part's defaults: written through its definition after
        // AccessSelections, typed (PROBES P39b; Sheet-Metal1's own definition takes nothing while the base flange overrides).
        internal static void WriteTR(IModelDoc2 doc, double t, double r)
        {
            List<IFeature> bfs = OfType(doc, TypeBaseFlange); if (bfs.Count == 0) Ctx.Fail("no base flange (type " + TypeBaseFlange + ") in this part");
            foreach (IFeature bf in bfs)
            {
                IBaseFlangeFeatureData d = bf.GetDefinition() as IBaseFlangeFeatureData; if (d == null) Ctx.Fail("could not read the definition of '" + bf.Name + "'");
                if (!d.AccessSelections(doc, null)) Ctx.Fail("could not open '" + bf.Name + "' for editing (AccessSelections returned false)");
                // A refused or failed edit gives the selection access back (late bound, as PROBES P39 does), else the feature stays
                // open for editing and the next AccessSelections on it fails.
                bool trOk = false;
                try { d.Thickness = Ctx.M(t); d.BendRadius = Ctx.M(r); trOk = bf.ModifyDefinition(d, doc, null); }
                finally { if (!trOk) { string re; TryCall(d, "ReleaseSelectionAccess", out re); } }
                if (!trOk) Ctx.Fail("SOLIDWORKS refused thickness " + Ctx.N(t) + " mm and bend radius " + Ctx.N(r) + " mm for '" + bf.Name + "' (ModifyDefinition returned false)");
            }
        }

        // The K-factor of one bend: its own allowance when it has one, else the part's. NaN for a type this does not read.
        internal static double BendK(IFeature f, double partK)
        {
            string ty = f.GetTypeName2();
            if (ty == TypeEdgeFlange)
            {
                IEdgeFlangeFeatureData d = f.GetDefinition() as IEdgeFlangeFeatureData; if (d == null || d.UseDefaultBendAllowance) return partK;
                CustomBendAllowance c = d.GetCustomBendAllowance(); return c != null && c.Type == KType() ? c.KFactor : double.NaN;
            }
            if (SketchBendTypes.Contains(ty))
            {
                ISketchedBendFeatureData d = f.GetDefinition() as ISketchedBendFeatureData; if (d == null || d.UseDefaultBendAllowance) return partK;
                CustomBendAllowance c = d.GetCustomBendAllowance(); return c != null && c.Type == KType() ? c.KFactor : double.NaN;
            }
            return partK;   // a formed base flange's bends: UNCONFIRMED whether they can hold their own (P39f)
        }

        // Gives one bend its own K-factor allowance (the part's K is fixed when the base flange is made: PROBES P39c to P39e). Edge
        // flanges: PROBES P39e (the flat moved exactly as a part made with that K). Sketched bends: UNCONFIRMED (P39f).
        internal static void WriteK(IModelDoc2 doc, IFeature f, double k)
        {
            IFeatureManager fm = doc.FeatureManager; CustomBendAllowance c = fm.CreateCustomBendAllowance(); c.Type = KType(); c.KFactor = k;
            string ty = f.GetTypeName2(); bool ok = false;
            // A refused or failed edit gives the selection access back (late bound, as PROBES P39 does).
            if (ty == TypeEdgeFlange)
            {
                IEdgeFlangeFeatureData d = (IEdgeFlangeFeatureData)f.GetDefinition();
                if (!d.AccessSelections(doc, null)) Ctx.Fail("could not open '" + f.Name + "' for editing (AccessSelections returned false)");
                try { d.UseDefaultBendAllowance = false; d.SetCustomBendAllowance(c); ok = f.ModifyDefinition(d, doc, null); }
                finally { if (!ok) { string re; TryCall(d, "ReleaseSelectionAccess", out re); } }
            }
            else if (SketchBendTypes.Contains(ty))
            {
                ISketchedBendFeatureData d = (ISketchedBendFeatureData)f.GetDefinition();
                if (!d.AccessSelections(doc, null)) Ctx.Fail("could not open '" + f.Name + "' for editing (AccessSelections returned false)");
                try { d.UseDefaultBendAllowance = false; d.SetCustomBendAllowance(c); ok = f.ModifyDefinition(d, doc, null); }
                finally { if (!ok) { string re; TryCall(d, "ReleaseSelectionAccess", out re); } }
            }
            else { Ctx.Fail("'" + f.Name + "' is a " + ty + ": its K-factor stays the one it was made with (SOLIDWORKS gives a formed base flange's bends no K-factor to write, PROBES P39f)"); return; }
            if (!ok) Ctx.Fail("SOLIDWORKS refused K " + Ctx.N(k) + " for '" + f.Name + "' (ModifyDefinition returned false)");
        }

        // After a new flange or bend: when sm_k differs from the part's K (sm_k changed after the base flange), the bend gets its own.
        internal static string MatchK(IModelDoc2 doc, IFeature f)
        {
            if (Par.Find("sm_k") < 0) return null;
            double k = ParValue("sm_k", "K-factor"), partK = Values(SheetOf(doc))[2], bk = BendK(f, partK);
            if (Math.Abs(bk - k) < 1e-9) return null;
            // PROBES P41e: a sketched bend made through ISketchedBendFeatureData carries its own K 0.5, not the part's.
            WriteK(doc, f, k); doc.EditRebuild3();
            double now = BendK(f, partK); if (Math.Abs(now - k) > 1e-9) Ctx.Fail("K " + Ctx.N(k) + " did not take on '" + f.Name + "' (reads " + Ctx.N(now) + ")");
            return "own K " + Ctx.N(k) + " = sm_k" + (Math.Abs(partK - k) < 1e-9 ? " (SOLIDWORKS gave it " + Ctx.N(bk) + ")" : " (the part's is " + Ctx.N(partK) + ")");
        }

        static List<IFeature> Bends(IModelDoc2 doc)
        {
            List<IFeature> l = OfType(doc, TypeEdgeFlange); l.AddRange(OfType(doc, SketchBendTypes)); l.AddRange(OfType(doc, TypeBaseBend)); return l;
        }

        // A per-bend override recorded like a waiver (R27): the custom property swmcp_waiver:<feature>.
        internal static void Waive(IModelDoc2 doc, string feature, string text)
        {
            try { ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); pm.Add3("swmcp_waiver:" + feature, 30, text, 1); } catch { }
        }

        static string Waiver(IModelDoc2 doc, string feature)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); string[] names = pm.GetNames() as string[]; if (names == null) return null;
                foreach (string n in names)
                {
                    if (!string.Equals(n, "swmcp_waiver:" + feature, StringComparison.OrdinalIgnoreCase)) continue;
                    string val, res; bool was; pm.Get5(n, false, out val, out res, out was); return string.IsNullOrEmpty(res) ? val : res;
                }
            }
            catch { }
            return null;
        }

        // Writes sm_t and sm_r into the base flange and sm_k into every bend, and rebuilds (N1, 4.5). The part's own K is fixed when the
        // base flange is made (PROBES P39c to P39e), so a new sm_k goes into each bend's own allowance. sw_parameters set on an sm_
        // parameter is meant to run this through the host (src/Params.cs, not yet); until then a script calls it after the change.
        public static void Sync(string thickness = "sm_t", string radius = "sm_r", string kFactor = "sm_k")
        {
            IModelDoc2 doc = Ctx.WriteModel("Sm.Sync"); if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            double t = ParValue(thickness, "thickness"), r = ParValue(radius, "bend radius"), k = ParValue(kFactor, "K-factor"); CheckValues(t, r, k);
            IFeature sm = SheetOf(doc);
            double before = Ft.VolumeOf(doc); List<string> did = new List<string>();
            double[] was = Values(sm);
            if (Math.Abs(was[0] - t) > 1e-6 || Math.Abs(was[1] - r) > 1e-6)
            {
                WriteTR(doc, t, r); doc.EditRebuild3();
                double[] now = Values(sm);
                if (Math.Abs(now[0] - t) > 1e-6 || Math.Abs(now[1] - r) > 1e-6) Ctx.Fail("'" + sm.Name + "' reads " + ValuesText(now[0], now[1], now[2], null, null, null) + " after the write, not " + ValuesText(t, r, k, thickness, radius, kFactor) + " (R27)");
                did.Add("thickness " + Ctx.N(was[0]) + " -> " + Ctx.N(t) + " mm, bend radius " + Ctx.N(was[1]) + " -> " + Ctx.N(r) + " mm");
            }
            else did.Add("thickness and bend radius already " + Ctx.N(t) + " / " + Ctx.N(r) + " mm");
            double partK = Values(sm)[2]; List<string> wrote = new List<string>(), kept = new List<string>();
            foreach (IFeature f in Bends(doc))
            {
                double bk = BendK(f, partK); if (Math.Abs(bk - k) < 1e-9) continue;
                if (f.GetTypeName2() == TypeBaseBend) { kept.Add("'" + f.Name + "' K " + Ctx.N(bk)); continue; }
                WriteK(doc, f, k); wrote.Add("'" + f.Name + "'");
            }
            if (wrote.Count > 0)
            {
                doc.EditRebuild3();
                foreach (IFeature f in Bends(doc)) { double bk = BendK(f, partK); if (f.GetTypeName2() != TypeBaseBend && !(Math.Abs(bk - k) < 1e-9)) Ctx.Fail("K " + Ctx.N(k) + " did not take on '" + f.Name + "' (reads " + Ctx.N(bk) + ")"); }
                did.Add("K " + Ctx.N(k) + " written into the own allowance of " + string.Join(", ", wrote.ToArray()) + " (the part's K " + Ctx.N(partK) + " is fixed when the base flange is made)");
            }
            else if (Math.Abs(partK - k) < 1e-9) did.Add("K already " + Ctx.N(k));
            else did.Add("K " + Ctx.N(k) + ": no bends to write it into yet; new flanges and bends take it as their own (the part's K stays " + Ctx.N(partK) + ")");
            IEquationMgr em = doc.GetEquationMgr(); if (em != null) em.EvaluateAll();
            doc.ForceRebuild3(false);   // t19a: links on sm_t (a flange's profile height) did not follow until the next rebuild
            if (kept.Count > 0) Ctx.Fail("K " + Ctx.N(k) + " cannot be written into a formed base flange's bends yet (" + string.Join(", ", kept.ToArray()) + "; PROBES P39f): make the base flange again with the new " + kFactor);
            bool warn; int code = sm.GetErrorCode2(out warn);
            if (code != 0 && !warn) Ctx.Fail("'" + sm.Name + "' has a rebuild error (code " + code + ") at " + ValuesText(t, r, k, thickness, radius, kFactor));
            double after = Ft.VolumeOf(doc);
            Ctx.Print("Sheet metal synced: " + ValuesText(t, r, k, thickness, radius, kFactor) + "; " + string.Join("; ", did.ToArray()) + "; volume " + Ctx.N(before) + " -> " + Ctx.N(after) + " mm3.");
        }

        // ------------------------------------------------ N4 the flat: bends, holes, size

        static double Sq(double x) { return x * x; }

        // Flattens the part (unsuppresses the flat pattern), reads, and folds it again in a finally (P41; 4.6). UNCONFIRMED (P41): that
        // unsuppressing Flat-Pattern is how to flatten, and IPartDoc.SetBendState is not needed.
        static SmFlat ReadFolded(IModelDoc2 doc, string tn, string rn, string kn)
        {
            IFeature sm = SheetOf(doc), fp = FlatOf(doc);
            double[] v = Values(sm);
            bool was = fp.IsSuppressed(); SmFlat res;
            if (was) { fp.SetSuppression2(1, 1, null); doc.EditRebuild3(); if (fp.IsSuppressed()) Ctx.Fail("'" + fp.Name + "' did not unsuppress: the part cannot be flattened"); }
            try { res = ReadFlat(doc, fp, v[0], v[1], double.IsNaN(v[2]) && kn != null && Par.Find(kn) >= 0 ? ParValue(kn, "K-factor") : v[2], rn, kn); }
            finally { if (was) { fp.SetSuppression2(0, 1, null); doc.EditRebuild3(); } }
            if (was && !fp.IsSuppressed()) Ctx.Fail("the part was left flattened: '" + fp.Name + "' is still unsuppressed; suppress it by hand (Ft.Suppress(\"" + fp.Name + "\"))");
            res.Refolded = was; res.FlatFeature = fp.Name;
            return res;
        }

        static SmFlat ReadFlat(IModelDoc2 doc, IFeature fp, double t, double r0, double k, string rn, string kn)
        {
            SmFlat res = new SmFlat(); res.Thickness = t; res.K = k;
            // PROBES P41: the bend lines are lines of a sketch under the flat pattern (Bend-Lines<n>) that say IsBendLine. PROBES P41e: while
            // flattened, each bend's own data (IOneBendFeatureData of EdgeBend1, SketchBend1, BaseBend1 ...) gives its line in that sketch
            // (FlatPatternSketchSegments2), its angle, radius and K; the lines' order is not the bends' order (t19).
            ISketch bl = null;
            for (IFeature s = fp.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
                if (s.GetTypeName2() == "ProfileFeature") { ISketch sk = s.GetSpecificFeature2() as ISketch; if (sk != null && BendLines(sk).Count > 0) { bl = sk; break; } }
            List<KeyValuePair<IFeature, IFeature>> bendFeats = BendFeatures(doc);   // (bend, the feature that owns it)
            if (bl == null)
            {
                if (bendFeats.Count > 0) Ctx.Fail("'" + fp.Name + "' has " + bendFeats.Count + " bends but no sketch with bend lines, so the bends cannot be read");
                bl = FirstSketch(fp);
                if (bl == null) Ctx.Fail("'" + fp.Name + "' has no sketch to take the flat's plane from");
            }
            SkXf xf = new SkXf(bl);
            List<ISketchLine> lines = BendLines(bl);
            bool kp = Placeholder(kn, false), rp = Placeholder(rn, true);
            List<string> unpaired = new List<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                ISketchLine l = lines[i]; SmBend b = new SmBend(); b.Order = 1000 + i;
                ISketchPoint p = l.GetStartPoint2() as ISketchPoint, q = l.GetEndPoint2() as ISketchPoint;
                b.A = new double[] { p.X * 1000, p.Y * 1000 }; b.B = new double[] { q.X * 1000, q.Y * 1000 };
                b.ModelA = xf.ToModel(b.A[0], b.A[1]); b.ModelB = xf.ToModel(b.B[0], b.B[1]);
                b.LineLength = Math.Sqrt(Sq(b.B[0] - b.A[0]) + Sq(b.B[1] - b.A[1]));
                int dir = l.GetBendLineDirection(); b.Direction = dir == 1 ? "up" : dir == 2 ? "down" : "direction " + dir;   // as the flat is seen (the DXF's view)
                b.Angle = double.NaN; b.Radius = r0; b.K = k; b.KPlaceholder = kp; b.RPlaceholder = rp;
                IOneBendFeatureData d = null; IFeature bf = null, owner = null;
                foreach (KeyValuePair<IFeature, IFeature> kv in bendFeats)
                {
                    IOneBendFeatureData dd = kv.Key.GetDefinition() as IOneBendFeatureData; if (dd == null) continue;
                    object[] segs = dd.FlatPatternSketchSegments2 as object[]; if (segs == null) continue;
                    foreach (object o in segs)
                    {
                        ISketchLine sl = o as ISketchLine; if (sl == null) continue;
                        ISketchPoint sa = sl.GetStartPoint2() as ISketchPoint, sb = sl.GetEndPoint2() as ISketchPoint;
                        bool same = (Math.Abs(sa.X - p.X) < 1e-8 && Math.Abs(sa.Y - p.Y) < 1e-8 && Math.Abs(sb.X - q.X) < 1e-8 && Math.Abs(sb.Y - q.Y) < 1e-8) ||
                                    (Math.Abs(sa.X - q.X) < 1e-8 && Math.Abs(sa.Y - q.Y) < 1e-8 && Math.Abs(sb.X - p.X) < 1e-8 && Math.Abs(sb.Y - p.Y) < 1e-8);
                        if (same) { d = dd; bf = kv.Key; owner = kv.Value; break; }
                    }
                    if (d != null) break;
                }
                if (d != null)
                {
                    b.Id = bf.Name; b.Feature = owner.Name; b.Order = d.BendOrder;
                    b.Angle = Math.Abs(d.BendAngle) * 180 / Math.PI;
                    double rr = d.BendRadius * 1000; if (rr > 0) { b.Radius = rr; if (Math.Abs(rr - r0) > 1e-6) b.RPlaceholder = false; }
                    CustomBendAllowance c = d.GetCustomBendAllowance(); b.K = c != null && c.Type == KType() ? c.KFactor : double.NaN;
                    if (!double.IsNaN(b.K) && Math.Abs(b.K - k) > 1e-9) b.KPlaceholder = false;
                }
                else { b.Id = "bend line " + (i + 1); b.Feature = "?"; unpaired.Add(b.Id); }
                double ar = double.IsNaN(b.Angle) ? double.NaN : b.Angle * Math.PI / 180;
                b.Allowance = ar * (b.Radius + b.K * t);                                     // BA = A * pi / 180 * (r + K * t)
                b.Deduction = 2 * (b.Radius + t) * Math.Tan(ar / 2) - b.Allowance;           // BD = 2 * OSSB - BA, OSSB = (r + t) tan(A / 2)
                res.Bends.Add(b);
            }
            res.Bends = res.Bends.OrderBy(x => x.Order).ToList(); for (int i = 0; i < res.Bends.Count; i++) res.Bends[i].Order = i + 1;
            if (unpaired.Count > 0) Ctx.Print("BEND NOTE: " + string.Join(", ", unpaired.ToArray()) + " in '" + fp.Name + "' belong to no bend feature this reads (types OneBend, " + TypeBaseBend + "): angle unread");

            // The flat face: the largest planar face parallel to the bend-line sketch. Its outer straight edges give the distances
            // from each bend line (the backgauge); its inner loops are the holes and cut-outs (R26).
            double[] n = xf.Axis(2); IFace2 flat = null; double best = 0;
            foreach (IBody2 body in Pick.Solids())
            {
                object[] fs = body.GetFaces() as object[]; if (fs == null) continue;
                foreach (object o in fs)
                {
                    IFace2 f = (IFace2)o; ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) continue;
                    double[] fn = f.Normal as double[]; if (fn == null || Math.Abs(fn[0] * n[0] + fn[1] * n[1] + fn[2] * n[2]) < 1 - 1e-9) continue;
                    double ar = f.GetArea(); if (ar > best) { best = ar; flat = f; }
                }
            }
            if (flat == null) Ctx.Fail("no planar face of the flat lies parallel to its bend-line sketch, so the flat cannot be measured");
            List<double[][]> outer = new List<double[][]>();
            object[] loops = flat.GetLoops() as object[];
            if (loops != null) foreach (object lo in loops)
            {
                ILoop2 loop = (ILoop2)lo; object[] es = loop.GetEdges() as object[]; if (es == null) continue;
                if (loop.IsOuter())
                {
                    foreach (object eo in es) { double[][] seg = LineIn(xf, (IEdge)eo); if (seg != null) outer.Add(seg); }
                    continue;
                }
                SmHole h = new SmHole(); double[] c0 = null; bool round = true;
                foreach (object eo in es)   // a round hole: every edge of the loop on one circle (one closed edge, or arcs)
                {
                    ICurve c = ((IEdge)eo).GetCurve() as ICurve; if (c == null || !c.IsCircle()) { round = false; break; }
                    double[] cp = c.CircleParams as double[]; if (c0 == null) c0 = cp;
                    else if (Math.Abs(cp[0] - c0[0]) + Math.Abs(cp[1] - c0[1]) + Math.Abs(cp[2] - c0[2]) + Math.Abs(cp[6] - c0[6]) > 1e-8) { round = false; break; }
                }
                if (round && c0 != null) { double[] cc = xf.FromModel(c0[0] * 1000, c0[1] * 1000, c0[2] * 1000); h.C = new double[] { cc[0], cc[1] }; h.D = c0[6] * 2000; }
                List<double[]> pts = new List<double[]>();
                foreach (object eo in es) { foreach (object vo in new object[] { ((IEdge)eo).GetStartVertex(), ((IEdge)eo).GetEndVertex() }) { IVertex vx = vo as IVertex; if (vx == null) continue; double[] p = vx.GetPoint() as double[]; double[] sp = xf.FromModel(p[0] * 1000, p[1] * 1000, p[2] * 1000); pts.Add(new double[] { sp[0], sp[1] }); } }
                if (h.C == null && pts.Count > 0) h.C = new double[] { pts.Average(x => x[0]), pts.Average(x => x[1]) };
                if (h.C == null) continue;
                for (int i = 0; i < res.Bends.Count; i++)
                {
                    SmBend b = res.Bends[i]; double[] u = Unit2(b.A, b.B); double[] nr = { -u[1], u[0] }; double dist;
                    if (h.D > 0) dist = Math.Abs((h.C[0] - b.A[0]) * nr[0] + (h.C[1] - b.A[1]) * nr[1]) - h.D / 2;
                    else
                    {
                        double lo2 = double.MaxValue, hi = double.MinValue;
                        foreach (double[] p in pts) { double sd = (p[0] - b.A[0]) * nr[0] + (p[1] - b.A[1]) * nr[1]; lo2 = Math.Min(lo2, sd); hi = Math.Max(hi, sd); }
                        dist = lo2 <= 0 && hi >= 0 ? 0 : Math.Min(Math.Abs(lo2), Math.Abs(hi));
                    }
                    if (double.IsNaN(h.ToBend) || dist < h.ToBend) { h.ToBend = dist; h.NearBend = b.Order; }
                }
                res.Holes.Add(h);
            }
            foreach (SmBend b in res.Bends)
            {
                double[] u = Unit2(b.A, b.B); double[] nr = { -u[1], u[0] }; double lo2 = 0, hi = 0;
                foreach (double[][] e in outer)
                {
                    double[] w = { e[1][0] - e[0][0], e[1][1] - e[0][1] }; double wl = Math.Sqrt(Sq(w[0]) + Sq(w[1])); if (wl < 1e-9) continue;
                    if (Math.Abs(u[0] * w[1] - u[1] * w[0]) / wl > 1e-6) continue;   // parallel to the bend line only
                    double sd = (e[0][0] - b.A[0]) * nr[0] + (e[0][1] - b.A[1]) * nr[1]; lo2 = Math.Min(lo2, sd); hi = Math.Max(hi, sd);
                }
                b.ToEdgeA = -lo2; b.ToEdgeB = hi;
            }

            // The flat's box in the sketch's plane, from the bodies' extreme points along the sketch axes.
            double[] ax = xf.Axis(0), ay = xf.Axis(1);
            res.MinX = res.MinY = double.MaxValue; res.MaxX = res.MaxY = double.MinValue;
            foreach (IBody2 body in Pick.Solids())
                foreach (double[] dv in new double[][] { ax, ay, new double[] { -ax[0], -ax[1], -ax[2] }, new double[] { -ay[0], -ay[1], -ay[2] } })
                {
                    double x, y, z; bool got; try { got = body.GetExtremePoint(dv[0], dv[1], dv[2], out x, out y, out z); } catch { got = false; x = y = z = 0; }
                    if (!got) continue;
                    double[] sp = xf.FromModel(x * 1000, y * 1000, z * 1000);
                    res.MinX = Math.Min(res.MinX, sp[0]); res.MaxX = Math.Max(res.MaxX, sp[0]); res.MinY = Math.Min(res.MinY, sp[1]); res.MaxY = Math.Max(res.MaxY, sp[1]);
                }
            if (res.MinX == double.MaxValue) Ctx.Fail("could not measure the flat (GetExtremePoint gave nothing)");
            res.Width = res.MaxX - res.MinX; res.Height = res.MaxY - res.MinY;
            return res;
        }

        static List<ISketchLine> BendLines(ISketch sk)
        {
            List<ISketchLine> r = new List<ISketchLine>(); object[] ss = sk.GetSketchSegments() as object[];
            if (ss != null) foreach (object o in ss) { ISketchSegment g = (ISketchSegment)o; if (g.GetType() == 0 && g.IsBendLine()) r.Add((ISketchLine)g); }
            return r;
        }

        static ISketch FirstSketch(IFeature fp)
        {
            IFeature s = fp.GetFirstSubFeature() as IFeature;
            while (s != null) { if (s.GetTypeName2() == "ProfileFeature") { ISketch sk = s.GetSpecificFeature2() as ISketch; if (sk != null) return sk; } s = s.GetNextSubFeature() as IFeature; }
            return null;
        }

        // The sheet-metal feature a bend sub-feature belongs to, from its parents. UNCONFIRMED (P41).
        // Every bend (OneBend under an edge flange or sketched bend, SketchBend under a formed base flange) with the feature that owns it.
        static List<KeyValuePair<IFeature, IFeature>> BendFeatures(IModelDoc2 doc)
        {
            List<KeyValuePair<IFeature, IFeature>> r = new List<KeyValuePair<IFeature, IFeature>>();
            for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
            {
                if (f.GetTypeName2() == TypeFlat) continue;
                for (IFeature sub = f.GetFirstSubFeature() as IFeature; sub != null; sub = sub.GetNextSubFeature() as IFeature)
                {
                    string ty = sub.GetTypeName2();
                    if (ty == "OneBend" || ty == TypeBaseBend) r.Add(new KeyValuePair<IFeature, IFeature>(sub, f));
                }
            }
            return r;
        }

        static string OwnerOf(IFeature bend)
        {
            object[] ps = null; try { ps = bend.GetParents() as object[]; } catch { }
            if (ps != null) foreach (object o in ps)
            {
                IFeature p = o as IFeature; if (p == null) continue; string ty = p.GetTypeName2();
                if (ty == TypeEdgeFlange || ty == TypeBaseFlange || SketchBendTypes.Contains(ty)) return p.Name;
            }
            return bend.Name;
        }

        static double[] Unit2(double[] a, double[] b) { double dx = b[0] - a[0], dy = b[1] - a[1], l = Math.Sqrt(dx * dx + dy * dy); return l < 1e-12 ? new double[] { 1, 0 } : new double[] { dx / l, dy / l }; }

        // A straight edge's ends in the sketch's plane (mm), or null.
        static double[][] LineIn(SkXf xf, IEdge e)
        {
            ICurve c = e.GetCurve() as ICurve; if (c == null || !c.IsLine()) return null;
            IVertex a = e.GetStartVertex() as IVertex, b = e.GetEndVertex() as IVertex; if (a == null || b == null) return null;
            double[] p = a.GetPoint() as double[], q = b.GetPoint() as double[];
            double[] sp = xf.FromModel(p[0] * 1000, p[1] * 1000, p[2] * 1000), sq = xf.FromModel(q[0] * 1000, q[1] * 1000, q[2] * 1000);
            return new double[][] { new double[] { sp[0], sp[1] }, new double[] { sq[0], sq[1] } };
        }

        // The bend list (N4): one line per bend in fold order, then the flat size and thickness. The part is flattened and folded again.
        public static SmFlat Bends(bool print = true)
        {
            IModelDoc2 doc = Ctx.Model(); if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            SmFlat r = ReadFolded(doc, "sm_t", "sm_r", "sm_k");
            if (print)
            {
                foreach (SmBend b in r.Bends) Ctx.Print(b.Line() + ".");
                Ctx.Print(r.Line() + (r.Refolded ? "; folded again ('" + r.FlatFeature + "' suppressed)" : "; the part was already flat") + ".");
            }
            return r;
        }

        // An export file a script writes (BendsCsv, FlatDxf), checked as Par.Share checks its file: never at the root of a drive, never
        // over a file this server did not write (created.txt), and a new one is recorded as the server's. sw_export calls these from
        // sw-mcp.exe's own copy of the library with a fresh temporary path, and checks and records the file it delivers itself; that
        // copy skips this (audit 2026-12-14). True when the file is new and is to be recorded once written.
        static bool OutFile(string path, string call)
        {
            bool server = false; try { server = typeof(Sm).Assembly == System.Reflection.Assembly.GetEntryAssembly(); } catch { }
            if (server) return false;
            string full = Path.GetFullPath(path), dir = Path.GetDirectoryName(full) ?? "", root = Path.GetPathRoot(full) ?? "";
            if (dir == "" || string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                Ctx.Fail(call + " writes into a folder of its own (the work folder or the project folder), never at the root of " + root + " (" + path + ")");
            if (!File.Exists(full)) return true;
            if (!Par.ServerMade(full))
                Ctx.Fail(path + " exists and this server did not write it (it is not in %LOCALAPPDATA%\\sw-mcp\\created.txt), so it counts as the user's file and " + call + " does not overwrite it. Give a new file name");
            return false;
        }

        // The bend list as CSV beside the DXF (N4, 4.13): one row per bend; returns the path.
        public static string BendsCsv(string path)
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path) || !path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) Ctx.Fail("BendsCsv needs a full path ending in .csv");
            bool record = OutFile(path, "Sm.BendsCsv");
            SmFlat r = Bends(false);
            Func<double, string> f = x => double.IsNaN(x) ? "" : Math.Round(x, 4).ToString("0.####", CultureInfo.InvariantCulture);
            StringBuilder b = new StringBuilder("bend,feature,angle_deg,direction,inside_r_mm,k_factor,placeholder,bend_allowance_mm,bend_deduction_mm,bend_line_mm,to_edge_a_mm,to_edge_b_mm\r\n");
            foreach (SmBend bd in r.Bends)
                b.Append(bd.Order + ",\"" + (bd.Feature ?? "").Replace("\"", "\"\"") + "\"," + f(bd.Angle) + "," + bd.Direction + "," + f(bd.Radius) + "," + f(bd.K) + "," + (bd.KPlaceholder || bd.RPlaceholder ? "yes" : "") + "," +
                    f(bd.Allowance) + "," + f(bd.Deduction) + "," + f(bd.LineLength) + "," + f(bd.ToEdgeA) + "," + f(bd.ToEdgeB) + "\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
            if (record) Par.RecordMade(path);
            Ctx.Print("Bend list written to " + path + ": " + r.Bends.Count + " rows; " + r.Line() + ".");
            return path;
        }

        // ------------------------------------------------ N5 brake check

        // Press-brake check for every bend (N5), with the die given in the call (M11: no tooling list is built in): air-bend force by
        // the rule of thumb tons per foot = 575 t^2 / V (t and V in inches, mild steel), the whole bend line against the brake's rating;
        // the die's natural inside radius (about 0.16 V) against the bend's radius; the minimum flange (about 0.7 V, to check against
        // the press brake maker's chart) against the flat's distance from each bend line to the outer edges. dieV 0: "tooling unknown". Returns the
        // number of bends over the rating.
        public static int Brake(double dieV = 0, double ratingT = 0, double ratingLen = 0)
        {
            SmFlat f = Bends(false);
            if (!(dieV > 0)) { Ctx.Print("BRAKE: tooling unknown: pass die_v (in), rating_t (tons) and rating_len (in) for a die and a brake; " + f.Line() + "."); return 0; }
            if (!(ratingT > 0) || !(ratingLen > 0)) Ctx.Fail("rating_t (tons) and rating_len (in) go with die_v: the brake's tonnage and the length it is rated over");
            double tIn = f.Thickness / 25.4, tpf = 575 * tIn * tIn / dieV, natural = 0.16 * dieV * 25.4, minFlange = 0.7 * dieV * 25.4;
            int over = 0;
            Ctx.Print("BRAKE: die V " + Ctx.N(dieV) + " in, " + Ctx.N(ratingT) + " t over " + Ctx.N(ratingLen) + " in; thickness " + Ctx.N(f.Thickness) + " mm (" + Ctx.N(tIn) + " in): " +
                Ctx.N(tpf) + " t/ft by the rule of thumb 575 t^2 / V (mild steel, air bend; a rule of thumb, not the brake maker's chart); the die's natural inside radius about " +
                Ctx.N(natural) + " mm (0.16 V), minimum flange about " + Ctx.N(minFlange) + " mm (0.7 V).");
            foreach (SmBend b in f.Bends)
            {
                double lenIn = b.LineLength / 25.4, tons = tpf * lenIn / 12;
                bool tooMuch = tons > ratingT, tooLong = lenIn > ratingLen + 1e-9; if (tooMuch || tooLong) over++;
                double flange = Math.Min(b.ToEdgeA, b.ToEdgeB);
                List<string> notes = new List<string>();
                if (Math.Abs(b.Radius - natural) > 0.25 * natural) notes.Add("inside r " + Ctx.N(b.Radius) + " mm is not near the die's " + Ctx.N(natural) + " mm: the brake bends the die's radius, not the model's (make sm_r about 0.16 V)");
                if (!double.IsNaN(flange) && flange < minFlange) notes.Add("the shorter side is " + Ctx.N(flange) + " mm from the bend line, under the minimum flange " + Ctx.N(minFlange) + " mm for this die (check the press brake maker's chart)");
                Ctx.Print("Bend " + b.Order + " '" + b.Feature + "': " + Ctx.N(b.Angle) + " deg " + b.Direction + ", bend line " + Ctx.N(b.LineLength) + " mm (" + Ctx.N(lenIn) + " in): " + Ctx.N(tons) + " t" +
                    (tooMuch ? ", OVER THE " + Ctx.N(ratingT) + " t RATING" : " of " + Ctx.N(ratingT) + " t") + (tooLong ? ", LONGER THAN THE " + Ctx.N(ratingLen) + " in BED" : "") +
                    (notes.Count > 0 ? "; NOTE: " + string.Join("; ", notes.ToArray()) : "") + ".");
            }
            Ctx.Print("BRAKE: " + over + " of " + f.Bends.Count + (f.Bends.Count == 1 ? " bend" : " bends") + " over the brake (" + f.Line() + ").");
            return over;
        }

        // ------------------------------------------------ R26 and R27

        // The sheet-metal rules: R27 (ERROR when a Sheet-Metal feature's values differ from sm_t / sm_r / sm_k, or a bend has a radius of
        // its own with no reason; NOTE for a reasoned one) and R26 (NOTEs: one thickness, holes and cut-outs near a bend line, plasma
        // holes under 1.5 t). Relief is not checked yet. Prints one line per finding and a summary; returns the number of errors.
        public static int Check(string thickness = "sm_t", string radius = "sm_r", string kFactor = "sm_k")
        {
            IModelDoc2 doc = Ctx.Model();
            double t = ParValue(thickness, "thickness"), r = ParValue(radius, "bend radius"), k = ParValue(kFactor, "K-factor");
            int errors = 0, notes = 0;
            List<IFeature> sms = OfType(doc, TypeSheetMetal);
            if (sms.Count == 0) Ctx.Fail("no Sheet-Metal feature in this part: is it sheet metal?");
            HashSet<string> ts = new HashSet<string>();
            foreach (IFeature f in sms)
            {
                double[] v = Values(f); ts.Add(Ctx.N(v[0]));
                List<string> bad = new List<string>();
                if (Math.Abs(v[0] - t) > 1e-6) bad.Add("thickness " + Ctx.N(v[0]) + " mm but " + thickness + " is " + Ctx.N(t) + " mm");
                if (Math.Abs(v[1] - r) > 1e-6) bad.Add("bend radius " + Ctx.N(v[1]) + " mm but " + radius + " is " + Ctx.N(r) + " mm");
                if (double.IsNaN(v[2]) || Math.Abs(v[2] - k) > 1e-9) bad.Add("K " + (double.IsNaN(v[2]) ? "not a K-factor" : Ctx.N(v[2])) + " but " + kFactor + " is " + Ctx.N(k));
                if (bad.Count > 0) { errors++; Ctx.Print("R27 ERROR: '" + f.Name + "' " + string.Join(", ", bad.ToArray()) + ": Sm.Sync() writes the parameters into it."); }
                else Ctx.Print("R27 ok: '" + f.Name + "' " + ValuesText(t, r, k, thickness, radius, kFactor) + ".");
            }
            List<string> types = new List<string>(SketchBendTypes); types.Add(TypeEdgeFlange);
            foreach (IFeature f in OfType(doc, types.ToArray()))
            {
                object d = f.GetDefinition(); object u = TryGet(d, "UseDefaultBendRadius");                         // UNCONFIRMED (P39)
                if (!(u is bool) || (bool)u) continue;
                object rr = TryGet(d, "BendRadius"); string why = Waiver(doc, f.Name);
                string own = rr == null ? "a bend radius of its own" : "its own bend radius " + Ctx.N(ToD(rr) * 1000) + " mm";
                if (why != null && why.IndexOf("bend radius", StringComparison.OrdinalIgnoreCase) >= 0) { notes++; Ctx.Print("R27 NOTE: '" + f.Name + "' has " + own + " (" + why + ")."); }
                else { errors++; Ctx.Print("R27 ERROR: '" + f.Name + "' has " + own + " and no reason: make it again with radius and radiusWhy, or let it take " + radius + "."); }
            }
            if (ts.Count > 1) { notes++; Ctx.Print("R26 NOTE: the part has " + ts.Count + " thicknesses (" + string.Join(", ", ts.ToArray()) + " mm): a cut-and-bent part is one sheet."); }
            SmFlat flat = ReadFolded(doc, thickness, radius, kFactor);
            double keep = HoleToBend * t + r, plasma = PlasmaHole * t;
            foreach (SmHole h in flat.Holes)
            {
                string what = h.D > 0 ? "hole " + Ctx.N(h.D) + " mm" : "cut-out"; string at = " at (" + Ctx.N(h.C[0]) + ", " + Ctx.N(h.C[1]) + ") in the flat";
                if (!double.IsNaN(h.ToBend) && h.ToBend < keep - 1e-6) { notes++; Ctx.Print("R26 NOTE: " + what + at + " is " + Ctx.N(h.ToBend) + " mm from bend line " + h.NearBend + "; keep holes at least 2.5 t + r = " + Ctx.N(keep) + " mm away (it will distort in the bend)."); }
                if (h.D > 0 && h.D < plasma - 1e-6) { notes++; Ctx.Print("R26 NOTE: " + what + at + " is under 1.5 t = " + Ctx.N(plasma) + " mm: drill it, do not plasma-cut it."); }
            }
            Ctx.Print("R26 INFO: relief where a bend runs into an edge is not checked yet.");
            Ctx.Print("SHEET METAL CHECK: " + errors + " errors, " + notes + " notes (" + flat.Bends.Count + " bends, " + flat.Holes.Count + " holes and cut-outs; " + flat.Line() + ").");
            return errors;
        }

        // ------------------------------------------------ N3 flat-pattern DXF

        // Writes the flat pattern as an ASCII DXF for the plasma table: SOLIDWORKS writes geometry and bend lines (ExportToDWG2, sheet
        // metal), then the layers are rewritten here: each LINE that matches a flat bend line (end points within 0.01 mm) goes to
        // BEND_UP or BEND_DOWN, every other curve to CUT; text (the licence line) keeps its layer and is reported, never stripped (4.13).
        // units "in" scales the drawing to inches. The check: every bend line found, the extents equal the flat's box 1:1 (0.01 mm).
        // A failed check leaves SOLIDWORKS' own file in place and fails with what it found.
        public static SmDxf FlatDxf(string path, string units = "mm")
        {
            IModelDoc2 doc = Ctx.Model(); if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path) || !path.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)) Ctx.Fail("FlatDxf needs a full path ending in .dxf");
            if (units != "mm" && units != "in") Ctx.Fail("units is \"mm\" or \"in\"");
            bool record = OutFile(path, "Sm.FlatDxf");
            string model = doc.GetPathName(); if (string.IsNullOrEmpty(model)) Ctx.Fail("save the part first (sw_session save_as): the flat-pattern export reads it from its file");
            SmFlat flat = ReadFolded(doc, "sm_t", "sm_r", "sm_k");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // UNCONFIRMED (P40): options 1 | 4 (geometry, bend lines) write the bend lines with the DXF preferences as they are, and the
            // Bend-Lines sketch as it is; P40 says whether the TrueType font and SOLIDWORKS line-style options must be set around it.
            bool ok = ((IPartDoc)doc).ExportToDWG2(path, model, 1, true, null, false, false, 1 | 4, null);
            if (!ok || !File.Exists(path)) Ctx.Fail("ExportToDWG2 wrote no flat pattern to " + path);
            if (record) Par.RecordMade(path);
            SmDxf r = DxfFile.Rewrite(path, flat, units);
            StringBuilder b = new StringBuilder("Flat DXF " + path + " (" + units + "): ");
            b.Append(string.Join(", ", r.Layers.Select(kv => kv.Key + " " + kv.Value).ToArray()));
            b.Append("; " + (r.BendUp + r.BendDown) + " bend lines (" + r.BendUp + " up, " + r.BendDown + " down) for " + r.Expected + " bends, matched " + r.Matched);
            double s = units == "in" ? 1 / 25.4 : 1;
            b.Append("; extents " + Ctx.N(r.Width) + " x " + Ctx.N(r.Height) + " " + units + " = the flat " + Ctx.N(flat.Width * s) + " x " + Ctx.N(flat.Height * s) + " " + units);
            b.Append(r.Text.Count > 0 ? "; text kept: " + string.Join(" | ", r.Text.ToArray()) : "; no text");
            Ctx.Print(b.ToString() + ".");
            return r;
        }
    }

    // ASCII DXF: group code and value on alternate lines. Only what N3 needs: entity layers, LINE ends, extents, the LAYER table, and a
    // millimetre-to-inch scale for the entity types a flat pattern holds.
    static class DxfFile
    {
        sealed class Ent { public string Type; public int Start, End, LayerAt = -1; public string Layer, LineType; }

        static double D(string s) { return double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture); }
        static string F(double v) { return v.ToString("0.0###########", CultureInfo.InvariantCulture); }
        static int Code(List<string> l, int i) { int c; return int.TryParse(l[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out c) ? c : int.MinValue; }

        // [start, end) pair indexes of a section's contents, or (-1, -1).
        static int[] Section(List<string> l, string name)
        {
            for (int i = 0; i + 3 < l.Count; i += 2)
                if (Code(l, i) == 0 && l[i + 1].Trim() == "SECTION" && Code(l, i + 2) == 2 && l[i + 3].Trim() == name)
                    for (int j = i + 4; j + 1 < l.Count; j += 2) if (Code(l, j) == 0 && l[j + 1].Trim() == "ENDSEC") return new int[] { i + 4, j };
            return new int[] { -1, -1 };
        }

        static List<Ent> Entities(List<string> l, int[] sec)
        {
            List<Ent> r = new List<Ent>(); Ent cur = null;
            for (int i = sec[0]; i < sec[1]; i += 2)
            {
                int c = Code(l, i);
                if (c == 0) { if (cur != null) { cur.End = i; r.Add(cur); } cur = new Ent(); cur.Type = l[i + 1].Trim(); cur.Start = i; continue; }
                if (cur == null) continue;
                if (c == 8) { cur.LayerAt = i + 1; cur.Layer = l[i + 1].Trim(); } else if (c == 6) cur.LineType = l[i + 1].Trim();
            }
            if (cur != null) { cur.End = sec[1]; r.Add(cur); }
            return r;
        }

        static List<double> Values(List<string> l, Ent e, int code)
        {
            List<double> r = new List<double>();
            for (int i = e.Start + 2; i < e.End; i += 2) if (Code(l, i) == code) r.Add(D(l[i + 1]));
            return r;
        }

        static string Str(List<string> l, Ent e, params int[] codes)
        {
            StringBuilder b = new StringBuilder();
            for (int i = e.Start + 2; i < e.End; i += 2) if (codes.Contains(Code(l, i))) b.Append(l[i + 1]);
            return b.ToString();
        }

        static readonly string[] Curves = { "LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "VERTEX", "SEQEND", "SPLINE", "ELLIPSE", "POINT" };
        static readonly string[] Texts = { "TEXT", "MTEXT", "INSERT", "ATTRIB", "DIMENSION" };

        // Grows box (minx, miny, maxx, maxy) by a curve.
        static void Grow(double[] box, List<string> l, Ent e)
        {
            Action<double, double> add = (x, y) => { box[0] = Math.Min(box[0], x); box[1] = Math.Min(box[1], y); box[2] = Math.Max(box[2], x); box[3] = Math.Max(box[3], y); };
            List<double> xs = Values(l, e, 10), ys = Values(l, e, 20);
            if (e.Type == "CIRCLE" || e.Type == "ARC")
            {
                if (xs.Count == 0 || ys.Count == 0) return; double cx = xs[0], cy = ys[0], rr = Values(l, e, 40).FirstOrDefault();
                if (e.Type == "CIRCLE") { add(cx - rr, cy - rr); add(cx + rr, cy + rr); return; }
                double a0 = Values(l, e, 50).FirstOrDefault(), a1 = Values(l, e, 51).FirstOrDefault(); if (a1 < a0) a1 += 360;
                add(cx + rr * Math.Cos(a0 * Math.PI / 180), cy + rr * Math.Sin(a0 * Math.PI / 180)); add(cx + rr * Math.Cos(a1 * Math.PI / 180), cy + rr * Math.Sin(a1 * Math.PI / 180));
                for (int q = 0; q <= 720; q += 90) if (q > a0 && q < a1) add(cx + rr * Math.Cos(q * Math.PI / 180), cy + rr * Math.Sin(q * Math.PI / 180));
                return;
            }
            if (e.Type == "LINE") { List<double> x2 = Values(l, e, 11), y2 = Values(l, e, 21); if (x2.Count > 0 && y2.Count > 0) add(x2[0], y2[0]); }
            for (int i = 0; i < Math.Min(xs.Count, ys.Count); i++) add(xs[i], ys[i]);   // polyline vertices, spline control points: an estimate
        }

        static bool Near(double ax, double ay, double bx, double by) { return Math.Abs(ax - bx) <= 0.01 && Math.Abs(ay - by) <= 0.01; }

        internal static SmDxf Rewrite(string path, SmFlat flat, string units)
        {
            string[] raw = File.ReadAllLines(path);
            if (raw.Length > 0 && raw[0].StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal)) Ctx.Fail("SOLIDWORKS wrote a binary DXF (" + path + "): set the DXF export to ASCII in SOLIDWORKS' export options");
            List<string> l = new List<string>(raw); if (l.Count % 2 == 1) l.RemoveAt(l.Count - 1);
            int[] ents = Section(l, "ENTITIES"); if (ents[0] < 0) Ctx.Fail(path + " has no ENTITIES section");
            List<Ent> es = Entities(l, ents);
            SmDxf r = new SmDxf(); r.Path = path; r.Units = units; r.Expected = flat.Bends.Count;
            foreach (Ent e in es) if (Texts.Contains(e.Type)) { string tx = Str(l, e, 1, 3); if (tx.Trim().Length > 0) r.Text.Add("'" + tx.Trim() + "' on " + (e.Layer ?? "?")); }

            // Bend lines: each flat bend line matched to one LINE. PROBES P40: the DXF's x and y are the Bend-Lines sketch's y and x
            // (unshifted on P40's part); a symmetric part matches a rotation as well, so all eight axis maps are tried, unshifted and
            // with the flat's box moved onto the DXF's extents, and a map is kept only when every matched LINE's line type agrees with
            // its bend's direction (PROBES P40: direction 1 = CONTINUOUS, direction 2 = HIDDEN).
            double[] box = { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue };
            foreach (Ent e in es) if (Curves.Contains(e.Type)) Grow(box, l, e);
            if (box[0] == double.MaxValue) Ctx.Fail(path + " holds no curves");
            List<Ent> dxfLines = new List<Ent>(); Dictionary<Ent, double[]> ends = new Dictionary<Ent, double[]>();
            foreach (Ent e in es)
            {
                if (e.Type != "LINE") continue;
                List<double> x1 = Values(l, e, 10), y1 = Values(l, e, 20), x2 = Values(l, e, 11), y2 = Values(l, e, 21);
                if (x1.Count == 0 || y1.Count == 0 || x2.Count == 0 || y2.Count == 0) continue;
                dxfLines.Add(e); ends[e] = new double[] { x1[0], y1[0], x2[0], y2[0] };
            }
            Dictionary<Ent, SmBend> hit = new Dictionary<Ent, SmBend>(); int bestCount = -1; string bestWhy = null;
            int[][] maps = { new[] { 1, 1, 0, 1 }, new[] { 0, 1, 1, 1 }, new[] { 1, -1, 0, 1 }, new[] { 1, 1, 0, -1 }, new[] { 1, -1, 0, -1 },
                             new[] { 0, -1, 1, 1 }, new[] { 0, 1, 1, -1 }, new[] { 0, -1, 1, -1 } };   // { which sketch axis gives DXF x (0 x, 1 y), its sign, the axis for DXF y, its sign }
            string[] mapNames = { "sketch y, x", "sketch x, y", "sketch -y, x", "sketch y, -x", "sketch -y, -x", "sketch -x, y", "sketch x, -y", "sketch -x, -y" };
            for (int m = 0; m < maps.Length && bestCount < flat.Bends.Count; m++)
            {
                int[] mp = maps[m];
                Func<double[], double[]> map = v => new double[] { mp[1] * v[mp[0]], mp[3] * v[mp[2]] };
                double[] fa = map(new double[] { flat.MinX, flat.MinY }), fb = map(new double[] { flat.MaxX, flat.MaxY });
                double[] shift = { box[0] - Math.Min(fa[0], fb[0]), box[1] - Math.Min(fa[1], fb[1]) };
                foreach (double[] sh in new double[][] { new double[] { 0, 0 }, shift })
                {
                    Dictionary<Ent, SmBend> h = new Dictionary<Ent, SmBend>(); bool agree = true;
                    foreach (SmBend b in flat.Bends)
                    {
                        double[] a = map(b.A), c = map(b.B); a[0] += sh[0]; a[1] += sh[1]; c[0] += sh[0]; c[1] += sh[1];
                        foreach (Ent e in dxfLines)
                        {
                            if (h.ContainsKey(e)) continue; double[] q = ends[e];
                            if ((Near(q[0], q[1], a[0], a[1]) && Near(q[2], q[3], c[0], c[1])) || (Near(q[0], q[1], c[0], c[1]) && Near(q[2], q[3], a[0], a[1])))
                            {
                                h[e] = b;
                                bool hidden = e.LineType != null && e.LineType.IndexOf("HIDDEN", StringComparison.OrdinalIgnoreCase) >= 0;
                                if ((b.Direction == "down") != hidden) agree = false;
                                break;
                            }
                        }
                    }
                    if (h.Count > bestCount && (agree || h.Count < flat.Bends.Count))
                    {
                        bestCount = h.Count; hit = h;
                        bestWhy = mapNames[m] + (sh[0] == 0 && sh[1] == 0 ? "" : ", moved by (" + Ctx.N(sh[0]) + ", " + Ctx.N(sh[1]) + ") mm");
                    }
                    if (bestCount == flat.Bends.Count) break;
                }
            }
            if (hit.Count != flat.Bends.Count)
                Ctx.Fail("the DXF " + path + " (as SOLIDWORKS wrote it) has " + hit.Count + " of the flat's " + flat.Bends.Count + " bend lines with line types that agree with their directions, under any of the eight axis maps; layers: " +
                    string.Join(", ", es.GroupBy(e => (e.Layer ?? "?") + " " + e.Type + (e.LineType != null ? " " + e.LineType : "")).Select(g => g.Key + " " + g.Count()).ToArray()));
            r.Matched = "DXF x, y = " + bestWhy;
            // A dashed line that matches no bend line would be cut by the plasma table: refuse.
            foreach (Ent e in es)
                if (e.Type == "LINE" && !hit.ContainsKey(e) && e.LineType != null && !string.Equals(e.LineType, "CONTINUOUS", StringComparison.OrdinalIgnoreCase) && !string.Equals(e.LineType, "BYLAYER", StringComparison.OrdinalIgnoreCase))
                    Ctx.Fail("the DXF " + path + " has a " + e.LineType + " LINE on layer " + e.Layer + " that matches no bend line of the flat: it would be cut");

            foreach (Ent e in es)
            {
                string to = null;
                SmBend b; if (hit.TryGetValue(e, out b)) { to = b.Direction == "down" ? "BEND_DOWN" : "BEND_UP"; if (b.Direction == "down") r.BendDown++; else r.BendUp++; }
                else if (Curves.Contains(e.Type) && e.Type != "VERTEX" && e.Type != "SEQEND") { to = "CUT"; r.Cut++; }
                if (to != null && e.LayerAt >= 0) l[e.LayerAt] = to;
                if (to != null && e.LayerAt < 0) Ctx.Fail("a " + e.Type + " in " + path + " has no layer (code 8)");
            }
            // POLYLINE vertices follow their POLYLINE's layer
            for (int i = 0; i < es.Count; i++) if (es[i].Type == "POLYLINE" && es[i].LayerAt >= 0) for (int j = i + 1; j < es.Count && (es[j].Type == "VERTEX" || es[j].Type == "SEQEND"); j++) if (es[j].LayerAt >= 0) l[es[j].LayerAt] = l[es[i].LayerAt];

            if (box[2] - box[0] < 0 || Math.Abs(Math.Max(box[2] - box[0], box[3] - box[1]) - Math.Max(flat.Width, flat.Height)) > 0.01 || Math.Abs(Math.Min(box[2] - box[0], box[3] - box[1]) - Math.Min(flat.Width, flat.Height)) > 0.01)
                Ctx.Fail("the DXF extents " + Ctx.N(box[2] - box[0]) + " x " + Ctx.N(box[3] - box[1]) + " mm differ from the flat " + Ctx.N(flat.Width) + " x " + Ctx.N(flat.Height) + " mm by more than 0.01 mm (scale or stray geometry)");

            AddLayers(l, new string[] { "CUT", "BEND_UP", "BEND_DOWN" }, new int[] { 7, 1, 5 });
            double s = 1;
            if (units == "in") { s = 1 / 25.4; ToInches(l); }
            r.Width = (box[2] - box[0]) * s; r.Height = (box[3] - box[1]) * s; r.MinX = box[0] * s; r.MinY = box[1] * s;
            foreach (Ent e in Entities(l, Section(l, "ENTITIES"))) { string key = e.Layer ?? "?"; int n; r.Layers.TryGetValue(key, out n); r.Layers[key] = n + 1; }
            File.WriteAllLines(path, l.ToArray());
            return r;
        }

        // Adds LAYER records (cloned from the first one: handle, name, colour, CONTINUOUS) for names the table lacks; bumps the table's
        // count and $HANDSEED.
        static void AddLayers(List<string> l, string[] names, int[] colours)
        {
            int[] tab = Section(l, "TABLES"); if (tab[0] < 0) return;
            int t0 = -1;
            for (int i = tab[0]; i + 3 < tab[1]; i += 2) if (Code(l, i) == 0 && l[i + 1].Trim() == "TABLE" && Code(l, i + 2) == 2 && l[i + 3].Trim() == "LAYER") { t0 = i; break; }
            if (t0 < 0) return;
            int end = -1, first = -1; HashSet<string> have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = t0 + 4; i + 1 < tab[1]; i += 2)
            {
                if (Code(l, i) != 0) continue;
                string v = l[i + 1].Trim(); if (v == "ENDTAB") { end = i; break; }
                if (v == "LAYER") { if (first < 0) first = i; for (int j = i + 2; j + 1 < tab[1] && Code(l, j) != 0; j += 2) if (Code(l, j) == 2) have.Add(l[j + 1].Trim()); }
            }
            if (end < 0 || first < 0) return;
            int fe = first + 2; while (fe + 1 < l.Count && Code(l, fe) != 0) fe += 2;
            List<string> proto = l.GetRange(first, fe - first);
            long seed = 0; for (int i = 0; i + 1 < l.Count; i += 2) if (Code(l, i) == 5 || Code(l, i) == 105) { long h; if (long.TryParse(l[i + 1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h)) seed = Math.Max(seed, h); }
            List<string> add = new List<string>(); int added = 0;
            for (int n = 0; n < names.Length; n++)
            {
                if (have.Contains(names[n])) continue;
                List<string> rec = new List<string>(proto);
                for (int j = 0; j + 1 < rec.Count; j += 2)
                {
                    int c; int.TryParse(rec[j].Trim(), out c);
                    if (c == 2) rec[j + 1] = names[n]; else if (c == 62) rec[j + 1] = colours[n].ToString(CultureInfo.InvariantCulture); else if (c == 6) rec[j + 1] = "CONTINUOUS";
                    else if (c == 5) rec[j + 1] = (++seed).ToString("X", CultureInfo.InvariantCulture); else if (c == 70) rec[j + 1] = "0";
                }
                add.AddRange(rec); added++;
            }
            if (added == 0) return;
            l.InsertRange(end, add);
            for (int j = t0 + 4; j + 1 < l.Count && Code(l, j) != 0; j += 2) if (Code(l, j) == 70) { int c; if (int.TryParse(l[j + 1].Trim(), out c)) l[j + 1] = (c + added).ToString(CultureInfo.InvariantCulture); break; }
            for (int i = 0; i + 3 < l.Count; i += 2) if (Code(l, i) == 9 && l[i + 1].Trim() == "$HANDSEED" && Code(l, i + 2) == 5) { l[i + 3] = (seed + 1).ToString("X", CultureInfo.InvariantCulture); break; }
        }

        // Millimetres to inches for the entity types a flat pattern holds; anything else fails (export in mm instead).
        static void ToInches(List<string> l)
        {
            const double s = 1 / 25.4;
            int[] sec = Section(l, "ENTITIES");
            foreach (Ent e in Entities(l, sec))
            {
                string[] ok = { "LINE", "ARC", "CIRCLE", "POINT", "LWPOLYLINE", "TEXT", "MTEXT" };
                if (!ok.Contains(e.Type)) Ctx.Fail("units \"in\": a " + e.Type + " in the DXF is not converted here; export in mm");
                for (int i = e.Start + 2; i < e.End; i += 2)
                {
                    int c = Code(l, i);
                    bool scale = (c >= 10 && c <= 39) || c == 40 || c == 43 || (c == 41 && (e.Type == "LWPOLYLINE" || e.Type == "MTEXT"));   // 40: radius, height, width
                    if (scale) l[i + 1] = F(D(l[i + 1]) * s);
                }
            }
            for (int i = 0; i + 3 < l.Count; i += 2)
            {
                if (Code(l, i) != 9) continue; string v = l[i + 1].Trim();
                if (v == "$INSUNITS" && Code(l, i + 2) == 70) l[i + 3] = "1";
                else if (v == "$MEASUREMENT" && Code(l, i + 2) == 70) l[i + 3] = "0";
                else if (v == "$EXTMIN" || v == "$EXTMAX") for (int j = i + 2; j + 1 < l.Count && Code(l, j) != 9 && Code(l, j) != 0; j += 2) l[j + 1] = F(D(l[j + 1]) * s);
            }
        }
    }
}
