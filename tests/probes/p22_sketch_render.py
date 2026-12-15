# P22 (docs/DESIGN.md D7, with D4 and D6): what sw_render sketch: and the outline's axis tags need from SOLIDWORKS 2027. Decides
#   - which display toggles IModelDoc2.SetUserPreferenceToggle takes at document level, and which of them mark a saved part changed
#     when set and put back: 198 (the clean render's hide-all), 196 swDisplaySketches, 229 swViewSketchRelations, 616
#     swHideShowSketchDimensions, 664 swDisplaySketchPlanes, and by name the planes, axes, temporary axes, origins, coordinate
#     systems, reference points, feature dimensions and annotations toggles (each name is listed with its value in this API, or
#     "not in this API"); for one that does not take, whether IModelDocExtension.SetUserPreferenceToggle does;
#   - whether IModelDoc2.BlankSketch / UnblankSketch on a selected sketch mark the part changed, and what IFeature.Visible reads for a
#     shown and a hidden sketch (swVisibilityState_e);
#   - whether the relation glyphs (229), the sketch dimensions (616) and the feature dimensions show in SaveBMP: the share of the
#     picture that is not background, for a front view of 'L profile' with each one on (BMPs in <work_dir>\probes);
#   - IDimension.DimensionLineDirection on Front Plane, Top Plane, face and oblique-plane sketches: model space or sketch space (D4's
#     tag for a dimension whose two entities cannot be read), next to the dimensioned line in both spaces;
#   - whether ILinearPatternFeatureData.D1Axis / D2Axis read without AccessSelections (D4 tags a pattern's spacings from them; the
#     outline of 'Holes', read out of process, shows the tag it got);
#   - whether ShowNamedView2("*Normal To") turns the view normal to a selected sketch on an oblique plane (sw_render's "normal" view);
#   - a user folder: the type, owner (GetOwnerFeature) and sub-features of the folder and of what follows it (D4's folder lines);
#   - and end to end: sw_render sketch on a saved part leaves it saved, and puts each sketch's visibility back (the result's
#     "first by ..." note names the step that marked it changed).
# Scratch part in <work_dir>\probes (tests/host.py), closed at the end. Needs the in-process host (sw_session load_host) for the sketches.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RECORD_STEP, RESTORE_STEP

PART = WORK + r"\p22_sketch.SLDPRT"

# An L bracket (model x 0..60, y 0..40, z 0..20), an unused sketch on Top Plane, an unused sketch on the base leg's top face, an unused
# sketch on a plane tilted 30 degrees about X, and a hole patterned along -X. The hole and its pattern go into a user folder in a step
# of their own (FOLDER_MAKE): Ft.Folder is a tree edit, so a failure restores the part as saved before that script (4.9 (b)); in the
# first run (2026-12-11) a failing Ft.Folder at the end of BUILD left an empty part for every later step.
BUILD = r"""
SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60); p.Length(l.Lines[1], "base_t", 4); p.Length(l.Lines[4], "upright_t", 4); p.Length(l.Lines[5], "leg_b", 40);
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.Blind(20));

SkSketch t = Sk.Begin("Top Plane", "Top lines");
SkLine tx = t.Line(10, 10, 40, 10), ty = t.Line(50, 10, 50, 30);
t.Length(tx, "along_x", 30); t.Length(ty, "along_sy", 20);
t.Close("p22: free lines for DimensionLineDirection");

SkSketch fc = Sk.Begin(Pick.FaceAt(30, 4, 10), "Face lines");
double[] f1 = fc.FromModel(10, 4, 5), f2 = fc.FromModel(40, 4, 5), f3 = fc.FromModel(45, 4, 3), f4 = fc.FromModel(45, 4, 15);
SkLine fx = fc.Line(f1[0], f1[1], f2[0], f2[1]), fz = fc.Line(f3[0], f3[1], f4[0], f4[1]);
fc.Length(fx, "model_x", 30); fc.Length(fz, "model_z", 12);
fc.Close("p22: free lines for DimensionLineDirection");

Ft.Axis("Tilt axis", "Front Plane", "Top Plane");
Ft.AnglePlane("Tilted", "Top Plane", "Tilt axis", 30);
SkSketch o = Sk.Begin("Tilted", "Tilted lines");
SkLine ox = o.Line(10, 10, 40, 10), oy = o.Line(50, 10, 50, 30);
o.Length(ox, "tilt_x", 30); o.Length(oy, "tilt_y", 20);
o.Close("p22: free lines for DimensionLineDirection");

SkSketch h = Sk.Begin(Pick.FaceAt(30, 4, 10), "Hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(50, 4, 10);
SkCircle c = h.Circle(at[0], at[1], 4);
h.Dia(c, "hole_d", 4);
h.Close("p22: the hole's position is free");
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
Ft.LinearPattern("Holes", "Hole", "-X", 2, 30);
"""

FOLDER_MAKE = 'Ft.Folder("Pattern group", "Hole", "Holes");'

MEMBERS = r'''
static string R(double v) { double r = Math.Round(v, 4); if (r == 0) r = 0; return r.ToString(CultureInfo.InvariantCulture); }
static string V3(object o) { double[] d = o as double[]; if (d == null || d.Length < 3) return o == null ? "null" : o.ToString(); return "(" + R(d[0]) + ", " + R(d[1]) + ", " + R(d[2]) + ")"; }
static int Tog(string name) { try { return Convert.ToInt32(Enum.Parse(typeof(swUserPreferenceToggle_e), name), CultureInfo.InvariantCulture); } catch { return -1; } }
static object LGet(object o, string p) { try { return o.GetType().InvokeMember(p, System.Reflection.BindingFlags.GetProperty, null, o, null); } catch (Exception ex) { Exception x = ex.InnerException ?? ex; return "(throws " + x.GetType().Name + ": " + x.Message + ")"; } }
static object LCall(object o, string m) { try { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, new object[0]); } catch (Exception ex) { Exception x = ex.InnerException ?? ex; return "(throws " + x.GetType().Name + ": " + x.Message + ")"; } }
static object LCallA(object o, string m, params object[] a) { try { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, a); } catch (Exception ex) { Exception x = ex.InnerException ?? ex; return "(throws " + x.GetType().Name + ": " + x.Message + ")"; } }
static string TreeLine() { List<string> l = new List<string>(); for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature) { string t = f.GetTypeName2(); if (t == "FtrFolder" || !(t.EndsWith("Folder") || t.EndsWith("Light") || t == "DetailCabinet" || t == "OriginProfileFeature" || t == "RefPlane")) l.Add(f.Name + " [" + t + "]"); } return string.Join("; ", l.ToArray()); }
static string Resave() { if (!doc.GetSaveFlag()) return ""; int er = 0, wa = 0; bool ok = doc.Save3(1, ref er, ref wa); return "; saved again to start clean (" + (ok ? "ok" : "FAILED, error " + er) + ")"; }
static IFeature Sketch(string name) { IFeature f = Feat(name); if (f == null) Fail("no feature '" + name + "'"); return f; }
static string Vis(IFeature f) { return Convert.ToString(LGet(f, "Visible"), CultureInfo.InvariantCulture); }
static string Kind(object o) {
  if (o == null) return "null"; if (o is string) return (string)o;
  IFeature f = o as IFeature; if (f != null) return "feature '" + f.Name + "' [" + f.GetTypeName2() + "]";
  if (o is IEdge) return "an edge"; if (o is IFace2) return "a face"; if (o is IRefAxis) return "a reference axis"; return o.GetType().Name;
}
static double Ink(string path) {
  using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(path)) {
    System.Drawing.Color bg = b.GetPixel(0, 0); long n = 0, all = 0;
    for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2) { System.Drawing.Color c = b.GetPixel(x, y); all++; if (Math.Abs(c.R - bg.R) > 24 || Math.Abs(c.G - bg.G) > 24 || Math.Abs(c.B - bg.B) > 24) n++; }
    return all == 0 ? 0 : 100.0 * n / all;
  }
}
'''

# Each toggle flipped and put back with IModelDoc2.SetUserPreferenceToggle: the document value, the application value and the save flag
# after each; the part is saved again whenever one marked it changed, so the next one starts clean. Application values that moved are
# put back at the end.
TOGGLES = r"""
string[] names = { "swDisplayPlanes", "swDisplayAxes", "swDisplayTemporaryAxes", "swDisplayOrigins", "swDisplayCoordSystems", "swDisplayCoordinateSystems",
  "swDisplayReferencePoints", "swDisplayReferencePoints2", "swDisplayRoutePoints", "swDisplayPoints", "swDisplayFeatureDimensions", "swShowFeatureDimensions", "swDisplayAnnotations", "swDisplayAllAnnotations",
  "swDisplaySketches", "swViewSketchRelations", "swHideShowSketchDimensions", "swDisplaySketchPlanes" };
List<KeyValuePair<string, int>> ids = new List<KeyValuePair<string, int>>();
ids.Add(new KeyValuePair<string, int>("198", 198));
foreach (string n in names) { int id = Tog(n); print(n + " = " + (id < 0 ? "not in this API" : id.ToString(CultureInfo.InvariantCulture))); if (id >= 0) ids.Add(new KeyValuePair<string, int>(n, id)); }
foreach (int id in new[] { 19, 196, 219, 229, 616, 664, 198 }) print(id + " is " + (Enum.GetName(typeof(swUserPreferenceToggle_e), id) ?? "(no name)"));
print("document changed at the start: " + doc.GetSaveFlag() + Resave());
Dictionary<int, bool> appStart = new Dictionary<int, bool>();
foreach (KeyValuePair<string, int> kv in ids) if (!appStart.ContainsKey(kv.Value)) appStart[kv.Value] = app.GetUserPreferenceToggle(kv.Value);
HashSet<int> done = new HashSet<int>();
foreach (KeyValuePair<string, int> kv in ids)
{
  int id = kv.Value; if (!done.Add(id)) continue;
  bool d0 = doc.GetUserPreferenceToggle(id), a0 = app.GetUserPreferenceToggle(id);
  doc.SetUserPreferenceToggle(id, !d0);
  bool d1 = doc.GetUserPreferenceToggle(id), a1 = app.GetUserPreferenceToggle(id), x1 = doc.GetSaveFlag();
  doc.SetUserPreferenceToggle(id, d0);
  bool d2 = doc.GetUserPreferenceToggle(id), a2 = app.GetUserPreferenceToggle(id), x2 = doc.GetSaveFlag();
  string ext = "";
  if (d1 == d0)
  {
    bool e0 = doc.Extension.GetUserPreferenceToggle(id, 0); bool ok = doc.Extension.SetUserPreferenceToggle(id, 0, !e0); bool e1 = doc.Extension.GetUserPreferenceToggle(id, 0);
    doc.Extension.SetUserPreferenceToggle(id, 0, e0);
    ext = "; Extension: " + e0 + " -> set " + ok + ", reads " + e1 + " -> put back reads " + doc.Extension.GetUserPreferenceToggle(id, 0) + ", document changed " + doc.GetSaveFlag();
  }
  print(kv.Key + " (" + id + "): document " + d0 + " -> " + d1 + " -> " + d2 + ", application " + a0 + " -> " + a1 + " -> " + a2 +
    (d1 == d0 ? ", THE DOCUMENT VALUE DID NOT TAKE" : "") + (a1 != a0 ? ", THE APPLICATION VALUE MOVED WITH IT" : "") +
    ", document changed after set " + x1 + ", after putting back " + x2 + ext + Resave());
}
foreach (KeyValuePair<int, bool> kv in appStart) if (app.GetUserPreferenceToggle(kv.Key) != kv.Value) { app.SetUserPreferenceToggle(kv.Key, kv.Value); print("put back application toggle " + kv.Key + " to " + kv.Value); }
"""

# BlankSketch / UnblankSketch on the selected sketch, each way and back; IFeature.Visible before and after; the save flag after each.
BLANK = r"""
Type vt = typeof(swUserPreferenceToggle_e).Assembly.GetType("SolidWorks.Interop.swconst.swVisibilityState_e");
if (vt == null) print("swVisibilityState_e: not in this interop");
else foreach (object v in Enum.GetValues(vt)) print("swVisibilityState_e." + Enum.GetName(vt, v) + " = " + Convert.ToInt32(v, CultureInfo.InvariantCulture));
print("document changed at the start: " + doc.GetSaveFlag() + Resave());
foreach (string n in new[] { "L profile", "Top lines" })
{
  IFeature f = Sketch(n); string v0 = Vis(f);
  string first = n == "L profile" ? "UnblankSketch" : "BlankSketch", back = n == "L profile" ? "BlankSketch" : "UnblankSketch";
  doc.ClearSelection2(true); bool s1 = f.Select2(false, 0); object r1 = LCall(doc, first); doc.ClearSelection2(true);
  string v1 = Vis(f); bool x1 = doc.GetSaveFlag();
  doc.ClearSelection2(true); bool s2 = f.Select2(false, 0); object r2 = LCall(doc, back); doc.ClearSelection2(true);
  string v2 = Vis(f); bool x2 = doc.GetSaveFlag();
  print("'" + n + "': Visible " + v0 + "; selected " + s1 + ", " + first + " -> " + Convert.ToString(r1) + ", Visible " + v1 + ", document changed " + x1 +
    "; selected " + s2 + ", " + back + " -> " + Convert.ToString(r2) + ", Visible " + v2 + ", document changed " + x2 + Resave());
}
"""

# A front view of 'L profile' (shown for the pictures and hidden again) with nothing, the relation glyphs, the sketch dimensions, the
# feature dimensions, and all three on: the share of each picture that is not background. Every value is put back.
INK = r"""
string dir = @"@WORK@";
Directory.CreateDirectory(dir);
IFeature lp = Sketch("L profile"); string v0 = Vis(lp);
doc.ClearSelection2(true); lp.Select2(false, 0); LCall(doc, "UnblankSketch"); doc.ClearSelection2(true);
int rel = 229, skd = 616, fd = Tog("swDisplayFeatureDimensions"), ann = Tog("swDisplayAnnotations"), sks = 196, hide = 198;
int[] used = { rel, skd, fd, ann, sks, hide }; Dictionary<int, bool> was = new Dictionary<int, bool>();
foreach (int id in used) if (id >= 0 && !was.ContainsKey(id)) was[id] = doc.GetUserPreferenceToggle(id);
if (hide >= 0) doc.SetUserPreferenceToggle(hide, false); doc.SetUserPreferenceToggle(sks, true); if (ann >= 0) doc.SetUserPreferenceToggle(ann, true);
doc.ShowNamedView2("*Front", 1); doc.ViewZoomtofit2();
string[] labels = { "none", "relations 229", "sketch dimensions 616", "feature dimensions", "all three" };
bool[][] sets = { new[] { false, false, false }, new[] { true, false, false }, new[] { false, true, false }, new[] { false, false, true }, new[] { true, true, true } };
for (int i = 0; i < labels.Length; i++)
{
  doc.SetUserPreferenceToggle(rel, sets[i][0]); doc.SetUserPreferenceToggle(skd, sets[i][1]); if (fd >= 0) doc.SetUserPreferenceToggle(fd, sets[i][2]);
  doc.GraphicsRedraw2();
  string path = Path.Combine(dir, "p22_ink_" + i + ".bmp"); bool ok = doc.SaveBMP(path, 800, 600);
  print(labels[i] + ": SaveBMP " + ok + (ok && File.Exists(path) ? ", " + R(Ink(path)) + " % not background, " + path : ""));
}
foreach (KeyValuePair<int, bool> kv in was) doc.SetUserPreferenceToggle(kv.Key, kv.Value);
if (Vis(lp) != v0) { doc.ClearSelection2(true); lp.Select2(false, 0); LCall(doc, "BlankSketch"); doc.ClearSelection2(true); }
doc.ShowNamedView2("*Isometric", 7); doc.ViewZoomtofit2();
print("'L profile' Visible " + v0 + " -> " + Vis(lp) + ", document changed " + doc.GetSaveFlag() + Resave());
"""

# Each sketch's axes in model space, then every display dimension's DimensionLineDirection beside the line it measures (from the
# annotation's attached entities) in sketch mm and in model mm.
DIMDIR = r"""
foreach (string n in new[] { "L profile", "Top lines", "Face lines", "Tilted lines" })
{
  IFeature f = Sketch(n); ISketch sk = (ISketch)f.GetSpecificFeature2(); SkXf x = new SkXf(sk);
  print("'" + n + "': sketch x = model " + V3(x.Axis(0)) + ", sketch y = model " + V3(x.Axis(1)) + ", normal = model " + V3(x.Axis(2)));
  IDisplayDimension dd = f.GetFirstDisplayDimension() as IDisplayDimension;
  while (dd != null)
  {
    IDimension d = dd.GetDimension2(0); object mv = LGet(d, "DimensionLineDirection"); MathVector v = mv as MathVector;
    string ent = "";
    try
    {
      IAnnotation an = (IAnnotation)dd.GetAnnotation(); object[] es = an.GetAttachedEntities3() as object[];
      if (es == null) ent = " no attached entities";
      else foreach (object en in es)
      {
        ISketchLine ln = en as ISketchLine;
        if (ln == null) { ent += " " + (en == null ? "null" : (en is ISketchPoint ? "a sketch point" : en is ISketchSegment ? "a sketch segment" : en is IEdge ? "an edge" : "other")); continue; }
        ISketchPoint a = (ISketchPoint)ln.GetStartPoint2(), b = (ISketchPoint)ln.GetEndPoint2();
        double[] ma = x.ToModel(a.X * 1000, a.Y * 1000), mb = x.ToModel(b.X * 1000, b.Y * 1000);
        ent += " line: sketch (" + R(b.X * 1000 - a.X * 1000) + ", " + R(b.Y * 1000 - a.Y * 1000) + "), model (" + R(mb[0] - ma[0]) + ", " + R(mb[1] - ma[1]) + ", " + R(mb[2] - ma[2]) + ")";
      }
    }
    catch (Exception ex) { ent = " (attached entities not read: " + ex.Message + ")"; }
    print("  " + d.Name + " = " + R(d.GetSystemValue2("") * 1000) + ": DimensionLineDirection " + (v != null ? V3(v.ArrayData) : Convert.ToString(mv)) + ";" + ent);
    dd = f.GetNextDisplayDimension(dd) as IDisplayDimension;
  }
}
"""

# D1Axis / D2Axis of 'Holes' before and after AccessSelections (in SOLIDWORKS, through the host).
D1AXIS = r"""
IFeature hf = Sketch("Holes");
ILinearPatternFeatureData ld = hf.GetDefinition() as ILinearPatternFeatureData; if (ld == null) Fail("'Holes' gives no ILinearPatternFeatureData");
print("before AccessSelections: D1Axis " + Kind(LGet(ld, "D1Axis")) + ", D2Axis " + Kind(LGet(ld, "D2Axis")));
bool acc = ld.AccessSelections(doc, null);
print("AccessSelections " + acc + ": D1Axis " + Kind(LGet(ld, "D1Axis")) + ", D2Axis " + Kind(LGet(ld, "D2Axis")));
ld.ReleaseSelectionAccess();
print("after ReleaseSelectionAccess: D1Axis " + Kind(LGet(ld, "D1Axis")) + ", document changed " + doc.GetSaveFlag() + Resave());
"""

# *Normal To with the sketch on the tilted plane selected, then with the plane itself: the view's orientation rows beside the normal.
NORMAL = r"""
IFeature tf = Sketch("Tilted lines"); double[] nrm = new SkXf((ISketch)tf.GetSpecificFeature2()).Axis(2);
print("plane normal of 'Tilted lines': model " + V3(nrm));
foreach (string n in new[] { "Tilted lines", "Tilted" })
{
  doc.ShowNamedView2("*Isometric", 7);
  doc.ClearSelection2(true); bool sel = Sketch(n).Select2(false, 0);
  doc.ShowNamedView2("*Normal To", -1);   // returns void (sw_api_docs): the orientation rows say whether the view turned
  IModelView mv = (IModelView)doc.ActiveView; double[] o = ((MathTransform)mv.Orientation3).ArrayData as double[];
  print("'" + n + "' selected " + sel + ", after ShowNamedView2 *Normal To: orientation rows " + V3(o) + " " + V3(new[] { o[3], o[4], o[5] }) + " " + V3(new[] { o[6], o[7], o[8] }));
}
doc.ClearSelection2(true); doc.ShowNamedView2("*Isometric", 7); doc.ViewZoomtofit2();
print("document changed " + doc.GetSaveFlag() + Resave());
"""

# From 'Bracket' on: each top-level feature's type, owner (late-bound GetOwnerFeature) and sub-features.
FOLDER = r"""
IFeature f = doc.FirstFeature() as IFeature; bool after = false;
while (f != null)
{
  if (f.Name == "Bracket") after = true;
  if (after)
  {
    object own = LCall(f, "GetOwnerFeature"); IFeature of = own as IFeature;
    List<string> subs = new List<string>(); IFeature s = f.GetFirstSubFeature() as IFeature;
    while (s != null) { subs.Add(s.Name + " [" + s.GetTypeName2() + "]"); s = s.GetNextSubFeature() as IFeature; }
    print(f.Name + " [" + f.GetTypeName2() + "] id " + f.GetID() + ", owner " + (of != null ? "'" + of.Name + "' [" + of.GetTypeName2() + "]" : Convert.ToString(own)) +
      ", sub-features: " + (subs.Count == 0 ? "none" : string.Join(", ", subs.ToArray())));
  }
  f = f.GetNextFeature() as IFeature;
}
if (!after) Fail("no 'Bracket' in the tree: the build did not run");
print("TREE " + TreeLine());
// where swMoveToFolder (5) puts a feature nothing in the folder is built on: 'Top lines' (above the folder) moved in, then back after
// 'Bracket' (swMoveAfter 3); Ft.Folder's ReorderFeature branch depends on it
print("ReorderFeature('Top lines', 'Pattern group', 5) = " + LCallA(doc.Extension, "ReorderFeature", "Top lines", "Pattern group", 5));
print("TREE " + TreeLine());
print("ReorderFeature('Top lines', 'Bracket', 3) = " + LCallA(doc.Extension, "ReorderFeature", "Top lines", "Bracket", 3));
print("TREE " + TreeLine() + "; document changed " + doc.GetSaveFlag() + Resave());
"""


def run(code):
    return ("sw_exec", {"code": code, "members": MEMBERS, "rebuild": False})


STEPS = [
    ("sw_api_docs", {"query": "IModelDoc2.SetUserPreferenceToggle;IModelDocExtension.SetUserPreferenceToggle;IModelDoc2.BlankSketch;IModelDoc2.UnblankSketch;"
                              "IFeature.Visible;IFeature.GetOwnerFeature;enum:swVisibilityState_e;enum:swUserPreferenceToggle_e:*Display*;enum:swUserPreferenceToggle_e:*Sketch*;"
                              "IDimension.DimensionLineDirection;ILinearPatternFeatureData.D1Axis;ILinearPatternFeatureData.AccessSelections;IModelDoc2.ShowNamedView2",
                     "max_lines": 220}),
    ("sw_session", {"action": "close", "name": "p22_sketch", "discard": True}),  # a leftover of an earlier run; not checked
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    RECORD_STEP,
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("note", "Ft.Folder on a feature and its pattern, in a call of its own: a failure restores the built part, not an empty one."),
    ("sw_exec", {"code": FOLDER_MAKE}),
    ("expect_error", False),
    ("expect", "Made folder 'Pattern group' and filed 'Hole', 'Holes'."),
    ("sw_session", {"action": "save"}),

    ("note", "Toggles: document or application level, and which mark the saved part changed (Render sets each one it needs and puts it back)."),
    run(TOGGLES),
    ("expect_error", False),
    ("note", "Sketch visibility: BlankSketch / UnblankSketch and IFeature.Visible (Render shows the named sketches and hides the others)."),
    run(BLANK),
    ("expect_error", False),
    ("note", "Glyphs and dimensions in SaveBMP: the share of the picture that is not background, per setting."),
    run(INK.replace("@WORK@", WORK)),
    ("expect_error", False),
    ("note", "DimensionLineDirection: model or sketch space (compare it with the line's direction in each)."),
    run(DIMDIR),
    ("expect_error", False),
    ("note", "D1Axis / D2Axis with and without AccessSelections, in SOLIDWORKS; then the outline of 'Holes', read out of process: [X] means D1Axis read there, [?] that it did not."),
    run(D1AXIS),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["outline"], "feature": "holes"}),
    ("expect_error", False),
    ("note", "*Normal To on an oblique plane: the view's third orientation row should be the plane normal (or its negative)."),
    run(NORMAL),
    ("expect_error", False),
    ("note", "A user folder: what SOLIDWORKS puts in the tree for it, and where swMoveToFolder puts a feature (the outline's folder line reads this)."),
    run(FOLDER),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect", "[folder] Pattern group: 2 items (Hole, Holes)"),

    # end to end: each render on a saved part; the summary says saved or unsaved changes, the render's own note names the first step
    ("note", "sw_render sketch on a saved part: does the part stay saved? The render's note names the first step that marked it changed."),
    ("sw_session", {"action": "save"}),
    ("sw_inspect", {"sections": ["sketches"]}),
    ("sw_render", {"sketch": "Top lines"}),
    ("expect_error", False),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "p22_sketch (part, config Default, saved)"),
    ("sw_session", {"action": "save"}),
    ("sw_render", {"sketch": "Tilted lines"}),
    ("expect_error", False),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "p22_sketch (part, config Default, saved)"),
    ("sw_session", {"action": "save"}),
    ("sw_render", {"sketch": ["L profile", "Face lines"], "dimensions": True}),
    ("expect_error", False),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_inspect", {"sections": ["summary", "sketches"]}),
    ("expect", "p22_sketch (part, config Default, saved)"),
    ("sw_session", {"action": "save"}),
    ("sw_render", {"dimensions": True, "views": ["iso"]}),
    ("expect_error", False),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "p22_sketch (part, config Default, saved)"),

    RESTORE_STEP,
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
