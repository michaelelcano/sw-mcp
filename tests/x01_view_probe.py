from host import work
OUT = work()
CODE = r'''
IModelView mv = doc.ActiveView as IModelView;
print("visible box: " + string.Join(", ", ((int[])mv.GetVisibleBox()).Select(x => x.ToString()).ToArray()));
print("frame w/h: " + mv.FrameWidth + " x " + mv.FrameHeight + " left/top " + mv.FrameLeft + "," + mv.FrameTop);
doc.ShowNamedView2("", 1); doc.ViewZoomtofit2();
int w = mv.FrameWidth, h = mv.FrameHeight;
print("SaveBMP same aspect: " + doc.SaveBMP(@"OUTDIR\probe_same.bmp", w, h));
print("SaveBMP half: " + doc.SaveBMP(@"OUTDIR\probe_half.bmp", w / 2, h / 2));
print("SaveBMP 4:3: " + doc.SaveBMP(@"OUTDIR\probe_43.bmp", 800, 600));
print("SaveBMP 0,0: " + doc.SaveBMP(@"OUTDIR\probe_00.bmp", 0, 0));
foreach (string f in new string[] { "same", "half", "43", "00" }) { using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(@"OUTDIR\probe_" + f + ".bmp")) { print(f + ": " + b.Width + "x" + b.Height); b.Save(@"OUTDIR\probe_" + f + ".png", System.Drawing.Imaging.ImageFormat.Png); } }
'''.replace("OUTDIR", OUT)
STEPS = [
    ("sw_api_docs", {"query": "IModelView.GetVisibleBox;IModelView.Frame*;IModelView.GetViewHWnd*"}),
    ("sw_exec", {"code": CODE, "rebuild": False}),
]
