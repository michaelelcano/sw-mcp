// sw_export: write STEP / STL / DXF / PDF and check the file that came out. STL, 3MF and STEP are written in the part's coordinate
// system 'Print' when it has one (docs/DESIGN.md F3, probe P26), and the STL and STEP are checked against the bodies in that frame.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public class DxfInfo
    {
        public Dictionary<string, int> Counts = new Dictionary<string, int>();
        public double MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue; public int Units = -1; public int Entities; public List<string> Texts = new List<string>();
        public void Pt(double x, double y) { if (x < MinX) MinX = x; if (x > MaxX) MaxX = x; if (y < MinY) MinY = y; if (y > MaxY) MaxY = y; }
        public bool HasExtents { get { return MaxX >= MinX; } }
        public string UnitName { get { return Units == 4 ? "mm" : Units == 1 ? "inch" : Units == 5 ? "cm" : Units == 6 ? "m" : Units == 0 ? "unitless" : Units < 0 ? "units not stated" : "unit code " + Units; } }

        public static DxfInfo Read(string path)
        {
            DxfInfo d = new DxfInfo(); string[] L = File.ReadAllLines(path); string section = "", ent = null; string headerVar = null;
            double x = 0, y = 0, r = 0, a1 = 0, a2 = 360, x2 = 0, y2 = 0; bool hx = false;
            Action flush = delegate
            {
                if (ent == null) return;
                if (ent == "LINE") { d.Pt(x, y); d.Pt(x2, y2); }
                else if (ent == "CIRCLE") { d.Pt(x - r, y - r); d.Pt(x + r, y + r); }
                else if (ent == "ARC")
                {
                    double s = a1, e = a2; while (e < s) e += 360;
                    d.Pt(x + r * Math.Cos(s * Math.PI / 180), y + r * Math.Sin(s * Math.PI / 180)); d.Pt(x + r * Math.Cos(e * Math.PI / 180), y + r * Math.Sin(e * Math.PI / 180));
                    for (double q = Math.Ceiling(s / 90) * 90; q <= e; q += 90) d.Pt(x + r * Math.Cos(q * Math.PI / 180), y + r * Math.Sin(q * Math.PI / 180));
                }
                else if (ent == "ELLIPSE") { double m = Math.Sqrt(x2 * x2 + y2 * y2); d.Pt(x - m, y - m); d.Pt(x + m, y + m); }
                else if (hx && (ent == "POINT")) d.Pt(x, y);
                ent = null;
            };
            for (int i = 0; i + 1 < L.Length; i += 2)
            {
                int code; if (!int.TryParse(L[i].Trim(), out code)) continue; string v = L[i + 1].Trim();
                if (code == 0)
                {
                    flush();
                    if (v == "SECTION") { section = "?"; continue; }
                    if (v == "ENDSEC") { section = ""; continue; }
                    if (section == "ENTITIES" && v != "SEQEND")
                    {
                        ent = v; d.Entities++; int c; d.Counts.TryGetValue(v, out c); d.Counts[v] = c + 1; x = y = r = x2 = y2 = 0; a1 = 0; a2 = 360; hx = false;
                    }
                    continue;
                }
                if (code == 2 && section == "?") { section = v; continue; }
                if (section == "HEADER") { if (code == 9) headerVar = v; else if (code == 70 && headerVar == "$INSUNITS") int.TryParse(v, out d.Units); continue; }
                if (section != "ENTITIES" || ent == null) continue;
                if (code == 1 && (ent == "MTEXT" || ent == "TEXT")) { d.Texts.Add(v); continue; }
                double n; if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) continue;
                bool poly = ent == "LWPOLYLINE" || ent == "SPLINE" || ent == "VERTEX" || ent == "POLYLINE";
                if (code == 10) { x = n; hx = true; }
                else if (code == 20) { y = n; if (poly && ent != "POLYLINE") d.Pt(x, y); }
                else if (code == 11) x2 = n; else if (code == 21) y2 = n; else if (code == 40) r = n; else if (code == 50) a1 = n; else if (code == 51) a2 = n;
            }
            flush(); return d;
        }
    }

    public static partial class Tools
    {
        static IFace2 PickFace(IModelDoc2 doc, double[] normal, out string why)
        {
            why = ""; IFace2 best = null; double bestScore = double.MinValue;
            object[] bodies = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bodies == null) return null;
            double nx = 0, ny = 0, nz = 0; bool dir = normal != null && normal.Length == 3;
            if (dir) { double l = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]); nx = normal[0] / l; ny = normal[1] / l; nz = normal[2] / l; }
            foreach (object bo in bodies)
            {
                object[] faces = ((IBody2)bo).GetFaces() as object[]; if (faces == null) continue;
                foreach (object fo in faces)
                {
                    IFace2 f = (IFace2)fo; ISurface s = f.GetSurface() as ISurface; if (s == null || !s.IsPlane()) continue;
                    double area = f.GetArea(); double score = area;
                    if (dir) { double[] n = f.Normal as double[]; if (n == null || n[0] * nx + n[1] * ny + n[2] * nz < 0.999) continue; }
                    if (score > bestScore) { bestScore = score; best = f; }
                }
            }
            if (best != null) { double[] n = best.Normal as double[]; why = "planar face of " + Measure.N(best.GetArea() * 1e6) + " mm2 with normal (" + Measure.N(n[0]) + ", " + Measure.N(n[1]) + ", " + Measure.N(n[2]) + ")"; }
            return best;
        }

        static ToolResult Export(Dictionary<string, object> a)
        {
            ISldWorks app = Sw.App; IModelDoc2 doc = Sw.RequireDoc(); int type = doc.GetType();
            string path = A.S(a, "path", "").Trim(); string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            // 4.13 (M15): a bare file name goes beside the delivered part, in its project's folder inside the project folder: cnc\ (the
            // router: a cut list, and panel DXFs written per body with bodies or per_body), plasma\ (flat DXF, bend list, other DXF and
            // DWG) or fea\ (STEP for the analysis run); the folder is made when the project's folder exists. A full path works as always.
            string projectNote = null;
            string table = A.S(a, "table", "").Trim().ToLowerInvariant();
            if (path != "" && path.IndexOfAny(new[] { '\\', '/', ':' }) < 0)
            {
                bool router = table == "cutlist" || ((ext == "dxf" || ext == "dwg") && (A.L(a, "bodies").Count > 0 || A.B(a, "per_body", false)));
                string sub = router ? "cnc" : ext == "dxf" || ext == "dwg" || ext == "csv" ? "plasma" : ext == "step" || ext == "stp" ? "fea" : null;
                if (sub == null) return ToolResult.Error("A bare file name goes to the delivered part's project folder for .dxf, .dwg and .csv (plasma\\; cnc\\ for a cut list and for panel DXFs with bodies or per_body) and .step (fea\\) only; give a full path for ." + ext + ". Nothing was written.");
                string dp = doc.GetPathName();
                if (string.IsNullOrEmpty(dp) || HostConfig.ProjectRelative(dp) == null)
                    return ToolResult.Error("A bare file name (" + path + ") goes beside the delivered part in the project folder " + HostConfig.ProjectRoot + ", and " + doc.GetTitle() + " is " + (string.IsNullOrEmpty(dp) ? "not saved" : "at " + dp + ", not in the project folder") +
                        ". Deliver it first (sw_session deliver), or give a full path. Nothing was written.");
                string pdir = Path.Combine(Path.GetDirectoryName(dp), sub);
                if (!Directory.Exists(pdir)) { Directory.CreateDirectory(pdir); projectNote = "Made the project folder " + pdir + ".\n"; }
                path = Path.Combine(pdir, path);
            }
            if (path == "" || !Path.IsPathRooted(path)) return ToolResult.Error("path must be a full path such as " + Session.WorkDir + "\\part.step, or a bare file name for the delivered part's project folder.");
            if (Array.IndexOf(new string[] { "step", "stp", "stl", "3mf", "x_t", "igs", "iges", "pdf", "dxf", "dwg", "png", "csv" }, ext) < 0) return ToolResult.Error("Unsupported extension ." + ext + ".");
            if (ext == "csv" && table != "bends" && table != "cutlist") return ToolResult.Error("A .csv export is a table: pass table \"bends\" (the bend list of a sheet-metal part) or table \"cutlist\" (the panels of a multibody part). Nothing was written.");
            if (table != "" && ext != "csv") return ToolResult.Error("table is for .csv paths. Nothing was written.");
            string dxfUnits = A.S(a, "units", "mm").Trim().ToLowerInvariant();
            if (dxfUnits != "mm" && dxfUnits != "in") return ToolResult.Error("units is \"mm\" or \"in\". Nothing was written.");
            if (dxfUnits != "mm" && ext != "dxf") return ToolResult.Error("units is for flat-pattern DXF files. Nothing was written.");

            // The coordinate system the file is written in (F3): stl, 3mf and step default to 'Print' when the document has it; x_t and
            // igs use one only when it is named; none / model / "" write model coordinates.
            bool csFormat = ext == "stl" || ext == "3mf" || ext == "step" || ext == "stp" || ext == "x_t" || ext == "igs" || ext == "iges";
            bool csDefault = ext == "stl" || ext == "3mf" || ext == "step" || ext == "stp";
            string csArg = A.S(a, "coordinate_system", null); string csTrim = csArg == null ? null : csArg.Trim();
            bool csModel = csTrim != null && (csTrim == "" || string.Equals(csTrim, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(csTrim, "model", StringComparison.OrdinalIgnoreCase));
            string csName = null; double[] csAxes = null;
            if (csTrim != null && !csModel && !csFormat) return ToolResult.Error("coordinate_system is for step, stl, 3mf, x_t and igs files, not ." + ext + ". Nothing was written.");
            bool csApplies = csFormat && (type == 1 || type == 2);
            if (csTrim != null && !csModel && !csApplies) return ToolResult.Error("coordinate_system needs a part or an assembly; the active document is a " + Measure.TypeName(type) + ". Nothing was written.");
            if (csApplies)
            {
                List<string> systems = ExCoordSystems(doc);
                if (csTrim != null && !csModel)
                {
                    csName = systems.FirstOrDefault(s => string.Equals(s, csTrim, StringComparison.OrdinalIgnoreCase));
                    if (csName == null) return ToolResult.Error("The document has no coordinate system named '" + csTrim + "'. It has: " + (systems.Count == 0 ? "none" : string.Join(", ", systems.ToArray())) + ". Pass none for model coordinates. Nothing was written.");
                }
                else if (csTrim == null && csDefault) csName = systems.FirstOrDefault(s => string.Equals(s, "Print", StringComparison.OrdinalIgnoreCase));
                if (csName != null)
                {
                    csAxes = ExCsAxes(doc, csName);
                    if (csAxes == null) return ToolResult.Error("SOLIDWORKS gives no transform for the coordinate system '" + csName + "' (GetCoordinateSystemTransformByName). Nothing was written.");
                }
            }
            // W4, F4: named bodies only (a panel's face DXF with its drill layers; the named bodies in a STEP or STL), one file per body
            // with per_body. These write their own files, so they are checked and written in ExportBodies.
            List<string> bodyNames = A.L(a, "bodies"); bool perBody = A.B(a, "per_body", false);
            if (bodyNames.Count > 0 || perBody) return ExportBodies(a, doc, type, path, ext, bodyNames, perBody, csApplies, csName, csAxes, projectNote);
            if (File.Exists(path))
            {
                if (!A.B(a, "overwrite", false)) return ToolResult.Error("File exists: " + path + ". Pass overwrite true or use another name.");
                if (!Session.Created.Contains(path) && !Session.InWorkDir(path)) return ToolResult.Error("File exists and was not written by this server: " + path + ". sw_export only replaces files it wrote itself or files in " + Session.WorkDir + ". Nothing was written; choose another name.");
            }
            string dir = Path.GetDirectoryName(path); if (!Directory.Exists(dir)) return ToolResult.Error("Folder does not exist: " + dir);
            string notInRoots = HostConfig.WriteRootRefusal(path); if (notInRoots != null) return ToolResult.Error(notInRoots);
            // SOLIDWORKS writes to a local folder first; network and shared folders are reached with a plain file copy afterwards.
            string stage = Path.Combine(Path.GetTempPath(), "sw-mcp-export"); Directory.CreateDirectory(stage);
            string local = Path.Combine(stage, Path.GetFileName(path)); if (File.Exists(local)) File.Delete(local);
            Snap snap = Measure.Take(doc); StringBuilder sb = new StringBuilder(); bool ok; string expect = null; double[] expectDims = null;

            if (ext == "csv")
            {
                if (table == "cutlist")
                {
                    // W3: one row per group of identical panel bodies (src/CutList.cs); reads only
                    if (type != 1) return ToolResult.Error("table cutlist needs a part (the cabinet's master); the active document is a " + Measure.TypeName(type) + ". Nothing was written.");
                    if (SwLib.Cab.Read(doc).Count == 0) return ToolResult.Error("table cutlist: " + SwLib.Cab.DocName(doc) + " has no solid body. Nothing was written.");
                    sb.Append(CutList.Csv(doc, local) + "\n"); foreach (string cl in CutList.Lines(doc)) sb.Append(cl + "\n");
                    ok = File.Exists(local);
                }
                else {
                // N4: the bend list, read with the part flattened and folded again (the library's Sm.BendsCsv)
                if (type != 1) return ToolResult.Error("table bends needs a sheet-metal part; the active document is a " + Measure.TypeName(type) + ". Nothing was written.");
                StringBuilder lo = new StringBuilder();
                try { WithLib(doc, lo, delegate { return SwLib.Sm.BendsCsv(local); }); }
                catch (SwLib.__ScriptFail e) { return ToolResult.Error("sw_export table bends: " + e.Message + (lo.Length > 0 ? "\n" + lo.ToString().TrimEnd() : "") + "\nNothing was written to " + path + "."); }
                sb.Append(lo.ToString()); ok = File.Exists(local);
                }
            }
            else if ((ext == "dxf" || ext == "dwg") && type == 1)
            {
                IPartDoc part = (IPartDoc)doc; string mode = A.S(a, "dxf_mode", "auto"); string model = doc.GetPathName();
                if (model == "") return ToolResult.Error("DXF export from a part needs the part saved to disk first (sw_session save_as).");
                bool sheetMetal = false; object[] bodies = part.GetBodies2(0, true) as object[];
                if (bodies != null) foreach (object bo in bodies) { try { if (((IBody2)bo).IsSheetMetal()) sheetMetal = true; } catch { } }
                if (mode == "auto") mode = sheetMetal ? "flat_pattern" : "face";
                if (mode == "flat_pattern")
                {
                    if (!sheetMetal) return ToolResult.Error("This part has no sheet metal body; use dxf_mode face or view.");
                    if (ext == "dxf" && A.B(a, "bend_lines", true))
                    {
                        // N3: bend lines on BEND_UP / BEND_DOWN, the rest on CUT, extents checked against the flat (the library's Sm.FlatDxf;
                        // PROBES P40, P41e)
                        StringBuilder lo = new StringBuilder();
                        try { WithLib(doc, lo, delegate { return SwLib.Sm.FlatDxf(local, dxfUnits); }); }
                        catch (SwLib.__ScriptFail e) { return ToolResult.Error("sw_export flat pattern: " + e.Message + (lo.Length > 0 ? "\n" + lo.ToString().TrimEnd() : "") + "\nNothing was written to " + path + "."); }
                        sb.Append(lo.ToString()); ok = File.Exists(local);
                    }
                    else
                    {
                        if (dxfUnits != "mm") return ToolResult.Error("units \"in\" needs the bend-line DXF (bend_lines true). Nothing was written.");
                        ok = part.ExportToDWG2(local, model, 1, true, null, false, false, A.B(a, "bend_lines", true) ? 5 : 1, null);
                    } sb.Append("Mode: sheet metal flat pattern" + (A.B(a, "bend_lines", true) ? " with bend lines" : ", geometry only") + ".\n");
                }
                else if (mode == "view")
                {
                    List<string> vs = A.L(a, "dxf_views"); if (vs.Count == 0) vs.Add("*Front");
                    ok = part.ExportToDWG2(local, model, 3, true, null, false, false, 0, vs.ToArray()); sb.Append("Mode: annotation views " + string.Join(", ", vs.ToArray()) + ".\n");
                }
                else
                {
                    string why; IFace2 f = PickFace(doc, A.Doubles(a, "dxf_normal"), out why);
                    if (f == null) return ToolResult.Error("No planar face found" + (A.Doubles(a, "dxf_normal") != null ? " facing dxf_normal" : "") + ".");
                    double[] fb = f.GetBox() as double[];
                    if (fb != null && fb.Length >= 6) // no box (degenerate face): the file is written and checked without the size comparison
                    {
                        List<double> dims = new List<double>(); dims.Add((fb[3] - fb[0]) * 1000); dims.Add((fb[4] - fb[1]) * 1000); dims.Add((fb[5] - fb[2]) * 1000); dims.Sort(); expectDims = new double[] { dims[2], dims[1] };
                        expect = "face bounding box " + Measure.N(dims[2]) + " x " + Measure.N(dims[1]) + " mm";
                    }
                    doc.ClearSelection2(true); ((IEntity)f).Select4(false, null);
                    ok = part.ExportToDWG2(local, model, 2, true, null, false, false, 0, null); doc.ClearSelection2(true);
                    sb.Append("Mode: outline of the " + why + ".\n");
                }
            }
            else
            {
                if (ext == "pdf" && type != 3) return ToolResult.Error("PDF export is for drawings; the active document is a " + Measure.TypeName(type) + ".");
                ok = false; List<KeyValuePair<int, string>> changed = new List<KeyValuePair<int, string>>(); bool wasDirty = doc.GetSaveFlag();
                try
                {
                    if (csApplies)
                    {
                        string set = ExSetExportCs(doc, csName ?? "", changed);
                        if (set == null) return ToolResult.Error("SOLIDWORKS did not take '" + (csName ?? "") + "' as the document's export coordinate system (options " + ExCsPref134 + " and " + ExCsPref16 + " read back " +
                            ExDocPref(doc, ExCsPref134) + " / " + ExDocPref(doc, ExCsPref16) + "). Nothing was written.");
                        sb.Append("Coordinate system: " + (csName != null ? csName + " (" + ExCsText(csAxes) + ")" + (csTrim == null ? ", the default for ." + ext + " when the document has one" : "")
                            : "model" + (csModel ? "" : csDefault ? " (the document has no coordinate system named Print)" : " (the default for ." + ext + ")")) + (set != "" ? "; " + set : "") + ".\n");
                    }
                    int err = 0, warn = 0; ok = doc.Extension.SaveAs3(local, 0, 1 | 2, null, null, ref err, ref warn);
                    if (err != 0 || warn != 0) sb.Append("SaveAs3 errors=" + err + " warnings=" + warn + ".\n");
                }
                finally
                {
                    string back = ExRestoreExportCs(doc, changed); if (back != null) sb.Append(back + "\n");
                    try { if (changed.Count > 0 && !wasDirty && doc.GetSaveFlag()) sb.Append("Setting the export option marked the document as changed; the model itself did not change.\n"); } catch { }
                }
            }
            if (!ok || !File.Exists(local)) return ToolResult.Error(sb + "Export failed: SOLIDWORKS returned " + ok + " and " + (File.Exists(local) ? "a file exists" : "no file was written") + ". " + Sw.BlockingText());

            long size = new FileInfo(local).Length; bool bad = false;
            // The bodies in the frame the file should be in (the coordinate system, or model axes): their exact box and volume centroid.
            double[] frame = csAxes ?? ExIdentity(); string frameName = csName ?? "model axes"; double[] expCen = null;
            double[] expBox = type == 1 && (ext == "stl" || ext == "step" || ext == "stp") ? ExFrameBox(doc, frame, out expCen) : null;
            if (ext == "dxf")
            {
                DxfInfo d = DxfInfo.Read(local); List<string> c = new List<string>(); foreach (KeyValuePair<string, int> kv in d.Counts) c.Add(kv.Value + " " + kv.Key);
                sb.Append("DXF check: " + d.Entities + " entities (" + string.Join(", ", c.ToArray()) + "), " + d.UnitName + ".\n");
                if (d.Texts.Count > 0) sb.Append("TEXT IN THE DXF (" + d.Texts.Count + "): " + string.Join(" | ", d.Texts.ToArray()) + ". This is the licence watermark SOLIDWORKS adds on this seat; it sits outside the part outline (not counted in the extents) and CAM software will see it as geometry to cut unless it is removed there.\n");
                if (d.Entities == 0) { sb.Append("EMPTY DXF: the file has no geometry.\n"); bad = true; }
                else if (d.HasExtents)
                {
                    double dw = d.MaxX - d.MinX, dh = d.MaxY - d.MinY; sb.Append("Extents: " + Measure.N(dw) + " x " + Measure.N(dh) + " drawing units, from (" + Measure.N(d.MinX) + ", " + Measure.N(d.MinY) + ").\n");
                    if (expectDims != null)
                    {
                        double big = Math.Max(dw, dh), small = Math.Min(dw, dh); double k = d.Units == 1 ? 25.4 : 1.0;
                        bool match = Math.Abs(big * k - expectDims[0]) < 0.01 + expectDims[0] * 1e-4 && Math.Abs(small * k - expectDims[1]) < 0.01 + expectDims[1] * 1e-4;
                        sb.Append((match ? "MATCH 1:1 with the model (" : "MISMATCH with the model (") + expect + ")" + (d.Units == 1 ? "; the DXF is in inches" : "") + ".\n"); if (!match) bad = true;
                    }
                }
            }
            else if (ext == "step" || ext == "stp")
            {
                int solids = 0, faces = 0; foreach (string line in File.ReadLines(local)) { if (line.IndexOf("MANIFOLD_SOLID_BREP", StringComparison.Ordinal) >= 0) solids++; if (line.IndexOf("ADVANCED_FACE", StringComparison.Ordinal) >= 0) faces++; }
                sb.Append("STEP check: " + solids + " solid(s), " + faces + " faces in the file; the model has " + snap.SolidBodies + " solid bodies and " + snap.Faces + " faces.\n");
                if (type == 1 && solids != snap.SolidBodies) { sb.Append("SOLID COUNT DIFFERS from the model.\n"); bad = true; }
                if (expBox != null)
                {
                    string units; int nv; double[] vb = ExStepVertexBox(local, out units, out nv);
                    if (vb == null) sb.Append("STEP vertices: none found (" + units + ").\n");
                    else
                    {
                        bool outside = false, equal = true;
                        for (int i = 0; i < 3; i++)
                        {
                            double tol = 0.01 + 1e-4 * Math.Abs(expBox[i + 3] - expBox[i]);
                            if (vb[i] < expBox[i] - tol || vb[i + 3] > expBox[i + 3] + tol) outside = true;
                            if (Math.Abs(vb[i] - expBox[i]) > tol || Math.Abs(vb[i + 3] - expBox[i + 3]) > tol) equal = false;
                        }
                        sb.Append("STEP vertices: " + ExRange(vb) + " mm (" + nv + " vertices, file in " + units + "); the bodies in " + frameName + ": " + ExRange(expBox) + ": " +
                            (outside ? "MISMATCH, the file is not in " + frameName : equal ? "MATCH" : "inside (curved faces have no vertex at their extremes)") + ".\n");
                        if (outside) bad = true;
                    }
                }
                if (A.B(a, "verify_reimport", false))
                {
                    // Import a uniquely named copy, so the imported document can never share a title with the model (or any open document)
                    // and CloseDoc, which closes by title and discards changes, cannot hit the wrong one.
                    int err = 0; IModelDoc2 imp = null; string srcTitle = doc.GetTitle();
                    string probe = Path.Combine(stage, "__reimport_" + Guid.NewGuid().ToString("N") + Path.GetExtension(local)); File.Copy(local, probe, true);
                    try { imp = app.LoadFile4(probe, "r", null, ref err) as IModelDoc2; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; sb.Append("Re-import failed: " + Sw.Describe(e) + "\n"); }
                    if (imp != null)
                    {
                        Snap s2 = Measure.Take(imp); string t2 = imp.GetTitle();
                        double[] impCen; double[] impBox = expBox != null ? ExFrameBox(imp, ExIdentity(), out impCen) : null;
                        if (!object.ReferenceEquals(imp, doc) && !string.Equals(t2, srcTitle, StringComparison.OrdinalIgnoreCase)) app.CloseDoc(t2);
                        else sb.Append("The re-imported copy has the same title as the model (" + t2 + "), so it was left open; close the imported one by hand.\n");
                        int e2 = Session.Activate(app, srcTitle); IModelDoc2 back = app.ActiveDoc as IModelDoc2;
                        if (back == null || !(object.ReferenceEquals(back, doc) || back.GetTitle() == srcTitle)) sb.Append("WARNING: " + srcTitle + " is not the active document after the re-import check" + Session.ActivateNote(e2) + "; check sw_status.\n");
                        else { try { doc.ClearSelection2(true); doc.GraphicsRedraw2(); } catch { } }
                        double rel = snap.Volume == 0 ? 0 : Math.Abs(s2.Volume - snap.Volume) / snap.Volume; bool m = rel < 1e-5;
                        sb.Append("Re-import: volume " + Measure.N(s2.Volume) + " mm3 against " + Measure.N(snap.Volume) + " in the model, " + s2.SolidBodies + " solid bodies: " + (m ? "MATCH" : "MISMATCH") + ".\n"); if (!m) bad = true;
                        if (impBox != null)
                        {
                            bool same = true;
                            for (int i = 0; i < 6; i++) { double tol = 0.01 + 1e-4 * Math.Abs(expBox[i % 3 + 3] - expBox[i % 3]); if (Math.Abs(impBox[i] - expBox[i]) > tol) same = false; }
                            sb.Append("Re-import box: " + ExRange(impBox) + " mm; the bodies in " + frameName + ": " + ExRange(expBox) + ": " + (same ? "MATCH" : "MISMATCH") + ".\n"); if (!same) bad = true;
                        }
                    }
                    else if (err != 0) sb.Append("Re-import returned no document (error " + err + ").\n");
                    try { File.Delete(probe); } catch { }
                }
            }
            else if (ext == "stl")
            {
                using (FileStream fs = File.OpenRead(local)) { byte[] head = new byte[84]; if (fs.Read(head, 0, 84) == 84) { uint tris = BitConverter.ToUInt32(head, 80); if (84 + (long)tris * 50 == size) sb.Append("STL check: binary, " + tris + " triangles.\n"); else sb.Append("STL check: text format or unusual header.\n"); } }
                if (expBox != null)
                {
                    long n; double[] cen; double[] mb = null; string why = null;
                    try { mb = ExReadStl(local, out n, out cen); } catch (Exception e) { n = 0; cen = null; why = e.Message; }
                    if (mb == null) sb.Append("STL frame check: the triangles could not be read" + (why != null ? " (" + why + ")" : "") + ".\n");
                    else { string t = ExStlFrameCheck(mb, cen, expBox, expCen, frameName, ref bad); sb.Append(t + "\n"); }
                }
            }
            else if (ext == "pdf") { byte[] hd = new byte[5]; using (FileStream fs = File.OpenRead(local)) fs.Read(hd, 0, 5); if (Encoding.ASCII.GetString(hd) != "%PDF-") { sb.Append("NOT A PDF: header missing.\n"); bad = true; } }
            if (size < 200 && ext != "csv") { sb.Append("File is only " + size + " bytes.\n"); bad = true; }

            if (!string.Equals(Path.GetFullPath(local), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) { File.Copy(local, path, true); File.Delete(local); }
            Session.Created.Add(path);
            ToolResult res = new ToolResult().Text((bad ? "EXPORT WRITTEN BUT FAILED ITS CHECK: " : "Exported ") + path + " (" + size + " bytes) from " + snap.Title + ".\n" + (projectNote ?? "") + sb);
            res.IsError = bad; return res;
        }

        // ---------------------------------------------------------------- named bodies (W4 panel DXFs; F4 bodies in STEP and STL)
        // bodies names the bodies to export, each by the feature that made it (a panel's name, P46) or by the body's present name;
        // per_body writes one file per body, <file name>-<body>.<ext> (with no bodies named: every body). A face DXF is always one
        // body's: the outline of its face on CUT, the holes that open on that face on DRILL_<diameter>_D<depth>, the holes the face
        // cannot show in <file>.holes.csv, and the same 1:1 check as a plain face DXF. A STEP or STL holds the named bodies only.
        static string ExBodyFile(string path, string body)
        {
            StringBuilder b = new StringBuilder(); char[] badChars = Path.GetInvalidFileNameChars();
            foreach (char c in body) b.Append(Array.IndexOf(badChars, c) >= 0 ? '_' : c);
            return Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "-" + b.ToString().Trim() + Path.GetExtension(path));
        }

        static string ExWriteRefusal(string file, bool overwrite)
        {
            if (!File.Exists(file)) return null;
            if (!overwrite) return "File exists: " + file + ". Pass overwrite true or use another name.";
            if (!Session.Created.Contains(file) && !Session.InWorkDir(file)) return "File exists and was not written by this server: " + file + ". sw_export only replaces files it wrote itself or files in " + Session.WorkDir + ". Nothing was written; choose another name.";
            return null;
        }

        static ToolResult ExportBodies(Dictionary<string, object> a, IModelDoc2 doc, int type, string path, string ext, List<string> names, bool perBody,
            bool csApplies, string csName, double[] csAxes, string projectNote)
        {
            bool dxf = ext == "dxf", solid = ext == "step" || ext == "stp" || ext == "stl";
            if (type != 1) return ToolResult.Error("bodies and per_body are for a part; the active document is a " + Measure.TypeName(type) + ". Nothing was written.");
            if (!dxf && !solid) return ToolResult.Error("bodies and per_body are for .step, .stl and face .dxf files, not ." + ext + ". Nothing was written.");
            string mode = A.S(a, "dxf_mode", "auto");
            if (dxf && mode != "auto" && mode != "face") return ToolResult.Error("bodies and per_body go with dxf_mode face (a body's outline and its holes), not " + mode + ". Nothing was written.");
            string model = doc.GetPathName();
            if (dxf && model == "") return ToolResult.Error("DXF export from a part needs the part saved to disk first (sw_session save_as).");
            double[] normal = dxf ? A.Doubles(a, "dxf_normal") : null;
            List<CutPanel> all = CutList.Read(doc, normal), pick = new List<CutPanel>();
            string have = all.Count == 0 ? "none" : string.Join(", ", all.Select(x => "'" + x.Name + "'").ToArray());
            if (all.Count == 0) return ToolResult.Error(SwLib.Cab.DocName(doc) + " has no solid body. Nothing was written.");
            if (names.Count == 0) pick.AddRange(all);
            else foreach (string n in names)
            {
                CutPanel p = CutList.Find(all, n);
                if (p == null) return ToolResult.Error("The part has no body '" + n + "'. Its bodies, each named by the feature that made it: " + have + ". Nothing was written.");
                if (pick.Contains(p)) return ToolResult.Error("bodies names '" + p.Name + "' twice. Nothing was written.");
                pick.Add(p);
            }
            bool each = dxf ? (perBody || pick.Count > 1) : perBody;
            List<string> files = new List<string>();
            if (each) foreach (CutPanel p in pick) files.Add(ExBodyFile(path, p.Name)); else files.Add(path);
            bool overwrite = A.B(a, "overwrite", false);
            string dir = Path.GetDirectoryName(path); if (!Directory.Exists(dir)) return ToolResult.Error("Folder does not exist: " + dir);
            string notInRoots = HostConfig.WriteRootRefusal(path); if (notInRoots != null) return ToolResult.Error(notInRoots);
            foreach (string f in files)
            {
                string no = ExWriteRefusal(f, overwrite) ?? (dxf ? ExWriteRefusal(Path.ChangeExtension(f, null) + ".holes.csv", overwrite) : null);
                if (no != null) return ToolResult.Error(no);
            }
            string stage = Path.Combine(Path.GetTempPath(), "sw-mcp-export"); Directory.CreateDirectory(stage);
            StringBuilder sb = new StringBuilder(); bool bad = false; int written = 0; List<string> failed = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                List<CutPanel> group = each ? new List<CutPanel> { pick[i] } : pick;
                string target = files[i], local = Path.Combine(stage, Path.GetFileName(target)), side = null; if (File.Exists(local)) File.Delete(local);
                StringBuilder fb = new StringBuilder(); bool fbad = false, ok;
                try { ok = dxf ? ExPanelDxf(doc, model, group[0], local, fb, ref fbad, out side) : ExBodiesSolid(doc, ext, group, local, csApplies, csName, csAxes, fb, ref fbad); }
                finally { try { doc.ClearSelection2(true); } catch { } }
                string label = string.Join(", ", group.Select(x => x.Name).ToArray());
                if (!ok || !File.Exists(local)) { failed.Add(target); sb.Append("NOT WRITTEN: " + target + " (" + label + "): SOLIDWORKS returned " + ok + ". " + Sw.BlockingText() + "\n" + fb); bad = true; continue; }
                long size = new FileInfo(local).Length; if (size < 200) { fb.Append("File is only " + size + " bytes.\n"); fbad = true; }
                if (!string.Equals(Path.GetFullPath(local), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) { File.Copy(local, target, true); File.Delete(local); }
                Session.Created.Add(target); written++;
                if (side != null)
                {
                    string sideTarget = Path.ChangeExtension(target, null) + ".holes.csv";
                    if (!string.Equals(Path.GetFullPath(side), Path.GetFullPath(sideTarget), StringComparison.OrdinalIgnoreCase)) { File.Copy(side, sideTarget, true); File.Delete(side); }
                    Session.Created.Add(sideTarget);
                }
                sb.Append((fbad ? "EXPORT WRITTEN BUT FAILED ITS CHECK: " : "Exported ") + target + " (" + size + " bytes), " + (group.Count == 1 ? "body '" + label + "'" : group.Count + " bodies (" + label + ")") + " of " + SwLib.Cab.DocName(doc) + ".\n" + fb);
                if (fbad) bad = true;
            }
            ToolResult res = new ToolResult().Text((files.Count > 1 ? written + " of " + files.Count + " files written" + (bad ? ", NOT ALL PASSED THEIR CHECKS" : ", every check passed") + ".\n" : "") + (projectNote ?? "") + sb);
            res.IsError = bad; return res;
        }

        // One panel's face as a DXF with its layers and its holes file; false when SOLIDWORKS wrote nothing.
        static bool ExPanelDxf(IModelDoc2 doc, string model, CutPanel p, string local, StringBuilder sb, ref bool bad, out string sidecar)
        {
            sidecar = null;
            if (p.Problem != null || p.Face == null) { sb.Append("Body '" + p.Name + "' has no face to export (" + (p.Problem ?? "no planar face") + ").\n"); return false; }
            doc.ClearSelection2(true); ((IEntity)p.Face).Select4(false, null);
            bool ok = ((IPartDoc)doc).ExportToDWG2(local, model, 2, true, null, false, false, 0, null); doc.ClearSelection2(true);
            if (!ok || !File.Exists(local)) return false;
            sb.Append("Mode: outline of body '" + p.Name + "', its planar face of " + Measure.N(p.Face.GetArea() * 1e6) + " mm2 with normal (" + Measure.N(p.N[0]) + ", " + Measure.N(p.N[1]) + ", " + Measure.N(p.N[2]) + "); the body is " +
                CutList.F(p.L) + " x " + CutList.F(p.W) + " x " + CutList.F(p.T) + " mm.\n");
            DxfInfo d = DxfInfo.Read(local); List<string> c = new List<string>(); foreach (KeyValuePair<string, int> kv in d.Counts) c.Add(kv.Value + " " + kv.Key);
            sb.Append("DXF check: " + d.Entities + " entities (" + string.Join(", ", c.ToArray()) + "), " + d.UnitName + ".\n");
            if (d.Texts.Count > 0) sb.Append("TEXT IN THE DXF (" + d.Texts.Count + "): " + string.Join(" | ", d.Texts.ToArray()) + ". This is the licence watermark SOLIDWORKS adds on this seat; it sits outside the part outline (not counted in the extents) and CAM software will see it as geometry to cut unless it is removed there.\n");
            if (d.Entities == 0) { sb.Append("EMPTY DXF: the file has no geometry.\n"); bad = true; return true; }
            if (d.HasExtents)
            {
                double dw = d.MaxX - d.MinX, dh = d.MaxY - d.MinY; sb.Append("Extents: " + Measure.N(dw) + " x " + Measure.N(dh) + " drawing units, from (" + Measure.N(d.MinX) + ", " + Measure.N(d.MinY) + ").\n");
                double big = Math.Max(dw, dh), small = Math.Min(dw, dh), k = d.Units == 1 ? 25.4 : 1.0, eb = Math.Max(p.L, p.W), es = Math.Min(p.L, p.W);
                bool match = Math.Abs(big * k - eb) < 0.01 + eb * 1e-4 && Math.Abs(small * k - es) < 0.01 + es * 1e-4;
                sb.Append((match ? "MATCH 1:1 with the model (" : "MISMATCH with the model (") + "body '" + p.Name + "' " + CutList.F(eb) + " x " + CutList.F(es) + " mm)" + (d.Units == 1 ? "; the DXF is in inches" : "") + ".\n"); if (!match) bad = true;
            }
            sb.Append(PanelDxf.Layer(local, p, d, ref bad));
            string side = Path.ChangeExtension(local, null) + ".holes.csv"; if (File.Exists(side)) File.Delete(side);
            int rest = CutList.HolesCsv(p, side);
            if (rest > 0) { sidecar = side; sb.Append("Holes the face cannot show: " + rest + " (edge bores, holes from the other face) listed in " + Path.GetFileName(side) + " beside the DXF (where each opens, its axis, diameter, depth and entry face).\n"); }
            else sb.Append(p.Holes.Count == 0 ? "The body has no holes: no .holes.csv.\n" : "Every hole of the body opens on this face: no .holes.csv.\n");
            if (p.UnreadCylinders > 0) sb.Append("NOTE: " + p.UnreadCylinders + " closed cylindrical face(s) were not read as holes (no opening in a planar face square to the axis); check them by hand.\n");
            return true;
        }

        // The bodies' box along the frame's axes in mm (exact: extreme points).
        static double[] ExBodiesBox(List<CutPanel> group, double[] ax)
        {
            double[] box = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            foreach (CutPanel p in group)
                for (int i = 0; i < 3; i++)
                    for (int s = 0; s < 2; s++)
                    {
                        double sg = s == 0 ? -1 : 1, x, y, z;
                        if (!p.Body.GetExtremePoint(sg * ax[3 * i], sg * ax[3 * i + 1], sg * ax[3 * i + 2], out x, out y, out z)) return null;
                        double v = ExCoord(x * 1000, y * 1000, z * 1000, ax, i);
                        if (s == 0) { if (v < box[i]) box[i] = v; } else if (v > box[i + 3]) box[i + 3] = v;
                    }
            return box;
        }

        // The named bodies in one STEP or STL: they are selected, and SaveAs3 writes the selection (checked: the solid count of a STEP,
        // the box of either against the bodies' own). false when SOLIDWORKS wrote nothing.
        static bool ExBodiesSolid(IModelDoc2 doc, string ext, List<CutPanel> group, string local, bool csApplies, string csName, double[] csAxes, StringBuilder sb, ref bool bad)
        {
            bool ok = false; List<KeyValuePair<int, string>> changed = new List<KeyValuePair<int, string>>(); bool wasDirty = doc.GetSaveFlag();
            try
            {
                if (csApplies)
                {
                    string set = ExSetExportCs(doc, csName ?? "", changed);
                    if (set == null) { sb.Append("SOLIDWORKS did not take '" + (csName ?? "") + "' as the document's export coordinate system.\n"); return false; }
                    sb.Append("Coordinate system: " + (csName != null ? csName + " (" + ExCsText(csAxes) + ")" : "model") + (set != "" ? "; " + set : "") + ".\n");
                }
                doc.ClearSelection2(true); int sel = 0;
                foreach (CutPanel p in group) if (p.Body.Select2(true, null)) sel++;
                if (sel != group.Count) { sb.Append("Only " + sel + " of " + group.Count + " bodies could be selected.\n"); return false; }
                int err = 0, warn = 0; ok = doc.Extension.SaveAs3(local, 0, 1 | 2, null, null, ref err, ref warn);
                if (err != 0 || warn != 0) sb.Append("SaveAs3 errors=" + err + " warnings=" + warn + ".\n");
            }
            finally
            {
                try { doc.ClearSelection2(true); } catch { }
                string back = ExRestoreExportCs(doc, changed); if (back != null) sb.Append(back + "\n");
                try { if (changed.Count > 0 && !wasDirty && doc.GetSaveFlag()) sb.Append("Setting the export option marked the document as changed; the model itself did not change.\n"); } catch { }
            }
            if (!ok || !File.Exists(local)) return false;
            double[] frame = csAxes ?? ExIdentity(); string frameName = csName ?? "model axes"; double[] exp = ExBodiesBox(group, frame);
            if (ext == "stl")
            {
                long n = 0; double[] cen; double[] mb = null; string why = null;
                try { mb = ExReadStl(local, out n, out cen); } catch (Exception e) { why = e.Message; }
                if (mb == null || exp == null) { sb.Append("STL check: the triangles or the bodies' box could not be read" + (why != null ? " (" + why + ")" : "") + ".\n"); return true; }
                // the file's unit: the one that brings its largest size onto the bodies'
                double[] ks = { 1, 25.4, 1000, 10 }; string[] kn = { "mm", "inches", "metres", "cm" }; int best = 0; double bestErr = double.MaxValue, emax = 0, mmax = 0;
                for (int i = 0; i < 3; i++) { emax = Math.Max(emax, exp[i + 3] - exp[i]); mmax = Math.Max(mmax, mb[i + 3] - mb[i]); }
                for (int q = 0; q < ks.Length; q++) { double er = Math.Abs(mmax * ks[q] - emax); if (er < bestErr) { bestErr = er; best = q; } }
                bool same = true; for (int i = 0; i < 6; i++) if (Math.Abs(mb[i] * ks[best] - exp[i]) > 0.05 + 1e-3 * emax) same = false;
                sb.Append("STL check: " + n + " triangles in " + kn[best] + ", box " + ExRange(new double[] { mb[0] * ks[best], mb[1] * ks[best], mb[2] * ks[best], mb[3] * ks[best], mb[4] * ks[best], mb[5] * ks[best] }) +
                    " mm; the named bodies in " + frameName + ": " + ExRange(exp) + ": " + (same ? "MATCH (the named bodies only)" : "MISMATCH: the file does not hold exactly the named bodies in " + frameName) + ".\n");
                if (!same) bad = true;
            }
            else
            {
                int solids = 0, faces = 0; foreach (string line in File.ReadLines(local)) { if (line.IndexOf("MANIFOLD_SOLID_BREP", StringComparison.Ordinal) >= 0) solids++; if (line.IndexOf("ADVANCED_FACE", StringComparison.Ordinal) >= 0) faces++; }
                int want = group.Sum(x => x.Faces);
                sb.Append("STEP check: " + solids + " solid(s), " + faces + " faces in the file; " + group.Count + " bod" + (group.Count == 1 ? "y was" : "ies were") + " named, with " + want + " faces.\n");
                if (solids != group.Count) { sb.Append("SOLID COUNT DIFFERS from the named bodies: SOLIDWORKS did not export the selection alone.\n"); bad = true; }
                if (exp != null)
                {
                    string units; int nv; double[] vb = ExStepVertexBox(local, out units, out nv);
                    if (vb == null) sb.Append("STEP vertices: none found (" + units + ").\n");
                    else
                    {
                        bool outside = false;
                        for (int i = 0; i < 3; i++) { double tol = 0.01 + 1e-4 * Math.Abs(exp[i + 3] - exp[i]); if (vb[i] < exp[i] - tol || vb[i + 3] > exp[i + 3] + tol) outside = true; }
                        sb.Append("STEP vertices: " + ExRange(vb) + " mm (" + nv + " vertices, file in " + units + "); the named bodies in " + frameName + ": " + ExRange(exp) + ": " + (outside ? "MISMATCH, the file holds more than the named bodies or is not in " + frameName : "MATCH") + ".\n");
                        if (outside) bad = true;
                    }
                }
            }
            return true;
        }

        // ---------------------------------------------------------------- coordinate systems (F3, probe P26)
        // swUserPreferenceStringValue_e: swFileSaveAsCoordinateSystem 16, swExportOutputCoordinateSystem 134. Both are set at document
        // level for the export and put back after it (which of them SOLIDWORKS reads is what P26 finds out).
        const int ExCsPref16 = 16, ExCsPref134 = 134;

        static List<string> ExCoordSystems(IModelDoc2 doc)
        {
            List<string> r = new List<string>(); IFeature f = doc.FirstFeature() as IFeature;
            while (f != null)
            {
                try { if (f.GetTypeName2() == "CoordSys") r.Add(f.Name); } catch { }
                IFeature s = f.GetFirstSubFeature() as IFeature;
                while (s != null) { try { if (s.GetTypeName2() == "CoordSys") r.Add(s.Name); } catch { } s = s.GetNextSubFeature() as IFeature; }
                f = f.GetNextFeature() as IFeature;
            }
            return r;
        }

        // A coordinate system's axes in model coordinates: [0..2] X, [3..5] Y, [6..8] Z, [9..11] its origin in mm; the rows of
        // GetCoordinateSystemTransformByName's matrix, read as IRefPlane.Transform is (lib/Part.cs Axes reads it the same way).
        static double[] ExCsAxes(IModelDoc2 doc, string name)
        {
            MathTransform t = null; try { t = doc.Extension.GetCoordinateSystemTransformByName(name) as MathTransform; } catch { }
            double[] d = t == null ? null : t.ArrayData as double[]; if (d == null || d.Length < 12) return null;
            double[] r = new double[12]; Array.Copy(d, r, 12); for (int i = 9; i < 12; i++) r[i] *= 1000.0; return r;
        }
        static double[] ExIdentity() { return new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 }; }

        static string ExN(double v) { double r = Math.Round(v, 4); if (r == 0) r = 0; return Measure.N(r); }
        static string ExAxisName(double x, double y, double z)
        {
            double[] v = { x, y, z }; string[] n = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(v[i]) - 1) < 1e-9) return (v[i] > 0 ? "+" : "-") + n[i];
            return "(" + ExN(x) + ", " + ExN(y) + ", " + ExN(z) + ")";
        }
        static string ExCsText(double[] ax)
        {
            return "X = model " + ExAxisName(ax[0], ax[1], ax[2]) + ", Y = model " + ExAxisName(ax[3], ax[4], ax[5]) + ", Z = model " + ExAxisName(ax[6], ax[7], ax[8]) +
                ", origin (" + ExN(ax[9]) + ", " + ExN(ax[10]) + ", " + ExN(ax[11]) + ") mm";
        }
        static string ExRange(double[] b) { return "X " + ExN(b[0]) + ".." + ExN(b[3]) + ", Y " + ExN(b[1]) + ".." + ExN(b[4]) + ", Z " + ExN(b[2]) + ".." + ExN(b[5]); }

        static string ExDocPref(IModelDoc2 doc, int id)
        {
            try { string v = doc.Extension.GetUserPreferenceString(id, 0); return "'" + (v ?? "") + "'"; } catch (Exception e) { return "(unreadable: " + e.Message + ")"; }
        }
        static bool ExSameCs(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim();
            if (string.Equals(a, "default", StringComparison.OrdinalIgnoreCase)) a = ""; if (string.Equals(b, "default", StringComparison.OrdinalIgnoreCase)) b = "";
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // Points the document's export options at target ("" = model coordinates). Records each option it changed, with its old value,
        // in changed (put back by ExRestoreExportCs). Returns null when target is a name and no option took it; else a note ("" when
        // nothing had to change).
        static string ExSetExportCs(IModelDoc2 doc, string target, List<KeyValuePair<int, string>> changed)
        {
            int took = 0; List<string> set = new List<string>(), still = new List<string>();
            foreach (int id in new int[] { ExCsPref134, ExCsPref16 })
            {
                string old; try { old = doc.Extension.GetUserPreferenceString(id, 0); } catch { old = null; }
                if (old != null && ExSameCs(old, target)) { took++; continue; }
                bool ok = false; try { ok = doc.Extension.SetUserPreferenceString(id, 0, target); } catch { }
                if (!ok) { if (old != null && old.Trim() != "") still.Add(id + " = '" + old + "'"); continue; }
                changed.Add(new KeyValuePair<int, string>(id, old ?? ""));
                string now; try { now = doc.Extension.GetUserPreferenceString(id, 0); } catch { now = null; }
                if (now == null || ExSameCs(now, target)) { took++; set.Add(id.ToString(CultureInfo.InvariantCulture)); }
                else if (now.Trim() != "") still.Add(id + " = '" + now + "'");
            }
            if (target != "" && took == 0) return null;
            string note = set.Count == 0 ? "" : "document export option" + (set.Count > 1 ? "s " : " ") + string.Join(" and ", set.ToArray()) + " set for this export and put back after it";
            if (target == "" && still.Count > 0) note += (note != "" ? "; " : "") + "WARNING: the document's export option " + string.Join(", ", still.ToArray()) + " could not be cleared, so the file may be in that coordinate system";
            return note;
        }

        static string ExRestoreExportCs(IModelDoc2 doc, List<KeyValuePair<int, string>> changed)
        {
            List<string> left = new List<string>();
            for (int i = changed.Count - 1; i >= 0; i--)
            {
                int id = changed[i].Key; string old = changed[i].Value;
                try { doc.Extension.SetUserPreferenceString(id, 0, old); } catch { }
                string now; try { now = doc.Extension.GetUserPreferenceString(id, 0); } catch { now = null; }
                if (now != null && !ExSameCs(now, old)) left.Add(id + " (wanted '" + old + "', reads '" + now + "')");
            }
            return left.Count == 0 ? null : "WARNING: the document's export coordinate system option " + string.Join(", ", left.ToArray()) + " could not be put back.";
        }

        static double ExCoord(double x, double y, double z, double[] ax, int i) { return (x - ax[9]) * ax[3 * i] + (y - ax[10]) * ax[3 * i + 1] + (z - ax[11]) * ax[3 * i + 2]; }

        // The solid bodies of a part in a frame (ax as ExCsAxes): the exact box from each body's extreme points along the frame's axes
        // (its GetBodyBox corners when that is refused), and the volume centroid. mm. Null when the part has no solid body.
        static double[] ExFrameBox(IModelDoc2 doc, double[] ax, out double[] centroid)
        {
            centroid = null; object[] bodies = null;
            try { IPartDoc p = doc as IPartDoc; if (p != null) bodies = p.GetBodies2(0, true) as object[]; } catch { }
            if (bodies == null || bodies.Length == 0) return null;
            double[] box = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            double vol = 0, cx = 0, cy = 0, cz = 0;
            foreach (object bo in bodies)
            {
                IBody2 b = (IBody2)bo; double[] e = new double[6]; bool exact = true;
                for (int i = 0; i < 3 && exact; i++)
                    for (int s = 0; s < 2 && exact; s++)
                    {
                        double sg = s == 0 ? -1 : 1, x, y, z; bool got;
                        try { got = b.GetExtremePoint(sg * ax[3 * i], sg * ax[3 * i + 1], sg * ax[3 * i + 2], out x, out y, out z); } catch { got = false; x = y = z = 0; }
                        if (!got) { exact = false; break; }
                        e[s == 0 ? i : i + 3] = ExCoord(x * 1000, y * 1000, z * 1000, ax, i);
                    }
                if (!exact)
                {
                    double[] bb = null; try { bb = b.GetBodyBox() as double[]; } catch { }
                    if (bb == null || bb.Length < 6) continue;
                    for (int i = 0; i < 3; i++) { e[i] = double.MaxValue; e[i + 3] = double.MinValue; }
                    for (int c = 0; c < 8; c++)
                    {
                        double x = (c & 1) == 0 ? bb[0] : bb[3], y = (c & 2) == 0 ? bb[1] : bb[4], z = (c & 4) == 0 ? bb[2] : bb[5];
                        for (int i = 0; i < 3; i++) { double v = ExCoord(x * 1000, y * 1000, z * 1000, ax, i); if (v < e[i]) e[i] = v; if (v > e[i + 3]) e[i + 3] = v; }
                    }
                }
                for (int i = 0; i < 3; i++) { if (e[i] < box[i]) box[i] = e[i]; if (e[i + 3] > box[i + 3]) box[i + 3] = e[i + 3]; }
                double[] mp = null; try { mp = b.GetMassProperties(1.0) as double[]; } catch { }
                if (mp != null && mp.Length > 3 && mp[3] > 0) { vol += mp[3]; cx += mp[3] * mp[0] * 1000; cy += mp[3] * mp[1] * 1000; cz += mp[3] * mp[2] * 1000; }
            }
            if (box[0] > box[3]) return null;
            if (vol > 0) centroid = new double[] { ExCoord(cx / vol, cy / vol, cz / vol, ax, 0), ExCoord(cx / vol, cy / vol, cz / vol, ax, 1), ExCoord(cx / vol, cy / vol, cz / vol, ax, 2) };
            return box;
        }

        // An STL's box and volume centroid, in the file's units; binary or text.
        static double[] ExReadStl(string path, out long tris, out double[] centroid)
        {
            tris = 0; centroid = null; long count = 0; // an anonymous method cannot write an out parameter
            double[] box = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            double vol = 0, cx = 0, cy = 0, cz = 0;
            long size = new FileInfo(path).Length; uint n = 0;
            using (FileStream fs = File.OpenRead(path)) { byte[] head = new byte[84]; if (fs.Read(head, 0, 84) == 84) n = BitConverter.ToUInt32(head, 80); }
            List<double[]> tri = new List<double[]>(3);
            Action<double[]> add = delegate(double[] p)
            {
                for (int i = 0; i < 3; i++) { if (p[i] < box[i]) box[i] = p[i]; if (p[i] > box[i + 3]) box[i + 3] = p[i]; }
                tri.Add(p);
                if (tri.Count == 3)
                {
                    double[] a = tri[0], b = tri[1], c = tri[2]; tri.Clear(); count++;
                    double v = (a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6.0;
                    vol += v; cx += v * (a[0] + b[0] + c[0]) / 4; cy += v * (a[1] + b[1] + c[1]) / 4; cz += v * (a[2] + b[2] + c[2]) / 4;
                }
            };
            if (84 + (long)n * 50 == size)
            {
                using (BinaryReader r = new BinaryReader(File.OpenRead(path)))
                {
                    r.ReadBytes(84);
                    for (long k = 0; k < n; k++)
                    {
                        r.ReadBytes(12); // normal
                        for (int j = 0; j < 3; j++) add(new double[] { r.ReadSingle(), r.ReadSingle(), r.ReadSingle() });
                        r.ReadBytes(2);
                    }
                }
            }
            else
            {
                foreach (string line in File.ReadLines(path))
                {
                    string t = line.Trim(); if (!t.StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
                    string[] p = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 4) continue;
                    add(new double[] { double.Parse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture) });
                }
            }
            tris = count; if (count == 0) return null;
            if (Math.Abs(vol) > 1e-12) centroid = new double[] { cx / vol, cy / vol, cz / vol };
            return box;
        }

        // Compares an STL with the bodies in the frame it should be in: the size along each axis (the file's unit found by the best
        // fit; SOLIDWORKS may move an STL into positive space, so positions are not compared) and where the volume centroid sits in
        // the box along each axis, which tells an axis that came out reversed unless the part is symmetric along it.
        static string ExStlFrameCheck(double[] mb, double[] cen, double[] expBox, double[] expCen, string frameName, ref bool bad)
        {
            double[] es = new double[3], ms = new double[3];
            for (int i = 0; i < 3; i++) { es[i] = expBox[i + 3] - expBox[i]; ms[i] = mb[i + 3] - mb[i]; }
            double emax = es.Max(), mmax = ms.Max();
            if (!(emax > 0) || !(mmax > 0)) return "STL frame check: nothing to compare.";
            double[] ks = { 1, 25.4, 1000, 10 }; string[] kn = { "mm", "inches", "metres", "cm" }; int best = 0; double bestErr = double.MaxValue;
            for (int j = 0; j < ks.Length; j++) { double e = Math.Abs(Math.Log(mmax * ks[j] / emax)); if (e < bestErr) { bestErr = e; best = j; } }
            double k = ks[best]; bool sizeOk = true;
            for (int i = 0; i < 3; i++) if (Math.Abs(ms[i] * k - es[i]) > 0.1 + 0.005 * es[i]) sizeOk = false;
            string t = "STL frame check (" + frameName + (best != 0 ? ", file in " + kn[best] : "") + "): size " + ExN(ms[0] * k) + " x " + ExN(ms[1] * k) + " x " + ExN(ms[2] * k) +
                " mm along X, Y, Z, the bodies " + ExN(es[0]) + " x " + ExN(es[1]) + " x " + ExN(es[2]) + ": " + (sizeOk ? "MATCH" : "MISMATCH");
            if (!sizeOk) bad = true;
            if (cen != null && expCen != null)
            {
                double[] fm = new double[3], fe = new double[3]; bool cOk = true; List<string> sym = new List<string>(); string[] an = { "X", "Y", "Z" };
                for (int i = 0; i < 3; i++)
                {
                    fm[i] = ms[i] > 1e-12 ? (cen[i] - mb[i]) / ms[i] : 0.5; fe[i] = es[i] > 1e-12 ? (expCen[i] - expBox[i]) / es[i] : 0.5;
                    if (Math.Abs(fe[i] - 0.5) < 0.01) sym.Add(an[i]);
                    if (Math.Abs(fm[i] - fe[i]) > 0.02) cOk = false;
                }
                t += "; centroid at " + ExN(fm[0]) + ", " + ExN(fm[1]) + ", " + ExN(fm[2]) + " of the box along X, Y, Z, the bodies " + ExN(fe[0]) + ", " + ExN(fe[1]) + ", " + ExN(fe[2]) + ": " + (cOk ? "MATCH" : "MISMATCH") +
                    (sym.Count > 0 ? " (symmetric along " + string.Join(", ", sym.ToArray()) + ": a reversed axis there cannot be told from the file)" : "");
                if (!cOk) bad = true;
            }
            return t + ".";
        }

        // The box of a STEP file's vertices (VERTEX_POINT -> CARTESIAN_POINT), in mm, and the file's length unit.
        static double[] ExStepVertexBox(string path, out string units, out int count)
        {
            string text = File.ReadAllText(path); double k = 1; count = 0;
            if (Regex.IsMatch(text, @"CONVERSION_BASED_UNIT\s*\(\s*'INCH'", RegexOptions.IgnoreCase)) { k = 25.4; units = "inches"; }
            else if (Regex.IsMatch(text, @"SI_UNIT\s*\(\s*\.MILLI\.\s*,\s*\.METRE\.\s*\)")) units = "mm";
            else if (Regex.IsMatch(text, @"SI_UNIT\s*\(\s*\.CENTI\.\s*,\s*\.METRE\.\s*\)")) { k = 10; units = "cm"; }
            else if (Regex.IsMatch(text, @"SI_UNIT\s*\(\s*\$\s*,\s*\.METRE\.\s*\)")) { k = 1000; units = "metres"; }
            else units = "mm (no length unit found)";
            Dictionary<string, double[]> pts = new Dictionary<string, double[]>();
            foreach (Match m in Regex.Matches(text, @"#(\d+)\s*=\s*CARTESIAN_POINT\s*\(\s*'[^']*'\s*,\s*\(([^)]*)\)"))
            {
                string[] c = m.Groups[2].Value.Split(','); if (c.Length != 3) continue;
                double x, y, z;
                if (double.TryParse(c[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(c[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
                    double.TryParse(c[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out z)) pts[m.Groups[1].Value] = new double[] { x * k, y * k, z * k };
            }
            double[] box = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            foreach (Match m in Regex.Matches(text, @"VERTEX_POINT\s*\(\s*'[^']*'\s*,\s*#(\d+)\s*\)"))
            {
                double[] p; if (!pts.TryGetValue(m.Groups[1].Value, out p)) continue; count++;
                for (int i = 0; i < 3; i++) { if (p[i] < box[i]) box[i] = p[i]; if (p[i] > box[i + 3]) box[i + 3] = p[i]; }
            }
            return count == 0 ? null : box;
        }
    }
}
