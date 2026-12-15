# x02: how toggle 131 (shadows) reads and sets at document, application and extension level on the active document, and a
# picture with it off. Writes WORKDIR\shadow_off.bmp (work_dir, tests/host.py) and tests/out/shadow_off.png.
import os
from host import work

CODE = r'''
foreach (int id in new int[] { 131, 485, 198, 5 }) {
  string s = "toggle " + id + ":";
  try { s += " doc=" + doc.GetUserPreferenceToggle(id); } catch (Exception e) { s += " doc!" + e.GetType().Name; }
  try { s += " app=" + app.GetUserPreferenceToggle(id); } catch (Exception e) { s += " app!" + e.GetType().Name; }
  try { s += " ext=" + doc.Extension.GetUserPreferenceToggle(id, 0); } catch (Exception e) { s += " ext!" + e.GetType().Name; }
  print(s);
}
print("dirty before: " + doc.GetSaveFlag());
bool r1 = doc.Extension.SetUserPreferenceToggle(131, 0, false);
print("ext set 131 false -> " + r1 + " now ext=" + doc.Extension.GetUserPreferenceToggle(131, 0) + " doc=" + doc.GetUserPreferenceToggle(131) + " dirty=" + doc.GetSaveFlag());
doc.ShowNamedView2("", 7); doc.ViewZoomtofit2();
doc.SaveBMP(@"WORKDIR\shadow_off.bmp", 1200, 500);
doc.Extension.SetUserPreferenceToggle(131, 0, true);
print("restored ext=" + doc.Extension.GetUserPreferenceToggle(131, 0) + " dirty=" + doc.GetSaveFlag());
using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(@"WORKDIR\shadow_off.bmp")) b.Save(@"OUTDIR\shadow_off.png", System.Drawing.Imaging.ImageFormat.Png);
'''.replace("WORKDIR", work()).replace("OUTDIR", os.path.join(os.path.dirname(os.path.abspath(__file__)), "out"))
STEPS = [("sw_api_docs", {"query": "IModelDocExtension.*UserPreferenceToggle"}), ("sw_exec", {"code": CODE, "rebuild": False})]
