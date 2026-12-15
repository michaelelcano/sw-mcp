# P42 (docs/DESIGN.md section 6, Phase 5; decides M13 and M10's table route): does an MMGS part take a global variable written in inches,
# and can this seat read a sheet-metal gauge table (.xlsx) with or without Excel? It decides Sm.SetIn in lib/FtSheet.cs (DESIGN's
# Par.SetIn) and whether M10 may use gauge or bend tables or stays on sm_k only.
# Decides
#   - which inch texts IEquationMgr.Add2 accepts in an MMGS part (0.25in, 1/4in, (1/4)in, 0.25 in, 1/4 in, 0.25*1in, with 6.35mm and
#     a bare 0.25 as controls): the equation text SOLIDWORKS keeps, IEquationMgr.Status, and what get_Value returns (6.35 in document
#     units, 0.25, or 0.00635);
#   - whether Par.Get, Par.Eval and ParRead read an inch variable as 6.35 mm (lib/Par.cs assumes document units);
#   - whether a blind extrude depth bound to "sm_t" = 0.25in measures 6.35 mm, and whether "sm_t" = 0.1875in then rebuilds it to
#     4.7625 mm, both by Par.Expr and by sw_parameters set (the tool path), and whether the inch text survives a save and reopen;
#   - whether Excel is installed (the Excel.Application ProgID, its CurVer, the App Paths entry in both registry views);
#   - where this seat keeps gauge and bend tables (the string preferences naming them, files under the install and ProgramData);
#   - whether a base flange takes a gauge table through its feature data, and the thickness that comes back: whether the seat reads
#     the .xlsx table at all, with or without Excel.
# Signatures assumed, and why: IEquationMgr.Add2(index, text, solve) -> int, get_Value(i), get_Equation(i), get_GlobalVariable(i) and
# Status are typed, as lib/Par.cs already compiles them. The gauge-table members are unknown (docs/PROBES.md has no lead), so every
# property and zero-argument method of the base-flange and sheet-metal data whose name holds Gauge or Table is printed, Get* methods
# holding Gauge are called (on a definition read from a live feature, not a fresh one), and the write tries the candidate names in
# order (UseGaugeTable / UseGaugeTables; GaugeTablePath / TableFile / GaugeTable / GaugeTableFile) through AccessSelections and
# ModifyDefinition, as p39 writes sheet-metal data. The ProgID lookup does not start Excel. The base flange comes from the
# library's Ft.BaseFlange (t19a, 2026-12-12). Scratch parts <work_dir>\probes\p42_part.SLDPRT and p42_gauge.SLDPRT, both closed at the
# end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39_sheet_metal import SM_MEMBERS  # noqa: E402

PART = WORK + r"\p42_part.SLDPRT"
GAUGE_PART = WORK + r"\p42_gauge.SLDPRT"

DOCS = ("sw_api_docs", {"query": "IEquationMgr.Add2;IEquationMgr.Add3;IEquationMgr.get_Value;IEquationMgr.Status;IBaseFlangeFeatureData.*Gauge*;"
                        "IBaseFlangeFeatureData.*Table*;ISheetMetalFeatureData.*Gauge*;ISheetMetalFeatureData.*Table*;Gauge;"
                        "enum:swUserPreferenceStringValue_e:*Gauge*;enum:swUserPreferenceStringValue_e:*Bend*;"
                        "enum:swUserPreferenceStringValue_e:*SheetMetal*;enum:swUnitSystem_e;enum:swLengthUnit_e", "max_lines": 200})

P42_MEMBERS = r'''
static string F(double v) { return v.ToString("R", CultureInfo.InvariantCulture) + " (" + Math.Round(v, 6).ToString(CultureInfo.InvariantCulture) + ")"; }
static string TryAdd(IEquationMgr em, string name, string rhs)
{
  string text = "\"" + name + "\" = " + rhs; int k = -99; string err = "";
  try { k = em.Add2(-1, text, true); } catch (Exception x) { err = " threw " + Msg(x); }
  string r = "P42 Add2(-1, " + text + ", true) -> " + k + err + ", Status " + em.Status;
  if (k >= 0) { try { r += ", kept " + em.get_Equation(k) + ", get_Value " + F(em.get_Value(k)) + ", GlobalVariable " + em.get_GlobalVariable(k); } catch (Exception x) { r += ", read threw " + Msg(x); } }
  return r;
}
// What the library reads for a parameter: Par.Get (get_Value) and ParRead's line.
static string ParLine(string name)
{
  string g; try { g = F(Par.Get(name)); } catch (Exception x) { g = "threw " + Msg(x); }
  ParInfo p = null; try { p = ParRead.Get(name); } catch (Exception x) { g += ", ParRead threw " + Msg(x); }
  return name + ": Par.Get " + g + (p == null ? ", ParRead none" : ", ParRead {Expression " + p.Expression + ", Note " + p.Note + ", Kind " + p.Kind + ", Value " + F(p.Value) +
    ", Drives " + string.Join("/", p.Drives.ToArray()) + "}");
}
static string Reg(Microsoft.Win32.RegistryKey root, string key)
{
  try { using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(key)) return k == null ? "none" : Convert.ToString(k.GetValue("")); }
  catch (Exception x) { return "threw " + Msg(x); }
}
static string Excel()
{
  Type t = null; string te = ""; try { t = Type.GetTypeFromProgID("Excel.Application"); } catch (Exception x) { te = " threw " + Msg(x); }
  return "P42 Excel: ProgID Excel.Application " + (t == null ? "not registered" + te : "registered, CLSID " + t.GUID) +
    ", CurVer " + Reg(Microsoft.Win32.Registry.ClassesRoot, @"Excel.Application\CurVer") +
    ", App Paths excel.exe " + Reg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\excel.exe") +
    ", WOW6432Node App Paths excel.exe " + Reg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\excel.exe") +
    ", ACE OLEDB 12.0 " + Reg(Microsoft.Win32.Registry.ClassesRoot, @"Microsoft.ACE.OLEDB.12.0\CLSID") + ", 16.0 " + Reg(Microsoft.Win32.Registry.ClassesRoot, @"Microsoft.ACE.OLEDB.16.0\CLSID") +
    "; this process is " + (IntPtr.Size * 8) + "-bit";
}
static void Dirs(string dir, int depth, List<string> hits)
{
  if (depth > 6 || hits.Count > 40) return; string[] subs;
  try { subs = Directory.GetDirectories(dir); } catch { return; }
  foreach (string s in subs)
  {
    string n = Path.GetFileName(s).ToLowerInvariant();
    if (n.Contains("gauge") || n.Contains("bend table") || n.Contains("bendtable")) hits.Add(s); else Dirs(s, depth + 1, hits);
  }
}
// Gauge and bend tables under the install folder and ProgramData\SOLIDWORKS: folders whose name holds gauge or bend table, and their files.
static List<string> TableList(StringBuilder b)
{
  List<string> roots = new List<string>(), dirs = new List<string>(), files = new List<string>();
  string exe = app.GetExecutablePath(); if (!string.IsNullOrEmpty(exe)) roots.Add(exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(exe) : exe);
  roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SOLIDWORKS"));
  foreach (string r in roots) { b.Append("P42 table search root " + r + (Directory.Exists(r) ? "" : " (missing)") + "\n"); if (Directory.Exists(r)) Dirs(r, 0, dirs); }
  foreach (string d in dirs)
  {
    string[] fs; try { fs = Directory.GetFiles(d); } catch (Exception x) { b.Append("P42 table folder " + d + " threw " + Msg(x) + "\n"); continue; }
    b.Append("P42 table folder " + d + ": " + fs.Length + " files " + string.Join(", ", fs.Take(12).Select(q => Path.GetFileName(q)).ToArray()) + (fs.Length > 12 ? ", ..." : "") + "\n");
    files.AddRange(fs);
  }
  return files;
}
static string PrefsWith(params string[] words)
{
  List<string> l = new List<string>();
  foreach (string tn in new string[] { "swUserPreferenceStringValue_e", "swUserPreferenceToggle_e", "swUserPreferenceIntegerValue_e" })
  {
    Type t = Enm(tn); if (t == null) { l.Add(tn + " not in this interop"); continue; }
    foreach (string n in Enum.GetNames(t))
    {
      if (!words.Any(w => n.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
      int id = Convert.ToInt32(Enum.Parse(t, n)); object v;
      try { v = tn.Contains("String") ? (object)app.GetUserPreferenceStringValue(id) : tn.Contains("Toggle") ? (object)app.GetUserPreferenceToggle(id) : (object)app.GetUserPreferenceIntegerValue(id); }
      catch (Exception x) { v = "threw " + Msg(x); }
      l.Add(n + " (" + id + ") = " + Show(v));
    }
  }
  return string.Join("; ", l.ToArray());
}
// Properties and zero-argument methods of the interface whose names hold Gauge or Table; Get* methods holding Gauge are called.
static string GaugeMembers(object o, string iface)
{
  Type t = Api(iface); if (t == null) return iface + ": not in this interop";
  if (o == null || !t.IsInstanceOfType(o)) return iface + ": not supported by this object";
  Func<string, bool> hit = n => n.IndexOf("gauge", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("table", StringComparison.OrdinalIgnoreCase) >= 0;
  List<string> l = new List<string>();
  foreach (System.Reflection.PropertyInfo p in t.GetProperties())
  {
    if (!hit(p.Name) && p.Name != "Thickness" && p.Name != "BendRadius") continue;
    if (!p.CanRead || p.GetIndexParameters().Length > 0) { l.Add(p.Name + " (not read)"); continue; }
    object v; try { v = p.GetValue(o, null); } catch (Exception x) { v = "threw " + Msg(x); }
    l.Add(p.Name + (p.CanWrite ? "" : " (ro)") + " = " + (v is double && (p.Name == "Thickness" || p.Name == "BendRadius") ? Mm(v) : Show(v)));
  }
  foreach (System.Reflection.MethodInfo m in t.GetMethods())
  {
    if (m.IsSpecialName || !hit(m.Name)) continue;
    string sig = m.Name + "(" + string.Join(", ", m.GetParameters().Select(q => (q.ParameterType.IsByRef ? "ref " : "") + q.ParameterType.Name.TrimEnd('&') + " " + q.Name).ToArray()) + ") : " + m.ReturnType.Name;
    if (m.GetParameters().Length == 0 && m.Name.StartsWith("Get") && m.Name.IndexOf("gauge", StringComparison.OrdinalIgnoreCase) >= 0)
    { object v; try { v = m.Invoke(o, null); } catch (Exception x) { v = "threw " + Msg(x); } sig += " = " + Show(v); }
    l.Add(sig);
  }
  return iface + " {" + string.Join("; ", l.ToArray()) + "}";
}
// Points the first base-flange (else sheet-metal) data at the gauge table and reads back what the rebuild gives.
static string GaugeTrial(string table)
{
  StringBuilder b = new StringBuilder(); IFeature target = null; string tIface = null;
  foreach (IFeature f in Walk())
  {
    object d = null; try { d = f.GetDefinition(); } catch { }
    foreach (string i in Ifaces(d))
    {
      if (i != "IBaseFlangeFeatureData" && i != "ISheetMetalFeatureData") continue;
      b.Append("P42 gauge members of '" + f.Name + "' [" + f.GetTypeName2() + "]: " + GaugeMembers(d, i) + "\n");
      if (target == null || (i == "IBaseFlangeFeatureData" && tIface != i)) { target = f; tIface = i; }
    }
  }
  if (target == null) return b + "P42 gauge: no base-flange or sheet-metal data in the tree (" + Types() + ")\n";
  if (table == null) return b + "P42 gauge: no gauge table file found, so no write was tried\n";
  double v0 = Vol(); object dd = target.GetDefinition();
  b.Append("P42 gauge write on '" + target.Name + "' (" + tIface + ") with " + table + ": AccessSelections -> " + Show(Late(dd, "AccessSelections", doc, null)) +
    "; " + SetFirst(dd, true, "UseGaugeTable", "UseGaugeTables") + "; " + SetFirst(dd, table, "GaugeTablePath", "TableFile", "GaugeTable", "GaugeTableFile") + "\n");
  b.Append("P42 gauge after the sets, before ModifyDefinition: " + GaugeMembers(dd, tIface) + "\n");
  bool ok = false; string err = ""; try { ok = target.ModifyDefinition(dd, doc, null); } catch (Exception x) { err = " threw " + Msg(x); }
  if (!ok) Late(dd, "ReleaseSelectionAccess");
  doc.ForceRebuild3(false);
  b.Append("P42 gauge ModifyDefinition -> " + ok + err + "; rebuilt: " + GaugeMembers(target.GetDefinition(), tIface) + "; volume " + v0 + " -> " + Vol() + "; " + Box() + "\n");
  return b.ToString();
}
'''

MEMBERS = SM_MEMBERS + P42_MEMBERS

ADD = r'''
int us = EnumVal("swUserPreferenceIntegerValue_e", "swUnitSystem"), ul = EnumVal("swUserPreferenceIntegerValue_e", "swUnitsLinear");
print("P42 units: swUnitSystem " + (us == int.MinValue ? "?" : doc.Extension.GetUserPreferenceInteger(us, 0).ToString()) + " (" + EnumList("swUnitSystem_e") + "); swUnitsLinear " +
  (ul == int.MinValue ? "?" : doc.Extension.GetUserPreferenceInteger(ul, 0).ToString()) + " (" + EnumList("swLengthUnit_e") + ")");
IEquationMgr em = doc.GetEquationMgr() as IEquationMgr;
string[][] forms = { new string[] { "p42_a", "0.25in" }, new string[] { "p42_b", "1/4in" }, new string[] { "p42_c", "(1/4)in" }, new string[] { "p42_d", "0.25 in" },
  new string[] { "p42_e", "1/4 in" }, new string[] { "p42_f", "0.25*1in" }, new string[] { "p42_g", "6.35mm" }, new string[] { "p42_h", "0.25" } };
foreach (string[] fm in forms) print(TryAdd(em, fm[0], fm[1]));
foreach (string[] fm in forms) print("P42 " + ParLine(fm[0]));
foreach (string ex in new string[] { "0.25in", "\"p42_a\" * 2", "\"p42_a\" + 1mm" }) { string v; try { v = F(Par.Eval(ex)); } catch (Exception x) { v = "threw " + Msg(x); } print("P42 Par.Eval(" + ex + ") = " + v); }
try { Par.Expr("p42_par", "0.25in", "P42 through Par.Expr"); print("P42 Par.Expr(p42_par, 0.25in): " + ParLine("p42_par")); } catch (Exception x) { print("P42 Par.Expr(p42_par, 0.25in) threw " + Msg(x)); }
print("P42 equations: " + Eqs());
'''

# A 40 x 30 block whose blind depth is bound to "sm_t" = 0.25in.
BLOCK = r'''
try
{
  Par.Expr("sm_t", "0.25in", "P42 quarter-inch plate");
  print("P42 sm_t written: " + ParLine("sm_t"));
  SkSketch s = Sk.Begin("Top Plane", "P42 sketch").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 40, 30); s.Coincident(r.Center, s.Origin); s.Length(r.Bottom, "p42_w", 40); s.Length(r.Left, "p42_d", 30); s.Close();
  IFeature f = Ft.Extrude("P42 block", "P42 sketch", Ft.Blind("sm_t"));
  print("P42 block depth at 0.25in: " + DimsOf(f) + "; " + Box());
}
catch (Exception x) { print("P42 block threw " + Msg(x)); }
print("P42 equations: " + Eqs());
'''

CHANGE = r'''
IFeature f = Feat("P42 block");
try { Par.Expr("sm_t", "0.1875in"); } catch (Exception x) { print("P42 Par.Expr(sm_t, 0.1875in) threw " + Msg(x)); }
doc.ForceRebuild3(false);
print("P42 after Par.Expr(sm_t, 0.1875in): " + ParLine("sm_t") + "; block " + (f == null ? "missing" : DimsOf(f)) + "; " + Box());
try { Par.Expr("sm_t", "0.25in"); } catch (Exception x) { print("P42 Par.Expr(sm_t, 0.25in) threw " + Msg(x)); }
doc.ForceRebuild3(false);
print("P42 back to 0.25in: " + ParLine("sm_t") + "; block " + (f == null ? "missing" : DimsOf(f)));
'''

READ = r'''
IFeature f = Feat("P42 block");
print("P42 %s: " + ParLine("sm_t") + "; block " + (f == null ? "missing" : DimsOf(f)) + "; " + Box());
print("P42 %s equations: " + Eqs());
'''

TABLES = r'''
print(Excel());
StringBuilder b = new StringBuilder(); List<string> files = TableList(b); print(b.ToString().TrimEnd()); print("P42 table files found: " + files.Count);
print("P42 table preferences: " + PrefsWith("Gauge", "BendTable", "SheetMetal", "Bend_Table"));
'''

GAUGE = r'''
Par.Set("sm_t", 6.35, note: "P42 thickness"); Par.Expr("sm_r", "\"sm_t\"", note: "P42 radius"); Par.Expr("sm_k", "0.44", note: "P42 K");
SkSketch s = Sk.Begin("Top Plane", "Gauge profile");
SkRect r = s.CenterRect(0, 0, 100, 60); s.Coincident(r.Center, s.Origin); s.Length(r.Bottom, "g_w", 100); s.Length(r.Left, "g_d", 60); s.Close();
Ft.BaseFlange("Gauge plate", "Gauge profile");
StringBuilder b = new StringBuilder(); List<string> files = TableList(b);
string table = files.Where(q => Path.GetFileName(q).ToLowerInvariant().Contains("gauge") && (q.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || q.EndsWith(".xls", StringComparison.OrdinalIgnoreCase)))
  .OrderBy(q => Path.GetFileName(q).ToLowerInvariant().Contains("steel") ? 0 : 1).FirstOrDefault();
print("P42 gauge table chosen: " + (table ?? "none"));
try { print(GaugeTrial(table).TrimEnd()); } catch (Exception x) { print("P42 gauge trial threw " + Msg(x)); }
'''


def ex(code, **kw):
    a = {"code": code, "members": MEMBERS, "render": False}
    a.update(kw)
    return ("sw_exec", a)


STEPS = [
    DOCS,
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ex(ADD), ("expect", "P42 Add2"),
    ex(BLOCK), ("expect", "P42 sm_t written"),
    ex(CHANGE),
    ("note", "P42: the same change through the tool the user uses; its light result shows the measured change."),
    ("sw_parameters", {"action": "set", "name": "sm_t", "value": "0.1875in", "render": False}),
    ex(READ.replace("%s", "after sw_parameters set")),
    ("sw_parameters", {"action": "list"}),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": PART}),
    ("sw_session", {"action": "open", "path": PART}),
    ex(READ.replace("%s", "reopened")),
    ex(TABLES),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": GAUGE_PART, "overwrite": True}),
    ex(GAUGE),
    ("sw_session", {"action": "close", "name": GAUGE_PART, "discard": True}),
    RESTORE_STEP,
]
