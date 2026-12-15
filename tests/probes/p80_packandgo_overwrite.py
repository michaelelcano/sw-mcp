# P80 (docs/DESIGN.md X, Phase 10, 2026-12-12): two things t29 hit on deliver. (1) After SavePackAndGo the work assembly read as having
# unsaved changes, so deliver skipped its read-back; is it Pack and Go that sets GetSaveFlag, on the assembly or its parts? (2) A
# second Pack and Go into the same folder wrote nothing: status 2 for each file (swPackAndGoSaveStatus_FileAlreadyExist), with
# SetSaveToName(true, folder). Does SetSaveToName2(true, folder) overwrite, and what do the files' write times say?
# The P78 parts (probes\p78_plate, p78_pin; run P78 first) in a new assembly saved to probes\p80_asm.SLDASM, packed into the local
# folder probes\p80_out (not the share), three times: SetSaveToName(true), again SetSaveToName(true), then SetSaveToName2(true).
# Closed with discard; p80_out is deleted at the end.
import ntpath
import sys

from host import work

D = work("probes")
PLATE = ntpath.join(D, "p78_plate.SLDPRT")
PIN = ntpath.join(D, "p78_pin.SLDPRT")
ASM = ntpath.join(D, "p80_asm.SLDASM")
OUT = ntpath.join(D, "p80_out")

BUILD = r"""
IAssemblyDoc asm = (IAssemblyDoc)doc;
double[] xf = new double[16]; xf[0] = 1; xf[4] = 1; xf[8] = 1; xf[12] = 1;
asm.AddComponents3(new string[] { @"__PLATE__" }, xf, new string[] { "" }); xf[10] = 0.03;
asm.AddComponents3(new string[] { @"__PIN__" }, xf, new string[] { "" }); doc.ClearSelection2(true); doc.EditRebuild3();
print("P80 components " + asm.GetComponentCount(false));
"""

PACK = r"""
string dir = @"__OUT__";
System.IO.Directory.CreateDirectory(dir);
Func<string> Flags = () => {
  string s = "assembly " + doc.GetSaveFlag();
  object[] cs = ((IAssemblyDoc)doc).GetComponents(true) as object[];
  if (cs != null) foreach (object o in cs) { IComponent2 c = (IComponent2)o; IModelDoc2 m = c.GetModelDoc2() as IModelDoc2; s += ", " + c.Name2 + " " + (m == null ? "not loaded" : m.GetSaveFlag().ToString()); }
  return s;
};
Func<string> Stamps = () => {
  List<string> s = new List<string>();
  foreach (string f in System.IO.Directory.GetFiles(dir)) s.Add(System.IO.Path.GetFileName(f) + " " + System.IO.File.GetLastWriteTimeUtc(f).ToString("HH:mm:ss.fff"));
  return s.Count == 0 ? "none" : string.Join(", ", s.ToArray());
};
Func<int, string> Pack = (how) => {
  PackAndGo pg = doc.Extension.GetPackAndGo() as PackAndGo;
  pg.FlattenToSingleFolder = true;
  bool took = how == 2 ? pg.SetSaveToName2(true, dir) : pg.SetSaveToName(true, dir);
  System.Threading.Thread.Sleep(1100);   // so a rewrite shows in the write times
  Array sa = doc.Extension.SavePackAndGo(pg) as Array;
  List<string> st = new List<string>(); if (sa != null) foreach (object o in sa) st.Add(Convert.ToString(o));
  return (how == 2 ? "SetSaveToName2" : "SetSaveToName") + "(true) " + took + ", statuses [" + string.Join(", ", st.ToArray()) + "]";
};
print("P80 before: save flags " + Flags() + "; folder " + Stamps());
print("P80 pack 1: " + Pack(1) + "; save flags " + Flags() + "; folder " + Stamps());
int e = 0, w = 0; bool sv = doc.Save3(1, ref e, ref w);
print("P80 Save3 after pack 1: " + sv + " (error " + e + ", warning " + w + "); save flags " + Flags() + "; path " + doc.GetPathName());
print("P80 pack 2: " + Pack(1) + "; save flags " + Flags() + "; folder " + Stamps());
print("P80 pack 3: " + Pack(2) + "; save flags " + Flags() + "; folder " + Stamps());
"""



def fill(code):
    return code.replace("__PLATE__", PLATE).replace("__PIN__", PIN).replace("__OUT__", OUT)


STEPS = [
    ("run", {"argv": [sys.executable, "-c", "import os, sys; sys.exit(0 if all(os.path.exists(p) for p in sys.argv[1:]) else 1)", PLATE, PIN], "timeout_s": 30}),
    ("run", {"argv": [sys.executable, "-c", "import shutil, sys; shutil.rmtree(sys.argv[1], ignore_errors=True)", OUT], "timeout_s": 30}),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("sw_exec", {"code": fill(BUILD), "timeout_s": 120, "render": False}),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": fill(PACK), "timeout_s": 180, "render": False}),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("run", {"argv": [sys.executable, "-c", "import shutil, sys; shutil.rmtree(sys.argv[1], ignore_errors=True)", OUT], "timeout_s": 30}),
    ("sw_status", {}),
]
