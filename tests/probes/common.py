# Shared helpers for the probes (docs/DESIGN.md section 6). Scratch parts live in <work_dir>\probes (tests/host.py; the folder is
# made on Windows only).
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))  # tests/, for host.py
from host import work  # noqa: E402

WORK = work("probes")
P01_PART = WORK + r"\p01_sketch.SLDPRT"

MEMBERS = r'''
static string Ids(object id) { if (id == null) return "null"; Array a = id as Array; if (a == null) return id.ToString(); List<string> l = new List<string>(); foreach (object o in a) l.Add(Convert.ToString(o, CultureInfo.InvariantCulture)); return "[" + string.Join(",", l.ToArray()) + "]"; }
static string Rels(ISketch sk) {
  object[] rs = sk.RelationManager.GetRelations(0) as object[];
  if (rs == null) return "0 rel";
  StringBuilder b = new StringBuilder(rs.Length + " rel:");
  foreach (object o in rs) { ISketchRelation r = (ISketchRelation)o; int[] et = r.GetEntitiesType() as int[];
    b.Append(" " + r.GetRelationType() + "(" + (et == null ? "?" : string.Join("/", et.Select(x => x.ToString()).ToArray())) + ")"); }
  return b.ToString();
}
static string Pts(ISketch sk) { object[] ps = sk.GetSketchPoints2() as object[]; if (ps == null) return "0 pts"; StringBuilder b = new StringBuilder(ps.Length + " pts:");
  foreach (object o in ps) { ISketchPoint p = (ISketchPoint)o; b.AppendFormat(CultureInfo.InvariantCulture, " ({0:0.###},{1:0.###},{2:0.###} t{3} s{4} id{5})", p.X * 1000, p.Y * 1000, p.Z * 1000, p.Type, p.Status, Ids(p.GetID())); }
  return b.ToString(); }
static string Segs(ISketch sk) { object[] ss = sk.GetSketchSegments() as object[]; if (ss == null) return "0 segs"; StringBuilder b = new StringBuilder(ss.Length + " segs:");
  foreach (object o in ss) { ISketchSegment s = (ISketchSegment)o; b.AppendFormat(" [type{0} c{1} s{2} id{3}]", s.GetType(), s.ConstructionGeometry ? 1 : 0, s.Status, Ids(s.GetID())); }
  return b.ToString(); }
static string St(ISketch sk) { return "status " + sk.GetConstrainedStatus() + ", " + Rels(sk); }
static ISketch OpenOn(string plane) { doc.ClearSelection2(true); if (!doc.Extension.SelectByID2(plane, "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no " + plane);
  doc.SketchManager.InsertSketch(true); ISketch s = doc.SketchManager.ActiveSketch; if (s == null) Fail("no active sketch on " + plane); return s; }
static IFeature CloseSk() { doc.SketchManager.InsertSketch(true); IFeature f = doc.FeatureByPositionReverse(0) as IFeature; return f; }
'''

# Preferences on any host (ground rule 11; docs/DESIGN.md V1). RECORD_STEP, run before a probe's first script that changes a
# toggle, writes the values this install has of toggles 9 (sketch automatic relations), 101 (set driven by default) and 249
# (sketch inference) to %LOCALAPPDATA%\sw-mcp\probe-toggles.txt, unless that file already exists (an earlier probe's record is
# kept: its values are the ones from before the probes). 101 is read from sw_exec's own pref-restore.txt when sw_exec changed it
# for this script (it turns 101 on around every script), else from SOLIDWORKS.
RECORD = r'''
string dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp");
string rec = Path.Combine(dir, "probe-toggles.txt"), pr = Path.Combine(dir, "pref-restore.txt");
if (File.Exists(rec)) { print("kept the earlier record " + rec + ": " + File.ReadAllText(rec).Replace("\r\n", " ").Trim()); return null; }
bool v101 = app.GetUserPreferenceToggle(101);
if (File.Exists(pr)) foreach (string l in File.ReadAllLines(pr)) if (l.StartsWith("t 101 ")) v101 = l.Substring(6).Trim() == "1";
string text = "9=" + app.GetUserPreferenceToggle(9) + "\r\n101=" + v101 + "\r\n249=" + app.GetUserPreferenceToggle(249) + "\r\n";
Directory.CreateDirectory(dir); File.WriteAllText(rec, text);
print("recorded " + rec + ": " + text.Replace("\r\n", " ").Trim());
'''
RECORD_STEP = ("sw_exec", {"code": RECORD})

# Every probe ends with this step: a native fault inside a script skips the script's own finally blocks (p02, 11:59 am PST
# 2026-12-11), so preferences are put back from a separate call. Only values recorded on this host by RECORD_STEP are put back;
# with no record no toggle is changed (the Parallels VM's values are never forced onto another install). Toggle 101 cannot be set
# from a script: sw_exec turns it on around every script and puts back what it found, so a 101 that differs from the record is
# reported for the user to set by hand. The record is deleted once every value matches it.
RESTORE = r'''
// 10 and 100 are not checked here: since Phase 1 sw_exec itself turns them off around every script and puts them back after it.
string dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp");
string rec = Path.Combine(dir, "probe-toggles.txt"), pr = Path.Combine(dir, "pref-restore.txt");
if (!File.Exists(rec)) print("no probe-toggles.txt record on this host: no toggle changed");
else
{
  bool same = true;
  foreach (string l in File.ReadAllLines(rec))
  {
    string[] kv = l.Split('='); int t; bool want;
    if (kv.Length != 2 || !int.TryParse(kv[0].Trim(), out t) || !bool.TryParse(kv[1].Trim(), out want)) continue;
    if (t == 101)
    {
      bool after = app.GetUserPreferenceToggle(101);
      if (File.Exists(pr)) foreach (string q in File.ReadAllLines(pr)) if (q.StartsWith("t 101 ")) after = q.Substring(6).Trim() == "1";
      if (after != want) { same = false; print("TOGGLE 101 DIFFERS: it will be " + after + " after this call but was " + want + " before the probes. Set it by hand: Tools > Options > System Options > Sketch, Over defining dimensions, Set driven by default " + (want ? "on" : "off") + "."); }
      continue;
    }
    bool was = app.GetUserPreferenceToggle(t);
    if (was != want) { app.SetUserPreferenceToggle(t, want); bool now = app.GetUserPreferenceToggle(t); print("restored toggle " + t + ": " + was + " -> " + now); if (now != want) same = false; }
  }
  if (same) { File.Delete(rec); print("toggles 9, 101 and 249 match the record; deleted " + rec); }
  else print("kept " + rec + " for the next RESTORE");
}
// A drawing's sheet sketch reads as the ActiveSketch and is not an open sketch (shared/OpenSketch.cs; p24, p37 and p38 printed "closed a
// sketch left open" with t03_plate_drawing active). doc is IModelDoc2: GetType() is SOLIDWORKS' document type, 3 = drawing.
ISketchManager sm0 = doc == null ? null : doc.SketchManager; if (sm0 != null) { if (sm0.ActiveSketch != null && doc.GetType() != 3) { sm0.InsertSketch(true); print("closed a sketch left open"); } if (sm0.AddToDB) { sm0.AddToDB = false; print("AddToDB -> False"); } if (!sm0.AutoInference) { sm0.AutoInference = true; print("AutoInference -> True"); } }
print("preferences checked");
'''
RESTORE_STEP = ("sw_exec", {"code": RESTORE})
