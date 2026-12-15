// Vendor parts (docs/DESIGN.md Y1; PROBES P81, P84): a purchased part's CAD file, kept by its part number in the vendor library folder,
// a host setting (vendor_root in sw-mcp.json or SWMCP_VENDOR_ROOT; src/HostConfig.cs). Nothing here downloads anything and nothing
// writes a vendor file: a file that is not there is supplied by the user, who gets it from the vendor under the vendor's terms and
// puts it in that folder; the assistant never fetches one. A vendor file
// says what it is through its custom properties (PartNo, Vendor, Material, Desc1, Desc2, Product Detail Link), which is all that is
// read; no vendor, no part number and no path is built into the library (R29).
//   Vendor.Root                      the vendor library folder ("" when the server gave none)
//   Vendor.Find(pn, out searched)    <PN>_*.SLDPRT, then <PN>.SLDPRT, then <PN>*.step / .stp, in the folder itself (not below it)
//   Vendor.Info(component or path)   what the file says about itself, and for a component its volume and a mass from the table's density
//   Vendor.IsVendorFile(path)        the file is in the vendor folder, or a part converted from a vendor STEP (<work>\vendor)
//   Asm.InsertVendor(pn, name)       lib/Asm.cs
// Read and IsVendorDoc need no Ctx (sw-mcp.exe calls them for sw_inspect and for the deliver refusal). C# 5.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // What a vendor file says about itself. Volume, Density and MassG are filled when a component was read (mm3, kg/m3, g; Density
    // from lib/FastTable.cs by the Material text, NaN when the table has no such material).
    public class VendorInfo
    {
        public string Path = "", PartNo = "", Vendor = "", Material = "", Desc1 = "", Desc2 = "", Link = "";
        public double Volume = double.NaN, Density = double.NaN, MassG = double.NaN;
        // A file counts as a vendor's when it names both the vendor and the part number.
        public bool IsVendor { get { return PartNo != "" && Vendor != ""; } }
        public string Description { get { return Desc1 == "" ? Desc2 : Desc2 == "" ? Desc1 : Desc1 + ", " + Desc2; } }
        // "Acme Fasteners 12345A678 (Socket Head Screw, M3 x 0.5 mm Thread, 10 mm Long)"
        public override string ToString()
        {
            string d = Description;
            return (Vendor + " " + PartNo).Trim() + (d != "" ? " (" + d + ")" : "");
        }
    }

    public static partial class Vendor
    {
        // The server's host settings. A script cannot see sw-mcp.exe, so sw_exec compiles one more source file into every script
        // that fills these in (src/Exec.cs CompileScript, HostConfig.ScriptFacts()); sw-mcp.exe itself fills them from HostConfig
        // (src/HostConfig.cs). With neither, the call is compiled away and the environment variables are read.
        static partial void HostFacts(ref string vendorRoot, ref string workDir);

        static string Tidy(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            p = p.Trim(); return p.Length > 3 ? p.TrimEnd('\\', '/') : p;
        }

        // The vendor library folder, or "" when no setting reached the library.
        public static string Root
        {
            get
            {
                string v = null, w = null; HostFacts(ref v, ref w);
                if (string.IsNullOrEmpty(v)) { try { v = System.Environment.GetEnvironmentVariable("SWMCP_VENDOR_ROOT"); } catch { } }
                return Tidy(v);
            }
        }

        // The server's work folder, or "" when no setting reached the library.
        public static string WorkDir
        {
            get
            {
                string v = null, w = null; HostFacts(ref v, ref w);
                if (string.IsNullOrEmpty(w)) { try { w = System.Environment.GetEnvironmentVariable("SWMCP_WORK_DIR"); } catch { } }
                return Tidy(w);
            }
        }

        // Where a part converted from a vendor's STEP file is kept: never in the vendor folder, and known as vendor material by its place.
        public static string ConvertedDir { get { string w = WorkDir; return w == "" ? "" : System.IO.Path.Combine(w, "vendor"); } }

        static bool Under(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            try
            {
                string p = System.IO.Path.GetFullPath(path), d = System.IO.Path.GetFullPath(dir);
                if (!d.EndsWith("\\", StringComparison.Ordinal) && !d.EndsWith("/", StringComparison.Ordinal)) d += System.IO.Path.DirectorySeparatorChar;
                return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // Is the file vendor material by where it is: in the vendor library folder (at any depth), or a part converted from a vendor
        // STEP file (<work>\vendor)? Such a file is never written, and never delivered or copied to anyone (DESIGN Y1).
        public static bool IsVendorFile(string path) { return Under(path, Root) || Under(path, ConvertedDir); }
        // A path in the work folder's vendor folder, where a vendor STEP converted to a part is saved once (sw_session save_as).
        public static bool IsConvertedPath(string path) { return Under(path, ConvertedDir); }

        // The same for an open document, which also counts when its properties name a vendor and a part number wherever it is.
        public static bool IsVendorDoc(IModelDoc2 doc)
        {
            if (doc == null) return false;
            string p = ""; try { p = doc.GetPathName() ?? ""; } catch { }
            if (p != "" && IsVendorFile(p)) return true;
            return Read(doc).IsVendor;
        }

        // The file's own properties (PROBES P81). Never throws; needs no Ctx.
        public static VendorInfo Read(IModelDoc2 doc)
        {
            VendorInfo v = new VendorInfo(); if (doc == null) return v;
            try { v.Path = doc.GetPathName() ?? ""; } catch { }
            v.PartNo = Prop(doc, "PartNo"); v.Vendor = Prop(doc, "Vendor"); v.Material = Prop(doc, "Material");
            v.Desc1 = Prop(doc, "Desc1"); v.Desc2 = Prop(doc, "Desc2"); v.Link = Prop(doc, "Product Detail Link");
            return v;
        }

        // A file-level custom property: the evaluated text when SOLIDWORKS gives one, else the text as written; "" when there is none.
        internal static string Prop(IModelDoc2 doc, string name)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); if (pm == null) return "";
                string val, res; bool was; pm.Get5(name, false, out val, out res, out was);
                string s = string.IsNullOrEmpty(res) ? val : res;
                return string.IsNullOrEmpty(s) ? "" : s.Trim();
            }
            catch { return ""; }
        }

        // ", vendor Acme Fasteners 12345A678 (Socket Head Screw, M3 x 0.5 mm Thread, 10 mm Long)" for a component's line in
        // sw_inspect components, or "" when its file names no vendor. Never throws; needs no Ctx.
        internal static string CompText(IComponent2 c)
        {
            try
            {
                IModelDoc2 md = c == null ? null : c.GetModelDoc2() as IModelDoc2; if (md == null) return "";
                VendorInfo v = Read(md);
                if (v.IsVendor) return ", vendor " + v;
                string p = ""; try { p = c.GetPathName() ?? ""; } catch { }
                return p != "" && IsVendorFile(p) ? ", vendor file (its properties name no vendor and part number)" : "";
            }
            catch { return ""; }
        }

        // The file for a part number in the vendor library folder (the folder itself, not below it): <PN>_*.SLDPRT (the vendor's own
        // naming, part number then a description), then <PN>.SLDPRT, then <PN>*.step or .stp. Null when there is none; searched says
        // where it looked. Fails only when no vendor folder is set.
        public static string Find(string pn, out string searched)
        {
            string root = Root; searched = root;
            string p = (pn ?? "").Trim();
            if (p == "" || p.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || p.IndexOf('*') >= 0 || p.IndexOf('?') >= 0)
                Ctx.Fail("a vendor part number is the plain number as the vendor writes it, not '" + pn + "'");
            if (root == "") Ctx.Fail("no vendor library folder reached the library: set vendor_root in sw-mcp.json or SWMCP_VENDOR_ROOT (sw_status shows it), and rebuild sw-mcp.exe if sw_status shows one already");
            if (!Directory.Exists(root)) return null;
            foreach (string pat in new string[] { p + "_*.sldprt", p + ".sldprt", p + "*.step", p + "*.stp" })
            {
                string[] hits = null; try { hits = Directory.GetFiles(root, pat, SearchOption.TopDirectoryOnly); } catch { }
                if (hits == null || hits.Length == 0) continue;
                // GetFiles matches a longer extension too (*.stp finds .stpx): keep the exact extension, the shortest name first.
                string ext = System.IO.Path.GetExtension(pat);
                List<string> ok = hits.Where(h => string.Equals(System.IO.Path.GetExtension(h), ext, StringComparison.OrdinalIgnoreCase) && !System.IO.Path.GetFileName(h).StartsWith("~$", StringComparison.Ordinal))
                    .OrderBy(h => System.IO.Path.GetFileName(h).Length).ThenBy(h => h, StringComparer.OrdinalIgnoreCase).ToList();
                if (ok.Count > 0) return ok[0];
            }
            return null;
        }

        // The refusal for a part number with no file: where it was looked for, and that nothing is downloaded by the server.
        internal static string Missing(string pn, string searched)
        {
            string p = (pn ?? "").Trim();
            return "there is no file for part number '" + p + "' in the vendor library folder " + searched + (Directory.Exists(searched) ? "" : " (the folder does not exist)") +
                " (looked for " + p + "_*.SLDPRT, " + p + ".SLDPRT, " + p + "*.step and " + p + "*.stp in the folder itself). This server downloads nothing, and the assistant does not fetch vendor files: " +
                "ask the user to get the part's CAD file (SLDPRT, else STEP) from the vendor for that part number and put it in that folder; then call again";
        }

        // The part file to insert for a vendor file: the SLDPRT itself, or for a STEP file the part converted from it earlier, kept
        // under the work folder (<work>\vendor\<same name>.SLDPRT), never beside the vendor's file. Fails with the two steps when
        // the STEP has not been converted yet: a script opens no other document on its own.
        internal static string PartFor(string path, string call)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".sldprt") return path;
            string dir = ConvertedDir;
            string part = dir == "" ? "" : System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(path) + ".SLDPRT");
            if (part != "" && File.Exists(part)) return part;
            Ctx.Fail(call + ": the vendor library holds " + System.IO.Path.GetFileName(path) + " for this part number, a STEP file, and an assembly takes a part file. Convert it once: sw_session open path \"" + path + "\", then sw_session save_as path \"" +
                (part != "" ? part : "<work folder>\\vendor\\" + System.IO.Path.GetFileNameWithoutExtension(path) + ".SLDPRT") + "\" (the work folder, never the vendor folder), close it, and call again: the converted part is found by its name");
            return null;
        }

        // What a vendor part says about itself: a component of the active assembly (Asm.Comp("M3 screw"), an IComponent2 or its
        // name), or the full path of a file that is open in SOLIDWORKS. For a component the volume is read from its bodies and the
        // mass worked out with the table's density for its Material text (the file's own Material feature is empty, P81, and a
        // component-level material does not change the mass, P84). Prints one line.
        public static VendorInfo Info(object componentOrPath)
        {
            IComponent2 c = null; IModelDoc2 md = null; string who = null;
            AsmComp ac = componentOrPath as AsmComp; if (ac != null) c = ac.Component;
            if (c == null) c = componentOrPath as IComponent2;
            string s = componentOrPath as string;
            if (c == null && s != null && !System.IO.Path.IsPathRooted(s.Trim()))
            {
                IModelDoc2 asm = Ctx.Model();
                if (asm.GetType() == 2) c = AsmRead.FindComp(asm, s.Trim());
                if (c == null) Ctx.Fail("Vendor.Info: the active document has no component '" + s + "'; pass a component (Asm.Comp(name)) or the full path of a file open in SOLIDWORKS");
            }
            if (c != null)
            {
                try { who = c.Name2; } catch { who = "?"; }
                try { md = c.GetModelDoc2() as IModelDoc2; } catch { }
                if (md == null) Ctx.Fail("Vendor.Info: the component '" + who + "' has no document loaded (it is suppressed or lightweight): resolve it in SOLIDWORKS first");
            }
            else if (s != null)
            {
                string p = s.Trim();
                try { if (Ctx.App != null) md = Ctx.App.GetOpenDocumentByName(p) as IModelDoc2; } catch { }
                if (md == null) Ctx.Fail("Vendor.Info reads a file that is open in SOLIDWORKS, and " + p + " is not: insert it (Asm.InsertVendor) and pass the component, or open it with sw_session open");
                who = System.IO.Path.GetFileName(p);
            }
            else Ctx.Fail("Vendor.Info takes a component (Asm.Comp(name), or its name) or the full path of an open file, not " + (componentOrPath == null ? "null" : componentOrPath.GetType().Name));

            VendorInfo v = Read(md);
            if (c != null)
            {
                double vol = 0; bool any = false;
                try
                {
                    object info; object[] bs = c.GetBodies3(0, out info) as object[];   // swSolidBody
                    if (bs != null) foreach (object b in bs) { double[] mp = ((IBody2)b).GetMassProperties(1.0) as double[]; if (mp != null && mp.Length > 3) { vol += mp[3] * 1e9; any = true; } }
                }
                catch { }
                if (any) { v.Volume = vol; v.Density = FastTable.Density(v.Material); if (!double.IsNaN(v.Density)) v.MassG = vol * 1e-9 * v.Density * 1000; }
            }
            string mass = double.IsNaN(v.Volume) ? "" : "; volume " + Ctx.N(v.Volume) + " mm3" +
                (double.IsNaN(v.MassG) ? (v.Material == "" ? ", no Material property, so no mass" : ", no density in the table for '" + v.Material + "', so no mass")
                                       : ", mass " + Ctx.N(v.MassG, 3) + " g at " + Ctx.N(v.Density) + " kg/m3 (" + v.Material + ")");
            if (v.IsVendor) Ctx.Print("Vendor part '" + who + "': " + v + (v.Material != "" && double.IsNaN(v.Volume) ? "; material " + v.Material : "") + mass + (v.Link != "" ? "; " + v.Link : "") + ".");
            else Ctx.Print("'" + who + "' names no vendor and part number in its file properties (PartNo, Vendor)" + (IsVendorFile(v.Path) ? ", though the file is in the vendor folder" : "") + mass + ".");
            return v;
        }
    }
}
