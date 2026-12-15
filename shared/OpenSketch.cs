// Compiled into BOTH sw-mcp.exe and SwMcpHost.dll. C# 5.
using System;
using SolidWorks.Interop.sldworks;

namespace SwMcp.Shared
{
    // The sketch open for editing in a document, or null. In a drawing with no view active, ISketchManager.ActiveSketch returns the
    // current sheet's own sketch (seen live 2026-12-11 on t03's drawing: "Sketch1", the sketch of the sheet view, after every call).
    // That is not an open sketch: closing it does nothing and it is "open" again at once.
    public static class OpenSketch
    {
        public static ISketch Of(IModelDoc2 d)
        {
            if (d == null) return null;
            ISketch sk = d.SketchManager.ActiveSketch as ISketch; if (sk == null) return null;
            if (d.GetType() != 3) return sk;
            IDrawingDoc dd = d as IDrawingDoc; if (dd == null) return sk;
            object av = null; try { av = dd.ActiveDrawingView; } catch { }
            if (av != null) return sk; // a sketch in a view being edited
            IView sheet = dd.GetFirstView() as IView; ISketch ss = sheet == null ? null : sheet.GetSketch() as ISketch;
            if (ss == null) return sk;
            string a = null, b = null; try { a = ((IFeature)sk).Name; b = ((IFeature)ss).Name; } catch { }
            return a != null && a == b ? null : sk;
        }
    }
}
