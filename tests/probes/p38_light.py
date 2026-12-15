# P38 (docs/DESIGN.md K2, M8): the light result's parts, measured on a small part and, when this host has it, on a
# server copy of the dock rear block (the part K2's 1 s target is set on). Decides:
#  a. the zoom call: IModelDoc2.ViewZoomTo2 on a feature's face box grown 30 % (src/Light.cs) against ViewZoomToSelection on the same
#     faces; both pictures are written to <work_dir>\probes\p38 for the user to compare;
#  b. what each piece costs: Track.Deep (D5a), the six extreme points per body (Measure.BodyBox), IMassProperty2, and GetPartBox,
#     with a visible sketch that no feature uses lying outside the body (GetPartBox is said to count it; the extreme points do not);
#  c. SaveBMP at 800 x 600: the size of the bitmap it writes (from the BMP header), and the time;
#  d. after an edit with its image, the user's view (orientation, scale, translation) is as before, and after a restore (a clean,
#     reopened part) the image leaves the part without unsaved changes;
#  e. every swUserPreferenceToggle_e name with Rebuild, Error, Verif or WhatsWrong in it, with its id and the user's value on this
#     install (Light.ErrorsOff looks up swShowErrorsEveryRebuild by name; sw_exec turns that one off around every script when it is on,
#     so the user's value is read from pref-restore.txt, as common.py's RECORD reads 101), and whether a change that breaks the rebuild
#     leaves a What's Wrong dialog open when "show errors at every rebuild" is on. The probe turns it on; no script can turn it off
#     again (sw_exec sets it on again after every script that started with it on), so the last e step says what to set by hand;
#  f. the view normal to a sketch built from ISketch.ModelToSketchTransform (Light.NormalTo) against SOLIDWORKS' own Normal To.
# Scratch part in <work_dir>\probes, closed at the end. Prints; expects little.
import ntpath
import os
import sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

PART = ntpath.join(WORK, "p38_light.SLDPRT")
SHOTS = ntpath.join(WORK, "p38")

BUILD = r"""
Par.Set("pw", 100, note: "plate width"); Par.Set("pd", 50, note: "plate depth"); Par.Set("pt", 10, note: "plate thickness");
// Front Plane: sketch x = model X, sketch y = model Y; the plate runs x 0..100, y 0..10, z 0..50
SkSketch p = Sk.Begin("Front Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = p.CornerRect(0, 0, 100, 10);
p.Coincident(r.BL, p.Origin);
p.Length(r.Bottom, "pw", 100).Bind("pw");
p.Length(r.Left, "pt", 10).Bind("pt");
p.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("pd"));
IFace2 top = Pick.FaceAt(50, 10, 25);
IEdge endEdge = Pick.EdgesBetween(top, Pick.Face(1, 0, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole sketch").For(Sk.Use.Cut);
double[] at = h.FromModel(70, 10, 25);
SkCircle c = h.Circle(at[0], at[1], 8);
h.Dia(c, "hole_d", 8);
h.Dist(c.Center, h.Ref(endEdge), "hole_x", 30);   // from the +X end: 500 puts the hole off the plate (e)
h.Dist(c.Center, h.Ref(sideEdge), "hole_z", 25);
h.Close();
Ft.Cut("Hole", "Hole sketch", Ft.ThroughAll());
// a visible sketch no feature uses, 200 mm beyond the plate
SkSketch s = Sk.Begin("Front Plane", "Stray sketch");
SkLine l = s.Line(300, 0, 320, 0); s.Horizontal(l); s.Horizontal(s.Origin, l.Start);
s.DistH(s.Origin, l.Start, "stray_x", 300); s.Length(l, "stray_len", 20);
s.Close();
"""

MEMBERS = r"""
static double[] FaceBox(IFeature f)
{
    double[] u = null; object[] faces = f.GetFaces() as object[];
    if (faces != null) foreach (object o in faces)
    {
        double[] b = ((IFace2)o).GetBox() as double[]; if (b == null) continue;
        if (u == null) { u = new double[6]; for (int i = 0; i < 3; i++) { u[i] = Math.Min(b[i], b[i + 3]); u[i + 3] = Math.Max(b[i], b[i + 3]); } }
        else for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], Math.Min(b[i], b[i + 3])); u[i + 3] = Math.Max(u[i + 3], Math.Max(b[i], b[i + 3])); }
    }
    return u;
}
static string Mm(double[] b) { if (b == null) return "none"; return string.Join(", ", b.Select(x => (x * 1000).ToString("0.###", CultureInfo.InvariantCulture)).ToArray()); }
static string Bmp(string f)
{
    byte[] h = File.ReadAllBytes(f); if (h.Length < 26) return "too short";
    return BitConverter.ToInt32(h, 18) + " x " + Math.Abs(BitConverter.ToInt32(h, 22)) + " px, " + h.Length + " bytes";
}
static string ViewText(IModelView mv)
{
    MathTransform o = mv.Orientation3; double[] d = o == null ? null : o.ArrayData as double[];
    MathVector t = mv.Translation3; double[] td = t == null ? null : t.ArrayData as double[];
    Func<double[], int, string> j = (a, n) => a == null ? "none" : string.Join(" ", a.Take(n).Select(x => x.ToString("0.####", CultureInfo.InvariantCulture)).ToArray());
    return "orientation " + j(d, 9) + " | scale " + mv.Scale2.ToString("0.######", CultureInfo.InvariantCulture) + " | translation " + j(td, 3);
}
static IFeature Named(IModelDoc2 doc, string name)
{
    for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
    {
        if (f.Name == name) return f;
        for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature) if (s.Name == name) return s;
    }
    return null;
}
"""

# The user's value of an application toggle. sw_exec turns some off around every script (10, 100, 477, and 77 when it is on) and
# writes the value it found to pref-restore.txt as "t <id> 1", so a toggle listed there is read from the file.
PREF_MEMBERS = r"""
static bool UserToggle(ISldWorks a, int id)
{
    bool v = a.GetUserPreferenceToggle(id);
    string pr = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "pref-restore.txt");
    string key = "t " + id + " ";
    if (File.Exists(pr)) foreach (string l in File.ReadAllLines(pr)) if (l.StartsWith(key, StringComparison.Ordinal)) v = l.Substring(key.Length).Trim() == "1";
    return v;
}
"""

# a and c: the two zoom calls on the Hole's faces, each rendered at 800 x 600 (no crop here: SaveBMP's own output).
ZOOM = r"""
string dir = @"%s"; Directory.CreateDirectory(dir);
IFeature hole = Named(doc, "Hole"); if (hole == null) Fail("no Hole");
double[] b = FaceBox(hole); print("a Hole face box (mm): " + Mm(b));
double[] g = new double[6];
for (int i = 0; i < 3; i++) { double c = (b[i] + b[i + 3]) / 2, h = Math.Max(Math.Abs(b[i + 3] - b[i]) / 2 * 1.3, 0.015); g[i] = c - h; g[i + 3] = c + h; }
doc.ShowNamedView2("", 7);
System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
doc.ViewZoomTo2(g[0], g[1], g[2], g[3], g[4], g[5]); long zoomMs = w.ElapsedMilliseconds;
string f1 = Path.Combine(dir, "a-viewzoomto2.bmp"); if (File.Exists(f1)) File.Delete(f1);
w.Restart(); bool ok1 = doc.SaveBMP(f1, 800, 600); long bmpMs = w.ElapsedMilliseconds;
print("a ViewZoomTo2 " + zoomMs + " ms; c SaveBMP(800, 600) " + ok1 + " in " + bmpMs + " ms: " + (File.Exists(f1) ? Bmp(f1) : "no file") + " -> " + f1);
object[] faces = hole.GetFaces() as object[]; doc.ClearSelection2(true);
foreach (object o in faces) ((IEntity)o).Select4(true, null);
doc.ShowNamedView2("", 7);
w.Restart(); doc.ViewZoomToSelection(); long selMs = w.ElapsedMilliseconds;
string f2 = Path.Combine(dir, "a-viewzoomtoselection.bmp"); if (File.Exists(f2)) File.Delete(f2);
bool ok2 = doc.SaveBMP(f2, 800, 600); doc.ClearSelection2(true);
print("a ViewZoomToSelection " + selMs + " ms; SaveBMP " + ok2 + ": " + (File.Exists(f2) ? Bmp(f2) : "no file") + " -> " + f2);
IModelView lv = doc.ActiveView as IModelView; double aspect = 3.0;
int[] vb = lv == null ? null : lv.GetVisibleBox() as int[]; if (vb != null && vb.Length == 4 && vb[3] > vb[1]) aspect = (vb[2] + 1.0) / (vb[3] - vb[1]);
int lw = Math.Min(7200, (int)(780 * aspect));
string f3 = Path.Combine(dir, "c-light-size.bmp"); if (File.Exists(f3)) File.Delete(f3);
w.Restart(); bool ok3 = doc.SaveBMP(f3, lw, 780);
print("c SaveBMP(" + lw + ", 780) as Light asks (780 high, the window's aspect " + aspect.ToString("0.###", CultureInfo.InvariantCulture) + " wide, then the middle 4:3 scaled to 800 x 600): " + ok3 + " in " + w.ElapsedMilliseconds + " ms: " + (File.Exists(f3) ? Bmp(f3) : "no file"));
""" % SHOTS

# b: what each piece of the light result costs on this part.
COSTS = r"""
System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
TrackSnap snap = Track.Deep(doc); long deepMs = w.ElapsedMilliseconds;
print("b Track.Deep " + deepMs + " ms, " + snap.ToJson().Length + " characters of JSON");
w.Restart(); TrackSnap snap2 = Track.Deep(doc); long deep2 = w.ElapsedMilliseconds;
w.Restart(); TrackDiff dd = Track.Diff(snap, snap2); long diffMs = w.ElapsedMilliseconds;
print("b Track.Deep again " + deep2 + " ms; Track.Diff " + diffMs + " ms, empty " + dd.Empty);
object[] solids = ((IPartDoc)doc).GetBodies2(0, true) as object[];
w.Restart();
double[] u = null;
foreach (object o in solids)
{
    IBody2 body = (IBody2)o; double[] dirs = { 1, 0, 0, -1, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 1, 0, 0, -1 };
    for (int k = 0; k < 6; k++)
    {
        double x, y, z; if (!body.GetExtremePoint(dirs[3 * k], dirs[3 * k + 1], dirs[3 * k + 2], out x, out y, out z)) { print("GetExtremePoint " + k + " returned false"); continue; }
        if (u == null) u = new double[] { x, y, z, x, y, z };
        u[0] = Math.Min(u[0], x); u[1] = Math.Min(u[1], y); u[2] = Math.Min(u[2], z); u[3] = Math.Max(u[3], x); u[4] = Math.Max(u[4], y); u[5] = Math.Max(u[5], z);
    }
}
long extMs = w.ElapsedMilliseconds;
print("b extreme points " + extMs + " ms: " + Mm(u));
w.Restart(); double[] pb = ((IPartDoc)doc).GetPartBox(true) as double[]; long pbMs = w.ElapsedMilliseconds;
print("b GetPartBox(true) " + pbMs + " ms: " + Mm(pb) + "  (on the plate the stray sketch reaches x = 320 mm)");
w.Restart(); IMassProperty2 m = doc.Extension.CreateMassProperty2() as IMassProperty2; m.UseSystemUnits = true; double v = m.Volume * 1e9, ar = m.SurfaceArea * 1e6; long massMs = w.ElapsedMilliseconds;
print("b IMassProperty2 " + massMs + " ms: volume " + Ctx.N(v) + " mm3, area " + Ctx.N(ar) + " mm2");
"""

VIEW = r"""
IModelView mv = doc.ActiveView as IModelView;
print("VIEW: " + ViewText(mv));
print("UNSAVED: " + doc.GetSaveFlag());
"""

# e: the option names and values; then "show errors at every rebuild" on for one call (its old value kept in a file and put back).
PREFS = r"""
foreach (string n in Enum.GetNames(typeof(swUserPreferenceToggle_e)))
{
    if (n.IndexOf("Rebuild", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Verif", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("WhatsWrong", StringComparison.OrdinalIgnoreCase) < 0) continue;
    int id = (int)Enum.Parse(typeof(swUserPreferenceToggle_e), n); string val;
    try { bool live = app.GetUserPreferenceToggle(id), user = UserToggle(app, id); val = user.ToString() + (user != live ? " (sw_exec has it " + live + " for this script)" : ""); } catch (Exception x) { val = "throws " + x.GetType().Name; }
    print("e " + n + " = " + id + ": " + val);
}
"""

ERRORS_ON = r"""
string dir = @"%s"; Directory.CreateDirectory(dir); string keep = Path.Combine(dir, "show-errors-was.txt");
int id = (int)Enum.Parse(typeof(swUserPreferenceToggle_e), "swShowErrorsEveryRebuild");
bool was = UserToggle(app, id);
if (!File.Exists(keep)) File.WriteAllText(keep, was.ToString());
app.SetUserPreferenceToggle(id, true);
print("e swShowErrorsEveryRebuild (" + id + ") was " + was + " for the user; on from now (sw_exec puts back only what it turned off itself); the value from before the probe is in " + keep);
""" % SHOTS

# 77 cannot be put back from a script: sw_exec turns it off around every script that starts with it on and sets it on again
# afterwards, whatever the script did (Exec.cs, Light.ErrorsOff), as with toggle 101 in common.py's RESTORE. So this step compares the
# user's value with the record and says what to set by hand.
ERRORS_BACK = r"""
string keep = Path.Combine(@"%s", "show-errors-was.txt");
int id = (int)Enum.Parse(typeof(swUserPreferenceToggle_e), "swShowErrorsEveryRebuild");
bool now = UserToggle(app, id);
if (!File.Exists(keep)) print("e nothing recorded (no " + keep + "); swShowErrorsEveryRebuild is " + now + " outside sw_exec");
else
{
    bool was = bool.Parse(File.ReadAllText(keep).Trim());
    if (now == was) { File.Delete(keep); print("e swShowErrorsEveryRebuild is " + now + ", as before the probe; deleted " + keep); }
    else print("e SHOW ERRORS DIFFERS: swShowErrorsEveryRebuild is " + now + " but was " + was + " before the probe, and no script can change it back. Set it by hand: Tools > Options > System Options > Messages/Errors/Warnings, Show errors every rebuild " + (was ? "on" : "off") + "; then delete " + keep + ".");
}
""" % SHOTS

# f: Light.NormalTo's orientation against SOLIDWORKS' Normal To on the same sketch.
NORMAL = r"""
IModelView mv = doc.ActiveView as IModelView;
IFeature skf = Named(doc, "Hole sketch"); if (skf == null) Fail("no Hole sketch");
ISketch sk = skf.GetSpecificFeature2() as ISketch;
double[] d = sk.ModelToSketchTransform.ArrayData as double[];
double[] r = new double[16]; for (int i = 0; i < 9; i++) r[i] = d[i]; r[12] = 1;
MathTransform rot = (app.GetMathUtility() as IMathUtility).CreateTransform(r) as MathTransform;
mv.Orientation3 = rot; doc.GraphicsRedraw2();
print("f Light.NormalTo: " + ViewText(mv));
doc.ClearSelection2(true); skf.Select2(false, 0);
try { doc.ShowNamedView2("*Normal To", -1); print("f Normal To:      " + ViewText(mv)); } catch (Exception x) { print("f ShowNamedView2(\"*Normal To\", -1) throws " + x.Message); }
doc.ClearSelection2(true);
doc.ShowNamedView2("", 7);
"""

DOCK = ntpath.join(ntpath.dirname(WORK), "dock2", "dock2-v39-rear-block-sw.SLDPRT")  # the user's file: opened read-only, never saved
DOCK_COPY = ntpath.join(WORK, "p38_dock_copy.SLDPRT")

# An edit on the dock copy (as P37's TOUCH): suppress the last solid feature, for one light result with its image.
TOUCH = r"""
IFeature last = null;
for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature)
{
    string t = f.GetTypeName2();
    if (!t.EndsWith("Folder") && t != "ProfileFeature" && t != "OriginProfileFeature" && t != "RefPlane" && t != "MaterialFolder" && !t.Contains("Light") && t != "DetailCabinet") last = f;
}
if (last == null) Fail("no feature to suppress");
doc.ClearSelection2(true); last.Select2(false, 0);
doc.EditSuppress2(); doc.EditRebuild3();
print("suppressed " + last.Name);
"""

# b on the part K2's 1 s target is set on: the pieces, a call that changes nothing, and one edit with its image (times in the log).
DOCK_STEPS = []
if os.path.exists(DOCK):
    DOCK_STEPS = [
        ("note", "b on a server copy of the dock rear block (the original is opened read-only and closed unchanged)"),
        ("sw_session", {"action": "close", "name": "p38_dock_copy", "discard": True}),
        ("sw_session", {"action": "open", "path": DOCK, "read_only": True}),
        ("expect", "read-only"),
        ("sw_session", {"action": "save_as", "path": DOCK_COPY, "copy": True, "overwrite": True}),
        ("expect_error", False),
        ("sw_session", {"action": "close", "name": "dock2-v39-rear-block-sw"}),
        ("expect_error", False),
        ("sw_session", {"action": "open", "path": DOCK_COPY}),
        ("expect_error", False),
        ("sw_exec", {"code": COSTS, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
        ("sw_exec", {"code": VIEW, "members": MEMBERS, "rebuild": False, "checkpoint": False}),
        ("log", 2),
        ("sw_exec", {"code": TOUCH}),
        ("expect_images", 1),
        ("log", 8),
        ("note", "b: K2's target is the 'light result' line under 1 s; record it, and the image time, in docs/PROBES.md P38"),
        ("sw_session", {"action": "close", "name": "p38_dock_copy", "discard": True}),
    ]
else:
    print("P38: no dock rear block at " + DOCK + " on this host; b runs on the plate only")

STEPS = [
    ("sw_session", {"action": "close", "name": "p38_light", "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": ZOOM, "members": MEMBERS, "checkpoint": False, "render": False}),
    ("note", "a: compare the two pictures named above (both iso, zoomed to the Hole)"),
    ("sw_exec", {"code": COSTS, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("sw_exec", {"code": PREFS, "members": PREF_MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),

    # d: the user's view around an edit with its image; the Light timings are in the server log
    ("sw_exec", {"code": VIEW, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("capture", ("view0", r"^VIEW: (.*)$")),
    ("sw_set_dimensions", {"values": {"hole_d@Hole sketch": 12}}),
    ("expect_images", 1),
    ("note", "d and f: the image above should look normal to 'Hole sketch' (the edited dimension's sketch)"),
    ("log", 8),
    ("sw_exec", {"code": VIEW, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("expect", "VIEW: {view0}"),
    ("sw_parameters", {"action": "set", "name": "pw", "value": 110}),
    ("expect_images", 1),
    ("log", 8),
    ("sw_exec", {"code": VIEW, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("expect", "VIEW: {view0}"),
    # d: a restore reopens the part clean; its image must not leave it with unsaved changes
    ("sw_session", {"action": "restore"}),
    ("sw_exec", {"code": VIEW, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("expect", "UNSAVED: False"),

    # e: a change that breaks the rebuild with "show errors at every rebuild" on
    ("sw_exec", {"code": ERRORS_ON, "members": PREF_MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("sw_set_dimensions", {"values": {"hole_x@Hole sketch": 500}}),  # the hole off the plate: the cut fails and is put back
    ("sw_dialog", {"action": "list"}),
    ("note", "e: a What's Wrong dialog listed above means Light.ErrorsOff did not hold it back; close it with sw_dialog press"),
    ("sw_exec", {"code": ERRORS_BACK, "members": PREF_MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),
    ("note", "e: SHOW ERRORS DIFFERS above means the option must be set by hand (no script can turn it off while sw_exec manages it)"),
    ("sw_exec", {"code": PREFS, "members": PREF_MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),

    # f
    ("sw_exec", {"code": NORMAL, "members": MEMBERS, "rebuild": False, "checkpoint": False, "render": False}),

    ("sw_session", {"action": "close", "name": "p38_light", "discard": True}),
] + DOCK_STEPS + [
    RESTORE_STEP,
]
