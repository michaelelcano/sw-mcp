using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // What a feature is to the reference rule (guide R30 to R33; research report "SolidWorks modeling best practices", Phase 12 MR6):
    // finishing features (fillets, chamfers) and pattern or mirror copies are never referenced by later geometry, because a change to
    // a radius or a count removes or renumbers the faces and edges they made. Type names as IFeature.GetTypeName2 reports them; t36
    // makes a fillet, a chamfer, a linear pattern and a mirror and checks each is classed.
    internal static class FeatClass
    {
        static readonly HashSet<string> Finish = new HashSet<string>(StringComparer.Ordinal)
        { "Fillet", "VarFillet", "Chamfer", "FullRoundFillet", "FaceFillet", "FilletXpert" };
        static readonly HashSet<string> Copy = new HashSet<string>(StringComparer.Ordinal)
        { "LPattern", "CirPattern", "MirrorPattern", "MirrorSolid", "MirrorStock", "SketchPattern", "TablePattern", "CurvePattern", "FillPattern",
          "DerivedLPattern", "DerivedCirPattern", "VarPattern", "LocalLPattern", "LocalCirPattern", "LocalSketchPattern", "LocalCurvePattern" };

        internal static bool IsFinish(string type) { return type != null && Finish.Contains(type); }
        internal static bool IsCopy(string type) { return type != null && Copy.Contains(type); }

        // "a fillet", "a chamfer", "a pattern copy", "a mirror copy", or null for anything a later feature may reference.
        internal static string Avoid(string type)
        {
            if (type == null) return null;
            if (type == "Chamfer") return "a chamfer";
            if (Finish.Contains(type)) return "a fillet";
            if (type.StartsWith("Mirror", StringComparison.Ordinal)) return "a mirror copy";
            if (Copy.Contains(type)) return "a pattern copy";
            return null;
        }

        // The feature that made a face (for an edge or vertex, any face it bounds whose feature is to be avoided), with its class, or null.
        internal static string AvoidedOwner(object entity, out string featureName)
        {
            featureName = null;
            List<IFace2> faces = new List<IFace2>();
            IFace2 fc = entity as IFace2; if (fc != null) faces.Add(fc);
            IEdge ed = entity as IEdge;
            if (ed != null) { try { object[] two = ed.GetTwoAdjacentFaces2() as object[]; if (two != null) foreach (object o in two) { IFace2 x = o as IFace2; if (x != null) faces.Add(x); } } catch { } }
            IVertex vx = entity as IVertex;
            if (vx != null) { try { object[] adj = vx.GetAdjacentFaces() as object[]; if (adj != null) foreach (object o in adj) { IFace2 x = o as IFace2; if (x != null) faces.Add(x); } } catch { } }
            foreach (IFace2 f in faces)
            {
                IFeature ft = null; try { ft = f.GetFeature() as IFeature; } catch { }
                if (ft == null) continue;
                string t = null; try { t = ft.GetTypeName2(); } catch { }
                string why = Avoid(t);
                // one such face is enough: an edge where a fillet meets a core face still moves with the fillet's radius
                if (why != null) { try { featureName = ft.Name; } catch { featureName = "?"; } return why; }
            }
            return null;
        }
    }
}
