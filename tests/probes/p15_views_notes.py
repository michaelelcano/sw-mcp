# P15, P16 and the section view (docs/DESIGN.md section 6, Phase 7; decides F1, C10 and F2).
# Decides
#   - P15: IModelView.UpAxisFlyout (swViewOrientationUpAxisFlyout_e: 0 Y up, 1 Z up): what a part reads, whether a set holds per
#     document or for the application (a second new part reads it after the first was set), whether the standard views follow it
#     (IModelView.Orientation3 rotation rows after ShowNamedView2 front, top and right, under each value), and whether setting it marks
#     the document changed (GetSaveFlag before and after);
#   - P16: IFeature.Description (get and set) and IFeature.AddComment (returns IComment): whether each is accepted on an extrude,
#     whether it marks the document changed, and whether both survive a save, close and reopen (read back from the reopened part);
#   - F2: IModelViewManager.CreateSectionViewData / CreateSectionView / RemoveSectionView with the Front Plane at an offset: whether it
#     is accepted, whether the section shows in a SaveBMP picture (the ink share with and without it), and whether it marks the
#     document changed or leaves anything behind after RemoveSectionView.
# Signatures from sw_api_docs (2026-12-12): IModelView.UpAxisFlyout int get/set; IModelView.Orientation3 MathTransform; IFeature.Description
# string get/set; IFeature.AddComment(string) : Comment; IComment.Text, Name; ICommentFolder.GetComments(); IModelViewManager
# CreateSectionViewData() : SectionViewData, CreateSectionView(SectionViewData) : bool, RemoveSectionView() : bool; ISectionViewData
# FirstPlane object, FirstOffset double, ShowSectionCap bool.
# Scratch parts <work_dir>\probes\p15.SLDPRT (saved for the reopen) and a second new part, both closed at the end.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

PART = WORK + r"\p15.SLDPRT"

# A block 60 along X, 20 along Y (up in a Y-up part), 40 along Z, with a 10 mm hole through it along Y so a section shows a cut.
BUILD = r"""
Par.Set("bw", 60); Par.Set("bh", 20); Par.Set("bd", 40);
SkSketch s = Sk.Begin("Top Plane", "Block sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "bw", 60).Bind("bw"); s.Length(r.Left, "bd", 40).Bind("bd");
s.Close();
Ft.Extrude("Block", "Block sketch", Ft.Blind("bh"));
print("P15 built");
"""

MEMBERS = r'''
static string R(IModelView v) { MathTransform t = v.Orientation3; double[] d = (double[])t.ArrayData;
  return string.Format(CultureInfo.InvariantCulture, "x ({0:0.###} {1:0.###} {2:0.###}) y ({3:0.###} {4:0.###} {5:0.###}) z ({6:0.###} {7:0.###} {8:0.###})", d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7], d[8]); }
static string Views(IModelDoc2 d) { IModelView v = (IModelView)d.ActiveView; List<string> l = new List<string>();
  foreach (KeyValuePair<string, int> p in new[] { new KeyValuePair<string, int>("front", 1), new KeyValuePair<string, int>("top", 5), new KeyValuePair<string, int>("right", 4), new KeyValuePair<string, int>("iso", 7) })
  { d.ShowNamedView2("", p.Value); l.Add(p.Key + ": " + R(v)); }
  return string.Join("; ", l.ToArray()); }
'''

UP = r"""
IModelView v = (IModelView)doc.ActiveView;
print("P15 UpAxisFlyout read " + v.UpAxisFlyout + ", dirty " + doc.GetSaveFlag());
print("P15 views at " + v.UpAxisFlyout + ": " + Views(doc));
try { v.UpAxisFlyout = 1; print("P15 set 1: reads " + v.UpAxisFlyout + ", dirty " + doc.GetSaveFlag()); }
catch (Exception x) { print("P15 set 1 threw " + x.Message); }
print("P15 views at " + v.UpAxisFlyout + ": " + Views(doc));
IModelDoc2 other = (IModelDoc2)app.NewDocument(app.GetUserPreferenceStringValue(8), 0, 0, 0);
if (other == null) print("P15 second part: NewDocument returned null");
else
{
  print("P15 second part '" + other.GetTitle() + "' UpAxisFlyout " + ((IModelView)other.ActiveView).UpAxisFlyout);
  app.CloseDoc(other.GetTitle());
  int e = 0; app.ActivateDoc3(doc.GetTitle(), false, 0, ref e);
}
v = (IModelView)doc.ActiveView;
print("P15 back on the first part: UpAxisFlyout " + v.UpAxisFlyout);
v.UpAxisFlyout = 0; print("P15 set 0: reads " + v.UpAxisFlyout + ", dirty " + doc.GetSaveFlag());
doc.ShowNamedView2("", 7);
"""

NOTE = r"""
IFeature f = (IFeature)((IPartDoc)doc).FeatureByName("Block");
print("P16 Description before '" + f.Description + "', dirty " + doc.GetSaveFlag());
try { f.Description = "P16 description: block height is the mount's clearance"; print("P16 Description after set '" + f.Description + "', dirty " + doc.GetSaveFlag()); }
catch (Exception x) { print("P16 Description set threw " + x.Message); }
try { IComment c = f.AddComment("P16 comment: 20 mm keeps the strap clear"); print("P16 AddComment " + (c == null ? "null" : "name '" + c.Name + "' text '" + c.Text + "' owner '" + (c.FeatureOwner == null ? "null" : ((IFeature)c.FeatureOwner).Name) + "'") + ", dirty " + doc.GetSaveFlag()); }
catch (Exception x) { print("P16 AddComment threw " + x.Message); }
List<string> types = new List<string>(); IFeature q = (IFeature)doc.FirstFeature(); while (q != null) { types.Add(q.Name + ":" + q.GetTypeName2()); q = (IFeature)q.GetNextFeature(); }
print("P16 tree " + string.Join(", ", types.ToArray()));
"""

READBACK = r"""
IFeature f = (IFeature)((IPartDoc)doc).FeatureByName("Block");
print("P16 reopened: Description '" + f.Description + "'");
IFeature q = (IFeature)doc.FirstFeature(); while (q != null) { if (q.GetTypeName2() == "CommentsFolder") { ICommentFolder cf = (ICommentFolder)q.GetSpecificFeature2(); object[] cs = cf.GetComments() as object[];
  print("P16 reopened: comments folder '" + q.Name + "' holds " + cf.GetCommentCount() + (cs == null ? "" : ": " + string.Join(" | ", cs.Select(o => { IComment c = (IComment)o; return "'" + c.Name + "' = '" + c.Text + "' on '" + (c.FeatureOwner == null ? "null" : ((IFeature)c.FeatureOwner).Name) + "'"; }).ToArray()))); }
  q = (IFeature)q.GetNextFeature(); }
"""

SECTION = r"""
string dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp");
Func<string, double> ink = tag => { string p = Path.Combine(dir, "p15_" + tag + ".bmp"); doc.SaveBMP(p, 800, 600);
  using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(p)) { int n = 0, all = 0; System.Drawing.Color c0 = b.GetPixel(0, 0);
    for (int y = 0; y < b.Height; y += 4) for (int x = 0; x < b.Width; x += 4) { all++; System.Drawing.Color c = b.GetPixel(x, y); if (Math.Abs(c.R - c0.R) + Math.Abs(c.G - c0.G) + Math.Abs(c.B - c0.B) > 24) n++; }
    return 100.0 * n / all; } };
doc.ShowNamedView2("", 7); doc.ViewZoomtofit2();
bool d0 = doc.GetSaveFlag(); print("P15b ink without section " + ink("plain").ToString("0.0") + "%, dirty " + d0);
IModelViewManager vm = doc.ModelViewManager; SectionViewData sd = vm.CreateSectionViewData();
print("P15b CreateSectionViewData " + (sd == null ? "null" : "ok"));
if (sd != null)
{
  IFeature fp = (IFeature)((IPartDoc)doc).FeatureByName("Front Plane");
  sd.FirstPlane = fp; sd.FirstOffset = 0.005; sd.ShowSectionCap = true;
  bool ok = vm.CreateSectionView(sd);
  print("P15b CreateSectionView(Front Plane, 5 mm) " + ok + ", dirty " + doc.GetSaveFlag() + ", ink " + ink("section").ToString("0.0") + "%");
  SectionViewData back = vm.GetSectionViewData("");
  print("P15b GetSectionViewData('') " + (back == null ? "null" : "offset " + back.FirstOffset + ", plane " + (back.FirstPlane == null ? "null" : back.FirstPlane.GetType().Name)));
  bool rm = vm.RemoveSectionView();
  print("P15b RemoveSectionView " + rm + ", dirty " + doc.GetSaveFlag() + ", ink after " + ink("after").ToString("0.0") + "%");
}
"""

# P15c (F1 without UpAxisFlyout, which marks the document changed): the Z-up views are the Y-up ones turned by C (rows (0 0 1),
# (1 0 0), (0 1 0)), as P15's first run read them. Set IModelView.Orientation3 to C x the Y-up front on a saved, unchanged part:
# does it take, does it read back as P15's Z-up front, and is the document still unchanged?
ORIENT = r"""
IModelView v = (IModelView)doc.ActiveView; print("P15c dirty at start " + doc.GetSaveFlag() + ", UpAxisFlyout " + v.UpAxisFlyout);
doc.ShowNamedView2("", 1); MathTransform t = v.Orientation3; double[] d = (double[])t.ArrayData;
double[] c = { 0, 0, 1, 1, 0, 0, 0, 1, 0 }; double[] n = (double[])d.Clone();
for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { double x = 0; for (int k = 0; k < 3; k++) x += c[i * 3 + k] * d[k * 3 + j]; n[i * 3 + j] = x; }
IMathUtility mu = (IMathUtility)app.GetMathUtility(); MathTransform nt = (MathTransform)mu.CreateTransform(n);
v.Orientation3 = nt; doc.ViewZoomtofit2(); doc.GraphicsRedraw2();
double[] r = (double[])((MathTransform)v.Orientation3).ArrayData;
print(string.Format(CultureInfo.InvariantCulture, "P15c after set: x ({0:0.###} {1:0.###} {2:0.###}) y ({3:0.###} {4:0.###} {5:0.###}) z ({6:0.###} {7:0.###} {8:0.###}), scale {9:0.###}, dirty {10}", r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7], r[8], r[12], doc.GetSaveFlag()));
doc.ShowNamedView2("", 7); print("P15c back to iso, dirty " + doc.GetSaveFlag());
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "render": False}), ("expect", "P15 built"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": ORIENT, "render": False, "rebuild": False}),
    ("sw_exec", {"code": SECTION, "render": False, "rebuild": False}),
    ("sw_exec", {"code": UP, "members": MEMBERS, "render": False, "rebuild": False}),
    ("sw_exec", {"code": NOTE, "render": False}),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": PART}),
    ("sw_session", {"action": "open", "path": PART}),
    ("sw_exec", {"code": READBACK, "render": False, "rebuild": False}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
