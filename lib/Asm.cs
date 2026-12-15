// Assemblies (docs/DESIGN.md X1 to X6, M25, M26, R28; PROBES P70 to P75). Inside an sw_exec script on the active assembly:
//   Asm.Insert(path, "Pin", 0, 30, 0)       adds a part with its origin at (x, y, z) mm, no rotation, named through its FeatureManager node;
//                                           the first component of an empty assembly is fixed at the origin, its planes on the assembly's (M25)
//   Asm.Comp("Pin")                         an instance already in the assembly (later scripts)
//   pin.Plane("Top Plane"), pin.Axis("Axis1"), pin.Origin, pin.Face("Pin side")   datums taken into the assembly (GetCorresponding);
//                                           a face only by a name given in the part with Pick.Name (R28)
//   pin.Cyl(3), pin.FlatAt("-Y")            a face of a part that carries no names (a vendor or imported part), found by its shape (Y2):
//                                           the cylindrical face of that diameter, the flat face at that end; the mate records how (R28 note)
//   Asm.InsertVendor("12345A678", "M3 screw", 0, 10, 0)   a purchased part by its part number, from the vendor library folder (Y1; lib/Vendor.cs)
//   Asm.Plane("Front Plane"), Asm.Axis(...) the assembly's own datums
//   Asm.Coincident / Concentric / Distance / Angle / Parallel / Lock (name, a, b, ...)   each with a purpose name; rebuilt at once, and
//                                           a mate in error or over-defining is deleted and named with the mate it fights
//   Asm.Close(allowFree: null)              the assembly check: every component fully placed, no mate in error (AsmRead.Problems)
//   Asm.Shared(path, names), Asm.LinkAll(path)   the project equation file (X5, M26; lib/ParShare.cs)
// Every mate is made with CreateMateData + CreateMate, entities wrapped in DispatchWrapper (P71: a plain object[] makes nothing), each
// through its typed mate data (members as the installed interop has them, 2026-12-12): coincident and distance confirmed by P71,
// concentric, parallel, angle and lock checked by probe P78 (tests/probes/p78_asm_api.py). Each mate made here leaves a record
// (AsmMateRec, lib/AsmRead.cs) that names its datums for the read-back. The calls that change the assembly work only on the document
// the script started on or one this server made (AsmWrite). No selection is left behind. C# 5.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // A mate entity already taken into the assembly, with what it is: Comp is the component's name ("" for the assembly's own datum),
    // Kind plane, axis, origin, face (a face named in the part) or shape (a face found by its shape, Y2), Datum the plane, axis or
    // face name (for a shape: how it was found, AsmMateRec.ShapeDatum).
    public class AsmRef
    {
        public readonly object Entity;
        public readonly string Comp, Kind, Datum;
        internal AsmRef(object entity, string comp, string kind, string datum) { Entity = entity; Comp = comp ?? ""; Kind = kind; Datum = datum ?? ""; }
        public override string ToString()
        {
            string who = Comp == "" ? "the assembly's" : Comp;
            if (Kind == "shape") return (Comp == "" ? "the assembly" : Comp) + " " + AsmMateRec.ShapeText(Datum);
            return Kind == "face" ? who + " face '" + Datum + "'" : who + " " + Datum;
        }
    }

    // A component of the active assembly by its instance name.
    public class AsmComp
    {
        public readonly string Name, Path;
        public readonly IComponent2 Component;
        internal AsmComp(IComponent2 c)
        {
            Component = c; string n = "?", p = "";
            try { n = c.Name2; } catch { }
            try { p = c.GetPathName() ?? ""; } catch { }
            Name = n; Path = p;
        }
        public AsmRef Plane(string name) { return Asm.CompDatum(this, name, "plane"); }
        public AsmRef Axis(string name) { return Asm.CompDatum(this, name, "axis"); }
        public AsmRef Origin { get { return Asm.CompOrigin(this); } }
        public AsmRef Face(string name) { return Asm.CompFace(this, name); }
        // Y2: a face of a part with no named faces (a vendor or imported part), found by its shape in the component's body as it sits
        // in the assembly. Cyl: the cylindrical face of that diameter (mm, within 0.05), the longest when several. FlatAt: the flat
        // face square to the component's own axis ("X", "Y", "Z": facing either way; "+Y", "-Y": facing that way only) at the end
        // "+" or "-" along it (default: the way it faces, "+" for a plain axis), the largest when several share the end.
        public AsmRef Cyl(double dia) { return Asm.CompCyl(this, dia); }
        public AsmRef FlatAt(string axis, string end = null) { return Asm.CompFlat(this, axis, end); }
        public override string ToString() { return Name; }
    }

    // A cylindrical face of a component as its shape reads, in the component's own coordinates (mm): O a point on the axis, A the
    // unit axis, R the radius, T0 to T1 its extent along A from O, Hole whether the material is outside it.
    internal class ShapeCyl
    {
        public IFace2 F; public double[] O, A; public double R, T0, T1, Area; public bool Hole;
        public double Len { get { return T1 - T0; } }
    }

    // Reading a component's faces by their shape (Y2 AsmComp.Cyl and FlatAt, Y4 Fast.Holes). The faces come from the component's
    // bodies in the assembly (IComponent2.GetBodies3), so they are mate entities as they are; their geometry reads in the component's
    // own coordinates, as its part document's does (AsmRead.Xf takes a direction into the assembly). UNCONFIRMED on this install:
    // both points are as the API help states them; tests/t30_making_lib.py places a pin by them and reads where it ends up.
    internal static class AsmShape
    {
        internal static List<IFace2> Faces(IComponent2 c)
        {
            List<IFace2> r = new List<IFace2>(); object[] bs = null;
            try { object info; bs = c.GetBodies3(0, out info) as object[]; } catch { }   // swBodyType_e swSolidBody 0
            if (bs != null) foreach (object b in bs)
            {
                object[] fs = null; try { fs = ((IBody2)b).GetFaces() as object[]; } catch { }
                if (fs != null) foreach (object f in fs) { IFace2 x = f as IFace2; if (x != null) r.Add(x); }
            }
            return r;
        }

        // IFace2.FaceInSurfaceSense says whether a face's outward normal is its surface's normal or the reverse of it, and which of
        // the two "true" means is read here from a flat face, whose outward normal IFace2.Normal gives: true when "true" is the reverse.
        internal static bool TrueIsOpposite(List<IFace2> faces)
        {
            foreach (IFace2 f in faces)
            {
                try
                {
                    ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) continue;
                    double[] n = f.Normal as double[], pp = su.PlaneParams as double[]; if (n == null || pp == null || pp.Length < 3) continue;
                    double d = n[0] * pp[0] + n[1] * pp[1] + n[2] * pp[2]; if (Math.Abs(d) < 0.5) continue;
                    return f.FaceInSurfaceSense() != (d > 0);
                }
                catch { }
            }
            return true;
        }

        // The start and end points of the face's edges (mm), which lie on it: IEdge.GetCurveParams2 gives both for every edge.
        internal static List<double[]> EdgePoints(IFace2 f)
        {
            List<double[]> r = new List<double[]>(); object[] es = null; try { es = f.GetEdges() as object[]; } catch { }
            if (es != null) foreach (object e in es)
            {
                double[] cp = null; try { cp = ((IEdge)e).GetCurveParams2() as double[]; } catch { }
                if (cp == null || cp.Length < 6) continue;
                r.Add(new double[] { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }); r.Add(new double[] { cp[3] * 1000, cp[4] * 1000, cp[5] * 1000 });
            }
            return r;
        }

        internal static double Along(double[] p, double[] o, double[] a) { return (p[0] - o[0]) * a[0] + (p[1] - o[1]) * a[1] + (p[2] - o[2]) * a[2]; }

        // Distance (mm) of a point from the line through o along the unit vector a.
        internal static double OffLine(double[] p, double[] o, double[] a)
        {
            double t = Along(p, o, a), dx = p[0] - o[0] - t * a[0], dy = p[1] - o[1] - t * a[1], dz = p[2] - o[2] - t * a[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // The face's extent along the line through o along a (mm), from its edges' end points; its box when it has no edge.
        internal static bool Extent(IFace2 f, double[] o, double[] a, out double t0, out double t1)
        {
            t0 = double.MaxValue; t1 = double.MinValue; List<double[]> pts = EdgePoints(f);
            if (pts.Count == 0)
            {
                double[] b = null; try { b = f.GetBox() as double[]; } catch { }
                if (b != null && b.Length >= 6)
                    for (int i = 0; i < 8; i++) pts.Add(new double[] { b[(i & 1) == 0 ? 0 : 3] * 1000, b[(i & 2) == 0 ? 1 : 4] * 1000, b[(i & 4) == 0 ? 2 : 5] * 1000 });
            }
            foreach (double[] p in pts) { double t = Along(p, o, a); if (t < t0) t0 = t; if (t > t1) t1 = t; }
            if (pts.Count == 0) { t0 = 0; t1 = 0; }
            return pts.Count > 0;
        }

        // The face as a cylinder, or null when it is not one. Hole: the face's outward normal points at the axis (the material is
        // outside it). A cylinder's surface normal points away from its axis; where SOLIDWORKS says otherwise at a point of the face
        // (ISurface.EvaluateAtPoint), that is taken.
        internal static ShapeCyl Cyl(IFace2 f, bool trueIsOpposite)
        {
            try
            {
                ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsCylinder()) return null;
                double[] p = su.CylinderParams as double[]; if (p == null || p.Length < 7) return null;
                ShapeCyl s = new ShapeCyl(); s.F = f; s.O = new double[] { p[0] * 1000, p[1] * 1000, p[2] * 1000 };
                s.A = AsmFree.Unit(new double[] { p[3], p[4], p[5] }); if (s.A == null) return null;
                s.R = p[6] * 1000; Extent(f, s.O, s.A, out s.T0, out s.T1);
                try { s.Area = f.GetArea() * 1e6; } catch { }
                bool away = true;
                try
                {
                    List<double[]> pts = EdgePoints(f);
                    if (pts.Count > 0)
                    {
                        double[] q = pts[0]; double t = Along(q, s.O, s.A);
                        double[] rad = new double[] { q[0] - s.O[0] - t * s.A[0], q[1] - s.O[1] - t * s.A[1], q[2] - s.O[2] - t * s.A[2] };
                        double[] ev = su.EvaluateAtPoint(q[0] / 1000, q[1] / 1000, q[2] / 1000) as double[];
                        if (ev != null && ev.Length >= 3) { double d = ev[0] * rad[0] + ev[1] * rad[1] + ev[2] * rad[2]; if (Math.Abs(d) > 1e-9) away = d > 0; }
                    }
                }
                catch { }
                bool opposite = f.FaceInSurfaceSense() == trueIsOpposite;
                s.Hole = opposite ? away : !away;
                return s;
            }
            catch { return null; }
        }

        // The outward unit normal of a flat face, or null when the face is not flat.
        internal static double[] FlatNormal(IFace2 f)
        {
            try
            {
                ISurface su = f.GetSurface() as ISurface; if (su == null || !su.IsPlane()) return null;
                return AsmFree.Unit(f.Normal as double[]);
            }
            catch { return null; }
        }

        // A point of a flat face (mm): the root point of its plane.
        internal static double[] FlatPoint(IFace2 f)
        {
            try { double[] pp = ((ISurface)f.GetSurface()).PlaneParams as double[]; if (pp != null && pp.Length >= 6) return new double[] { pp[3] * 1000, pp[4] * 1000, pp[5] * 1000 }; } catch { }
            return null;
        }

        // A point (mm) of the component's own coordinates in the assembly's (the transform's rows are the part's axes, AsmRead.Rot).
        internal static double[] ToAsm(double[] p, double[] xf)
        {
            if (p == null) return null; if (xf == null) return new double[] { p[0], p[1], p[2] };
            double[] r = new double[3];
            for (int j = 0; j < 3; j++) r[j] = p[0] * xf[j] + p[1] * xf[3 + j] + p[2] * xf[6 + j] + xf[9 + j] * 1000;
            return r;
        }
    }

    // One end of a mate as Asm resolved it.
    internal class AsmEnd { public object Entity; public string Comp = "", End = "entity", Datum = "", Shape = "an entity"; }

    public static class Asm
    {
        // SOLIDWORKS' own mate names (Coincident1, Distance3): refused like Sketch1 (R14).
        static readonly Regex DefaultMate = new Regex(@"^(Coincident|Concentric|Distance|Angle|Parallel|Perpendicular|Tangent|Lock|Width|Symmetric|LimitDistance|LimitAngle|Gear|Screw|Hinge|Slot|Path|CamFollower|RackPinion|LinearCoupler|UniversalJoint|ProfileCenter)\d+$", RegexOptions.CultureInvariant);

        // ------------------------------------------------------------------ the document and names

        internal static IModelDoc2 AsmDoc(string call)
        {
            IModelDoc2 d = Ctx.Model(); int t = d.GetType();
            if (t != 2) Ctx.Fail(call + " works in an assembly, and the active document " + d.GetTitle() + " is " + (t == 1 ? "a part" : t == 3 ? "a drawing" : "not an assembly") +
                ": make one with sw_session new kind assembly (then save_as into the work or project folder), or activate it with sw_session activate");
            return d;
        }

        // The assembly a call that changes it may work on (Insert, the mates, DeleteMate, Close with allowFree, Shared, LinkAll): the
        // document the script started on, which sw_exec checked (one this server made, or user_file_ok), or another this server made.
        // Ctx.Model() follows the active document, so a script that activated the user's assembly would otherwise change it unchecked
        // (review 2026-12-12). The check is Ctx.MayWrite, which Ctx.WriteModel applies to the calls that change a part.
        internal static IModelDoc2 AsmWrite(string call)
        {
            IModelDoc2 d = AsmDoc(call);
            if (Ctx.MayWrite(d)) return d;
            string start = "none"; try { if (Ctx.Doc != null) start = AsmRead.DocName(Ctx.Doc); } catch { start = "a document no longer open"; }
            Ctx.Fail(call + " would change " + AsmRead.DocName(d) + ", the active document, which is not the one this script started on (" + start + ") and which this server did not make, so it counts as the user's. Nothing was changed. " +
                "Activate the script's own document again before calling Asm, or change " + AsmRead.DocName(d) + " in an sw_exec call of its own (a user's document needs user_file_ok, given only when the user asked for it to be changed)");
            return d;
        }

        static string Plural(int n, string what) { return n + " " + what + (n == 1 ? "" : "s"); }
        static string JoinQ(IEnumerable<string> xs) { return string.Join(", ", xs.Select(x => "'" + x + "'").ToArray()); }

        // A purpose name no component, mate or other feature of the assembly has yet.
        internal static void CheckName(IModelDoc2 doc, string name, string what)
        {
            string eg = what == "mate" ? "'Pin lift'" : "'Base plate'";
            if (string.IsNullOrEmpty(name) || name.Trim() != name) Ctx.Fail("the " + what + " needs a purpose name (for example " + eg + ")");
            foreach (char ch in "@\"/\\<>|:*?")
                if (name.IndexOf(ch) >= 0) Ctx.Fail(what + " name '" + name + "' may not contain " + ch + " (SOLIDWORKS uses @ / < > in its own names, and the others are kept out of the mate record and file names)");
            if (DefaultMate.IsMatch(name) || Sk.DefaultFeatureName.IsMatch(name)) Ctx.Fail("'" + name + "' is a SOLIDWORKS default name; give the " + what + " a purpose name such as " + eg + " (R14)");
            IComponent2 c = AsmRead.FindComp(doc, name);
            if (c != null) { string f = ""; try { f = System.IO.Path.GetFileName(c.GetPathName()); } catch { } Ctx.Fail("the name '" + name + "' is taken: the component '" + c.Name2 + "' (" + f + ") already has it, and every component and mate needs its own name. Give the " + what + " another purpose name"); }
            IFeature held = AsmRead.OwnFeature(doc, name);
            if (held != null) Ctx.Fail("the name '" + name + "' is taken: " + Sk.Holder(held) + " already has it, and every component and mate needs its own name. Give the " + what + " another purpose name");
        }

        // ------------------------------------------------------------------ components

        // Adds a part (or a sub-assembly) with its origin at (x, y, z) mm, no rotation (AddComponents3 with a transform: PROBES P70; it
        // works with the part closed). The first component of an empty assembly must go at the origin and is fixed there (M25).
        public static AsmComp Insert(string path, string name, double x = 0, double y = 0, double z = 0)
        {
            IModelDoc2 doc = AsmWrite("Asm.Insert"); IAssemblyDoc asm = (IAssemblyDoc)doc;
            CheckName(doc, name, "component");
            string p = (path ?? "").Trim();
            if (p == "" || !System.IO.Path.IsPathRooted(p)) Ctx.Fail("Asm.Insert needs the full path of a part or assembly file, not '" + path + "'");
            try { p = System.IO.Path.GetFullPath(p); } catch (Exception e) { Ctx.Fail("Asm.Insert: '" + path + "' is not a usable path (" + e.Message + ")"); }
            string ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
            if (ext != ".sldprt" && ext != ".sldasm") Ctx.Fail("Asm.Insert takes a .SLDPRT or .SLDASM file, not " + System.IO.Path.GetFileName(p) + " (open a STEP file with sw_session open and save_as a part first)");
            if (!File.Exists(p)) Ctx.Fail("there is no file " + p + ": save the part first (sw_session save_as), then insert it by that path");
            string own = ""; try { own = doc.GetPathName() ?? ""; } catch { }
            if (own != "" && string.Equals(own, p, StringComparison.OrdinalIgnoreCase)) Ctx.Fail("Asm.Insert: an assembly cannot contain itself");
            string stem = System.IO.Path.GetFileNameWithoutExtension(p);
            if (Regex.IsMatch(name, "^" + Regex.Escape(stem) + @"-\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                Ctx.Fail("'" + name + "' is the name SOLIDWORKS gives the instance itself; give it a purpose name ('Base plate', 'Left pin')");
            int before = 0; try { before = asm.GetComponentCount(false); } catch { }
            bool first = before == 0;
            if (first && (x != 0 || y != 0 || z != 0))
                Ctx.Fail("the first component of an assembly goes at the origin, fixed, with its planes on the assembly's, so it takes no (x, y, z): Asm.Insert(path, \"" + name + "\") places it, and mates place the others");
            double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[9] = x / 1000.0; xf[10] = y / 1000.0; xf[11] = z / 1000.0; xf[12] = 1;
            // AddComponents3 gives every renamed component back its file-based name, with new instance numbers ('Alpha' -> 'p78_plate-2',
            // PROBES P79); AddComponent5 and DeleteSelection2 leave names alone, but AddComponent5 places the bounding-box centre, not the
            // origin. So the names are read before the insert and put back after it, each on its own component object.
            RestoreNames(doc);   // a document made and closed earlier in the script resets them (see RestoreNames)
            List<KeyValuePair<IComponent2, string>> names = TopNames(asm);
            object[] got = null; string err = null;
            try { got = asm.AddComponents3(new string[] { p }, xf, new string[] { "" }) as object[]; } catch (Exception e) { err = e.Message; }
            string lost = PutNamesBack(doc, names);
            IComponent2 c = got != null && got.Length > 0 ? got[0] as IComponent2 : null;
            if (lost != null && c != null) { bool gone = Remove(doc, c); lost += gone ? "; the new component was taken out again" : "; the new component is still in the assembly as '" + Safe(c) + "'"; }
            if (lost != null)
                Ctx.Fail("inserting " + System.IO.Path.GetFileName(p) + " reset the other components' names (SOLIDWORKS does this on every insert, PROBES P79) and " + lost +
                    ". Rename them in SOLIDWORKS (or undo) before going on");
            if (c == null) Ctx.Fail("SOLIDWORKS did not insert " + p + " (AddComponents3 " + (err != null ? "failed: " + err : "returned nothing") +
                "). The file may be from a newer SOLIDWORKS, or open as a document with unsaved changes (sw_status lists the open documents)");
            doc.ClearSelection2(true);
            if (first)
            {
                bool held = false;
                try { c.Select4(false, null, false); asm.FixComponent(); held = c.IsFixed(); } catch { } finally { doc.ClearSelection2(true); }
                if (!held)
                    Ctx.Fail("the first component '" + name + "' could not be fixed (FixComponent left IsFixed false), " + (Remove(doc, c) ? "so it was taken out again" : "and SOLIDWORKS did not take it out again (DeleteSelection2 returned false): it is still in the assembly, floating") +
                        ": nothing else in the assembly would hold still");
            }
            string moved;
            if (!Rename(doc, c, name, out moved))
            {
                string kept = "?"; try { kept = c.Name2; } catch { }
                string tail = Remove(doc, c) ? ", so it was taken out again" : ", and SOLIDWORKS did not take it out again (DeleteSelection2 returned false): it is still in the assembly as '" + kept + "'";
                if (moved != null)
                    Ctx.Fail("naming the component '" + name + "' changed the file it refers to (" + moved + "), although SOLIDWORKS' option to rename component files from the FeatureManager tree was held off; its old name was put back" + tail +
                        ". Nothing was saved; check that file in SOLIDWORKS before going on (PROBES P78)");
                Ctx.Fail("could not name the component '" + name + "': SOLIDWORKS kept '" + kept + "' (the name is set on its FeatureManager node, PROBES P70)" + tail + ". Give it another purpose name");
            }
            // A waiver left under this name (a component deleted since, or an earlier script rolled back) is not this one's. Dropped as
            // soon as the component carries the name, so it is gone even if the checks below fail and the component cannot be taken out.
            DropRecord(doc, AsmRead.WaiverKey(name));
            doc.EditRebuild3(); doc.ClearSelection2(true);
            // The name must survive the rebuild (a guard; P79 lost names only on an insert).
            string named = null; try { named = c.Name2; } catch { }
            if (!string.Equals(named, name, StringComparison.Ordinal))
            {
                bool gone = Remove(doc, c);
                Ctx.Fail("the component '" + name + "' lost its name in the rebuild after it was named (SOLIDWORKS reads '" + (named ?? "?") + "'), " +
                    (gone ? "so it was taken out again" : "and SOLIDWORKS did not take it out again (DeleteSelection2 returned false): it is still in the assembly as '" + (named ?? "?") + "'") +
                    ". Report this: Asm names a component on its FeatureManager node (PROBES P70, P78)");
            }
            string file = System.IO.Path.GetFileName(p);
            if (first) Ctx.Print("Component '" + name + "': " + file + ", the first in the assembly, so it is fixed at the origin with its planes on the assembly's.");
            else Ctx.Print("Component '" + name + "': " + file + " at (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ") mm, floating: mate it until it is fully placed (Asm.Close checks).");
            return new AsmComp(c);
        }

        // Y1: a purchased part by its part number, from the vendor library folder (vendor_root; lib/Vendor.cs): <PN>_*.SLDPRT, then
        // <PN>.SLDPRT, then a part converted earlier from <PN>*.step (<work>\vendor). The vendor's file is read and inserted, never
        // written. A file that is not there is not fetched: the call fails saying where it looked.
        public static AsmComp InsertVendor(string pn, string name, double x = 0, double y = 0, double z = 0)
        {
            AsmWrite("Asm.InsertVendor");
            string searched; string path = Vendor.Find(pn, out searched);
            if (path == null) Ctx.Fail("Asm.InsertVendor: " + Vendor.Missing(pn, searched));
            path = Vendor.PartFor(path, "Asm.InsertVendor");
            AsmComp c = Insert(path, name, x, y, z);
            VendorInfo v = new VendorInfo();
            try { v = Vendor.Read(c.Component.GetModelDoc2() as IModelDoc2); } catch { }
            Ctx.Print("Vendor part '" + name + "': " + (v.IsVendor ? v.ToString() : "its file names no vendor and part number (PartNo, Vendor)") + "; " + path +
                " (read and inserted; never saved, never delivered). Its faces carry no names: mate it with Asm.Comp(\"" + name + "\").Cyl(dia) and .FlatAt(axis).");
            return c;
        }

        // Renames the component through its FeatureManager node (type "Reference"): IComponent2.Name2 = x changes nothing, the node's
        // IFeature.Name does, and Name2 then reads it (PROBES P70, p70d). The node is the one named as the component; failing that, the
        // one whose specific feature is the component (GetSpecificFeature2 on a Reference node: UNCONFIRMED, probe P78).
        // With 'Allow component files to be renamed from FeatureManager tree' (swFeatureManagerEnableRenamingComponent, 633) on, a node
        // rename may rename the component's file too, which on a user's part renames the user's file (review 2026-12-12; P70d renamed
        // with it on but read Name2 only, P78 reads GetPathName). So the option is held off around the rename and put back in finally,
        // noted in pref-restore.txt meanwhile as the server notes its own (src/Sw.cs Prefs); a rename that still changes the component's
        // path is undone and fails, with moved "before -> after".
        // Puts each top-level component's purpose name (kept in its ComponentReference by Rename) back on its tree node where SOLIDWORKS
        // gave it the file-based name again. That happens when the assembly is opened (PROBES P94) and when it becomes the active
        // document again after another document was made and closed in the same script (t30 2026-12-14: Fast.MakeScrew left 'Plate'
        // as 't30_plate-2'). Returns how many were put back; never fails.
        public static int RestoreNames(IModelDoc2 doc = null)
        {
            if (doc == null) doc = Ctx.Doc;
            IAssemblyDoc asm = doc as IAssemblyDoc; if (asm == null) return 0;
            int n = 0; object[] cs = null; try { cs = asm.GetComponents(true) as object[]; } catch { }
            if (cs == null) return 0;
            foreach (object o in cs)
            {
                IComponent2 c = o as IComponent2; if (c == null) continue;
                string nm = Safe(c), cr = null, cp = null; try { cr = c.ComponentReference; cp = c.GetPathName(); } catch { }
                if (string.IsNullOrEmpty(cr) || nm == null || nm == cr || !FileBased(nm, cp)) continue;
                string moved; bool ok = false; try { ok = Rename(doc, c, cr, out moved); } catch { }
                if (ok) n++;
            }
            return n;
        }
        // True when name is SOLIDWORKS' own component name for the file: its name without extension, a dash and an instance number.
        static bool FileBased(string name, string path)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(path ?? ""); if (stem == "" || name == null) return false;
            if (!name.StartsWith(stem + "-", StringComparison.OrdinalIgnoreCase)) return false;
            int k; return int.TryParse(name.Substring(stem.Length + 1), out k);
        }

        // The top-level components with their names, to put back after AddComponents3 (PROBES P79).
        static List<KeyValuePair<IComponent2, string>> TopNames(IAssemblyDoc asm)
        {
            List<KeyValuePair<IComponent2, string>> r = new List<KeyValuePair<IComponent2, string>>();
            object[] cs = null; try { cs = asm.GetComponents(true) as object[]; } catch { }
            if (cs != null) foreach (object o in cs) { IComponent2 c = o as IComponent2; string n = Safe(c); if (c != null && n != null) r.Add(new KeyValuePair<IComponent2, string>(c, n)); }
            return r;
        }
        static string Safe(IComponent2 c) { try { return c == null ? null : c.Name2; } catch { return null; } }
        // Renames back each component whose name changed; null when every name reads as before, else which could not be put back.
        static string PutNamesBack(IModelDoc2 doc, List<KeyValuePair<IComponent2, string>> before)
        {
            List<string> failed = new List<string>();
            foreach (KeyValuePair<IComponent2, string> kv in before)
            {
                string now = Safe(kv.Key);
                if (now == null || now == kv.Value) continue;
                string moved; bool ok = false;
                try { ok = Rename(doc, kv.Key, kv.Value, out moved); } catch { moved = null; }
                if (!ok) failed.Add("'" + kv.Value + "' (now '" + (Safe(kv.Key) ?? "?") + "'" + (moved != null ? ", its file changed: " + moved : "") + ")");
            }
            return failed.Count == 0 ? null : "could not put back " + string.Join(", ", failed.ToArray());
        }

        static bool Rename(IModelDoc2 doc, IComponent2 c, string name, out string moved)
        {
            moved = null;
            string was = null; try { was = c.Name2; } catch { }
            IFeature node = null; int guard = 0;
            IFeature f = doc.FirstFeature() as IFeature;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2() ?? ""; } catch { }
                if (t == "Reference")
                {
                    string n = ""; try { n = f.Name ?? ""; } catch { }
                    if (was != null && string.Equals(n, was, StringComparison.OrdinalIgnoreCase)) { node = f; break; }
                    if (node == null) { object sp = null; try { sp = f.GetSpecificFeature2(); } catch { } if (sp != null && Pick.Same(sp, c)) node = f; }
                }
                f = f.GetNextFeature() as IFeature;
            }
            if (node == null) return false;
            string before = ""; try { before = c.GetPathName() ?? ""; } catch { }
            ISldWorks app = Ctx.App; int opt = Ft.FtEnum("swUserPreferenceToggle_e", "swFeatureManagerEnableRenamingComponent", 633); bool held = false;
            try
            {
                try { if (app != null && app.GetUserPreferenceToggle(opt)) { PrefHeld(opt, true); app.SetUserPreferenceToggle(opt, false); held = true; } } catch { }
                try { node.Name = name; } catch { }
                string after = ""; try { after = c.GetPathName() ?? ""; } catch { }
                if (before != "" && !string.Equals(before, after, StringComparison.OrdinalIgnoreCase))
                {
                    moved = before + " -> " + after;
                    if (was != null) { try { node.Name = was; } catch { } }
                    return false;
                }
            }
            finally { if (held) PrefBack(app, opt, true); }
            string now = null; try { now = c.Name2; } catch { }
            bool ok = string.Equals(now, name, StringComparison.Ordinal);
            // The node's name does not survive closing the assembly; ComponentReference does (PROBES P94). sw_session open puts the
            // name back on the node from it, and Asm.Comp finds a component by it.
            if (ok) { try { c.ComponentReference = name; } catch { } }
            return ok;
        }

        // pref-restore.txt (src/Sw.cs Prefs): "t <id> <1|0>" for an option a call holds changed, so that the server's next call puts it
        // back if SOLIDWORKS or the script dies first. The first value noted is the original and is kept.
        static string PrefFile() { return System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "pref-restore.txt"); }
        static void PrefHeld(int id, bool was)
        {
            try
            {
                string f = PrefFile(), key = "t " + id + " ";
                List<string> l = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
                if (l.Any(s => s.StartsWith(key, StringComparison.Ordinal))) return;
                l.Add(key + (was ? "1" : "0")); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f)); File.WriteAllLines(f, l.ToArray());
            }
            catch { }
        }
        // Puts the option back; its line goes only once it reads back as it was (else the server retries it, as Prefs.PutBack).
        static void PrefBack(ISldWorks app, int id, bool was)
        {
            try
            {
                app.SetUserPreferenceToggle(id, was); if (app.GetUserPreferenceToggle(id) != was) return;
                string f = PrefFile(), key = "t " + id + " "; if (!File.Exists(f)) return;
                List<string> l = File.ReadAllLines(f).Where(s => !s.StartsWith(key, StringComparison.Ordinal)).ToList();
                if (l.Count == 0) File.Delete(f); else File.WriteAllLines(f, l.ToArray());
            }
            catch { }
        }

        // Takes a component out again (an insert that could not be named or fixed); true when it is gone.
        internal static bool Remove(IModelDoc2 doc, IComponent2 c)
        {
            string n = null; try { n = c.Name2; } catch { }
            bool ok = false;
            try { doc.ClearSelection2(true); c.Select4(false, null, false); ok = doc.Extension.DeleteSelection2((int)SolidWorks.Interop.swconst.swDeleteSelectionOptions_e.swDelete_Absorbed); } catch { }
            try { doc.ClearSelection2(true); doc.EditRebuild3(); } catch { }
            if (n == null) return ok;
            try { return AsmRead.FindComp(doc, n) == null; } catch { return ok; }
        }

        // An instance already in the assembly, by its name or by the purpose name kept in its ComponentReference (P94).
        public static AsmComp Comp(string name)
        {
            IModelDoc2 doc = AsmDoc("Asm.Comp");
            IComponent2 c = AsmRead.FindComp(doc, name);
            if (c == null)
            {
                List<string> all = new List<string>(); foreach (IComponent2 x in AsmRead.Comps(doc)) { try { all.Add(x.Name2); } catch { } }
                Ctx.Fail("the assembly has no component '" + name + "'" + (all.Count > 0 ? " (it has " + JoinQ(all) + ")" : " (it has none)") + "; Asm.Insert(path, name) adds one");
            }
            return new AsmComp(c);
        }

        // The component as it is now (found again by name), and its loaded document.
        static IComponent2 Live(IModelDoc2 doc, AsmComp ac)
        {
            IComponent2 c = AsmRead.FindComp(doc, ac.Name); if (c != null) return c;
            if (ac.Component != null) return ac.Component;
            Ctx.Fail("the assembly has no component '" + ac.Name + "' any more"); return null;
        }
        static IModelDoc2 ModelOf(IComponent2 c, string name)
        {
            bool sup = false; try { sup = c.IsSuppressed(); } catch { }
            if (sup) Ctx.Fail("the component '" + name + "' is suppressed, so its datums are not in the assembly: unsuppress it first");
            IModelDoc2 md = null; try { md = c.GetModelDoc2() as IModelDoc2; } catch { }
            if (md == null) Ctx.Fail("the component '" + name + "' has no document loaded (it is lightweight or its file is missing): resolve it in SOLIDWORKS, then call again");
            return md;
        }
        static IFeature FeatureIn(IModelDoc2 md, string name)
        {
            IFeature f = null;
            try { int t = md.GetType(); if (t == 1) f = ((IPartDoc)md).FeatureByName(name) as IFeature; else if (t == 2) f = ((IAssemblyDoc)md).FeatureByName(name) as IFeature; } catch { }
            return f ?? AsmRead.OwnFeature(md, name);
        }
        static List<string> NamesOfType(IModelDoc2 d, string type)
        {
            List<string> r = new List<string>(); int guard = 0;
            try { IFeature f = d.FirstFeature() as IFeature; while (f != null && guard++ < 20000) { if (f.GetTypeName2() == type) r.Add(f.Name); f = f.GetNextFeature() as IFeature; } } catch { }
            return r;
        }

        // A plane or axis of the component, taken into the assembly: IComponent2.GetCorresponding of the part's own feature (PROBES P71).
        internal static AsmRef CompDatum(AsmComp ac, string name, string kind)
        {
            string call = ac.Name + "." + (kind == "plane" ? "Plane" : "Axis") + "(\"" + name + "\")";
            IModelDoc2 doc = AsmDoc(call); IComponent2 c = Live(doc, ac); IModelDoc2 md = ModelOf(c, ac.Name);
            string want = kind == "plane" ? "RefPlane" : "RefAxis";
            IFeature f = string.IsNullOrEmpty(name) ? null : FeatureIn(md, name);
            string t = ""; try { if (f != null) t = f.GetTypeName2(); } catch { }
            if (f == null || t != want)
            {
                List<string> have = NamesOfType(md, want);
                Ctx.Fail(call + ": " + AsmRead.DocName(md) + " has no " + kind + " '" + name + "'" + (f != null ? " ('" + f.Name + "' is " + Sk.Holder(f) + ")" : "") +
                    "; its " + kind + "s: " + (have.Count > 0 ? JoinQ(have) : "none") + (kind == "axis" ? " (an axis is made in the part with Ft.Axis)" : ""));
            }
            object e = null; string err = null;
            try { e = c.GetCorresponding(f); } catch (Exception x) { err = x.Message; }
            if (e == null) Ctx.Fail(call + ": SOLIDWORKS gave no assembly entity for it (IComponent2.GetCorresponding " + (err != null ? "failed: " + err : "returned null") + "); the component may be lightweight: resolve it in SOLIDWORKS");
            return new AsmRef(e, ac.Name, kind, f.Name);
        }

        // The component's origin point (UNCONFIRMED, probe P78): the sketch point of its Origin feature taken into the assembly. Only a
        // sketch point is taken: the Origin feature itself is not a point a mate can use (review 2026-12-12), so anything else fails with
        // the planes advice.
        internal static AsmRef CompOrigin(AsmComp ac)
        {
            string call = ac.Name + ".Origin";
            IModelDoc2 doc = AsmDoc(call); IComponent2 c = Live(doc, ac); IModelDoc2 md = ModelOf(c, ac.Name);
            IFeature of = null; int guard = 0;
            try { IFeature f = md.FirstFeature() as IFeature; while (f != null && guard++ < 2000) { if (f.GetTypeName2() == "OriginProfileFeature") { of = f; break; } f = f.GetNextFeature() as IFeature; } } catch { }
            if (of == null) Ctx.Fail(call + ": " + AsmRead.DocName(md) + " shows no Origin feature");
            object pt = null, e = null;
            try { ISketch sk = of.GetSpecificFeature2() as ISketch; object[] ps = sk == null ? null : sk.GetSketchPoints2() as object[]; if (ps != null && ps.Length > 0) pt = ps[0]; } catch { }
            try { if (pt != null) e = c.GetCorresponding(pt); } catch { }
            if (!(e is ISketchPoint))
                Ctx.Fail(call + ": SOLIDWORKS gave no assembly point for the origin of " + ac.Name + " (" + (pt == null ? "its Origin feature showed no sketch point" : e == null ? "IComponent2.GetCorresponding returned nothing" : "IComponent2.GetCorresponding returned something other than a sketch point") +
                    "). Mate its planes instead: Coincident mates of its Right, Top and Front planes place its origin");
            return new AsmRef(e, ac.Name, "origin", "Origin");
        }

        // A face named in the part with Pick.Name (R28: a named face survives rebuilds, a face found by position may not), taken into the
        // assembly (GetEntityByName as Pick.Named; GetCorresponding on a named face: PROBES P78).
        internal static AsmRef CompFace(AsmComp ac, string name)
        {
            string call = ac.Name + ".Face(\"" + name + "\")";
            IModelDoc2 doc = AsmDoc(call); IComponent2 c = Live(doc, ac); IModelDoc2 md = ModelOf(c, ac.Name);
            IPartDoc pd = md.GetType() == 1 ? md as IPartDoc : null;
            if (pd == null) Ctx.Fail(call + ": faces are named in parts, and " + ac.Name + " is " + AsmRead.DocName(md) + "; mate its datums (Plane, Axis)");
            IFace2 f = null; try { f = pd.GetEntityByName(name, 2) as IFace2; } catch { }   // swSelectType_e faces 2 (Pick.Named)
            if (f == null) Ctx.Fail(call + ": " + AsmRead.DocName(md) + " has no face named '" + name + "'. Name it in the part: Pick.Name(face, \"" + name + "\") in a script on the part (sw_guide pick), save the part, then call " + call + " again");
            object e = null; string err = null;
            try { e = c.GetCorresponding(f); } catch (Exception x) { err = x.Message; }
            if (e == null) Ctx.Fail(call + ": SOLIDWORKS gave no assembly face for it (IComponent2.GetCorresponding on a face " + (err != null ? "failed: " + err : "returned null") + "). Mate the part's planes or axes instead");
            return new AsmRef(e, ac.Name, "face", name);
        }

        // A face found by its shape as a mate entity (Y2): type "cyl", "flat" or "cone", how it was found, and its axis or outward
        // normal in the component's own coordinates (the record keeps it, so the placement read needs no face).
        internal static AsmRef ShapeRef(object face, string comp, string type, string how, double[] dir)
        {
            return new AsmRef(face, comp, "shape", AsmMateRec.ShapeDatum(type, how, dir));
        }

        static List<IFace2> ShapeFaces(IModelDoc2 doc, AsmComp ac, string call, out IComponent2 c)
        {
            c = Live(doc, ac); ModelOf(c, ac.Name);
            List<IFace2> faces = AsmShape.Faces(c);
            if (faces.Count == 0) Ctx.Fail(call + ": SOLIDWORKS gave no solid body for " + ac.Name + " (IComponent2.GetBodies3 returned none); the component may be hidden or lightweight, or hold surfaces only");
            return faces;
        }

        // The cylindrical face of that diameter (mm, within 0.05), the longest when several.
        internal static AsmRef CompCyl(AsmComp ac, double dia)
        {
            string how = "Cyl(" + Ctx.N(dia) + ")", call = ac.Name + "." + how;
            IModelDoc2 doc = AsmDoc(call); IComponent2 c;
            if (!(dia > 0)) Ctx.Fail(call + ": the diameter is in mm and must be positive");
            List<IFace2> faces = ShapeFaces(doc, ac, call, out c); bool opp = AsmShape.TrueIsOpposite(faces);
            List<ShapeCyl> all = new List<ShapeCyl>();
            foreach (IFace2 f in faces) { ShapeCyl s = AsmShape.Cyl(f, opp); if (s != null) all.Add(s); }
            List<ShapeCyl> hit = all.Where(s => Math.Abs(2 * s.R - dia) <= 0.05).OrderByDescending(s => Math.Round(s.Len, 3)).ThenByDescending(s => s.Area).ToList();
            if (hit.Count == 0)
            {
                List<string> have = all.GroupBy(s => Math.Round(2 * s.R, 2)).OrderBy(g => g.Key)
                    .Select(g => "dia " + Ctx.N(g.Key) + " (" + Ctx.N(Math.Round(g.Max(s => s.Len), 2)) + " long" + (g.All(s => s.Hole) ? ", a hole" : "") + ")").ToList();
                Ctx.Fail(call + ": " + ac.Name + " has no cylindrical face of diameter " + Ctx.N(dia) + " mm (within 0.05). " +
                    (have.Count > 0 ? "Its cylindrical faces: " + string.Join(", ", have.Take(12).ToArray()) + (have.Count > 12 ? " and " + (have.Count - 12) + " more" : "") : "It has no cylindrical face at all") +
                    ". A thread modelled as a helix leaves no cylinder at the nominal diameter: take the head or another plain diameter");
            }
            return ShapeRef(hit[0].F, ac.Name, "cyl", how, hit[0].A);
        }

        // The flat face square to one of the component's own axes, at one end along it.
        internal static AsmRef CompFlat(AsmComp ac, string axis, string end)
        {
            string ax = (axis ?? "").Trim().ToUpperInvariant().Replace(" ", ""), en = (end ?? "").Trim();
            int sign = 0; if (ax.StartsWith("+", StringComparison.Ordinal)) { sign = 1; ax = ax.Substring(1); } else if (ax.StartsWith("-", StringComparison.Ordinal)) { sign = -1; ax = ax.Substring(1); }
            string how = "FlatAt(\"" + (sign > 0 ? "+" : sign < 0 ? "-" : "") + ax + "\"" + (en != "" ? ", \"" + en + "\"" : "") + ")", call = ac.Name + "." + how;
            IModelDoc2 doc = AsmDoc(call); IComponent2 c;
            int k = ax == "X" ? 0 : ax == "Y" ? 1 : ax == "Z" ? 2 : -1;
            if (k < 0) Ctx.Fail(call + ": the axis is \"X\", \"Y\" or \"Z\" of the component's own coordinates (a face facing either way), or signed, \"+Y\" or \"-Y\" (a face facing that way only)");
            int top = en == "" ? (sign < 0 ? -1 : 1) : en == "+" || en.ToLowerInvariant() == "max" ? 1 : en == "-" || en.ToLowerInvariant() == "min" ? -1 : 0;
            if (top == 0) Ctx.Fail(call + ": the end is \"+\" (the face farthest along the axis) or \"-\" (the nearest), not '" + end + "'");
            List<IFace2> faces = ShapeFaces(doc, ac, call, out c);
            double[] e = new double[3]; e[k] = 1;
            List<KeyValuePair<IFace2, double[]>> flat = new List<KeyValuePair<IFace2, double[]>>();   // face; { position along the axis, n . axis, area }
            int[] facing = new int[6]; int other = 0;
            foreach (IFace2 f in faces)
            {
                double[] n = AsmShape.FlatNormal(f); if (n == null) continue;
                bool square = false;
                for (int j = 0; j < 3; j++) if (Math.Abs(Math.Abs(n[j]) - 1) < 1e-6) { facing[2 * j + (n[j] > 0 ? 0 : 1)]++; square = true; }
                if (!square) other++;
                double d = n[k]; if (Math.Abs(Math.Abs(d) - 1) > 1e-6) continue;
                if (sign != 0 && (d > 0) != (sign > 0)) continue;
                double[] p = AsmShape.FlatPoint(f); if (p == null) continue;
                double area = 0; try { area = f.GetArea() * 1e6; } catch { }
                flat.Add(new KeyValuePair<IFace2, double[]>(f, new double[] { p[k], d, area }));
            }
            if (flat.Count == 0)
            {
                string[] nm = { "+X", "-X", "+Y", "-Y", "+Z", "-Z" }; List<string> have = new List<string>();
                for (int j = 0; j < 6; j++) if (facing[j] > 0) have.Add(facing[j] + " facing " + nm[j]);
                Ctx.Fail(call + ": " + ac.Name + " has no flat face " + (sign == 0 ? "square to its " + ax + " axis" : "facing " + (sign > 0 ? "+" : "-") + ax) + ". Its flat faces: " +
                    (have.Count > 0 ? string.Join(", ", have.ToArray()) : "none square to an axis") + (other > 0 ? ", " + other + " at an angle" : "") + " (the component's own axes, not the assembly's)");
            }
            double edge = top > 0 ? flat.Max(x => x.Value[0]) : flat.Min(x => x.Value[0]);
            KeyValuePair<IFace2, double[]> best = flat.Where(x => Math.Abs(x.Value[0] - edge) < 0.01).OrderByDescending(x => x.Value[2]).First();
            double[] nrm = new double[3]; nrm[k] = best.Value[1] > 0 ? 1 : -1;
            return ShapeRef(best.Key, ac.Name, "flat", how, nrm);
        }

        // The assembly's own plane or axis ("Front Plane").
        public static AsmRef Plane(string name) { return OwnDatum(AsmDoc("Asm.Plane"), name, "plane", "Asm.Plane(\"" + name + "\")"); }
        public static AsmRef Axis(string name) { return OwnDatum(AsmDoc("Asm.Axis"), name, "axis", "Asm.Axis(\"" + name + "\")"); }
        static AsmRef OwnDatum(IModelDoc2 doc, string name, string kind, string call)
        {
            string want = kind == "plane" ? "RefPlane" : "RefAxis";
            IFeature f = null; try { if (!string.IsNullOrEmpty(name)) f = ((IAssemblyDoc)doc).FeatureByName(name) as IFeature; } catch { }
            if (f == null && !string.IsNullOrEmpty(name)) f = AsmRead.OwnFeature(doc, name);
            string t = ""; try { if (f != null) t = f.GetTypeName2(); } catch { }
            if (f == null || t != want)
            {
                List<string> have = NamesOfType(doc, want);
                Ctx.Fail(call + ": the assembly has no " + kind + " '" + name + "'" + (f != null ? " ('" + f.Name + "' is " + Sk.Holder(f) + ")" : "") + "; its " + kind + "s: " + (have.Count > 0 ? JoinQ(have) : "none") +
                    ". A component's own " + kind + " is Asm.Comp(\"name\")." + (kind == "plane" ? "Plane" : "Axis") + "(\"" + name + "\")");
            }
            return new AsmRef(f, "", kind, f.Name);
        }

        // ------------------------------------------------------------------ mate ends

        static string Describe(object o)
        {
            IFeature f = o as IFeature; if (f != null) { try { return "the feature '" + f.Name + "'"; } catch { return "a feature"; } }
            try { return Pick.Describe(o); } catch { return o == null ? "nothing" : o.GetType().Name; }
        }

        static AsmEnd End(IModelDoc2 doc, object o, string which, string call)
        {
            if (o == null) Ctx.Fail(call + ": the " + which + " entity is null; pass a datum such as Asm.Comp(\"Pin\").Plane(\"Top Plane\") or Asm.Plane(\"Top Plane\")");
            AsmComp ac = o as AsmComp;
            if (ac != null) Ctx.Fail(call + ": the " + which + " entity is the component '" + ac.Name + "', and a mate takes one of its datums: " + ac.Name + ".Plane(\"Top Plane\"), .Axis(\"Axis1\"), .Origin or .Face(\"named face\"); on a vendor part with no names, .Cyl(dia) or .FlatAt(\"Y\") (Asm.Lock takes components)");
            AsmRef r = o as AsmRef;
            string s = o as string;
            if (s != null)
            {
                IFeature f = null; try { f = ((IAssemblyDoc)doc).FeatureByName(s) as IFeature; } catch { }
                string t = ""; try { if (f != null) t = f.GetTypeName2(); } catch { }
                r = OwnDatum(doc, s, t == "RefAxis" ? "axis" : "plane", call + " (" + which + " entity \"" + s + "\")");
            }
            AsmEnd e = new AsmEnd();
            // R34 (Phase 12 MR11): never a face, edge or vertex a fillet, chamfer or pattern copy made
            { string fn; string why = FeatClass.AvoidedOwner(r != null ? r.Entity : o, out fn);
              if (why != null) Ctx.Fail(call + ": the " + which + " entity (" + (r != null ? r.ToString() : Describe(o)) + ") is a face of " + why + " ('" + fn + "'): a change to that radius, size or count removes or remakes the face and breaks the mate (guide R34). Mate to the component's planes, origin or a core face instead."); }
            if (r != null)
            {
                e.Entity = r.Entity; e.Comp = r.Comp; e.End = r.Kind; e.Datum = r.Datum;
                if (r.Kind == "plane") e.Shape = "a plane";
                else if (r.Kind == "axis") e.Shape = "an axis";
                else if (r.Kind == "origin") e.Shape = "a point";
                else if (r.Kind == "shape") e.Shape = AsmMateRec.ShapeIsCyl(r.Datum) ? "a cylindrical face" : AsmMateRec.ShapeIsCone(r.Datum) ? "a conical face" : "a planar face";
                else { AsmGeo g = AsmRead.GeoOf(doc, r.Comp, "face", r.Datum); e.Shape = g.G == "plane" ? "a planar face" : g.G == "line" ? "a cylindrical face" : "a face"; }
                return e;
            }
            // anything else: taken as it is (R28 NOTE at Close and in sw_check health)
            e.Entity = o; e.End = "entity"; e.Datum = Describe(o); e.Shape = e.Datum;
            try { IEntity ent = o as IEntity; IComponent2 c = ent == null ? null : ent.GetComponent() as IComponent2; if (c != null) e.Comp = c.Name2; } catch { }   // IEntity.GetComponent (P78 reads it on a face)
            return e;
        }

        static IComponent2 CompOf(IModelDoc2 doc, object o, string which, string call)
        {
            AsmComp ac = o as AsmComp; if (ac != null) return Live(doc, ac);
            IComponent2 c = o as IComponent2; if (c != null) return c;
            string s = o as string;
            if (s != null) { c = AsmRead.FindComp(doc, s); if (c != null) return c; Ctx.Fail(call + ": the assembly has no component '" + s + "'"); }
            Ctx.Fail(call + ": the " + which + " argument must be a component (Asm.Comp(\"name\"), or the name), not " + (o == null ? "null" : Describe(o)));
            return null;
        }

        // ------------------------------------------------------------------ mates

        // A face of a part, named there or found by shape: its normal or axis direction is the solid's, not a datum the part chose.
        static bool FaceEnd(AsmEnd e) { return e != null && (e.End == "shape" || e.End == "face"); }

        static int Aligned(bool flip)
        {
            return (int)(flip ? SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignANTI_ALIGNED : SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignALIGNED);
        }

        static object Wrap(params object[] xs)
        {
            DispatchWrapper[] w = new DispatchWrapper[xs.Length];
            for (int i = 0; i < xs.Length; i++) w[i] = new DispatchWrapper(xs[i]);
            return w;
        }

        static string Needs(string kind)
        {
            switch (kind)
            {
                case "coincident": return "A coincident mate takes two planes or planar faces, two axes, or a point and a plane, axis or point";
                case "concentric": return "A concentric mate takes two cylindrical faces or axes, or one of each";
                case "distance": return "A distance mate takes two planes or planar faces facing the same way, or a plane and a point";
                case "angle": return "An angle mate takes two planes or planar faces";
                case "parallel": return "A parallel mate takes two planes, planar faces or axes";
                case "lock": return "A lock mate takes two components";
                case "perpendicular": return "A perpendicular mate takes two planes, planar faces or axes";
                case "tangent": return "A tangent mate takes a cylindrical face and a plane, planar face or cylinder";
                case "width": return "A width mate takes two planar faces on each side";
                case "profile center": case "locked profile center": return "A profile center mate takes two planar faces with rectangular or round outlines";
                case "symmetric": return "A symmetric mate takes two faces, edges or points and a plane";
                case "distance limit": return "A distance limit takes two planes or planar faces facing the same way";
                case "angle limit": return "An angle limit takes two planes or planar faces";
                case "locked concentric": return "A concentric mate takes two cylindrical faces or axes, or one of each";
            }
            return "";
        }

        // mate name -> {error code, warning 1/0} (GetErrorCode2, PROBES P71)
        static Dictionary<string, int[]> States(IModelDoc2 doc)
        {
            Dictionary<string, int[]> r = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (IFeature m in AsmRead.MateFeatures(doc))
            {
                string n = null; try { n = m.Name; } catch { } if (n == null || r.ContainsKey(n)) continue;
                int code = 0; bool w = false; try { code = m.GetErrorCode2(out w); } catch { }
                r[n] = new int[] { code, w ? 1 : 0 };
            }
            return r;
        }
        // component name -> constrained status (PROBES P72)
        static Dictionary<string, int> CompStates(IModelDoc2 doc)
        {
            Dictionary<string, int> r = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (IComponent2 c in AsmRead.Comps(doc)) { string n = null; try { n = c.Name2; } catch { } if (n != null && !r.ContainsKey(n)) r[n] = AsmRead.Status(c); }
            return r;
        }

        static bool DeleteFeature(IModelDoc2 doc, IFeature f)
        {
            bool ok = false;
            try { doc.ClearSelection2(true); if (f.Select2(false, 0)) ok = doc.Extension.DeleteSelection2((int)SolidWorks.Interop.swconst.swDeleteSelectionOptions_e.swDelete_Absorbed); } catch { }
            try { doc.ClearSelection2(true); } catch { }
            return ok;
        }

        // The equations that drive D1@<mate>, deleted (before the mate goes); the right sides they had.
        static List<string> DropLinks(IModelDoc2 doc, string mate)
        {
            List<string> r = new List<string>();
            try
            {
                IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return r;
                string want = "D1@" + mate;
                for (int i = em.GetCount() - 1; i >= 0; i--)
                {
                    string l, rh; if (!Par.SplitEquation(em.get_Equation(i), out l, out rh)) continue;
                    if (string.Equals(l, want, StringComparison.OrdinalIgnoreCase) || l.StartsWith(want + "@", StringComparison.OrdinalIgnoreCase)) { r.Add((rh ?? "").Trim()); em.Delete(i); }
                }
            }
            catch { }
            return r;
        }

        static void DropRecord(IModelDoc2 doc, string key)
        {
            try { ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); pm.GetType().InvokeMember("Delete2", BindingFlags.InvokeMethod, null, pm, new object[] { key }); } catch { }   // late, as lib/Rough.cs
        }

        // "Pin is fully placed." or "Pin is not fully placed yet: it still slides along Y." for each floating component of the mate.
        static string Placed(IModelDoc2 doc, AsmMateRec rec)
        {
            List<string> said = new List<string>(); List<string> seen = new List<string>(); List<AsmMateInfo> mates = null;
            for (int i = 0; i < 2; i++)
            {
                string n = rec.Comp[i]; if (n == "" || seen.Contains(n.ToLowerInvariant())) continue; seen.Add(n.ToLowerInvariant());
                IComponent2 c = AsmRead.FindComp(doc, n); if (c == null) continue;
                bool fx = false; try { fx = c.IsFixed(); } catch { } if (fx) continue;
                int st = AsmRead.Status(c);
                if (st == 3)
                {
                    if (mates == null) mates = AsmRead.Mates(doc);
                    string mw = AsmRead.MovesWithin(doc, c, mates);
                    said.Add(mw == "" ? n + " is fully placed" : n + " reads fully placed in SOLIDWORKS, but " + mw); continue;
                }
                if (st == 2)
                {
                    if (mates == null) mates = AsmRead.Mates(doc);
                    string fix; string t = AsmRead.FreeOf(doc, c, mates, out fix).Text();
                    said.Add(n + " is not fully placed yet" + (t != "" ? ": " + t : "")); continue;
                }
                said.Add(n + " reads constrained status " + st);
            }
            return said.Count == 0 ? "" : " " + string.Join("; ", said.ToArray()) + ".";
        }

        // Makes the mate, names it, rebuilds, and keeps it only when it is not in error and over-defines nothing (PROBES P71: the new mate
        // reads 47, the one it fights 46 as a warning, the component 4); then binds its value and writes its record.
        static IFeature Make(IModelDoc2 doc, string call, string kind, string name, AsmEnd a, AsmEnd b, int type, Action<object> fill, string param, double value, bool angle)
        {
            IAssemblyDoc asm = (IAssemblyDoc)doc;
            AsmMateRec rec = new AsmMateRec(); rec.Kind = kind;
            rec.Comp[0] = a.Comp; rec.End[0] = a.End; rec.Datum[0] = a.Datum; rec.Comp[1] = b.Comp; rec.End[1] = b.End; rec.Datum[1] = b.Datum;
            string ends = kind == "lock" ? a.Comp + " to " + b.Comp : rec.EndText(0) + " to " + rec.EndText(1);
            if (a.Comp != "" && string.Equals(a.Comp, b.Comp, StringComparison.OrdinalIgnoreCase)) Ctx.Fail(call + ": both entities are on " + a.Comp + "; a mate places one component against another component or the assembly");
            if (a.Comp == "" && b.Comp == "" && a.End != "entity" && b.End != "entity") Ctx.Fail(call + ": both entities are the assembly's own; one of them must be a component's (Asm.Comp(\"Pin\").Plane(\"Top Plane\"))");
            Dictionary<string, int[]> before = States(doc); Dictionary<string, int> stBefore = CompStates(doc);
            IFeature f = null;
            try
            {
                doc.ClearSelection2(true);
                object md = null; string err = null;
                try { md = asm.CreateMateData(type); } catch (Exception e) { err = e.Message; }
                if (md == null) Ctx.Fail(call + ": SOLIDWORKS gave no " + kind + " mate data (CreateMateData(" + type + ") " + (err != null ? "failed: " + err : "returned null") + ")");
                try { fill(md); } catch (__ScriptFail) { throw; } catch (Exception e) { Ctx.Fail(call + ": setting the " + kind + " mate data failed: " + e.Message); }
                object made = null; err = null;
                try { made = asm.CreateMate(md); } catch (Exception e) { err = e.Message; }
                f = made as IFeature;
                if (f == null) Ctx.Fail("SOLIDWORKS made no " + kind + " mate '" + name + "' from " + rec.EndText(0) + " (" + a.Shape + ") and " + rec.EndText(1) + " (" + b.Shape + ") (CreateMate " + (err != null ? "failed: " + err : "returned null") + "). " + Needs(kind) +
                    "; with the right kinds, the two may be unable to meet as asked: flip: true turns the alignment");
                try { f.Name = name; } catch { }
                string got = "?"; try { got = f.Name; } catch { }
                if (!string.Equals(got, name, StringComparison.Ordinal))
                {
                    bool gone = DeleteFeature(doc, f); doc.EditRebuild3();
                    Ctx.Fail("could not name the mate '" + name + "': SOLIDWORKS kept '" + got + "', " + (gone ? "so it was deleted. Give it another purpose name" :
                        "and did not delete it again (DeleteSelection2 returned false), so '" + got + "' is still in the assembly: delete it with Asm.DeleteMate(\"" + got + "\"), then give the mate another purpose name"));
                }
                doc.EditRebuild3();

                bool warn = false; int code = 0; try { code = f.GetErrorCode2(out warn); } catch { }
                Dictionary<string, int> stNow = CompStates(doc);
                List<string> over = stNow.Where(kv => kv.Value >= 4 && (!stBefore.ContainsKey(kv.Key) || stBefore[kv.Key] < 4)).Select(kv => kv.Key).ToList();
                if ((code != 0 && !warn) || over.Count > 0)
                {
                    Dictionary<string, int[]> now = States(doc);
                    List<string> fights = now.Where(kv => !string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase) && kv.Value[0] != 0 &&
                        (!before.ContainsKey(kv.Key) || before[kv.Key][0] != kv.Value[0] || before[kv.Key][1] != kv.Value[1])).Select(kv => kv.Key).ToList();
                    if (fights.Count == 0) fights = now.Where(kv => !string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase) && kv.Value[0] != 0).Select(kv => kv.Key).ToList();
                    string codes = (warn ? "warning " : "error ") + code + " on '" + name + "'";
                    foreach (string x in fights) codes += ", " + (now[x][1] == 1 ? "warning " : "error ") + now[x][0] + " on '" + x + "'";
                    bool gone = DeleteFeature(doc, f); doc.EditRebuild3(); if (gone) f = null;
                    string head = "mate '" + name + "' " + (over.Count > 0 ? "over-defines " + string.Join(" and ", over.ToArray()) : "is in error") +
                        (fights.Count > 0 ? ": it fights mate " + JoinQ(fights) : "") + " (SOLIDWORKS " + codes + ")" + (gone ? ", so it was deleted." :
                        ", and SOLIDWORKS did not delete it (DeleteSelection2 returned false), so it is still in the assembly: delete it with Asm.DeleteMate(\"" + name + "\") before anything else.");
                    string advice = fights.Count > 0
                        ? " Each freedom of a component is held by one mate, and " + JoinQ(fights) + (fights.Count == 1 ? " already holds" : " already hold") + " what '" + name + "' would: keep one. Change '" + fights[0] +
                          "' (its value, or its parameter with Par.Set), or delete it first with Asm.DeleteMate(\"" + fights[0] + "\") and add '" + name + "' again."
                        : " Check that " + rec.EndText(0) + " and " + rec.EndText(1) + " can meet as asked (flip: true turns the alignment); sw_inspect lists the other mates and their state.";
                    Ctx.Fail(head + advice);
                }
                if (param != null)
                {
                    string p = param.Trim().Trim('"');
                    try { Par.Bind("D1@" + name, p); }
                    catch (__ScriptFail e)
                    {
                        DropLinks(doc, name); bool gone = DeleteFeature(doc, f); doc.EditRebuild3(); if (gone) f = null;
                        Ctx.Fail("mate '" + name + "' was not kept: binding its value to '" + p + "' failed (" + e.Message + ")" + (gone ? ", so it was deleted" :
                            ", and SOLIDWORKS did not delete it (DeleteSelection2 returned false), so it is still in the assembly, unbound: delete it with Asm.DeleteMate(\"" + name + "\")"));
                    }
                    doc.EditRebuild3();
                }
                try { ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); pm.Add3(AsmMateRec.Prefix + name, 30, rec.Text(), 1); }
                catch (Exception e) { Ctx.Print("MATE NOTE: the record of mate '" + name + "' could not be written (" + e.Message + "); sw_inspect reads it by its type only"); }
                if (code != 0) Ctx.Print("MATE NOTE: mate '" + name + "' reports a warning (SOLIDWORKS " + AsmRead.CodeText(code, true) + "); another mate may hold the same freedom.");
            }
            finally { try { doc.ClearSelection2(true); } catch { } }
            string val = kind == "distance" || kind == "distance limit" ? " " + Ctx.N(value) + " mm" : kind == "angle" || kind == "angle limit" ? " " + Ctx.N(value) + " deg" : "";
            if (kind == "distance limit" || kind == "angle limit") val += " " + AsmRead.LimitText(doc, name);
            string bind = param != null ? " = " + param.Trim().Trim('"') : "";
            string r28 = a.End == "entity" || b.End == "entity" ? " NOTE R28: an entity found some other way than a datum or a face named in its part; a rebuild that remakes it can break the mate." : "";
            // Y2: a face found by its shape is the way to mate a part with no names; a note, and the record says how it was found.
            if (a.End == "shape" || b.End == "shape") r28 += " NOTE R28: " + (a.End == "shape" && b.End == "shape" ? "both faces were" : (a.End == "shape" ? rec.EndText(0) : rec.EndText(1)) + " was") +
                " found by shape (a part with no named faces); the mate records how.";
            Ctx.Print("Mate '" + name + "': " + kind + val + bind + ", " + ends + "." + Placed(doc, rec) + r28);
            return f;
        }

        // A parameter to bind the mate's value to must exist and hold that value already, so binding moves nothing (as Par.Bind).
        static void CheckParam(string call, string mate, string param, double value, bool angle)
        {
            if (param == null) return;
            string p = param.Trim().Trim('"'); string unit = angle ? " deg" : " mm";
            if (p == "" || Par.Find(p) < 0) Ctx.Fail(call + " '" + mate + "': there is no parameter '" + p + "' in this assembly to bind it to; make it first with " + (angle ? "Par.SetAngle" : "Par.Set") + "(\"" + p + "\", " + Ctx.N(value) + ")");
            double have = Par.Get(p);
            if (Math.Abs(have - value) > Sk.Tol(angle))
                Ctx.Fail(call + " '" + mate + "': the parameter '" + p + "' is " + Ctx.NApart(have, value) + unit + " and the mate is given " + Ctx.NApart(value, have) + unit +
                    ": give the mate the parameter's value (" + call + "(..., Par.Get(\"" + p + "\"), \"" + p + "\")), so binding moves nothing");
        }

        // Planes face the same way (flip: true, opposite), touching. a and b: datums (AsmRef from Asm.Comp(..).Plane/Axis/Origin/Face or
        // Asm.Plane), or the name of an assembly plane.
        public static IFeature Coincident(string name, object a, object b, bool flip = false)
        {
            const string call = "Asm.Coincident"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(flip);
            IFeature made = Make(doc, call, "coincident", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateCOINCIDENT, md =>
            {
                ICoincidentMateFeatureData d = (ICoincidentMateFeatureData)md;   // the base IMateFeatureData has no entities (P71)
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al;
            }, null, 0, false);
            // two solid faces with flip false end up flush (side by side, looking the same way); a seat, face on face, is flip: true
            if (!flip && FaceEnd(ea) && FaceEnd(eb) && ea.Shape == "a planar face" && eb.Shape == "a planar face")
                Ctx.Print("  Both faces look the same way (flush). For one part seated on the other, face on face, pass flip: true.");
            return made;
        }

        // Two axes or cylindrical faces on one line. Y2: when an end is a face (named in its part, or found by shape with
        // comp.Cyl(dia)), which way its axis runs is SOLIDWORKS' own choice, so the mate takes the alignment nearer to how the
        // component sits now (swMateAlignCLOSEST): the part keeps pointing the way it points. Until 2026-12-15 only a face found by
        // shape did; with named faces the aligned mate turned the part end for end in 9 of 11 mates of a 20-part test assembly.
        // Two datum axes are aligned as their parts define them. flip: true asks for the anti-aligned mate as before.
        // lockRotation: true also holds the turn about the shared axis (IConcentricMateFeatureData.LockRotation, PROBES P99): a pin
        // that must not spin, a knob whose flat must stay put, in one mate instead of a second plane mate.
        public static IFeature Concentric(string name, object a, object b, bool flip = false, bool lockRotation = false)
        {
            const string call = "Asm.Concentric"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call);
            int al = !flip && (FaceEnd(ea) || FaceEnd(eb)) ? (int)SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignCLOSEST : Aligned(flip);
            return Make(doc, call, lockRotation ? "locked concentric" : "concentric", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateCONCENTRIC, md =>
            {
                IConcentricMateFeatureData d = (IConcentricMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.LockRotation = lockRotation;
            }, null, 0, false);
        }

        // Y4 (Fast.Place): a concentric mate that takes whichever alignment is nearer to how the component sits now
        // (swMateAlignCLOSEST 2). A screw's seat is mated first, which settles the way it points; the axis mate then has one
        // alignment that fits, and which of the two it is depends on how each cylinder's axis happens to run.
        internal static IFeature ConcentricClosest(string name, object a, object b)
        {
            const string call = "Asm.Concentric"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call);
            return Make(doc, call, "concentric", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateCONCENTRIC, md =>
            {
                IConcentricMateFeatureData d = (IConcentricMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = (int)SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignCLOSEST;
            }, null, 0, false);
        }

        // Two parallel planes mm apart (flip: true, measured to the other side). param binds D1@<name> to a global variable, which must
        // exist and equal mm (Par.Bind). opposed: true for two faces that look at each other across the gap (anti-aligned), which
        // the mate could not make before 2026-12-15; false keeps them looking the same way, as two datum planes do.
        public static IFeature Distance(string name, object a, object b, double mm, string param = null, bool flip = false, bool opposed = false)
        {
            const string call = "Asm.Distance"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            if (!(mm > 0)) Ctx.Fail(call + " '" + name + "': a distance mate takes a distance above 0 mm, not " + Ctx.N(mm) + (mm == 0 ? "; 0 is a coincident mate (Asm.Coincident)" : "; flip: true puts it on the other side"));
            CheckParam(call, name, param, mm, false);
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(opposed);
            IFeature made = Make(doc, call, "distance", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateDISTANCE, md =>
            {
                IDistanceMateFeatureData d = (IDistanceMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.Distance = mm / 1000.0; d.FlipDimension = flip;
            }, param, mm, false);
            if (opposed) Ctx.Print("  The two ends look at each other across the gap (opposed).");
            return made;
        }

        // Two planes at deg degrees (IAngleMateFeatureData.Angle in radians, FlipDimension; D1@<name> as its dimension: probe P78).
        public static IFeature Angle(string name, object a, object b, double deg, string param = null, bool flip = false)
        {
            const string call = "Asm.Angle"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            if (!(deg > 0) || deg >= 360) Ctx.Fail(call + " '" + name + "': an angle mate takes an angle above 0 and below 360 deg, not " + Ctx.N(deg) + (deg == 0 ? "; 0 is a parallel mate (Asm.Parallel)" : ""));
            CheckParam(call, name, param, deg, true);
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(false);
            return Make(doc, call, "angle", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateANGLE, md =>
            {
                IAngleMateFeatureData d = (IAngleMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.Angle = deg * Math.PI / 180.0; d.FlipDimension = flip;
            }, param, deg, true);
        }

        // Two planes, faces or axes parallel (it holds turning only).
        public static IFeature Parallel(string name, object a, object b, bool flip = false)
        {
            const string call = "Asm.Parallel"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(flip);
            return Make(doc, call, "parallel", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMatePARALLEL, md =>
            {
                IParallelMateFeatureData d = (IParallelMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al;
            }, null, 0, false);
        }

        // Two planes, planar faces or axes at right angles (it holds one turn only; PROBES P99).
        public static IFeature Perpendicular(string name, object a, object b)
        {
            const string call = "Asm.Perpendicular"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call);
            return Make(doc, call, "perpendicular", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMatePERPENDICULAR, md =>
            {
                IPerpendicularMateFeatureData d = (IPerpendicularMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity);
            }, null, 0, false);
        }

        // A cylindrical face touching a plane or planar face along a line (PROBES P99: a pin lying on a plate). flip: true puts it on the
        // other side.
        public static IFeature Tangent(string name, object a, object b, bool flip = false)
        {
            const string call = "Asm.Tangent"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(flip);
            if (ea.Shape != "a cylindrical face" && eb.Shape != "a cylindrical face" && ea.Shape != "a face" && eb.Shape != "a face")
                Ctx.Fail(call + " '" + name + "': a tangent mate takes a cylindrical face and a plane, planar face or other cylinder; " + ea.Shape + " and " + eb.Shape + " are flat: Asm.Coincident or Asm.Distance places flat on flat");
            return Make(doc, call, "tangent", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateTANGENT, md =>
            {
                ITangentMateFeatureData d = (ITangentMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al;
            }, null, 0, false);
        }

        // Width (PROBES P99): the tab's two faces (tabA, tabB, on the component being placed) centred between the two width faces
        // (widthA, widthB, on the other component or the assembly). It holds the tab's position across the width, the way a slot holds a
        // key; the tab may be narrower than the gap. The design intent "centred in the slot" in one mate, with no distance to keep equal.
        public static IFeature Width(string name, object widthA, object widthB, object tabA, object tabB)
        {
            const string call = "Asm.Width"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd w1 = End(doc, widthA, "first width", call), w2 = End(doc, widthB, "second width", call);
            AsmEnd t1 = End(doc, tabA, "first tab", call), t2 = End(doc, tabB, "second tab", call);
            if (!string.Equals(w1.Comp, w2.Comp, StringComparison.OrdinalIgnoreCase)) Ctx.Fail(call + " '" + name + "': the two width faces must be on one component (" + (w1.Comp == "" ? "the assembly" : w1.Comp) + " and " + (w2.Comp == "" ? "the assembly" : w2.Comp) + ")");
            if (!string.Equals(t1.Comp, t2.Comp, StringComparison.OrdinalIgnoreCase)) Ctx.Fail(call + " '" + name + "': the two tab faces must be on one component (" + (t1.Comp == "" ? "the assembly" : t1.Comp) + " and " + (t2.Comp == "" ? "the assembly" : t2.Comp) + ")");
            foreach (AsmEnd e in new AsmEnd[] { w1, w2, t1, t2 }) if (e.Shape != "a planar face" && e.Shape != "a plane") Ctx.Fail(call + " '" + name + "': width and tab selections are planar faces or planes; " + e.Shape + " is not");
            return Make(doc, call, "width", name, t1, w1, (int)SolidWorks.Interop.swconst.swMateType_e.swMateWIDTH, md =>
            {
                IWidthMateFeatureData d = (IWidthMateFeatureData)md;
                d.WidthSelection = Wrap(w1.Entity, w2.Entity); d.TabSelection = Wrap(t1.Entity, t2.Entity);
                d.ConstraintType = (int)SolidWorks.Interop.swconst.swMateWidthOptions_e.swMateWidth_Centered;
            }, null, 0, false);
        }

        // Profile Center (PROBES P99): two planar faces face to face (flip: true, facing the same way), their outlines centred on each
        // other: a rectangle on a rectangle also lines up the edges, so the component is fully placed in one mate; a round profile still
        // turns unless lockRotation. offset: a gap between the faces in mm.
        public static IFeature ProfileCenter(string name, object a, object b, double offset = 0, bool lockRotation = false, bool flip = false)
        {
            const string call = "Asm.ProfileCenter"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            if (offset < 0) Ctx.Fail(call + " '" + name + "': the offset is a gap of 0 mm or more, not " + Ctx.N(offset) + "; flip: true turns the alignment");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call);
            if (ea.Shape != "a planar face" || eb.Shape != "a planar face") Ctx.Fail(call + " '" + name + "': a profile center mate takes two planar faces whose outlines are a rectangle or a circle; " + ea.Shape + " and " + eb.Shape + " given");
            int al = (int)(flip ? SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignALIGNED : SolidWorks.Interop.swconst.swMateAlign_e.swMateAlignANTI_ALIGNED);
            return Make(doc, call, lockRotation ? "locked profile center" : "profile center", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMatePROFILECENTER, md =>
            {
                IProfileCenterMateFeatureData d = (IProfileCenterMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.LockRotation = lockRotation; d.OffsetDistance = offset / 1000.0;
            }, null, 0, false);
        }

        // Symmetric (PROBES P99): two faces, edges or points held mirror images of each other about a plane (a datum or planar face of a
        // third component, or an assembly plane). Two component planes were refused by SOLIDWORKS: give the faces they stand for.
        public static IFeature Symmetric(string name, object a, object b, object plane)
        {
            const string call = "Asm.Symmetric"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call), ep = End(doc, plane, "symmetry plane", call);
            if (ea.End == "plane" && eb.End == "plane") Ctx.Fail(call + " '" + name + "': SOLIDWORKS makes no symmetric mate from two component planes (PROBES P99); give the faces, edges or points that are to mirror each other");
            if (ep.Shape != "a plane" && ep.Shape != "a planar face") Ctx.Fail(call + " '" + name + "': the symmetry plane must be a plane or planar face, not " + ep.Shape);
            AsmEnd other = !string.Equals(ea.Comp, eb.Comp, StringComparison.OrdinalIgnoreCase) ? eb : ep;
            AsmEnd keep = eb; IFeature f = Make(doc, call, "symmetric", name, ea, other, (int)SolidWorks.Interop.swconst.swMateType_e.swMateSYMMETRIC, md =>
            {
                ISymmetricMateFeatureData d = (ISymmetricMateFeatureData)md;
                d.SymmetryPlane = ep.Entity; d.EntitiesToMate = Wrap(ea.Entity, keep.Entity); d.MateAlignment = Aligned(false);
            }, null, 0, false);
            Ctx.Print("  about " + (ep.Comp == "" ? "the assembly's " + ep.Datum : ep.Comp + " " + ep.Datum) + ".");
            return f;
        }

        // A distance mate that allows a range (PROBES P99: IsAdvancedMate with MinimumDistance and MaximumDistance; SOLIDWORKS names it
        // LimitDistance and keeps the range in the mate, D1 being the distance it starts at). A drawer, a slide: min <= mm <= max.
        // opposed: as Asm.Distance (two faces that look at each other across the gap).
        public static IFeature DistanceLimit(string name, object a, object b, double mm, double min, double max, bool flip = false, bool opposed = false)
        {
            const string call = "Asm.DistanceLimit"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            if (!(min >= 0) || !(max > min) || mm < min || mm > max) Ctx.Fail(call + " '" + name + "': give 0 <= min < max and min <= mm <= max (mm " + Ctx.N(mm) + ", min " + Ctx.N(min) + ", max " + Ctx.N(max) + ")");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(opposed);
            return Make(doc, call, "distance limit", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateDISTANCE, md =>
            {
                IDistanceMateFeatureData d = (IDistanceMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.FlipDimension = flip;
                d.IsAdvancedMate = true; d.Distance = mm / 1000.0; d.MinimumDistance = min / 1000.0; d.MaximumDistance = max / 1000.0;
            }, null, mm, false);
        }

        // An angle mate that allows a range (LimitAngle; a lid, a hinge stop): min <= deg <= max, in degrees.
        public static IFeature AngleLimit(string name, object a, object b, double deg, double min, double max, bool flip = false)
        {
            const string call = "Asm.AngleLimit"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            if (!(min >= 0) || !(max > min) || max > 360 || deg < min || deg > max) Ctx.Fail(call + " '" + name + "': give 0 <= min < max <= 360 and min <= deg <= max (deg " + Ctx.N(deg) + ", min " + Ctx.N(min) + ", max " + Ctx.N(max) + ")");
            AsmEnd ea = End(doc, a, "first", call), eb = End(doc, b, "second", call); int al = Aligned(false);
            return Make(doc, call, "angle limit", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateANGLE, md =>
            {
                IAngleMateFeatureData d = (IAngleMateFeatureData)md;
                d.EntitiesToMate = Wrap(ea.Entity, eb.Entity); d.MateAlignment = al; d.FlipDimension = flip;
                d.IsAdvancedMate = true; d.Angle = deg * Math.PI / 180.0; d.MinimumAngle = min * Math.PI / 180.0; d.MaximumAngle = max * Math.PI / 180.0;
            }, null, deg, true);
        }

        // Two components held as they are now (ILockMateFeatureData has EntitiesToMate only, given the two components: probe P78).
        // compA, compB: Asm.Comp(...), an IComponent2 or a component name.
        public static IFeature Lock(string name, object compA, object compB)
        {
            const string call = "Asm.Lock"; IModelDoc2 doc = AsmWrite(call); CheckName(doc, name, "mate");
            IComponent2 ca = CompOf(doc, compA, "first", call), cb = CompOf(doc, compB, "second", call);
            AsmEnd ea = new AsmEnd(), eb = new AsmEnd();
            ea.Entity = ca; ea.Comp = ca.Name2; ea.End = "component"; ea.Shape = "a component";
            eb.Entity = cb; eb.Comp = cb.Name2; eb.End = "component"; eb.Shape = "a component";
            return Make(doc, call, "lock", name, ea, eb, (int)SolidWorks.Interop.swconst.swMateType_e.swMateLOCK, md =>
            {
                ILockMateFeatureData d = (ILockMateFeatureData)md;
                d.EntitiesToMate = Wrap(ca, cb);
            }, null, 0, false);
        }

        // Deletes a mate by name, with the equation that drives its value and its record. A mate whose value another equation uses
        // ("gap" = "D1@Pin lift" - 1) is refused before anything is deleted: that equation would name a dimension that is gone, and a
        // deleted feature's dimension left in the table breaks it (PROBES P8; review 2026-12-12).
        public static void DeleteMate(string name)
        {
            IModelDoc2 doc = AsmWrite("Asm.DeleteMate");
            IFeature f = AsmRead.MateFeature(doc, name);
            if (f == null)
            {
                List<string> all = new List<string>(); foreach (IFeature m in AsmRead.MateFeatures(doc)) { try { all.Add(m.Name); } catch { } }
                Ctx.Fail("the assembly has no mate '" + name + "'" + (all.Count > 0 ? " (its mates: " + JoinQ(all) + ")" : " (it has none)"));
            }
            string real = f.Name;
            List<string> users = new List<string>();
            try
            {
                IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; string own = "D1@" + real;
                Regex use = new Regex("\"D1@" + Regex.Escape(real) + "(@[^\"]*)?\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                for (int i = 0; em != null && i < em.GetCount(); i++)
                {
                    string q = em.get_Equation(i), l, rh; if (!Par.SplitEquation(q, out l, out rh)) continue;
                    if (string.Equals(l, own, StringComparison.OrdinalIgnoreCase) || l.StartsWith(own + "@", StringComparison.OrdinalIgnoreCase)) continue;   // its own link: DropLinks
                    string bare = rh ?? ""; int cm = Par.CommentAt(bare); if (cm >= 0) bare = bare.Substring(0, cm);   // not its comment
                    if (use.IsMatch(bare)) users.Add(q.Trim());
                }
            }
            catch { }
            if (users.Count > 0)
                Ctx.Fail("mate '" + real + "' was not deleted: its value D1@" + real + " is used by " + string.Join("; ", users.ToArray()) + ". Change or delete " + (users.Count == 1 ? "that equation" : "those equations") +
                    " first (Par.Expr, Par.Delete), then Asm.DeleteMate(\"" + real + "\") again");
            List<string> links = DropLinks(doc, real);
            if (!DeleteFeature(doc, f)) Ctx.Fail("SOLIDWORKS did not delete mate '" + real + "' (DeleteSelection2 returned false)" + (links.Count > 0 ? "; its link to " + links[0] + " was already removed" : ""));
            DropRecord(doc, AsmMateRec.Prefix + real);
            doc.EditRebuild3(); doc.ClearSelection2(true);
            Ctx.Print("Deleted mate '" + real + "'" + (links.Count > 0 ? " and its link to " + string.Join(", ", links.ToArray()) : "") + ".");
        }

        // ------------------------------------------------------------------ the check

        // The assembly check (X2), like SkSketch.Close: every component fully placed and no mate in error or over-defining, by
        // AsmRead.Problems (what sw_check health reports). A failure names each component not fully placed, its mates and what is still
        // free, with the mate that would hold it. allowFree: the reason the components that are not fully placed now may move; it is
        // stored in the assembly as a waiver (swmcp_waiver:component:<name>), and health reports them as NOTE A1 from then on. A Close
        // that fails waives nothing: the waivers it wrote are taken out again, and one it replaced is put back (review 2026-12-12).
        public static void Close(string allowFree = null)
        {
            IModelDoc2 doc = allowFree != null ? AsmWrite("Asm.Close") : AsmDoc("Asm.Close");
            if (allowFree != null && allowFree.Trim() == "") Ctx.Fail("Asm.Close: allowFree needs the reason the free components may move (it is stored as a waiver)");
            doc.EditRebuild3();
            List<KeyValuePair<string, string>> wrote = new List<KeyValuePair<string, string>>();   // waiver key, the value it had (null: none)
            if (allowFree != null)
            {
                List<AsmMateInfo> mates = AsmRead.Mates(doc);
                foreach (IComponent2 c in AsmRead.Comps(doc))
                {
                    bool fx = false, sup = false; try { fx = c.IsFixed(); sup = c.IsSuppressed(); } catch { }
                    if (fx || sup || AsmRead.Status(c) != 2) continue;
                    string fix; string t = AsmRead.FreeOf(doc, c, mates, out fix).Text();
                    try
                    {
                        string key = AsmRead.WaiverKey(c.Name2), old = Rules.Prop(doc, key);
                        ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); pm.Add3(key, 30, "free accepted: " + allowFree.Trim() + (t != "" ? " (" + t + ")" : ""), 1);
                        wrote.Add(new KeyValuePair<string, string>(key, old));
                    }
                    catch { }
                }
            }
            List<string> ps = AsmRead.Problems(doc);
            List<string> errs = ps.Where(l => l.StartsWith("ERROR ", StringComparison.Ordinal)).ToList();
            List<string> notes = ps.Where(l => !l.StartsWith("ERROR ", StringComparison.Ordinal)).ToList();
            int nc = 0, nm = 0; try { nc = AsmRead.Comps(doc).Count; nm = AsmRead.MateFeatures(doc).Count; } catch { }
            string who = "Assembly " + AsmRead.DocName(doc) + ": " + Plural(nc, "component") + ", " + Plural(nm, "mate");
            if (errs.Count > 0)
            {
                foreach (KeyValuePair<string, string> w in wrote)
                {
                    if (w.Value == null) DropRecord(doc, w.Key);
                    else { try { doc.Extension.get_CustomPropertyManager("").Add3(w.Key, 30, w.Value, 1); } catch { } }
                }
                Ctx.Fail("assembly " + AsmRead.DocName(doc) + " is not finished (Asm.Close), " + Plural(errs.Count, "error") + ": " + string.Join(" | ", errs.Select(l => l.Substring(6)).ToArray()));
            }
            List<string> free = new List<string>(), ranged = new List<string>(); List<AsmMateInfo> closeMates = null;
            foreach (IComponent2 c in AsmRead.Comps(doc))
            {
                bool fx = false, sup = false; try { fx = c.IsFixed(); sup = c.IsSuppressed(); } catch { }
                if (fx || sup) continue;
                int cst = AsmRead.Status(c);
                if (cst == 2) free.Add(c.Name2);
                else if (cst == 3)
                {
                    if (closeMates == null) closeMates = AsmRead.Mates(doc);
                    if (AsmRead.MovesWithin(doc, c, closeMates) != "") ranged.Add(c.Name2);
                }
            }
            Ctx.Print(who + "; every component is fully placed" + (free.Count > 0 ? " except " + string.Join(", ", free.ToArray()) + " (free accepted: " + (allowFree != null ? allowFree.Trim() : "waived before") + ")" : "") + ", no mate is in error." +
                (ranged.Count > 0 ? " " + string.Join(", ", ranged.ToArray()) + (ranged.Count == 1 ? " moves" : " move") + " within a limit mate's range (SOLIDWORKS reads that as fully placed)." : ""));
            foreach (string n in notes) Ctx.Print(n);
        }

        // ------------------------------------------------------------------ the project equation file (X5, M26)

        // Writes these global variables of the assembly into the project equation file (Par.Share from the assembly): the assembly then
        // owns them, and Asm.LinkAll links the parts that use them. As Par.Share, a new file or one this server wrote, never at a root.
        public static void Shared(string path, params string[] names)
        {
            AsmWrite("Asm.Shared");
            Par.Share(path, names);
        }

        static bool SamePath(string a, string b)
        {
            try { return string.Equals(System.IO.Path.GetFullPath(a.Trim()), System.IO.Path.GetFullPath(b.Trim()), StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        // Links the assembly and every part in it that this server made to the project equation file, through Par.Link on each document
        // (the part's own, through its component: no window opens, PROBES P75). A document with its own variable of a name the file has
        // owns that value (it shares, the others link: lib/ParShare.cs) and is left as it is; so is one linked to another file. A part
        // this server did not make is refused by name before anything is linked (leaveOut: instance names to skip; a link goes into the
        // part's document, which every instance of its file shares, so leaving out one instance leaves out its file). The links are in the
        // documents in memory: deliver (sw_session) saves the server's changed parts with the assembly. Call it at the end of a script: a
        // later failure in the same script does not undo a link (as Par.Link).
        public static void LinkAll(string path, params string[] leaveOut)
        {
            IModelDoc2 doc = AsmWrite("Asm.LinkAll");
            string p = (path ?? "").Trim();
            if (p == "" || !System.IO.Path.IsPathRooted(p)) Ctx.Fail("Asm.LinkAll needs the full path of the project equation file (a .txt file Asm.Shared or Par.Share wrote)");
            try { p = System.IO.Path.GetFullPath(p); } catch (Exception e) { Ctx.Fail("Asm.LinkAll: '" + path + "' is not a usable path (" + e.Message + ")"); }
            if (!File.Exists(p)) Ctx.Fail("there is no equation file " + p + ": write it first with Asm.Shared(path, names) in this assembly, or Par.Share in the part that owns the values");
            List<string> vars = new List<string>();
            try { foreach (string raw in File.ReadAllLines(p)) { string l, rh; if (Par.SplitEquation(raw.Trim(), out l, out rh) && !vars.Contains(l)) vars.Add(l); } }
            catch (Exception e) { Ctx.Fail("could not read " + p + ": " + e.Message); }
            if (vars.Count == 0) Ctx.Fail(p + " holds no variables (\"name\" = value lines): Asm.Shared(path, names) writes them");
            HashSet<string> skip = new HashSet<string>((leaveOut ?? new string[0]).Where(s => s != null).Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);

            // the files left out, by the instance named for each (review 2026-12-12: a second instance of a left-out file was linked)
            Dictionary<string, string> skipFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (IComponent2 c in AsmRead.Comps(doc))
            {
                string n = null, cp = ""; try { n = c.Name2; cp = c.GetPathName() ?? ""; } catch { }
                if (n == null || cp == "" || !skip.Contains(n)) continue;
                string key = cp; try { key = System.IO.Path.GetFullPath(cp); } catch { }
                if (!skipFiles.ContainsKey(key)) skipFiles[key] = n;
            }

            List<IComponent2> parts = new List<IComponent2>(); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> notes = new List<string>(), foreign = new List<string>(); string firstForeign = null;
            foreach (IComponent2 c in AsmRead.Comps(doc))
            {
                string n = "?", cp = ""; bool sup = false;
                try { n = c.Name2; cp = c.GetPathName() ?? ""; sup = c.IsSuppressed(); } catch { }
                if (skip.Contains(n)) { notes.Add(n + " left out as asked"); continue; }
                string key = cp; try { if (cp != "") key = System.IO.Path.GetFullPath(cp); } catch { }
                string by; if (cp != "" && skipFiles.TryGetValue(key, out by)) { notes.Add(n + " left out with '" + by + "': it is an instance of the same file, and a link goes into that file's one document"); continue; }
                if (sup) { notes.Add(n + " is suppressed, so it was not linked"); continue; }
                if (!cp.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase)) { notes.Add(n + " is not a part (run Asm.LinkAll in a sub-assembly itself)"); continue; }
                if (!seen.Add(key)) continue;   // another instance of a part already listed
                if (!Par.ServerMade(cp)) { foreign.Add("'" + n + "' (" + cp + ")"); if (firstForeign == null) firstForeign = n; }
                parts.Add(c);
            }
            if (foreign.Count > 0)
                Ctx.Fail("Asm.LinkAll links only parts this server created, and " + string.Join(", ", foreign.ToArray()) + (foreign.Count == 1 ? " was" : " were") +
                    " not: linking changes a part's equations, and " + (foreign.Count == 1 ? "it is" : "they are") + " the user's. Nothing was linked. Leave " + (foreign.Count == 1 ? "it" : "them") +
                    " out by instance name (Asm.LinkAll(path, \"" + firstForeign + "\")), or put a copy in its place (sw_session save_as with copy true writes one into the work folder)");

            List<string> linked = new List<string>(), owners = new List<string>(), again = new List<string>(); List<IModelDoc2> rebuilt = new List<IModelDoc2>();
            LinkOne(doc, "the assembly", p, vars, linked, owners, again, notes, rebuilt);
            foreach (IComponent2 c in parts)
            {
                string n = "?"; IModelDoc2 md = null; try { n = c.Name2; md = c.GetModelDoc2() as IModelDoc2; } catch { }
                if (md == null) { notes.Add(n + " has no document loaded (lightweight?), so it was not linked"); continue; }
                LinkOne(md, n, p, vars, linked, owners, again, notes, rebuilt);
            }
            // PROBES P75: a rebuild takes the linked values. Only the documents linked or read again here are force-rebuilt, then the
            // assembly: ForceRebuild3(false) on the assembly rebuilt every part in it, the ones left out and the user's too, and can mark
            // them changed, which then holds up sw_session save of the assembly (review 2026-12-12).
            foreach (IModelDoc2 md in rebuilt) if (!ReferenceEquals(md, doc)) { try { md.ForceRebuild3(false); } catch { } }
            doc.EditRebuild3();
            doc.ClearSelection2(true);
            Ctx.Print("LinkAll " + p + ": " + (linked.Count > 0 ? "linked " + string.Join(", ", linked.ToArray()) : "linked nothing new") +
                (again.Count > 0 ? "; already linked, read again: " + string.Join(", ", again.ToArray()) : "") +
                (owners.Count > 0 ? "; not linked because they own values of the file (they share, the others link): " + string.Join(", ", owners.ToArray()) : "") +
                (notes.Count > 0 ? "; " + string.Join("; ", notes.ToArray()) : "") +
                ". The links are in the documents in memory: sw_session deliver saves the server's changed parts with the assembly.");
        }

        // Par.Link on one document: Ctx points at it while Par's calls run (Ctx.Model() is then that document), and is put back after.
        static void LinkOne(IModelDoc2 d, string who, string p, List<string> vars, List<string> linked, List<string> owners, List<string> again, List<string> notes, List<IModelDoc2> rebuilt)
        {
            ISldWorks app = Ctx.App; IModelDoc2 was = Ctx.Doc; StringBuilder out0 = Ctx.Out, buf = new StringBuilder();
            try
            {
                Ctx.App = null; Ctx.Doc = d; Ctx.Out = buf;
                string lf = Par.LinkedFile();
                if (lf != null && !SamePath(lf, p)) { notes.Add(who + " is linked to another file, " + lf + ", and was left as it is (Par.Unlink there first)"); return; }
                if (lf != null) { Par.Refresh(); again.Add(who); rebuilt.Add(d); return; }
                List<string> own = vars.Where(v => Par.Find(v) >= 0).ToList();
                if (own.Count > 0) { owners.Add(who + " (" + string.Join(", ", own.ToArray()) + ")"); return; }
                Par.Link(p);
                foreach (string line in buf.ToString().Split('\n')) { string t = line.Trim(); if (t.StartsWith("NOTE", StringComparison.Ordinal)) notes.Add(who + ": " + t); }
                linked.Add(who); rebuilt.Add(d);
            }
            catch (__ScriptFail e)
            {
                Ctx.Fail("Asm.LinkAll stopped at " + who + ": " + e.Message + (linked.Count > 0 ? ". Linked before it (still linked): " + string.Join(", ", linked.ToArray()) : ". Nothing was linked"));
            }
            finally { Ctx.App = app; Ctx.Doc = was; Ctx.Out = out0; }
        }
    }
}
