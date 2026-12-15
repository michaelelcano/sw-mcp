# P26 (docs/DESIGN.md F3): the print coordinate system. Decides
#   - whether IFeatureManager.InsertCoordinateSystem takes the origin (mark 1), the X direction (mark 2) and the Z direction (mark 8)
#     from a vertex and two reference planes, and which way a plane points as a direction;
#   - what GetCoordinateSystemTransformByName returns: the coordinate system's axes as the rows of the matrix with its origin as the
#     translation (coordinate system -> model, read as IRefPlane.Transform is), or the inverse (model -> coordinate system);
#   - which export option SOLIDWORKS reads for STL and STEP: document option 16 (swFileSaveAsCoordinateSystem), document option
#     134 (swExportOutputCoordinateSystem), or the application-level values; whether setting one marks the document changed, and
#     whether "" puts it back;
#   - whether an STL is moved into positive space, and its unit (the STL toggles and integer options are listed by name).
# Then lib/Part.cs Part.Start ("y" and "z"). Scratch part in <work_dir>\probes (tests/host.py), closed at the end.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP

PART = WORK + r"\p26_print.SLDPRT"

# An L bracket that is not symmetric along any axis but Z: model x 0..60, y 0..40, z 0..20, volume 7680, centroid (19.5, 9.5, 10).
BUILD = r"""
SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60); p.Length(l.Lines[1], "base_t", 4); p.Length(l.Lines[4], "upright_t", 4); p.Length(l.Lines[5], "leg_b", 40);
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.Blind(20));
"""

MEMBERS = r'''
static string PF(double v) { double r = Math.Round(v, 6); if (r == 0) r = 0; return r.ToString("0.######", CultureInfo.InvariantCulture); }
static string PArr(object o) { double[] d = o as double[]; if (d == null) return "null"; return "[" + string.Join(", ", d.Select(x => PF(x)).ToArray()) + "]"; }
static string PBox(double[] b) { return "X " + PF(b[0]) + ".." + PF(b[3]) + ", Y " + PF(b[1]) + ".." + PF(b[4]) + ", Z " + PF(b[2]) + ".." + PF(b[5]); }
static string PS(Func<string> f) { try { string s = f(); return s == null ? "(null)" : "'" + s + "'"; } catch (Exception e) { return "(throws " + e.GetType().Name + ": " + e.Message + ")"; } }
static string PPrefs() {
  return "doc 16 = " + PS(() => doc.Extension.GetUserPreferenceString(16, 0)) + ", doc 134 = " + PS(() => doc.Extension.GetUserPreferenceString(134, 0)) +
    ", app 16 = " + PS(() => app.GetUserPreferenceStringValue(16)) + ", app 134 = " + PS(() => app.GetUserPreferenceStringValue(134)) + ", document changed " + doc.GetSaveFlag();
}
static string POut() { string d = @"WORKDIR"; Directory.CreateDirectory(d); return d; }
static string PStl(string path) {
  long size = new FileInfo(path).Length; uint n = 0;
  using (FileStream fs = File.OpenRead(path)) { byte[] h = new byte[84]; if (fs.Read(h, 0, 84) == 84) n = BitConverter.ToUInt32(h, 80); }
  bool bin = 84 + (long)n * 50 == size; List<double[]> pts = new List<double[]>();
  if (bin) { using (BinaryReader r = new BinaryReader(File.OpenRead(path))) { r.ReadBytes(84); for (long k = 0; k < n; k++) { r.ReadBytes(12); for (int j = 0; j < 3; j++) pts.Add(new double[] { r.ReadSingle(), r.ReadSingle(), r.ReadSingle() }); r.ReadBytes(2); } } }
  else foreach (string line in File.ReadLines(path)) { string t = line.Trim(); if (!t.StartsWith("vertex")) continue; string[] q = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); pts.Add(new double[] { double.Parse(q[1], NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(q[2], NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(q[3], NumberStyles.Float, CultureInfo.InvariantCulture) }); }
  double[] b = { 1e300, 1e300, 1e300, -1e300, -1e300, -1e300 }; double vol = 0, cx = 0, cy = 0, cz = 0; int tris = 0;
  for (int i = 0; i + 2 < pts.Count; i += 3) {
    double[] a = pts[i], c = pts[i + 1], d = pts[i + 2]; tris++;
    foreach (double[] p in new double[][] { a, c, d }) for (int k = 0; k < 3; k++) { if (p[k] < b[k]) b[k] = p[k]; if (p[k] > b[k + 3]) b[k + 3] = p[k]; }
    double v = (a[0] * (c[1] * d[2] - c[2] * d[1]) - a[1] * (c[0] * d[2] - c[2] * d[0]) + a[2] * (c[0] * d[1] - c[1] * d[0])) / 6.0;
    vol += v; cx += v * (a[0] + c[0] + d[0]) / 4; cy += v * (a[1] + c[1] + d[1]) / 4; cz += v * (a[2] + c[2] + d[2]) / 4;
  }
  if (tris == 0) return "no triangles (" + size + " bytes)";
  return (bin ? "binary" : "text") + ", " + tris + " triangles, box " + PBox(b) + " (file units), volume " + PF(vol) + ", centroid (" + PF(cx / vol) + ", " + PF(cy / vol) + ", " + PF(cz / vol) + ")";
}
static string PStep(string path) {
  string text = File.ReadAllText(path);
  string units = System.Text.RegularExpressions.Regex.IsMatch(text, @"CONVERSION_BASED_UNIT\s*\(\s*'INCH'") ? "inch" : System.Text.RegularExpressions.Regex.IsMatch(text, @"SI_UNIT\s*\(\s*\.MILLI\.\s*,\s*\.METRE\.\s*\)") ? "mm" : "other";
  Dictionary<string, double[]> pts = new Dictionary<string, double[]>();
  foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"#(\d+)\s*=\s*CARTESIAN_POINT\s*\(\s*'[^']*'\s*,\s*\(([^)]*)\)")) {
    string[] c = m.Groups[2].Value.Split(','); if (c.Length != 3) continue;
    pts[m.Groups[1].Value] = new double[] { double.Parse(c[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(c[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture), double.Parse(c[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture) };
  }
  double[] b = { 1e300, 1e300, 1e300, -1e300, -1e300, -1e300 }; int n = 0;
  foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"VERTEX_POINT\s*\(\s*'[^']*'\s*,\s*#(\d+)\s*\)")) {
    double[] p; if (!pts.TryGetValue(m.Groups[1].Value, out p)) continue; n++;
    for (int k = 0; k < 3; k++) { if (p[k] < b[k]) b[k] = p[k]; if (p[k] > b[k + 3]) b[k + 3] = p[k]; }
  }
  return units + ", " + n + " vertices, box " + (n > 0 ? PBox(b) : "none") + " (file units)";
}
static string PExp(string tag, string ext) {
  string p = Path.Combine(POut(), "p26_" + tag + "." + ext); if (File.Exists(p)) File.Delete(p);
  int err = 0, warn = 0; bool ok = doc.Extension.SaveAs3(p, 0, 1 | 2, null, null, ref err, ref warn);
  if (!ok || !File.Exists(p)) return tag + "." + ext + ": SaveAs3 " + ok + ", error " + err + ", warning " + warn;
  return tag + "." + ext + ": " + (ext == "stl" ? PStl(p) : PStep(p));
}
static void PEnum(Type t, string part) { foreach (string nm in Enum.GetNames(t)) if (nm.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) print("  " + t.Name + "." + nm + " = " + Convert.ToInt32(Enum.Parse(t, nm))); }
'''
MEMBERS = MEMBERS.replace("WORKDIR", WORK.replace('"', '""'))  # the configured work_dir\probes (common.WORK), not a fixed folder under the profile

# 1. Part.Start through the library, then the raw API: the transform convention and the selection marks.
CS = r"""
print("before: " + PPrefs());
Part.Start();
MathTransform t = doc.Extension.GetCoordinateSystemTransformByName("Print") as MathTransform;
print("Print ArrayData " + PArr(t.ArrayData) + "; read by Part.Axes as rows: " + Part.AxesText(Part.Axes(doc, "Print")));
print("  expected if rows are the axes (coordinate system -> model): [1, 0, 0, 0, 0, -1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0]");

// A coordinate system at the vertex (60, 4, 20) with X from the Top Plane (mark 2) and Z from the Right Plane (mark 8).
IVertex vx = Pick.Vertex(60, 4, 20);
ISelectionMgr sm = (ISelectionMgr)doc.SelectionManager; doc.ClearSelection2(true);
SelectData d1 = sm.CreateSelectData(); d1.Mark = 1;
bool s1 = ((IEntity)vx).Select4(true, d1), s2 = Feat("Top Plane").Select2(true, 2), s3 = Feat("Right Plane").Select2(true, 8);
print("selected vertex " + s1 + " (mark 1), Top Plane " + s2 + " (mark 2), Right Plane " + s3 + " (mark 8); marks read back: " +
    string.Join(", ", Enumerable.Range(1, sm.GetSelectedObjectCount2(-1)).Select(i => sm.GetSelectedObjectMark(i).ToString()).ToArray()));
IFeature cs = doc.FeatureManager.InsertCoordinateSystem(false, false, false) as IFeature; doc.ClearSelection2(true);
if (cs == null) print("InsertCoordinateSystem with a vertex and two planes: NOTHING");
else
{
    cs.Name = "Probe CS"; print("created " + cs.Name + " [" + cs.GetTypeName2() + "]");
    MathTransform pt = doc.Extension.GetCoordinateSystemTransformByName("Probe CS") as MathTransform;
    print("Probe CS ArrayData " + PArr(pt.ArrayData));
    print("  if rows are the axes (coordinate system -> model): [0, 1, 0, 0, 0, 1, 1, 0, 0, 0.06, 0.004, 0.02, 1, ...] (X = Top Plane normal +Y, Z = Right Plane normal +X)");
    print("  if it is model -> coordinate system:               [0, 0, 1, 1, 0, 0, 0, 1, 0, -0.004, -0.02, -0.06, 1, ...]");
    IMathUtility mu = app.GetMathUtility() as IMathUtility;
    foreach (double[] q in new double[][] { new double[] { 0.06, 0.004, 0.02 }, new double[] { 0.061, 0.004, 0.02 }, new double[] { 0.06, 0.005, 0.02 } })
    {
        IMathPoint mp = mu.CreatePoint(q) as IMathPoint;
        MathTransform inv = pt.Inverse() as MathTransform;
        IMathPoint a = mp.MultiplyTransform(pt) as IMathPoint, b = mp.MultiplyTransform(inv) as IMathPoint;
        print("  model point " + PArr(q) + ": * T = " + PArr(a.ArrayData) + ", * T^-1 = " + PArr(b.ArrayData));
    }
    print("  the map that sends the vertex to (0, 0, 0) and model +1 mm X to (0, 0, 0.001) takes model points into the coordinate system");
    print("  definition: " + (cs.GetDefinition() == null ? "null" : "ICoordinateSystemFeatureData " + (cs.GetDefinition() is ICoordinateSystemFeatureData)));
}

print("enums:");
PEnum(typeof(swUserPreferenceStringValue_e), "Coord");
PEnum(typeof(swUserPreferenceToggle_e), "STL");
PEnum(typeof(swUserPreferenceToggle_e), "3MF");
PEnum(typeof(swUserPreferenceIntegerValue_e), "STL");
PEnum(typeof(swUserPreferenceIntegerValue_e), "ExportUnit");
foreach (string nm in Enum.GetNames(typeof(swUserPreferenceToggle_e))) if (nm.IndexOf("STL", StringComparison.OrdinalIgnoreCase) >= 0) { int v = Convert.ToInt32(Enum.Parse(typeof(swUserPreferenceToggle_e), nm)); print("  app toggle " + nm + " = " + PS(() => app.GetUserPreferenceToggle(v).ToString())); }
print("after: " + PPrefs());
"""

# 2. Which option the STL and STEP writers read. Each variant sets one option, exports, and puts every option back to what it was.
EXPORTS = r"""
string d16 = doc.Extension.GetUserPreferenceString(16, 0), d134 = doc.Extension.GetUserPreferenceString(134, 0);
string a16 = null, a134 = null; try { a16 = app.GetUserPreferenceStringValue(16); a134 = app.GetUserPreferenceStringValue(134); } catch (Exception e) { print("app-level string 16/134 read: " + e.Message); }
print("start: " + PPrefs());
try
{
    print(PExp("none", "stl")); print(PExp("none", "step"));

    print("set doc 16 = Print: " + doc.Extension.SetUserPreferenceString(16, 0, "Print") + "; " + PPrefs());
    print(PExp("doc16", "stl")); print(PExp("doc16", "step"));
    print("put doc 16 back to '" + d16 + "': " + doc.Extension.SetUserPreferenceString(16, 0, d16 ?? "") + "; " + PPrefs());

    print("set doc 134 = Print: " + doc.Extension.SetUserPreferenceString(134, 0, "Print") + "; " + PPrefs());
    print(PExp("doc134", "stl")); print(PExp("doc134", "step"));
    print("put doc 134 back to '" + d134 + "': " + doc.Extension.SetUserPreferenceString(134, 0, d134 ?? "") + "; " + PPrefs());

    print("set doc 134 = Probe CS: " + doc.Extension.SetUserPreferenceString(134, 0, "Probe CS") + "; set doc 16 = Probe CS: " + doc.Extension.SetUserPreferenceString(16, 0, "Probe CS") + "; " + PPrefs());
    print(PExp("probe", "stl")); print(PExp("probe", "step"));
    doc.Extension.SetUserPreferenceString(16, 0, d16 ?? ""); doc.Extension.SetUserPreferenceString(134, 0, d134 ?? "");

    if (a16 != null)
    {
        print("set app 16 = Print: " + PS(() => app.SetUserPreferenceStringValue(16, "Print").ToString()) + "; " + PPrefs());
        print(PExp("app16", "stl")); print(PExp("app16", "step"));
        print("put app 16 back: " + PS(() => app.SetUserPreferenceStringValue(16, a16).ToString()));
        print("set app 134 = Print: " + PS(() => app.SetUserPreferenceStringValue(134, "Print").ToString()) + "; " + PPrefs());
        print(PExp("app134", "stl")); print(PExp("app134", "step"));
        print("put app 134 back: " + PS(() => app.SetUserPreferenceStringValue(134, a134 ?? "").ToString()));
    }
}
finally
{
    try { doc.Extension.SetUserPreferenceString(16, 0, d16 ?? ""); doc.Extension.SetUserPreferenceString(134, 0, d134 ?? ""); } catch { }
    try { if (a16 != null) { app.SetUserPreferenceStringValue(16, a16); app.SetUserPreferenceStringValue(134, a134 ?? ""); } } catch { }
}
print("end: " + PPrefs());
print("model: x 0..60, y 0..40, z 0..20 mm, volume 7680, centroid (19.5, 9.5, 10). In Print (x, -z, y): X 0..60, Y -20..0, Z 0..40, centroid (19.5, -10, 9.5).");
print("In Probe CS (if rows are the axes): X = y - 4, Y = z - 20, Z = x - 60: X -4..36, Y -20..0, Z -60..0.");
"""

# 3. Part.Start with up "z", then back to "y"; a 'Print' that points the wrong way is refused.
UP_Z = r"""
Ft.Delete("Print");
Part.Start("z");
print(Part.AxesText(Part.Axes(doc, "Print")));
try { Part.Start(); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Ft.Delete("Print");
Part.Start();
try { Part.Start("x"); } catch (__ScriptFail e) { print("refused: " + e.Message); }
"""

STEPS = [
    ("sw_api_docs", {"query": "IFeatureManager.InsertCoordinateSystem;IModelDocExtension.GetCoordinateSystemTransformByName;IModelDocExtension.SetUserPreferenceString;"
                              "IModelDocExtension.GetUserPreferenceString;ISldWorks.SetUserPreferenceStringValue;ICoordinateSystemFeatureData;"
                              "enum:swUserPreferenceStringValue_e:*Coord*;enum:swUserPreferenceToggle_e:*STL*;enum:swUserPreferenceIntegerValue_e:*STL*;"
                              "IBody2.GetExtremePoint;IExtrudeFeatureData2.SetDraftOutward;IExtrudeFeatureData2.GetDraftOutward;IFeatureManager.FeatureExtrusion3;IFeatureManager.FeatureCut4",
                     "max_lines": 160}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "volume 0 -> 7680 mm3."),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": CS, "members": MEMBERS}),
    ("expect_error", False),
    ("expect", "Coordinate system 'Print' at the origin: X = model +X, Y = model -Z, Z = model +Y (up = model +Y)"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": EXPORTS, "members": MEMBERS}),
    ("expect_error", False),
    ("sw_exec", {"code": UP_Z, "members": MEMBERS}),
    ("expect", "Coordinate system 'Print' at the origin: X = model +X, Y = model +Y, Z = model +Z (up = model +Z)"),
    ("expect", "refused: coordinate system 'Print' is already there but its Z is not model +Y"),
    ("expect", "refused: up must be \"y\""),
    ("sw_inspect", {"sections": ["features"]}),
    RESTORE_STEP,
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
