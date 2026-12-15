// Features (docs/DESIGN.md C1): extrude and cut. End conditions blind, mid plane, through all, through all both ways (cuts), up to next,
// up to a face or plane, offset from a face, up to a vertex; a second direction (end2), a draft, a start offset (R16's last resort).
// Every call takes the feature's purpose name first, accepts a parameter name or expression wherever it takes a length or an angle
// (then links the feature's dimension to it), names the feature's own dimensions (depth, depth2, start, draft), checks that material
// was added or removed, and prints one line. Cuts run against the sketch normal by default, extrudes along it (PROBES section 12);
// reverse: true flips either. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // An end condition. T is swEndConditions_e: 0 blind, 1 through all, 3 up to vertex, 4 up to surface, 5 offset from surface,
    // 6 mid plane, 11 up to next. Both: through all in both directions (a cut made as two through-all directions, PROBES P21).
    // Ref: the face, plane or vertex the end refers to (3, 4, 5). Flip: the offset from the face goes to its other side (5).
    public class FtEnd
    {
        internal int T; internal object Depth; internal bool Both; internal string Text;
        internal object Ref; internal bool Flip;
    }

    // Where the feature starts when it does not start on the sketch plane: an offset along the sketch normal (Flip: against it).
    public class FtStart
    {
        internal object Offset; internal bool Flip;
    }

    public static partial class Ft
    {
        // Selection marks for FeatureExtrusion3 / FeatureCut4 references (API help remarks; first checked by tests/t12g).
        const int MarkEndRef1 = 1, MarkEndRef2 = 2;

        public static FtEnd Blind(object depth) { FtEnd e = new FtEnd(); e.T = 0; e.Depth = depth; e.Text = "blind"; return e; }
        public static FtEnd MidPlane(object depth) { FtEnd e = new FtEnd(); e.T = 6; e.Depth = depth; e.Text = "mid plane"; return e; }
        public static FtEnd ThroughAll() { FtEnd e = new FtEnd(); e.T = 1; e.Text = "through all"; return e; }
        // Through all in both directions (cuts only).
        public static FtEnd ThroughAllBoth() { FtEnd e = new FtEnd(); e.T = 1; e.Both = true; e.Text = "through all, both directions"; return e; }
        // To the next face that covers the whole profile. Material must lie ahead in the feature's direction (P21): pass reverse: true
        // when it lies behind.
        public static FtEnd UpToNext() { FtEnd e = new FtEnd(); e.T = 11; e.Text = "up to next"; return e; }
        // To a model face (Pick.Face, Pick.FaceAt) or a plane (name or feature).
        public static FtEnd UpToFace(object face)
        {
            if (face == null) Ctx.Fail("UpToFace needs a face (Pick.Face, Pick.FaceAt) or a plane (its name)");
            FtEnd e = new FtEnd(); e.T = 4; e.Ref = face; e.Text = "up to face"; return e;
        }
        // To offset mm short of a face or plane, measured from it (flip: true puts the end on the face's other side).
        public static FtEnd OffsetFromFace(object face, object offset, bool flip = false)
        {
            if (face == null) Ctx.Fail("OffsetFromFace needs a face (Pick.Face, Pick.FaceAt) or a plane (its name)");
            FtEnd e = new FtEnd(); e.T = 5; e.Ref = face; e.Depth = offset; e.Flip = flip; e.Text = "offset from face"; return e;
        }
        // To the plane parallel to the sketch through a model vertex (Pick.Vertex).
        public static FtEnd UpToVertex(object vertex)
        {
            if (vertex == null) Ctx.Fail("UpToVertex needs a vertex (Pick.Vertex(x, y, z))");
            FtEnd e = new FtEnd(); e.T = 3; e.Ref = vertex; e.Text = "up to vertex"; return e;
        }
        // The feature starts offset mm from the sketch plane along its normal (a negative number or flip: true: against the normal).
        // R16: sketch on the plane or face where the feature starts; this is the named last resort.
        public static FtStart StartOffset(object offset, bool flip = false)
        {
            if (offset == null) Ctx.Fail("StartOffset needs a distance");
            FtStart s = new FtStart(); s.Offset = offset; s.Flip = flip; return s;
        }

        static IFeature SketchOf(IModelDoc2 doc, object sketch)
        {
            IFeature f = sketch as IFeature; string n = sketch as string;
            if (f == null && n != null) f = Sk.Feature(doc, n);
            if (f == null) Ctx.Fail("sketch " + (n ?? "(null)") + " not found");
            string t = f.GetTypeName2(); if (t != "ProfileFeature") Ctx.Fail("'" + f.Name + "' is a " + t + ", not a sketch");
            // R24 / A9: a sketch kept as drawn (Rough.Keep) is never built from; its drawing stays exactly as the user left it.
            string kept = RoughProp(doc, f.Name);
            if (kept != null) Ctx.Fail("'" + f.Name + "' is a rough sketch kept as drawn (R24: " + kept + "); no feature is built from it. Draw the profile in a new sketch (Rough.Read(\"" + f.Name + "\"), then s.Trace) and build from that.");
            return f;
        }

        // The swmcp_rough:<sketch> custom property Rough.Keep writes (its resolved value, "recorded" when empty), or null.
        internal static string RoughProp(IModelDoc2 doc, string sketch)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
                if (pm == null) return null;
                string[] names = pm.GetNames() as string[]; if (names == null) return null;
                foreach (string pn in names)
                {
                    if (pn == null || !string.Equals(pn, "swmcp_rough:" + sketch, StringComparison.OrdinalIgnoreCase)) continue;
                    string val, res; bool was; pm.Get5(pn, false, out val, out res, out was);
                    string v = string.IsNullOrEmpty(res) ? val : res;
                    return string.IsNullOrEmpty(v) ? "recorded" : v;
                }
            }
            catch { }
            return null;
        }

        // A length in mm: a number, or a parameter name / expression (returned in expr for linking).
        static double Length(object v, out string expr)
        {
            expr = null; if (v == null) Ctx.Fail("a depth is needed");
            string s = v as string;
            if (s != null) { expr = s; return Par.Eval(Par.Rhs(s)); }
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { Ctx.Fail("depth " + v + " is not a number, a parameter name or an expression"); return 0; }
        }

        // The part's volume as Measure and "Measured change" read it: document-level mass properties at the document's own accuracy
        // (PROBES P18, E6; never set AccuracyLevel, it changes document state). The body sum is the fallback when that call gives nothing.
        static double Volume(IModelDoc2 doc)
        {
            try { IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2; if (m != null) { m.UseSystemUnits = true; return m.Volume * 1e9; } } catch { }
            double v = 0; object[] bs = null; try { bs = ((IPartDoc)doc).GetBodies2(0, true) as object[]; } catch { }
            if (bs != null) foreach (object b in bs) { double[] p = ((IBody2)b).GetMassProperties(1.0) as double[]; if (p != null && p.Length > 3) v += p[3] * 1e9; }
            return v;
        }

        static string Dir(double[] v, double sign) { return SkXf.AxisName(new double[] { v[0] * sign, v[1] * sign, v[2] * sign }); }

        // The end as the printed line says it: "blind 10 mm", "up to next", "up to 'Floor plane'", "offset 3 mm from the planar face ...".
        static string EndText(FtEnd e, double d, string refText)
        {
            switch (e.T)
            {
                case 3: case 4: return "up to " + refText;
                case 5: return "offset " + Ctx.N(d) + " mm from " + refText + (e.Flip ? " (offset reversed)" : "");
                default: return e.Text + (e.Depth != null ? " " + Ctx.N(d) + " mm" : "");
            }
        }

        // Names one of the feature's own dimensions: the one SOLIDWORKS called prefer (D1, D2) when it has this value, else the untaken
        // one of this kind and value. Dims() walks every display dimension and keeps only this feature's: a sketch on a reference plane
        // lists the plane's offset dimension first (2026-12-11), so the first display dimension is not always the feature's.
        static string NameOwn(IFeature f, List<OwnDim> dims, string prefer, int kind, double value, string name, string expr)
        {
            OwnDim hit = prefer == null ? null : dims.FirstOrDefault(x => !x.Taken && x.Kind == kind && string.Equals(x.D.Name, prefer, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(x.V - value) < 1e-6 * Math.Max(1, Math.Abs(value)));
            if (hit == null) return NameDim(f, dims, kind, value, name, expr);
            hit.Taken = true; hit.D.Name = name; string full = name + "@" + f.Name;
            if (expr != null) Par.Bind(full, expr);
            return full + (expr != null ? " = " + Par.Rhs(expr) : "");
        }

        // A feature Make has just made and refuses: its parameter links come off and it is deleted (its sketch stays), so a script
        // that catches the failure can try again with the same name. Returns the clause for the message.
        static string Undo(IModelDoc2 doc, IFeature f)
        {
            string n = f.Name;
            try
            {
                Par.UnbindAll(n);
                doc.ClearSelection2(true);
                bool ok = f.Select2(false, 0) && doc.Extension.DeleteSelection2(0); doc.ClearSelection2(true);
                if (ok && Sk.Feature(doc, n) == null) { doc.EditRebuild3(); return " (the feature was deleted; its sketch is kept)"; }
            }
            catch { }
            return " (the feature '" + n + "' is still in the tree: delete it with Ft.Delete before trying the same name again)";
        }

        // end2: the second direction's end (blind, through all, up to next, up to face, offset from face, up to vertex).
        // draft: degrees (number or parameter / expression), tapering inward unless draftOutward; on direction 1 only.
        // start: Ft.StartOffset(d). merge: false makes a separate body.
        public static IFeature Extrude(string name, object sketch, FtEnd end, bool reverse = false, bool merge = true, FtEnd end2 = null, object draft = null, FtStart start = null, bool draftOutward = false)
        {
            return Make(name, sketch, end, reverse, merge, false, end2, draft, start, draftOutward);
        }
        public static IFeature Cut(string name, object sketch, FtEnd end, bool reverse = false, FtEnd end2 = null, object draft = null, FtStart start = null, bool draftOutward = false)
        {
            return Make(name, sketch, end, reverse, true, true, end2, draft, start, draftOutward);
        }

        static IFeature Make(string name, object sketch, FtEnd end, bool reverse, bool merge, bool cut, FtEnd end2, object draft, FtStart start, bool draftOutward)
        {
            IModelDoc2 doc = Ctx.WriteModel(cut ? "Ft.Cut" : "Ft.Extrude"); string what = cut ? "cut" : "extrude";
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            Sk.CheckFeatureName(doc, name, what);
            if (end == null) Ctx.Fail("an end condition is needed (Ft.Blind(depth), Ft.MidPlane(depth), Ft.ThroughAll(), Ft.UpToNext(), Ft.UpToFace(face), Ft.OffsetFromFace(face, d), Ft.UpToVertex(v))");
            if (end.Both && !cut) Ctx.Fail("ThroughAllBoth is for cuts; for an extrude use MidPlane");
            if (end2 != null)
            {
                if (end.T == 6 || end.Both) Ctx.Fail("end2 (a second direction) does not go with " + end.Text + ", which already runs both ways");
                if (end2.T == 6 || end2.Both) Ctx.Fail("end2 cannot be " + end2.Text + ": it ends the second direction (blind, through all, up to next, up to face, offset from face, up to vertex)");
            }
            IFeature sk = SketchOf(doc, sketch);

            // Every value is checked before anything is selected or made.
            string expr = null; double depth = end.Depth != null ? Length(end.Depth, out expr) : 0;
            if (end.Depth != null && !(depth > 0)) Ctx.Fail((end.T == 5 ? "the offset" : "depth") + " must be positive (" + Ctx.N(depth) + ")" + (end.T == 5 ? "; flip: true puts it on the face's other side" : ""));
            string expr2 = null; double depth2 = end2 != null && end2.Depth != null ? Length(end2.Depth, out expr2) : 0;
            if (end2 != null && end2.Depth != null && !(depth2 > 0)) Ctx.Fail("direction 2 " + (end2.T == 5 ? "offset" : "depth") + " must be positive (" + Ctx.N(depth2) + ")");
            string dexpr = null; double dang = 0;
            if (draft != null)
            {
                dang = Val(draft, "draft", out dexpr);
                if (dang < 0 || dang >= 90) Ctx.Fail("draft must be between 0 and 90 deg (" + Ctx.N(dang) + "); draftOutward: true tapers outward");
                if (dang == 0 && dexpr != null) Ctx.Fail("draft " + dexpr + " is 0 deg: leave draft out for no draft");
            }
            bool drafted = dang > 0;
            string sexpr = null; double soff = 0; bool sflip = false;
            if (start != null)
            {
                soff = Val(start.Offset, "start offset", out sexpr); sflip = start.Flip;
                if (soff < 0)
                {
                    if (sexpr != null) Ctx.Fail("the start offset " + sexpr + " is " + Ctx.N(soff) + " mm: a linked offset must be positive; pass flip: true to start on the other side of the sketch plane");
                    soff = -soff; sflip = !sflip;
                }
                if (!(soff > 0)) Ctx.Fail("the start offset is 0: leave start out to start on the sketch plane");
            }
            double[] normal = new SkXf((ISketch)sk.GetSpecificFeature2()).Axis(2);
            double sgn = (cut ? -1 : 1) * (reverse ? -1 : 1); // direction 1 along the normal (+1) or against it (-1)

            double before = Volume(doc);
            doc.ClearSelection2(true); if (!sk.Select2(false, 0)) Ctx.Fail("could not select sketch '" + sk.Name + "'");
            string ref1 = end.Ref != null ? Sel(doc, end.Ref, MarkEndRef1, "the end reference") : null;
            string ref2 = end2 != null && end2.Ref != null ? Sel(doc, end2.Ref, MarkEndRef2, "the direction 2 end reference") : null;
            bool sd = end2 == null; int t2 = end2 != null ? end2.T : 0, t0 = start != null ? 3 : 0;
            double d1 = Ctx.M(depth), d2 = Ctx.M(depth2), a1 = drafted ? dang * Math.PI / 180 : 0, s0 = Ctx.M(soff);
            bool in1 = drafted && draftOutward, flip1 = end.Flip, flip2 = end2 != null && end2.Flip;
            IFeature f;
            if (!cut)
                f = doc.FeatureManager.FeatureExtrusion3(sd, false, reverse, end.T, t2, d1, d2, drafted, false, in1, false, a1, 0, flip1, flip2, false, false, merge, true, true, t0, s0, sflip) as IFeature;
            else if (end.Both)
                f = doc.FeatureManager.FeatureCut4(false, false, false, 1, 1, 0.01, 0.01, drafted, false, in1, false, a1, 0, false, false, false, false, false, true, true, false, false, false, t0, s0, sflip, false) as IFeature;
            else
                f = doc.FeatureManager.FeatureCut4(sd, false, reverse, end.T, t2, d1, d2, drafted, false, in1, false, a1, 0, flip1, flip2, false, false, false, true, true, false, false, false, t0, s0, sflip, false) as IFeature;
            doc.ClearSelection2(true);
            if (f == null)
            {
                string hint;
                if (end.T == 11 || (end2 != null && end2.T == 11))
                    hint = "up to next needs material ahead: it runs from the sketch plane along model " + Dir(normal, sgn) + "; pass reverse: true to run the other way";
                else if (ref1 != null || ref2 != null)
                    hint = "the end reference must lie ahead of the sketch plane, which it runs from along model " + Dir(normal, sgn) + " (reverse: true runs the other way); the reference was selected with mark " +
                        (ref1 != null ? MarkEndRef1.ToString(CultureInfo.InvariantCulture) : "") + (ref1 != null && ref2 != null ? " and " : "") + (ref2 != null ? MarkEndRef2.ToString(CultureInfo.InvariantCulture) + " (direction 2)" : "");
                else if (cut && !end.Both)
                    hint = "FeatureCut4 returns nothing when no material lies ahead: it runs from the sketch plane" + (start != null ? " (starting " + Ctx.N(soff) + " mm off it)" : "") + " along model " + Dir(normal, sgn) +
                        " (reverse: " + (reverse ? "false" : "true") + " runs the other way); otherwise check the profile (Close with For(Sk.Use.Cut) checks it)";
                else hint = "check the profile (Close with For(Sk.Use." + (cut ? "Cut" : "Boss") + ") checks it)";
                Ctx.Fail(what + " '" + name + "' was not created from '" + sk.Name + "' (" + end.Text + (end2 != null ? ", direction 2 " + end2.Text : "") + "): " + hint + TouchNote(doc, sk));
            }
            f.Name = name;
            if (f.Name != name) Ctx.Fail(Sk.NameRefused(doc, f, name, "feature"));

            // The feature's own dimensions, named and linked. SOLIDWORKS calls the depths D1 and D2.
            List<OwnDim> dims = Dims(f); List<string> dimTexts = new List<string>();
            if (end.Depth != null) dimTexts.Add(NameOwn(f, dims, "D1", 0, depth, "depth", expr));
            if (end2 != null && end2.Depth != null) dimTexts.Add(NameOwn(f, dims, "D2", 0, depth2, "depth2", expr2));
            if (start != null) dimTexts.Add(NameOwn(f, dims, null, 0, soff, "start", sexpr));
            if (drafted) dimTexts.Add(NameOwn(f, dims, null, 1, dang, "draft", dexpr));
            doc.EditRebuild3();

            // The draft's side, read back: FeatureExtrusion3 / FeatureCut4's Ddir1 true means OUTWARD (t12g, 2026-12-11: taken as inward,
            // the draft came out outward). A mismatch is still put right through the feature data and said.
            string draftNote = null;
            if (drafted)
            {
                IExtrudeFeatureData2 x = f.GetDefinition() as IExtrudeFeatureData2;
                if (x == null) Ctx.Fail("the definition of '" + name + "' could not be read to check its draft");
                if (x.GetDraftOutward(true) != draftOutward)
                {
                    x.SetDraftOutward(true, draftOutward);
                    bool ok = f.ModifyDefinition(x, doc, null);
                    if (!ok)
                    {
                        IExtrudeFeatureData2 y = f.GetDefinition() as IExtrudeFeatureData2;
                        if (y != null && y.AccessSelections(doc, null)) { y.SetDraftOutward(true, draftOutward); ok = f.ModifyDefinition(y, doc, null); if (!ok) { try { y.ReleaseSelectionAccess(); } catch { } } }
                    }
                    IExtrudeFeatureData2 z = f.GetDefinition() as IExtrudeFeatureData2;
                    if (!ok || z == null || z.GetDraftOutward(true) != draftOutward) Ctx.Fail("'" + name + "' was made with its draft " + (draftOutward ? "inward" : "outward") + ", and SOLIDWORKS refused to turn it " + (draftOutward ? "outward" : "inward"));
                    draftNote = "Note: the draft came out " + (draftOutward ? "inward" : "outward") + " and was turned " + (draftOutward ? "outward" : "inward") + " through the feature data, so FeatureExtrusion3 / FeatureCut4's Ddir1 means the opposite of what lib/Ft.cs assumes; fix in1 there.";
                    doc.EditRebuild3();
                }
            }
            bool warn = false; int code = f.GetErrorCode2(out warn);
            if (code != 0 && !warn) { string touch = TouchNote(doc, sk); Ctx.Fail("'" + name + "' has a rebuild error (" + Track.ErrorName(code) + ", code " + code + ")" + Undo(doc, f) + touch); }
            double after = Volume(doc);
            if (cut && !(after < before - 1e-9)) Ctx.Fail("cut '" + name + "' removed no material: it runs from the sketch plane" + (start != null ? " (starting " + Ctx.N(soff) + " mm off it)" : "") + " along model " + (end.Both ? "both ways" : Dir(normal, sgn)) +
                (end.Both ? "" : ". Pass reverse: " + (reverse ? "false" : "true") + " to cut the other way") + ", or move the sketch" + Undo(doc, f));
            if (!cut && merge && !(after > before + 1e-9)) Ctx.Fail("extrude '" + name + "' added no material" + Undo(doc, f));

            string line = EndText(end, depth, ref1) + (end.Both ? "" : end.T == 6 ? " on both sides of the sketch plane" : " along model " + Dir(normal, sgn));
            if (end2 != null) line += ", direction 2: " + EndText(end2, depth2, ref2) + " along model " + Dir(normal, -sgn);
            if (start != null) line += ", starting " + Ctx.N(soff) + " mm from the sketch plane along model " + Dir(normal, sflip ? -1 : 1);
            if (drafted) line += ", draft " + Ctx.N(dang) + " deg " + (draftOutward ? "outward" : "inward");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "] from '" + sk.Name + "': " + line + (dimTexts.Count > 0 ? ", " + string.Join(", ", dimTexts.ToArray()) : "") +
                "; volume " + Ctx.N(before) + " -> " + Ctx.N(after) + " mm3.");
            if (draftNote != null) Ctx.Print(draftNote);
            return f;
        }
    }
}
