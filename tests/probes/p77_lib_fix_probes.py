# P77 (2026-12-12): the library agent's confirmation probes for the camera module fixes (tests/t25_lib_fixes.py covers the same ground
# as tests). Each block's expectation is in its comment; results go to docs/PROBES.md. Scratch parts only, closed with discard.

# MERGE: Issue 2: does sgMERGEPOINTS merge a circle's centre with a CenterRect centre point, and if not, does the new fallback hold them? Run on a new scratch part.
# Expect: Either a merge (point count drops by 1 and both ids are equal afterwards), or the line 'Coincident ..: SOLIDWORKS did not merge the two points, so a coincident relation holds them.' (or the horizontal/vertical fallback line) with the ids still different. Never different ids with no printed line. Record which of these happens in PROBES.
MERGE = r"""
SkSketch s = Sk.Begin("Front Plane", "probe merge");
SkRect r = s.CenterRect(30, 20, 60, 40);
SkCircle c = s.Circle(30, 20, 12);
int before = ((object[])s.S.GetSketchPoints2()).Length;
string ids = c.Center.Id + ", " + r.Center.Id;
s.Coincident(c.Center, r.Center);
int after = ((object[])s.S.GetSketchPoints2()).Length;
print("points " + before + " -> " + after + "; " + ids + " -> " + c.Center.Id + ", " + r.Center.Id + "; status " + SkRead.StatusName(s.S.GetConstrainedStatus()));
s.Close(allowUnderDefined: "probe");
"""

# COINC: Issue 2 fallback: does sgCOINCIDENT between two of the sketch's own points add a relation, and of which type (9 or 42)?
# Expect: The relation count grows by 1, with a new key starting '9:' or '42:' that names the two point ids. If nothing is added, only the horizontal plus vertical point fallback holds such points.
COINC = r"""
SkSketch s = Sk.Begin("Front Plane", "probe coincident");
SkRect r = s.CenterRect(30, 20, 60, 40);
SkCircle c = s.Circle(30, 20, 12);
object[] r0 = s.S.RelationManager.GetRelations(0) as object[];
doc.ClearSelection2(true); c.Center.P.Select4(true, null); r.Center.P.Select4(true, null);
doc.SketchAddConstraints("sgCOINCIDENT"); doc.ClearSelection2(true);
object[] r1 = s.S.RelationManager.GetRelations(0) as object[];
print("relations " + (r0 == null ? 0 : r0.Length) + " -> " + (r1 == null ? 0 : r1.Length));
if (r1 != null) foreach (object o in r1) print("  " + SkRead.RelKey((ISketchRelation)o));
s.Close(allowUnderDefined: "probe");
"""

# ANGLE: Issue 7: where Angle places its text by default and with supplement: true, on the user's 98/82 case.
# Expect: 'default 98' and 'supplement 82'.
ANGLE = r"""
SkSketch s = Sk.Begin("Front Plane", "probe angle");
double ax = 40 * Math.Cos(98 * Math.PI / 180), ay = 40 * Math.Sin(98 * Math.PI / 180);
SkPath p = s.Polyline(false, 40, 0, 0, 0, ax, ay);
SkDim a1 = s.Angle(p.Lines[0], p.Lines[1], "corner_a");
print("default " + Ctx.N(a1.Value));
s.DeleteDim("corner_a");
SkDim a2 = s.Angle(p.Lines[0], p.Lines[1], "tilt_a", double.NaN, true);
print("supplement " + Ctx.N(a2.Value));
s.Close(allowUnderDefined: "probe");
"""

# UNLINK: Issue 19: what IEquationMgr does on unlink, which P75 and P75b did not try. The same run checks the append and file-unchanged behaviour that Par.Link relies on. Run on a new scratch part.
# Expect: Linked: 3 equations (own_v plus lw = 50 and lh = 25 appended), file unchanged True. Unlinked: either 3 equations with the same values (Par.Unlink prints the plain line) or 1 equation (Par.Unlink writes lw and lh back as the part's own). Record which in PROBES.
UNLINK = r"""
string f = Path.Combine(Path.GetTempPath(), "swmcp_probe_link.equations.txt");
string txt = "\"lw\" = 50mm 'width\r\n\"lh\" = \"lw\" / 2 'half\r\n";
File.WriteAllText(f, txt);
Par.Set("own_v", 7, note: "the part's own");
IEquationMgr em = (IEquationMgr)doc.GetEquationMgr();
print("before: " + em.GetCount() + " equations, linked " + em.LinkToFile);
em.FilePath = f; em.LinkToFile = true; bool u = em.UpdateValuesFromExternalEquationFile(); em.EvaluateAll(); doc.EditRebuild3();
print("linked: update " + u + ", " + em.GetCount() + " equations, linked " + em.LinkToFile + ", path " + em.FilePath + ", file unchanged " + (File.ReadAllText(f) == txt));
for (int i = 0; i < em.GetCount(); i++) print("  " + em.get_Equation(i) + " = " + Ctx.N(em.get_Value(i)) + (em.get_GlobalVariable(i) ? " (global)" : ""));
em.LinkToFile = false; em.EvaluateAll(); doc.EditRebuild3();
print("unlinked: " + em.GetCount() + " equations, linked " + em.LinkToFile + ", path '" + em.FilePath + "'");
for (int i = 0; i < em.GetCount(); i++) print("  " + em.get_Equation(i) + " = " + Ctx.N(em.get_Value(i)));
"""

# SNAP: Issue 10: does SetSystemValue3 at Close set a dimension of the closed, non-traced sketch to the exact value?
# Expect: The line 'SET snap_w 15.0001 -> 15 mm: drawn off the expected size by rounding only (Sk.LengthTol)', then 'snap_w 15, status' fully defined. If SOLIDWORKS does not take the value, the result shows 'SKETCH NOTE: snap_w stays 15.0001 mm'.
SNAP = r"""
SkSketch s = Sk.Begin("Top Plane", "probe snap");
SkRect r = s.CornerRect(0, 0, 15.0001, 10);
s.Coincident(r.BL, s.Origin);
s.Length(r.Bottom, "snap_w", 15); s.Length(r.Left, "snap_h", 10);
s.Close();
IDimension d = (IDimension)doc.Parameter("snap_w@probe snap");
print("snap_w " + Ctx.N(((double[])d.GetSystemValue3(1, null))[0] * 1000, 8) + ", status " + SkRead.StatusName(((ISketch)Sk.Feature(doc, "probe snap").GetSpecificFeature2()).GetConstrainedStatus()));
"""

# BIND: Issue 6: IsReference and DrivenState of a sketch dimension when plain, when linked, and after Unbind, both before and after a rebuild.
# Expect: plain False/2. linked False/1 (P8). unbound + rebuild False/2. The 'unbound' line before the rebuild shows whether Par.Bind needs its rebuild-and-reread step (DrivenState 1 there).
BIND = r"""
Par.Set("pw", 60, note: "probe");
SkSketch s = Sk.Begin("Top Plane", "probe bind");
SkRect r = s.CornerRect(0, 0, 60, 40); s.Coincident(r.BL, s.Origin);
s.Length(r.Bottom, "pw_d", 60); s.Length(r.Left, "ph_d", 40); s.Close();
IDimension d = (IDimension)doc.Parameter("pw_d@probe bind");
print("plain: reference " + d.IsReference() + ", DrivenState " + d.DrivenState);
Par.Bind("pw_d@probe bind", "pw"); doc.EditRebuild3();
print("linked: reference " + d.IsReference() + ", DrivenState " + d.DrivenState);
Par.Unbind("pw_d@probe bind");
print("unbound: reference " + d.IsReference() + ", DrivenState " + d.DrivenState);
doc.EditRebuild3();
print("unbound + rebuild: reference " + d.IsReference() + ", DrivenState " + d.DrivenState);
"""

# TANGENT: Issue 4: does SOLIDWORKS refuse a through-all cut whose circle is tangent to a wall, and does the failure carry the touch text and the swFeatureError_e name?
# Expect: A 'cut: ...' line, either 'was not created from' or "has a rebuild error (<name>, code N)", ending with "In 'Probe wall hole sketch' a curve touches ... circle .. (Ø10, centre 25, 0) touches the planar face, normal model +X". If there is no 'cut:' line, SOLIDWORKS built the tangent cut, and t25's issue 4 step needs another case.
TANGENT = r"""
SkSketch s = Sk.Begin("Top Plane", "Probe plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "pl_w", 60); s.Length(r.Left, "pl_d", 40); s.Close();
Ft.Extrude("Probe plate", "Probe plate sketch", Ft.Blind(10));
IFace2 top = Pick.FaceAt(0, 10, 0);
SkSketch h = Sk.Begin(top, "Probe wall hole sketch").For(Sk.Use.Cut);
double[] c = h.FromModel(25, 10, 0); SkCircle k = h.Circle(c[0], c[1], 10);
h.Horizontal(h.Origin, k.Center); h.DistH(h.Origin, k.Center, "wh_x"); h.Dia(k, "wh_d", 10); h.Close();
try { Ft.Cut("Probe wall hole", "Probe wall hole sketch", Ft.ThroughAll()); } catch (__ScriptFail e) { print("cut: " + e.Message); }
"""

# ARCDIR: FtTouch reads ISketchArc.GetRotationDir() == 1 as counter-clockwise when it decides whether a touch point lies on an arc.
# Expect: 'ccw 1, cw -1'. Any other pair means FtTouch.TouchCurves must invert Ccw.
ARCDIR = r"""
SkSketch s = Sk.Begin("Front Plane", "probe arcs");
SkArc a = s.Arc(0, 0, 10, 0, 0, 10, true);
SkArc b = s.Arc(30, 0, 40, 0, 30, -10, false);
print("ccw " + ((ISketchArc)a.Seg).GetRotationDir() + ", cw " + ((ISketchArc)b.Seg).GetRotationDir());
s.Close(allowUnderDefined: "probe");
"""


def new(var):
    return [("sw_session", {"action": "new", "kind": "part"}), ("capture", (var, r"New part from [^:]+: (.+?) \(part")), ("expect_error", False)]

def close(var):
    return [("sw_session", {"action": "close", "name": "{%s}" % var, "discard": True})]

STEPS = new("a") + [
    ("sw_exec", {"code": MERGE}), ("sw_exec", {"code": COINC}), ("sw_exec", {"code": ANGLE}),
    ("sw_exec", {"code": SNAP}), ("sw_exec", {"code": BIND}), ("sw_exec", {"code": ARCDIR}),
] + close("a") + new("b") + [("sw_exec", {"code": UNLINK})] + close("b") + new("c") + [("sw_exec", {"code": TANGENT})] + close("c") + [("sw_status", {})]
