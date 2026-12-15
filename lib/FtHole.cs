// DESIGN C8 Hole Wizard and C9 Shell (Phase 4, build features). Same contract as the other Ft creators: the purpose name first, numbers
// or parameter names / expressions (then linked), one printed line. C# 5.
// Hole Wizard facts (PROBES P69, T4 live 2026-12-11): IFeatureManager.HoleWizard5 places holes on the selected sketch points (selecting
// the sketch feature returns null); Value1 and Value2 are the counterbore diameter and depth, the near-side countersink is not set by
// any Value and is switched on afterwards through IWizardHoleFeatureData2 (NearSideCounterSink, ModifyDefinition); unused values are -1
// (small positive values in Value3 and Value6 to Value12 made it return null). The feature's own sizes live in its profile sketch as
// "Thru Hole Dia.", "C'Bore Dia.", "C'Bore Depth" and "Thru Hole Depth", and a parameter can drive them (Par.Bind).
// Y3 (DESIGN Phase 11; PROBES P82, P83, 2026-12-14): beside Ft.Cbore, Ft.Clear (a clearance hole: type 2, ISO screw clearances 144, made
// blind and switched to through all, because through all returns null at creation), Ft.Csk (type 1, 140: Value1 the countersink
// diameter, Value2 its angle), Ft.Tap (type 4, 147: the thread depth and the cosmetic thread are set every time) and Ft.Insert (the
// pilot of a heat-set insert: type 2, ISO drill sizes 143, size "<dia sign>4.0", flat bottom, lead-in chamfer). Diameters come from
// lib/FastTable.cs and are always passed. Every hole names its faces: "<hole>.axis" the wall, "<hole>.seat" the counterbore floor or
// the countersink cone, "<hole>.floor" a flat blind bottom; from the second point on "<hole>.2.axis" and so on, in the order given.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public sealed class FtHoleSpec
    {
        internal string Size; internal object Thru, CboreD, CboreH, Chamfer, ChamferAngle;
        // Y3: Kind cbore (Ft.Cbore), clear, csk, tap or insert. Fit and Dia: clear. HeadD and Angle: csk. Depth (null: through all)
        // and ThreadDepth: tap. Series, Pilot and Length: insert.
        internal string Kind = "cbore", Fit = "normal", Series = "generic";
        internal object Dia, HeadD, Depth, ThreadDepth, Pilot, Length; internal double Angle;
        public override string ToString() { return (Kind == "cbore" ? "counterbore " : Kind == "clear" ? "clearance hole " : Kind == "csk" ? "countersink " : Kind == "tap" ? "tapped hole " : "insert pilot ") + Size; }
    }

    public static partial class Ft
    {
        // A counterbored hole for an ISO socket head cap screw: size as Hole Wizard names it ("M3"), clearance diameter, counterbore
        // diameter and depth, and an optional chamfer on the counterbore rim (distance at 45 deg, made as Hole Wizard's near-side
        // countersink). Each value is a number in mm or a parameter name / expression, which then drives the hole.
        public static FtHoleSpec Cbore(string size, object thru, object cboreD, object cboreH, object chamfer = null)
        {
            if (string.IsNullOrEmpty(size)) Ctx.Fail("Ft.Cbore needs a size as Hole Wizard names it, such as \"M3\"");
            FtHoleSpec s = new FtHoleSpec(); s.Size = size; s.Thru = thru; s.CboreD = cboreD; s.CboreH = cboreH; s.Chamfer = chamfer; return s;
        }

        const int HwCounterBore = 0, HwStandardIso = 8, HwIsoSocketHeadCap = 139;   // swWzdGeneralHoleTypes_e, swWzdHoleStandards_e, swWzdHoleStandardFastenerTypes_e

        // Holes at the given points of a closed sketch on a planar face (Sk.Close() first), drilled into the part from that face.
        // end: Ft.ThroughAll() (default) or Ft.Blind(depth).
        public static IFeature Hole(string name, IEnumerable<SkPoint> points, FtHoleSpec spec, FtEnd end = null, bool reverse = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Hole"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "hole");
            if (spec == null) Ctx.Fail("Ft.Hole needs a spec: Ft.Cbore(\"M3\", \"screw_d\", \"cbore_d\", \"cbore_h\"), Ft.Clear(\"M3\"), Ft.Csk(\"M4\"), Ft.Tap(\"M4\", 10) or Ft.Insert(\"M3\")");
            List<SkPoint> pts = points == null ? new List<SkPoint>() : points.ToList();
            if (pts.Count == 0) Ctx.Fail("Ft.Hole needs at least one sketch point");
            foreach (SkPoint p in pts) if (p == null || p.IsOrigin || p.P == null) Ctx.Fail("Ft.Hole takes points of a closed sketch (s.Point), not the origin or null");
            if (spec.Kind != "cbore") return HoleOfKind(doc, name, pts, spec, end, reverse);   // Y3: clear, csk, tap, insert
            if (end == null) end = ThroughAll();
            if (end.T != 0 && end.T != 1) Ctx.Fail("Ft.Hole takes Ft.ThroughAll() or Ft.Blind(depth), not " + end.Text);

            string te, de, he, ce = null, depthExpr = null;
            double thru = Val(spec.Thru, "the clearance diameter", out te), cd = Val(spec.CboreD, "the counterbore diameter", out de),
                   ch = Val(spec.CboreH, "the counterbore depth", out he), cham = spec.Chamfer == null ? 0 : Val(spec.Chamfer, "the rim chamfer", out ce);
            double depth = end.T == 0 ? Val(end.Depth, "the hole depth", out depthExpr) : 10;
            if (!(thru > 0)) Ctx.Fail("the clearance diameter must be positive (" + Ctx.N(thru) + ")");
            if (!(cd > thru)) Ctx.Fail("the counterbore diameter " + Ctx.N(cd) + " must be larger than the clearance diameter " + Ctx.N(thru));
            if (!(ch > 0)) Ctx.Fail("the counterbore depth must be positive (" + Ctx.N(ch) + ")");
            if (cham < 0) Ctx.Fail("the rim chamfer cannot be negative (" + Ctx.N(cham) + ")");
            if (end.T == 0 && !(depth > ch)) Ctx.Fail("the hole depth " + Ctx.N(depth) + " must be more than the counterbore depth " + Ctx.N(ch));

            double before = Volume(doc);
            doc.ClearSelection2(true);
            foreach (SkPoint p in pts) if (!p.P.Select4(true, null)) Ctx.Fail("could not select " + p + " as a hole position");
            IFeature f = doc.FeatureManager.HoleWizard5(HwCounterBore, HwStandardIso, HwIsoSocketHeadCap, spec.Size, (short)end.T,
                Ctx.M(thru), Ctx.M(depth), 0, Ctx.M(cd), Ctx.M(ch), -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, "", reverse, true, true, false, false, false) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "hole", "Hole Wizard made nothing: the points must be on a planar face of the part, and \"" + spec.Size + "\" a size in the ISO socket head cap screw table");

            string chamText = "";
            if (cham > 0)
            {
                IWizardHoleFeatureData2 d = (IWizardHoleFeatureData2)f.GetDefinition();
                if (!d.AccessSelections(doc, null)) Ctx.Fail("could not open the definition of '" + name + "' to add the rim chamfer");
                bool chamOk = false;   // a refused or failed edit gives the selection access back, as below
                try { d.NearSideCounterSink = true; d.NearCounterSinkDiameter = Ctx.M(cd + 2 * cham); d.NearCounterSinkAngle = Math.PI / 2; chamOk = f.ModifyDefinition(d, doc, null); }
                finally { if (!chamOk) { try { d.ReleaseSelectionAccess(); } catch { } } }
                if (!chamOk) Ctx.Fail("Hole Wizard refused the rim chamfer " + Ctx.N(cham) + " mm on '" + name + "'");
                chamText = ", rim chamfer " + Ctx.N(cham) + " x 45 deg";
            }

            // Its own sizes, linked where they were given as parameters or expressions.
            List<string> linked = new List<string>();
            Dictionary<string, IDimension> own = HoleDims(f);
            Action<string, string> link = (label, expr) =>
            {
                if (expr == null) return; IDimension dm;
                if (!own.TryGetValue(label, out dm)) Ctx.Fail("'" + name + "' has no dimension '" + label + "' to link to " + expr + "; its dimensions: " + string.Join(", ", own.Keys.ToArray()));
                Par.Bind(dm.FullName, expr); linked.Add(label + " = " + Par.Rhs(expr));   // the full name with "@part.Part" binds (P69)
            };
            link("Thru Hole Dia.", te); link("C'Bore Dia.", de); link("C'Bore Depth", he); if (end.T == 0) link("Thru Hole Depth", depthExpr);
            if (cham > 0 && (ce != null || de != null))
            {
                // The countersink's diameter is the only unnamed length in the profile sketch; name it and link it, so the chamfer
                // keeps its size when the counterbore changes.
                IDimension cs = null;
                foreach (IDimension u in Unnamed(f)) { double v = ((double[])u.GetSystemValue3(1, null))[0] * 1000; if (Math.Abs(v - (cd + 2 * cham)) < 1e-6) cs = u; }
                if (cs != null)
                {
                    string expr = "(" + Par.Rhs(de ?? Ctx.N(cd)) + ") + 2 * (" + Par.Rhs(ce ?? Ctx.N(cham)) + ")";
                    try { cs.Name = "rim_chamfer_d"; Par.Bind(cs.FullName, expr); linked.Add("rim chamfer diameter = " + expr); }
                    catch (Exception ex) { linked.Add("rim chamfer diameter not linked (" + ex.Message + ")"); }
                }
                else linked.Add("rim chamfer diameter not linked (no " + Ctx.N(cd + 2 * cham) + " mm dimension in the profile sketch)");
            }

            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "hole '" + name + "'");
            int holes = 0; object[] fs = f.GetFaces() as object[];
            if (fs != null) foreach (object o in fs) { ISurface su = (ISurface)((IFace2)o).GetSurface(); if (su.IsCylinder() && Math.Abs(((double[])su.CylinderParams)[6] * 2000 - thru) < 1e-3) holes++; }
            Ctx.Print("Feature '" + name + "' [HoleWzd]: " + holes + " counterbored " + spec.Size + " " + (holes == 1 ? "hole" : "holes") + " at " + pts.Count + " " + (pts.Count == 1 ? "point" : "points") +
                ", clearance " + Ctx.N(thru) + ", counterbore " + Ctx.N(cd) + " x " + Ctx.N(ch) + chamText + ", " + (end.T == 0 ? "blind " + Ctx.N(depth) : "through all") +
                (linked.Count > 0 ? "; linked: " + string.Join(", ", linked.ToArray()) : "") + "; " + Delta(before, after) + "." + NameHoleFaces(f, name, pts, thru, "cbore"));
            if (holes != pts.Count) Ctx.Fail("'" + name + "' made " + holes + " holes for " + pts.Count + " points: a point may be off the part or two holes merge");
            return f;
        }

        // ---------------------------------------------------------------- Y3: clearance, countersunk, tapped and insert holes

        // swWzdGeneralHoleTypes_e, swWzdHoleStandards_e and swWzdHoleStandardFastenerTypes_e. The ISO fastener types are the numbers
        // PROBES P82 and P83 measured on this install (the reflection dump of that enum is cut short before them); the inch ones are
        // in the dump (swStandardAnsiInchFlatSocket82 13, swStandardAnsiInchScrewClearances 22, swStandardAnsiInchTappedHole 27).
        const int HwCounterSink = 1, HwHole = 2, HwTap = 4, HwStandardInch = 0;
        const int HwIsoCsk = 140, HwIsoDrillSizes = 143, HwIsoClearance = 144, HwIsoTapped = 147, HwInchFlat82 = 13, HwInchClearance = 22, HwInchTapped = 27;
        // The record Ft.Insert leaves in the part, swmcp_hole:<feature> = "v1|insert|<size>|<series>|<insert length>|<pilot>": a pilot
        // is a plain drilled hole to the Hole Wizard, and two sizes share a pilot diameter, so Fast.Holes reads the size from here.
        internal const string HoleRecPrefix = "swmcp_hole:";

        // A clearance hole for a screw of that size ("M3", "#6", "1/4"): fit "close", "normal" or "loose" (ISO 273 fine, medium,
        // coarse; inch ASME B18.2.8), with the diameter from lib/FastTable.cs, or dia (mm, or a parameter name / expression, which
        // then drives it). Ft.Hole's end: Ft.ThroughAll() (default) or Ft.Blind(depth).
        public static FtHoleSpec Clear(string size, string fit = "normal", object dia = null)
        {
            if (string.IsNullOrEmpty(size)) Ctx.Fail("Ft.Clear needs a screw size such as \"M3\"");
            FtHoleSpec s = new FtHoleSpec(); s.Kind = "clear"; s.Size = FastTable.Key(size); s.Fit = FastTable.FitName(fit); s.Dia = dia;
            if (dia == null) FastTable.Clearance(s.Size, s.Fit);   // fails here, naming the sizes the table holds
            return s;
        }

        // A countersunk hole for a flat head socket screw: the clearance diameter (normal fit) and the countersink from the table
        // (ISO 10642 at 90 deg, inch at 82 deg), or headDia, angle (deg; 0: the table's) and thru given. End as Ft.Clear.
        public static FtHoleSpec Csk(string size, object headDia = null, double angle = 0, object thru = null)
        {
            if (string.IsNullOrEmpty(size)) Ctx.Fail("Ft.Csk needs a screw size such as \"M4\"");
            if (angle != 0 && !(angle > 0 && angle < 180)) Ctx.Fail("Ft.Csk: the countersink angle is the included angle in degrees (90 for ISO 10642, 82 for inch flat heads), not " + Ctx.N(angle));
            FtHoleSpec s = new FtHoleSpec(); s.Kind = "csk"; s.Size = FastTable.Key(size); s.HeadD = headDia; s.Angle = angle; s.Thru = thru;
            if (headDia == null || thru == null || angle == 0) FastTable.Csk(s.Size);   // fails here when the table has no such size
            return s;
        }

        // A tapped hole with a cosmetic thread: the tap drill from the table, depth the tap drill depth (null: through all, thread
        // through as well), threadDepth the full thread (default: 2 d, or the depth less one pitch when that is shorter; never deeper
        // than the drill). Depths in mm or as a parameter name / expression. Ft.Hole's end, when given, wins over depth.
        public static FtHoleSpec Tap(string size, object depth = null, object threadDepth = null)
        {
            if (string.IsNullOrEmpty(size)) Ctx.Fail("Ft.Tap needs a thread size such as \"M4\"");
            FtHoleSpec s = new FtHoleSpec(); s.Kind = "tap"; s.Size = FastTable.Key(size); s.Depth = depth; s.ThreadDepth = threadDepth;
            FastTable.TapDrill(s.Size);   // fails here when the table has no such size
            return s;
        }

        // The pilot hole of a heat-set insert: diameter, depth (insert length + 1 mm, flat bottom) and lead-in chamfer from the table's
        // series (kind; "generic" is the one it holds), or pilot and length (mm) from the maker's own sheet. Ft.Hole's end, when given,
        // wins over the depth.
        public static FtHoleSpec Insert(string size, string kind = "generic", object pilot = null, object length = null)
        {
            if (string.IsNullOrEmpty(size)) Ctx.Fail("Ft.Insert needs the insert's thread size such as \"M3\"");
            FtHoleSpec s = new FtHoleSpec(); s.Kind = "insert"; s.Size = FastTable.Key(size); s.Pilot = pilot; s.Length = length;
            s.Series = string.IsNullOrEmpty(kind) ? "generic" : kind.Trim().ToLowerInvariant();
            if (pilot == null || length == null) FastTable.Insert(s.Size, s.Series);   // fails here when the table has no such row
            return s;
        }

        // One Hole Wizard call on the given points (selected here, nothing left selected). Unused values are -1 (P69).
        static IFeature Wizard(IModelDoc2 doc, List<SkPoint> pts, int type, int std, int fastener, string size, int endType, double dia, double depth, double v1, double v2, bool reverse)
        {
            doc.ClearSelection2(true);
            foreach (SkPoint p in pts) if (!p.P.Select4(true, null)) { doc.ClearSelection2(true); Ctx.Fail("could not select " + p + " as a hole position"); }
            IFeature f = doc.FeatureManager.HoleWizard5(type, std, fastener, size, (short)endType, Ctx.M(dia), Ctx.M(depth), 0, v1, v2, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, "", reverse, true, true, false, false, false) as IFeature;
            doc.ClearSelection2(true);
            return f;
        }

        static IFeature HoleOfKind(IModelDoc2 doc, string name, List<SkPoint> pts, FtHoleSpec spec, FtEnd end, bool reverse)
        {
            if (end != null && end.T != 0 && end.T != 1) Ctx.Fail("Ft.Hole takes Ft.ThroughAll() or Ft.Blind(depth), not " + end.Text);
            string kind = spec.Kind, size = spec.Size; bool known = FastTable.Known(size), inch = known && FastTable.IsInch(size);
            int std = inch ? HwStandardInch : HwStandardIso;
            string diaExpr = null, depthExpr = null, headExpr = null, tdExpr = null, lenExpr = null;
            double dia = 0, depth = 10, headD = 0, angle = 0, td = 0, insLen = 0, lead = 0, wall = 0; bool through = false;

            // Every value is worked out and checked before anything is selected or made.
            if (kind == "clear")
            {
                dia = spec.Dia != null ? Val(spec.Dia, "the hole diameter", out diaExpr) : FastTable.Clearance(size, spec.Fit);
                through = end == null || end.T == 1;
                if (!through) depth = Val(end.Depth, "the hole depth", out depthExpr);
            }
            else if (kind == "csk")
            {
                dia = spec.Thru != null ? Val(spec.Thru, "the clearance diameter", out diaExpr) : FastTable.Clearance(size, "normal");
                headD = spec.HeadD != null ? Val(spec.HeadD, "the countersink diameter", out headExpr) : FastTable.Csk(size)[0];
                angle = spec.Angle > 0 ? spec.Angle : FastTable.Csk(size)[1];
                through = end == null || end.T == 1;
                if (!through) depth = Val(end.Depth, "the hole depth", out depthExpr);
                if (!(headD > dia)) Ctx.Fail("the countersink diameter " + Ctx.N(headD) + " must be larger than the clearance diameter " + Ctx.N(dia));
                double cone = (headD - dia) / 2 / Math.Tan(angle * Math.PI / 360);
                if (!through && !(depth > cone)) Ctx.Fail("the hole depth " + Ctx.N(depth) + " must be more than the countersink's own depth " + Ctx.N(cone));
            }
            else if (kind == "tap")
            {
                dia = FastTable.TapDrill(size); double d = FastTable.Dia(size), pitch = FastTable.Pitch(size);
                through = end != null ? end.T == 1 : spec.Depth == null;
                if (!through)
                {
                    depth = end != null ? Val(end.Depth, "the tap drill depth", out depthExpr) : Val(spec.Depth, "the tap drill depth", out depthExpr);
                    if (!(depth > 0)) Ctx.Fail("the tap drill depth must be positive (" + Ctx.N(depth) + ")");
                    td = spec.ThreadDepth != null ? Val(spec.ThreadDepth, "the thread depth", out tdExpr) : Math.Min(2 * d, depth - pitch);
                    if (!(td > 0)) Ctx.Fail("a tap drill depth of " + Ctx.N(depth) + " leaves no thread for " + FastTable.Thread(size) + " (the default thread depth is the drill depth less one pitch, " + Ctx.N(pitch) + "): drill deeper, or pass threadDepth");
                    if (td > depth + 1e-9) Ctx.Fail("the thread depth " + Ctx.N(td) + " is deeper than the tap drill depth " + Ctx.N(depth) + ": SOLIDWORKS rebuilds such a hole with a warning (PROBES P83). Give a thread depth up to the drill depth, or drill deeper");
                }
            }
            else
            {
                FastInsert row = known && !inch && spec.Series == "generic" ? FastTable.Insert(size, "generic") : null;
                if (row == null && (spec.Pilot == null || spec.Length == null)) row = FastTable.Insert(size, spec.Series);   // fails, saying what the table holds
                dia = spec.Pilot != null ? Val(spec.Pilot, "the pilot diameter", out diaExpr) : row.Pilot;
                insLen = spec.Length != null ? Val(spec.Length, "the insert length", out lenExpr) : row.Length;
                lead = row != null ? row.Lead : 0.3; wall = row != null ? row.MinWall : 0;
                through = end != null && end.T == 1;
                if (!through) depth = end != null ? Val(end.Depth, "the pilot depth", out depthExpr) : insLen + 1;
                if (!(insLen > 0)) Ctx.Fail("the insert length must be positive (" + Ctx.N(insLen) + ")");
                if (!through && depth < insLen - 1e-9) Ctx.Fail("the pilot depth " + Ctx.N(depth) + " is less than the insert's length " + Ctx.N(insLen) + ": the insert would stand proud. The default is the insert length + 1 mm");
            }
            if (!(dia > 0)) Ctx.Fail("the hole diameter must be positive (" + Ctx.N(dia) + ")");
            if (!through && !(depth > 0)) Ctx.Fail("the hole depth must be positive (" + Ctx.N(depth) + ")");

            double before = Volume(doc); IFeature f = null; bool switchThrough = false; string made = size, hint;
            if (kind == "clear")
            {
                // Through all returns null at creation for this type (P82): made blind, then switched through the definition.
                f = Wizard(doc, pts, HwHole, std, inch ? HwInchClearance : HwIsoClearance, size, 0, dia, depth, -1, -1, reverse); switchThrough = through;
                hint = "\"" + size + "\" must be a size in the Hole Wizard's " + (inch ? "ANSI inch" : "ISO") + " screw clearance table";
            }
            else if (kind == "csk")
            {
                int ft = inch ? HwInchFlat82 : HwIsoCsk; double a = angle * Math.PI / 180;
                f = Wizard(doc, pts, HwCounterSink, std, ft, size, through ? 1 : 0, dia, depth, Ctx.M(headD), a, reverse);
                if (f == null && through) { f = Wizard(doc, pts, HwCounterSink, std, ft, size, 0, dia, depth, Ctx.M(headD), a, reverse); switchThrough = f != null; }
                hint = "\"" + size + "\" must be a size in the Hole Wizard's " + (inch ? "ANSI inch flat head socket (82 deg)" : "ISO countersunk head") + " table";
            }
            else if (kind == "tap")
            {
                // The table's sizes carry the pitch ("M5x0.8", "1/4-20"); the plain size is accepted too (P83), so it is the second try.
                int ft = inch ? HwInchTapped : HwIsoTapped; string full = FastTable.Thread(size);
                foreach (string t in full == size ? new string[] { size } : new string[] { full, size })
                {
                    f = Wizard(doc, pts, HwTap, std, ft, t, through ? 1 : 0, dia, depth, -1, -1, reverse);
                    if (f == null && through) { f = Wizard(doc, pts, HwTap, std, ft, t, 0, dia, depth, -1, -1, reverse); switchThrough = f != null; }
                    if (f != null) break;
                }
                made = full;
                hint = "\"" + full + "\" must be a size in the Hole Wizard's " + (inch ? "ANSI inch" : "ISO") + " tapped hole table";
            }
            else
            {
                // The drill sizes are named with the diameter sign and one decimal (P82). The pilot's own size first, then the nearest
                // half and whole millimetre in case the table lacks it: the diameter given is kept either way.
                List<string> tries = new List<string>();
                foreach (double v in new double[] { Math.Round(dia, 1), Math.Round(dia * 2) / 2, Math.Round(dia) })
                {
                    string t = "\u00D8" + v.ToString("0.0", CultureInfo.InvariantCulture); if (!tries.Contains(t)) tries.Add(t);
                }
                foreach (string t in tries)
                {
                    f = Wizard(doc, pts, HwHole, HwStandardIso, HwIsoDrillSizes, t, 0, dia, depth, -1, -1, reverse);
                    if (f != null) { made = t; break; }
                }
                switchThrough = through;
                hint = "the Hole Wizard's ISO drill size table took none of " + string.Join(", ", tries.ToArray());
            }
            Named(f, name, "hole", "Hole Wizard made nothing: the points must be on a planar face of the part, and " + hint);

            // What HoleWizard5 does not take: through all for a hole made blind, the fit, the thread, the flat bottom and the lead-in.
            int fitIdx = kind == "clear" ? FastTable.FitIndex(spec.Fit) : 1;
            if (switchThrough || kind == "tap" || kind == "insert" || (kind == "clear" && fitIdx != 1))
            {
                IWizardHoleFeatureData2 d = f.GetDefinition() as IWizardHoleFeatureData2;
                if (d == null) Ctx.Fail("the definition of '" + name + "' could not be read (GetDefinition gave no IWizardHoleFeatureData2); the feature is in the tree as Hole Wizard made it: Ft.Delete(\"" + name + "\") before trying again");
                if (!d.AccessSelections(doc, null)) Ctx.Fail("could not open the definition of '" + name + "'; the feature is in the tree as Hole Wizard made it: Ft.Delete(\"" + name + "\") before trying again");
                bool ok = false;
                try
                {
                    if (switchThrough)
                    {
                        d.EndCondition = 1;                                      // swEndCondThroughAll
                        // A through hole keeps its diameter in another member than a blind one (P82): the one given goes there too.
                        try { if (kind == "tap") d.ThruTapDrillDiameter = Ctx.M(dia); else d.ThruHoleDiameter = Ctx.M(dia); } catch { }
                    }
                    if (kind == "clear" && fitIdx != 1) d.HoleFit = fitIdx;      // swWzdHoleScrewClearanceTypes_e: close 0, normal 1, loose 2
                    if (kind == "tap")
                    {
                        if (through) d.ThreadEndCondition = 1;                   // swWzdHoleThreadEndCondition_e: through all
                        else
                        {
                            d.ThreadDepth = Ctx.M(td);
                            // HoleWizard5 makes a blind tapped hole swTapBlind (31): the hole is cut at the thread's major diameter
                            // over the thread depth, so it could not be tapped (PROBES P95). swTapBlindCosmeticThread (46) cuts the tap
                            // drill all the way and keeps the thread cosmetic. Its drill angle is set again below.
                            d.Type = 46;
                        }
                        d.CosmeticThreadType = 2;                                // without callout; set every time, the setting sticks (P83)
                    }
                    if (kind == "insert")
                    {
                        if (!through) d.DrillAngle = Math.PI;                    // flat bottom
                        if (lead > 0) { d.NearSideCounterSink = true; d.NearCounterSinkDiameter = Ctx.M(dia + 2 * lead); d.NearCounterSinkAngle = Math.PI / 2; }
                    }
                    ok = f.ModifyDefinition(d, doc, null);
                }
                finally { if (!ok) { try { d.ReleaseSelectionAccess(); } catch { } } }
                if (!ok) Ctx.Fail("Hole Wizard refused the settings of '" + name + "' (" + (switchThrough ? "through all" : "") + (kind == "tap" ? (switchThrough ? ", " : "") + "thread and cosmetic thread" : kind == "insert" ? (switchThrough ? ", " : "") + "flat bottom and lead-in" : "") +
                    (kind == "clear" && fitIdx != 1 ? (switchThrough ? ", " : "") + "fit" : "") + "); the feature is in the tree as Hole Wizard made it: Ft.Delete(\"" + name + "\") before trying again");

                // Second pass (PROBES P95): set together with the lead-in, an insert pilot's flat bottom (DrillAngle pi) reads back
                // 118 deg; a blind tap switched to type 46 loses its drill angle (0.17 deg, a 4 mm cone). Set alone it holds.
                if (!through && (kind == "insert" || kind == "tap"))
                {
                    double wantAngle = kind == "insert" ? Math.PI : 118 * Math.PI / 180;
                    IWizardHoleFeatureData2 d2 = f.GetDefinition() as IWizardHoleFeatureData2;
                    if (d2 != null && Math.Abs(d2.DrillAngle - wantAngle) > 1e-3)
                    {
                        bool ok2 = false;
                        if (d2.AccessSelections(doc, null))
                        {
                            try { d2.DrillAngle = wantAngle; ok2 = f.ModifyDefinition(d2, doc, null); }
                            finally { if (!ok2) { try { d2.ReleaseSelectionAccess(); } catch { } } }
                        }
                        IWizardHoleFeatureData2 d3 = f.GetDefinition() as IWizardHoleFeatureData2;
                        double got = d3 == null ? double.NaN : d3.DrillAngle;
                        if (!(Math.Abs(got - wantAngle) <= 1e-3))
                            Ctx.Fail("Hole Wizard did not keep the " + (kind == "insert" ? "flat bottom" : "118 deg drill point") + " of '" + name + "' (drill angle reads " +
                                (double.IsNaN(got) ? "nothing" : Ctx.N(got * 180 / Math.PI) + " deg") + "); the feature is in the tree: Ft.Delete(\"" + name + "\") before trying again");
                    }
                }
            }

            // Its own sizes, linked where they were given as parameters or expressions (the names differ between blind and through).
            List<string> linked = new List<string>(); Dictionary<string, IDimension> own = HoleDims(f);
            Action<string, string, string> link = (label, alt, expr) =>
            {
                if (expr == null) return; IDimension dm;
                if (!own.TryGetValue(label, out dm) && (alt == null || !own.TryGetValue(alt, out dm)))
                    Ctx.Fail("'" + name + "' has no dimension '" + label + "' to link to " + expr + "; its dimensions: " + string.Join(", ", own.Keys.ToArray()));
                Par.Bind(dm.FullName, expr); linked.Add(dm.Name + " = " + Par.Rhs(expr));
            };
            if (kind == "clear" || kind == "insert")
            {
                link(through ? "Thru Hole Dia." : "Hole Dia.", through ? "Hole Dia." : "Thru Hole Dia.", diaExpr);
                if (!through) link("Hole Depth", "Thru Hole Depth", depthExpr);
            }
            else if (kind == "csk")
            {
                link("Thru Hole Dia.", "Hole Dia.", diaExpr); link("C'Sink Dia.", "Near C'Sink Dia.", headExpr);
                if (!through) link("Thru Hole Depth", "Hole Depth", depthExpr);
            }
            else if (!through) { link("Tap Drill Depth", null, depthExpr); link("Thread Depth", null, tdExpr); }

            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "hole '" + name + "'");
            int holes = HoleAxes(f, dia).Count, cones = 0;
            object[] fs = f.GetFaces() as object[];
            if (fs != null) foreach (object o in fs) { if (((ISurface)((IFace2)o).GetSurface()).IsCone()) cones++; }
            if (kind == "insert")
            {
                try { doc.Extension.get_CustomPropertyManager("").Add3(HoleRecPrefix + name, 30, "v1|insert|" + size + "|" + spec.Series + "|" + Ctx.N(insLen) + "|" + Ctx.N(dia), 1); }
                catch (Exception e) { Ctx.Print("HOLE NOTE: the record of insert pilot '" + name + "' could not be written (" + e.Message + "); Fast.Holes reads it as a plain hole"); }
            }

            string pl = holes == 1 ? "hole" : "holes", at = " at " + pts.Count + (pts.Count == 1 ? " point" : " points"), text;
            string endText = through ? "through all" : "blind " + Ctx.N(depth);
            if (kind == "clear") text = holes + " clearance " + size + " " + pl + " (" + (spec.Dia != null ? "diameter given" : spec.Fit + " fit") + ")" + at + ", diameter " + Ctx.N(dia) + ", " + endText;
            else if (kind == "csk") text = holes + " countersunk " + size + " " + pl + at + ", clearance " + Ctx.N(dia) + ", countersink " + Ctx.N(headD) + " at " + Ctx.N(angle) + " deg, " + endText;
            else if (kind == "tap") text = holes + " tapped " + made + " " + pl + at + ", tap drill " + Ctx.N(dia) + ", " + (through ? "through all, thread through" : "blind " + Ctx.N(depth) + ", thread " + Ctx.N(td) + " deep") + ", cosmetic thread";
            else text = holes + " insert " + (holes == 1 ? "pilot" : "pilots") + " for " + size + " (" + spec.Series + ", insert " + Ctx.N(insLen) + " long)" + at + ", diameter " + Ctx.N(dia) + ", " + (through ? "through all" : "blind " + Ctx.N(depth) + ", flat bottom") +
                (lead > 0 ? ", lead-in " + Ctx.N(lead) + " x 45 deg" : "") + (wall > 0 ? ", wall around it " + Ctx.N(wall) + " or more" : "");
            Ctx.Print("Feature '" + name + "' [HoleWzd]: " + text + (linked.Count > 0 ? "; linked: " + string.Join(", ", linked.ToArray()) : "") + "; " + Delta(before, after) + "." + NameHoleFaces(f, name, pts, dia, kind));
            if (holes != pts.Count) Ctx.Fail("'" + name + "' made " + holes + " holes of diameter " + Ctx.N(dia) + " for " + pts.Count + " points: a point may be off the part, two holes merge, or Hole Wizard used another diameter than the one given (sw_inspect lists its dimensions)");
            if (kind == "csk" && cones < pts.Count) Ctx.Fail("'" + name + "' has " + cones + " countersink cones for " + pts.Count + " points: the countersink " + Ctx.N(headD) + " at " + Ctx.N(angle) + " deg was not made as given");
            return f;
        }

        // The distinct axes of the feature's cylinders of that diameter (a wall split into two faces counts once): cylinder parameters.
        static List<double[]> HoleAxes(IFeature f, double dia)
        {
            List<double[]> r = new List<double[]>(); object[] fs = f.GetFaces() as object[]; if (fs == null) return r;
            foreach (object o in fs)
            {
                ISurface su = (ISurface)((IFace2)o).GetSurface(); if (!su.IsCylinder()) continue;
                double[] c = (double[])su.CylinderParams; if (Math.Abs(c[6] * 2000 - dia) > 1e-3) continue;
                bool seen = false; foreach (double[] k in r) if (OffAxis(new double[] { c[0] * 1000, c[1] * 1000, c[2] * 1000 }, k) < 0.01) seen = true;
                if (!seen) r.Add(c);
            }
            return r;
        }

        // Distance (mm) of a model point (mm) from the axis of a cylinder or circle given by its parameters (origin 0..2 in m, unit axis 3..5).
        static double OffAxis(double[] pmm, double[] c)
        {
            double vx = pmm[0] - c[0] * 1000, vy = pmm[1] - c[1] * 1000, vz = pmm[2] - c[2] * 1000;
            double t = vx * c[3] + vy * c[4] + vz * c[5];
            double dx = vx - t * c[3], dy = vy - t * c[4], dz = vz - t * c[5];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // Is every edge of the face a circle centred on that axis (an annulus, a disc, a cone)? maxR: its largest circle, mm.
        static bool OnAxis(IFace2 fc, double[] axis, out double maxR)
        {
            maxR = 0; int n = 0; object[] es = fc.GetEdges() as object[]; if (es == null) return false;
            foreach (object o in es)
            {
                ICurve cv = ((IEdge)o).GetCurve() as ICurve; if (cv == null || !cv.IsCircle()) return false;
                double[] cp = (double[])cv.CircleParams;
                if (OffAxis(new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }, axis) > 0.01) return false;
                n++; maxR = Math.Max(maxR, cp[6] * 1000);
            }
            return n > 0;
        }

        // Names the faces of each hole of a Hole Wizard feature (IPartDoc.SetEntityName, as Pick.Name), so that mates and later
        // scripts find them by name (Y3, R28): "<hole>.axis" the wall (the cylinder of mainDia), "<hole>.seat" what a screw head sits
        // on (the counterbore's floor for a counterbore, the cone for a countersink), "<hole>.floor" the flat bottom of a blind hole;
        // the hole at the second point given is "<hole>.2.axis" and so on. Returns the sentence for the printed line; never fails.
        static string NameHoleFaces(IFeature f, string name, List<SkPoint> pts, double mainDia, string kind)
        {
            List<string> given = new List<string>(), failed = new List<string>();
            try
            {
                IPartDoc part = Ctx.Model() as IPartDoc; object[] fs = f.GetFaces() as object[];
                if (part == null || fs == null) return "";
                List<double[]> at = new List<double[]>();
                foreach (SkPoint p in pts)
                {
                    double x = p.X, y = p.Y; try { x = p.P.X * 1000; y = p.P.Y * 1000; } catch { }
                    at.Add(p.Owner.Xf.ToModel(x, y));
                }
                double mainR = mainDia / 2;
                IFace2[] wallOf = new IFace2[pts.Count]; double[][] axisOf = new double[pts.Count][];
                foreach (object o in fs)
                {
                    IFace2 fc = (IFace2)o; ISurface su = (ISurface)fc.GetSurface(); if (!su.IsCylinder()) continue;
                    double[] c = (double[])su.CylinderParams; if (Math.Abs(c[6] * 1000 - mainR) > 1e-3) continue;
                    for (int i = 0; i < at.Count; i++)
                        if (wallOf[i] == null && OffAxis(at[i], c) < 0.01) { wallOf[i] = fc; axisOf[i] = c; break; }
                }
                for (int i = 0; i < pts.Count; i++)
                {
                    if (wallOf[i] == null) continue;
                    string pre = i == 0 ? name : name + "." + (i + 1).ToString(CultureInfo.InvariantCulture);
                    NameFace(part, wallOf[i], pre + ".axis", given, failed);
                    IFace2 seat = null, floor = null;
                    foreach (object o in fs)
                    {
                        IFace2 fc = (IFace2)o; ISurface su = (ISurface)fc.GetSurface(); bool plane = su.IsPlane(), cone = su.IsCone();
                        if (!plane && !cone) continue;
                        double maxR; if (!OnAxis(fc, axisOf[i], out maxR)) continue;
                        if (plane && maxR > mainR + 1e-3) { if (kind == "cbore" && seat == null) seat = fc; }
                        else if (plane) { if (floor == null) floor = fc; }
                        else if (kind == "csk" && maxR > mainR + 1e-3 && seat == null) seat = fc;
                    }
                    if (seat != null) NameFace(part, seat, pre + ".seat", given, failed);
                    if (floor != null) NameFace(part, floor, pre + ".floor", given, failed);
                }
            }
            catch (Exception e) { failed.Add("(naming stopped: " + e.Message + ")"); }
            string s = "";
            if (given.Count > 0) s += " Faces named: " + string.Join(", ", given.Take(6).Select(x => "'" + x + "'").ToArray()) + (given.Count > 6 ? " and " + (given.Count - 6) + " more, numbered alike" : "") + ".";
            if (failed.Count > 0) s += " NOT named (SOLIDWORKS refused; the name may be in use): " + string.Join(", ", failed.ToArray()) + ".";
            return s;
        }

        static void NameFace(IPartDoc part, IFace2 face, string n, List<string> given, List<string> failed)
        {
            bool ok = false; try { ok = part.SetEntityName(face, n); } catch { }
            if (ok) given.Add(n); else failed.Add(n);
        }

        // The Hole Wizard's own dimensions with no name (the countersink's diameter and angle).
        static List<IDimension> Unnamed(IFeature f)
        {
            List<IDimension> r = new List<IDimension>(); IFeature sub = f.GetFirstSubFeature() as IFeature;
            while (sub != null)
            {
                object dd = sub.GetFirstDisplayDimension();
                while (dd != null) { IDimension d = ((IDisplayDimension)dd).GetDimension2(0); if (d != null && string.IsNullOrEmpty(d.Name)) r.Add(d); dd = sub.GetNextDisplayDimension(dd); }
                sub = sub.GetNextSubFeature() as IFeature;
            }
            return r;
        }

        // The Hole Wizard's own dimensions by their names ("C'Bore Dia." ...; "" for the unnamed ones, the last one kept).
        static Dictionary<string, IDimension> HoleDims(IFeature f)
        {
            Dictionary<string, IDimension> r = new Dictionary<string, IDimension>();
            IFeature sub = f.GetFirstSubFeature() as IFeature;
            while (sub != null)
            {
                object dd = sub.GetFirstDisplayDimension();
                while (dd != null) { IDimension d = ((IDisplayDimension)dd).GetDimension2(0); if (d != null) r[d.Name ?? ""] = d; dd = sub.GetNextDisplayDimension(dd); }
                sub = sub.GetNextSubFeature() as IFeature;
            }
            return r;
        }

        // C9: hollows the body, removing the given faces (open faces), walls of the given thickness inside (outward: outside).
        public static IFeature Shell(string name, object facesToRemove, object thickness, bool outward = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Shell"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "shell");
            string texpr; double t = Val(thickness, "the shell thickness", out texpr); if (!(t > 0)) Ctx.Fail("the shell thickness must be positive (" + Ctx.N(t) + ")");
            List<object> faces = new List<object>();
            if (facesToRemove is IFace2) faces.Add(facesToRemove);
            else if (facesToRemove is System.Collections.IEnumerable) foreach (object o in (System.Collections.IEnumerable)facesToRemove) faces.Add(o);
            else if (facesToRemove != null) Ctx.Fail("Ft.Shell takes a face or a list of faces to remove, not " + facesToRemove.GetType().Name);
            double before = Volume(doc);
            IFeature last = doc.FeatureByPositionReverse(0) as IFeature; string lastName = last == null ? "" : last.Name;
            doc.ClearSelection2(true); foreach (object o in faces) Sel(doc, o, 1, "a face to remove");
            doc.InsertFeatureShell(Ctx.M(t), outward);
            doc.ClearSelection2(true);
            IFeature f = doc.FeatureByPositionReverse(0) as IFeature;
            if (f == null || f.Name == lastName || f.GetTypeName2() != "Shell") f = null;
            Named(f, name, "shell", "the thickness may be too large for the part's smallest radius or wall, or a face to remove is not on this body");
            string dim = NameDim(f, Dims(f), 0, t, "thickness", texpr);
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "shell '" + name + "'");
            Ctx.Print("Feature '" + name + "' [Shell]: walls " + Ctx.N(t) + " mm " + (outward ? "outside" : "inside") + ", " + faces.Count + " open " + (faces.Count == 1 ? "face" : "faces") + ", " + dim + "; " + Delta(before, after) + ".");
            return f;
        }
    }
}
