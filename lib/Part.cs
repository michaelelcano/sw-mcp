// The part's setup (docs/DESIGN.md F3, decision M1). Part.Start makes the coordinate system 'Print' that sw_export writes STL, 3MF and
// STEP in by default, so a part modelled SOLIDWORKS-native (Y up, base sketch on the Top Plane) lies Z up on the slicer's bed.
// Selection marks and the transform convention are from the API help and checked by probe P26 (tests/probes/p26_print_cs.py). C# 5.
using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static class Part
    {
        public const string PrintName = "Print";
        // IFeatureManager.InsertCoordinateSystem selection marks: origin 1, X axis 2, Y axis 4, Z axis 8.
        const int MarkOrigin = 1, MarkX = 2, MarkZ = 8;

        // Makes coordinate system 'Print' at the part origin with X along model +X and Z along the up axis: up "y" (the default,
        // SOLIDWORKS-native, the Top Plane is the bed; then Print Y = model -Z) or "z" (the Front Plane is the bed; Print = model axes).
        // Call it first in a new part's build script. A 'Print' that is already there and points the same way is kept.
        public static IFeature Start(string up = "y")
        {
            if (!Ctx.InHost) Ctx.Fail("Part.Start runs only inside SOLIDWORKS: the in-process host is not loaded (see sw_status; sw_session load_host)");
            IModelDoc2 doc = Ctx.WriteModel("Part.Start");
            if (doc.GetType() != 1) Ctx.Fail("Part.Start works in parts only");
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            string u = (up ?? "").Trim().TrimStart('+').ToLowerInvariant();
            if (u != "y" && u != "z") Ctx.Fail("up must be \"y\" (SOLIDWORKS-native: the Top Plane is the print bed) or \"z\" (the Front Plane is the bed), not '" + up + "'");
            double[] wantX = { 1, 0, 0 }, wantZ = u == "y" ? new double[] { 0, 1, 0 } : new double[] { 0, 0, 1 };
            int zk = u == "y" ? 1 : 2;   // the up axis: model Y (the Top Plane's normal) or model Z (the Front Plane's)

            IFeature had = Sk.Feature(doc, PrintName);
            if (had != null)
            {
                if (had.GetTypeName2() != "CoordSys") Ctx.Fail("a feature named 'Print' already exists and is a " + had.GetTypeName2() + ", not a coordinate system");
                double[] h = Axes(doc, PrintName); string wrong = Wrong(h, wantX, wantZ);
                if (wrong != null) Ctx.Fail("coordinate system 'Print' is already there but " + wrong + " (" + AxesText(h) + "); Ft.Delete(\"Print\") and run Part.Start again");
                Ctx.Print("Coordinate system 'Print' is already there: " + AxesText(h) + ".");
                return had;
            }
            Sk.CheckFeatureName(doc, PrintName, "coordinate system");

            // The X and Z directions from the standard planes' normals; if SOLIDWORKS does not take planes as directions, from
            // reference axes where the planes meet. The planes are found by direction among the first three of the tree, not by
            // name: a template in another language, or a renamed plane, calls them something else.
            IFeature px = BasePlane(doc, 0), py = BasePlane(doc, 1), pz = BasePlane(doc, 2);
            if (px == null || py == null || pz == null)
                Ctx.Fail("the part's first three planes do not face model X, Y and Z (the Right, Top and Front Planes of the template): Part.Start uses those standard planes");
            IFeature xRef = px, zRef = zk == 1 ? py : pz; string via = "the normals of '" + xRef.Name + "' and '" + zRef.Name + "'";
            IFeature f = Insert(doc, xRef, zRef, false, false);
            if (f == null)
            {
                xRef = RefAxis(doc, "Print X axis", py, pz);
                zRef = zk == 1 ? RefAxis(doc, "Print up axis", pz, px) : RefAxis(doc, "Print up axis", py, px);
                via = "reference axes 'Print X axis' and 'Print up axis' (InsertCoordinateSystem took no planes as directions)";
                f = Insert(doc, xRef, zRef, false, false);
                if (f == null) Ctx.Fail("coordinate system 'Print' was not created: InsertCoordinateSystem returned nothing with the origin (mark " + MarkOrigin + "), the X direction (mark " + MarkX + ") and the Z direction (mark " + MarkZ + ") selected, from planes and from axes (docs/PROBES.md P26)");
            }
            Name(f);
            double[] a = Axes(doc, PrintName); string bad = Wrong(a, wantX, wantZ), flipped = "";
            if (bad != null)
            {
                // A direction taken from a plane or axis can come out reversed: make it again with that axis flipped.
                double dx = Dot(a, 0, wantX), dz = Dot(a, 2, wantZ);
                if (Math.Abs(Math.Abs(dx) - 1) > 1e-6 || Math.Abs(Math.Abs(dz) - 1) > 1e-6)
                    Ctx.Fail("coordinate system 'Print' came out " + AxesText(a) + ", not X = model +X and Z = model " + SkXf.AxisName(wantZ) + "; check the InsertCoordinateSystem marks (docs/PROBES.md P26)");
                bool fx = dx < 0, fz = dz < 0;
                f.Select2(false, 0); bool gone = doc.Extension.DeleteSelection2(0); doc.ClearSelection2(true);
                if (!gone) Ctx.Fail("coordinate system 'Print' came out " + AxesText(a) + " and could not be deleted to make it again flipped");
                f = Insert(doc, xRef, zRef, fx, fz);
                if (f == null) Ctx.Fail("coordinate system 'Print' came out " + AxesText(a) + ", and InsertCoordinateSystem returned nothing when asked to flip " + (fx ? "X" : "") + (fx && fz ? " and " : "") + (fz ? "Z" : ""));
                Name(f);
                a = Axes(doc, PrintName); bad = Wrong(a, wantX, wantZ);
                if (bad != null) Ctx.Fail("coordinate system 'Print' still " + bad + " after flipping " + (fx ? "X" : "") + (fx && fz ? " and " : "") + (fz ? "Z" : "") + " (" + AxesText(a) + ")");
                flipped = "; made with " + (fx ? "X" : "") + (fx && fz ? " and " : "") + (fz ? "Z" : "") + " flipped";
            }
            doc.EditRebuild3();
            Ctx.Print("Coordinate system 'Print' at the origin: " + AxesText(a) + " (up = model " + SkXf.AxisName(wantZ) + "), from " + via + flipped +
                ". sw_export writes STL, 3MF and STEP in it.");
            return f;
        }

        static IFeature Insert(IModelDoc2 doc, IFeature xRef, IFeature zRef, bool flipX, bool flipZ)
        {
            doc.ClearSelection2(true);
            if (!doc.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, true, MarkOrigin, null, 0)) Ctx.Fail("could not select the part origin (Point1@Origin)");
            if (!xRef.Select2(true, MarkX)) Ctx.Fail("could not select '" + xRef.Name + "' as the X direction");
            if (!zRef.Select2(true, MarkZ)) Ctx.Fail("could not select '" + zRef.Name + "' as the Z direction");
            IFeature f = doc.FeatureManager.InsertCoordinateSystem(flipX, false, flipZ) as IFeature;
            doc.ClearSelection2(true);
            return f;
        }

        static void Name(IFeature f)
        {
            f.Name = PrintName; if (f.Name != PrintName) Ctx.Fail("could not name the coordinate system 'Print' (it is '" + f.Name + "')");
        }

        // A reference axis where two planes meet (the fallback direction references); Ft.Axis prints its line.
        static IFeature RefAxis(IModelDoc2 doc, string name, IFeature p1, IFeature p2)
        {
            IFeature had = Sk.Feature(doc, name);
            if (had != null && had.GetTypeName2() == "RefAxis") return had;
            return Ft.Axis(name, p1, p2);
        }

        // The base plane whose normal is model axis k (0 X, 1 Y, 2 Z): one of the first three planes of the tree, whatever the template
        // calls it (as Cab's). Null when none of them faces that way.
        static IFeature BasePlane(IModelDoc2 doc, int k)
        {
            int seen = 0; IFeature f = doc.FirstFeature() as IFeature;
            while (f != null && seen < 3)
            {
                if (f.GetTypeName2() == "RefPlane")
                {
                    seen++; double[] t = null;
                    try { t = ((MathTransform)((IRefPlane)f.GetSpecificFeature2()).Transform).ArrayData as double[]; } catch { }
                    if (t != null && t.Length > 8 && Math.Abs(t[6 + k]) > 0.99) return f;
                }
                f = f.GetNextFeature() as IFeature;
            }
            return null;
        }

        // A coordinate system's axes in model coordinates: [0..2] X, [3..5] Y, [6..8] Z, [9..11] its origin in mm. Read as the rows of
        // GetCoordinateSystemTransformByName's matrix, the convention IRefPlane.Transform has (lib/FtMore.cs PlaneText); probe P26 checks it.
        public static double[] Axes(IModelDoc2 doc, string name)
        {
            MathTransform t = null; try { t = doc.Extension.GetCoordinateSystemTransformByName(name) as MathTransform; } catch { }
            double[] d = t == null ? null : t.ArrayData as double[];
            if (d == null || d.Length < 12) Ctx.Fail("SOLIDWORKS gives no transform for coordinate system '" + name + "'");
            double[] r = new double[12]; Array.Copy(d, r, 12);
            for (int i = 9; i < 12; i++) r[i] *= 1000.0;
            return r;
        }

        static double Dot(double[] a, int row, double[] v) { return a[3 * row] * v[0] + a[3 * row + 1] * v[1] + a[3 * row + 2] * v[2]; }

        static string Wrong(double[] a, double[] wantX, double[] wantZ)
        {
            List<string> w = new List<string>();
            if (Dot(a, 0, wantX) < 1 - 1e-6) w.Add("its X is not model +X");
            if (Dot(a, 2, wantZ) < 1 - 1e-6) w.Add("its Z is not model " + SkXf.AxisName(wantZ));
            if (Math.Abs(a[9]) > 1e-6 || Math.Abs(a[10]) > 1e-6 || Math.Abs(a[11]) > 1e-6) w.Add("it is not at the origin");
            return w.Count == 0 ? null : string.Join(", ", w.ToArray());
        }

        public static string AxesText(double[] a)
        {
            return "X = model " + SkXf.AxisName(new double[] { a[0], a[1], a[2] }) + ", Y = model " + SkXf.AxisName(new double[] { a[3], a[4], a[5] }) +
                ", Z = model " + SkXf.AxisName(new double[] { a[6], a[7], a[8] }) + (Math.Abs(a[9]) > 1e-6 || Math.Abs(a[10]) > 1e-6 || Math.Abs(a[11]) > 1e-6 ?
                ", origin (" + Ctx.N(a[9]) + ", " + Ctx.N(a[10]) + ", " + Ctx.N(a[11]) + ") mm" : "");
        }
    }
}
