// Phase 12 MR6 (2026-12-14): health checks on what each sketch and feature is tied to, from the research report "SolidWorks modeling
// best practices" and PROBES P97/P98. Part of Rules.Check (sw_check health); read-only like the rest of it.
//  R30 ERROR  a sketch or feature built on a fillet, chamfer or pattern/mirror copy (its parent in IFeature.GetParents): a change to
//             the radius or count removes or renumbers what it was tied to. Fillets on fillets and copies of copies are the normal
//             largest-first and pattern-of-pattern chains and are not flagged.
//  R31 NOTE   a detail feature (or its sketch) tied to another detail feature: details tie to the core (the first body feature,
//             shells, and features named with Ft.Core), so one can be suppressed or deleted without the other failing.
//  R32 NOTE   accidental alignment: a sketch point that lies exactly on a vertex or straight edge of an earlier feature with no
//             relation tying it (or a line it ends) to the model: it was put there by numbers and stays there only while they agree.
//  R33 NOTE   a Blind depth equal to the distance from the sketch plane to a face of an earlier feature: it is meant to reach the
//             face, so Up To Surface, Offset From Surface or Through All keeps it there when the face moves.
// C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        // Names the part's core features (guide R30-R31): the base and the features every detail may tie to (a shell, the main boss).
        // Without it the health check takes the first body feature and every shell as the core. Written to the custom property
        // swmcp_core; a second call replaces the list.
        public static void Core(params string[] features)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Core"); if (doc.GetType() != 1) Ctx.Fail("Ft.Core works in parts only");
            if (features == null || features.Length == 0) Ctx.Fail("Ft.Core names at least one feature");
            foreach (string n in features) if (Sk.FeatureDeep(doc, n) == null) Ctx.Fail("Ft.Core: the part has no feature '" + n + "'");
            ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
            pm.Add3("swmcp_core", 30, string.Join(";", features), 1);
            Ctx.Print("Core features: " + string.Join(", ", features) + " (details tie to these; sw_check health R31).");
        }
    }

    public static partial class Rules
    {
        static readonly HashSet<string> SolidTypes = new HashSet<string>(StringComparer.Ordinal)
        { "Extrusion", "Boss", "BossThin", "Cut", "CutThin", "ICE", "Revolution", "RevCut", "RevolutionThin", "HoleWzd", "Sweep", "SweepCut",
          "Blend", "BlendCut", "Rib", "Dome", "Thicken", "Shell", "BaseBody", "Wrap", "Emboss" };

        static void RefChecks(IModelDoc2 doc, HealthReport r, List<Entry> tree, HashSet<string> skip)
        {
            List<Entry> live = tree.Where(e => !Hidden(e.Type) && !e.Suppressed && !e.ParentSuppressed).ToList();
            Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < live.Count; i++) if (!index.ContainsKey(live[i].Name)) index[live[i].Name] = i;
            Dictionary<string, string> type = live.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.OrdinalIgnoreCase);

            // the core: swmcp_core, else the first body feature and every shell
            HashSet<string> core = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string declared = Prop(doc, "swmcp_core");
            if (!string.IsNullOrEmpty(declared)) foreach (string n in declared.Split(';')) { if (n.Trim() != "") core.Add(n.Trim()); }
            else
            {
                Entry first = live.FirstOrDefault(e => SolidTypes.Contains(e.Type) && e.Type != "HoleWzd");
                if (first != null) core.Add(first.Name);
                foreach (Entry e in live) if (e.Type == "Shell") core.Add(e.Name);
            }
            Func<string, bool> isDetail = n => { string t; return type.TryGetValue(n, out t) && SolidTypes.Contains(t) && !core.Contains(n); };

            // a sketch's role is its consumer's
            Dictionary<string, string> consumer = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Entry e in live)
            {
                if (!IsSketch(e.Type)) continue;
                try { object[] ch = e.F.GetChildren() as object[]; if (ch != null) foreach (object o in ch) { IFeature c = o as IFeature; if (c == null) continue; string ct = c.GetTypeName2(); if (SolidTypes.Contains(ct) || FeatClass.IsCopy(ct)) { consumer[e.Name] = c.Name; break; } } } catch { }
            }

            int tiesChecked = 0; HashSet<string> pairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // role|parent, said once
            foreach (Entry e in live)
            {
                if (skip.Contains(e.Name)) continue;
                bool sketch = IsSketch(e.Type);
                string role = sketch ? (consumer.ContainsKey(e.Name) ? consumer[e.Name] : null) : e.Name;
                string roleType = role != null && type.ContainsKey(role) ? type[role] : null;
                if (!sketch && !SolidTypes.Contains(e.Type) && !FeatClass.IsFinish(e.Type) && !FeatClass.IsCopy(e.Type) && e.Type != "RefPlane" && e.Type != "RefAxis") continue;
                object[] ps = null; try { ps = e.F.GetParents() as object[]; } catch { }
                if (ps == null) continue;
                string subject = (sketch ? "sketch '" : "feature '") + e.Name + "'";
                HashSet<string> said = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object o in ps)
                {
                    IFeature p = o as IFeature; if (p == null) continue;
                    string pn = "?", pt = ""; try { pn = p.Name; pt = p.GetTypeName2(); } catch { }
                    if (IsSketch(pt) || said.Contains(pn)) continue;
                    tiesChecked++;
                    string avoid = FeatClass.Avoid(pt);
                    bool selfFinishOrCopy = FeatClass.IsFinish(e.Type) || FeatClass.IsCopy(e.Type) || (roleType != null && (FeatClass.IsFinish(roleType) || FeatClass.IsCopy(roleType)));
                    // a fillet named in the core (Ft.Core) is the stated exception of modeling-rules step 15: one that must come before the shell
                    if (avoid != null && !selfFinishOrCopy && !core.Contains(pn))
                    {
                        said.Add(pn); if (!pairs.Add((role ?? e.Name) + "|" + pn)) continue;
                        Add(r, "ERROR", "R30", subject, e.Name, "is built on " + avoid + " ('" + pn + "' [" + pt + "]): a change to its " + (avoid == "a fillet" || avoid == "a chamfer" ? "size" : "count or spacing") +
                            " removes or renumbers the faces and edges it is tied to, and the tie breaks or silently moves (PROBES P97).",
                            "tie it to the face, edge or plane the " + (avoid == "a fillet" || avoid == "a chamfer" ? pt.ToLowerInvariant() + " was made from (it exists before '" + pn + "'), or move '" + pn + "' after it (fillets and chamfers go last, nothing references them)" : "pattern seed or a plane, not to a copy"));
                        continue;
                    }
                    if (role != null && !string.Equals(pn, role, StringComparison.OrdinalIgnoreCase) && isDetail(role) && isDetail(pn))
                    {
                        said.Add(pn); if (!pairs.Add(role + "|" + pn)) continue;
                        Add(r, "NOTE", "R31", subject, e.Name, (sketch ? "belongs to the detail feature '" + role + "' and is" : "is a detail feature") + " tied to the detail feature '" + pn + "': suppressing or deleting '" + pn + "' breaks it.",
                            "tie it to the core (" + (core.Count > 0 ? string.Join(", ", core.ToArray()) : "the base feature") + "), a standard plane or the origin; Ft.Core names a feature that details may build on.");
                    }
                }
            }
            r.Checked.Add("ties to fillets, chamfers, copies and other details (R30, R31): " + tiesChecked + " parent links; core: " + (core.Count > 0 ? string.Join(", ", core.ToArray()) : "none found"));

            // R32 and R33 look at the core's geometry only: it is the only geometry a detail may tie to (R30, R31). Agreement with
            // another detail comes through shared parameters, and a relation or end condition to a fillet, chamfer or copy breaks R30.
            Func<string, bool> isCore = n => core.Contains(n);
            AlignmentChecks(doc, r, live, index, skip, isCore);
            BlindChecks(doc, r, live, index, isCore);
        }

        // ---------------------------------------------------------------- R32

        static double[] Tf(IMathUtility mu, IMathTransform t, double x, double y, double z)
        {
            IMathPoint p = (IMathPoint)mu.CreatePoint(new double[] { x, y, z });
            return (double[])((IMathPoint)p.MultiplyTransform(t)).ArrayData;
        }
        static string Mm(double[] p) { return "(" + Ctx.N(p[0] * 1000) + ", " + Ctx.N(p[1] * 1000) + ", " + Ctx.N(p[2] * 1000) + ")"; }
        static int Owner(IFace2 f, Dictionary<string, int> index) { try { IFeature ft = f.GetFeature() as IFeature; int i; return ft != null && index.TryGetValue(ft.Name, out i) ? i : int.MaxValue; } catch { return int.MaxValue; } }
        static int OwnerMax(object[] faces, Dictionary<string, int> index) { int m = -1; if (faces == null) return int.MaxValue; foreach (object o in faces) { IFace2 f = o as IFace2; if (f != null) m = Math.Max(m, Owner(f, index)); } return m < 0 ? int.MaxValue : m; }
        static string IdKey(object e)
        {
            // GetID gives an Array whose element type varies, so it is read through Ctx.Ids as SkRead does
            try { ISketchPoint p = e as ISketchPoint; if (p != null) { object id = p.GetID(); return id == null ? null : "P" + Ctx.Ids(id); } } catch { }
            try { ISketchSegment s = e as ISketchSegment; if (s != null) { object id = s.GetID(); return id == null ? null : "S" + Ctx.Ids(id); } } catch { }
            return null;
        }

        static bool OnLine(double[] p, double[][] ln, double tol)
        {
            double[] a = ln[0], b = ln[1]; double[] d = { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
            double len2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2]; if (len2 < 1e-14) return false;
            double t = ((p[0] - a[0]) * d[0] + (p[1] - a[1]) * d[1] + (p[2] - a[2]) * d[2]) / len2;
            double dx = a[0] + t * d[0] - p[0], dy = a[1] + t * d[1] - p[1], dz = a[2] + t * d[2] - p[2];
            return dx * dx + dy * dy + dz * dz < tol * tol;
        }

        static void AlignmentChecks(IModelDoc2 doc, HealthReport r, List<Entry> live, Dictionary<string, int> index, HashSet<string> skip, Func<string, bool> isCore)
        {
            int pts = 0;
            try
            {
                IMathUtility mu = (IMathUtility)((ISldWorks)Ctx.App).GetMathUtility();
                object[] bodies = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bodies == null) return;
                // vertices and straight edges with the latest feature among the faces they bound
                List<KeyValuePair<double[], int>> verts = new List<KeyValuePair<double[], int>>();
                List<KeyValuePair<double[][], int>> lines = new List<KeyValuePair<double[][], int>>();
                foreach (object bo in bodies)
                {
                    IBody2 b = (IBody2)bo;
                    object[] vs = b.GetVertices() as object[];
                    if (vs != null) foreach (object vo in vs) { IVertex v = (IVertex)vo; verts.Add(new KeyValuePair<double[], int>((double[])v.GetPoint(), OwnerMax(v.GetAdjacentFaces() as object[], index))); }
                    object[] es = b.GetEdges() as object[];
                    if (es != null) foreach (object eo in es)
                    {
                        IEdge ed = (IEdge)eo; ICurve c = ed.GetCurve() as ICurve; if (c == null || !c.IsLine()) continue;
                        IVertex a = ed.GetStartVertex() as IVertex, z = ed.GetEndVertex() as IVertex; if (a == null || z == null) continue;
                        lines.Add(new KeyValuePair<double[][], int>(new double[][] { (double[])a.GetPoint(), (double[])z.GetPoint() }, OwnerMax(ed.GetTwoAdjacentFaces2() as object[], index)));
                    }
                }
                const double tol = 1e-7;
                for (int si = 0; si < live.Count; si++)
                {
                    Entry e = live[si]; if (!IsSketch(e.Type) || skip.Contains(e.Name)) continue;
                    ISketch sk = e.F.GetSpecificFeature2() as ISketch; if (sk == null) continue;
                    IMathTransform toModel = (IMathTransform)sk.ModelToSketchTransform.Inverse();
                    // what is tied to the model: own points and segments in a relation with an entity that is not the sketch's own
                    HashSet<string> own = new HashSet<string>();
                    object[] ownPts = sk.GetSketchPoints2() as object[]; object[] ownSegs = sk.GetSketchSegments() as object[];
                    if (ownPts != null) foreach (object o in ownPts) { string k = IdKey(o); if (k != null) own.Add(k); }
                    if (ownSegs != null) foreach (object o in ownSegs) { string k = IdKey(o); if (k != null) own.Add(k); }
                    HashSet<string> tied = new HashSet<string>();
                    object[] rels = sk.RelationManager.GetRelations(0) as object[];
                    if (rels != null) foreach (object ro in rels)
                    {
                        // dimensions are listed as relations too (type 1 distance, 2 angle, 3 radius, 15 diameter): a point held by numbers is
                        // exactly what R32 looks for, so they do not count as a tie
                        int rt = -1; try { rt = ((ISketchRelation)ro).GetRelationType(); } catch { }
                        if (rt == 1 || rt == 2 || rt == 3 || rt == 15) continue;
                        object[] ents = null; try { ents = ((ISketchRelation)ro).GetEntities() as object[]; } catch { }
                        if (ents == null) continue;
                        List<string> keys = ents.Select(IdKey).ToList();
                        if (keys.Any(k => k == null || !own.Contains(k))) foreach (string k in keys) if (k != null && own.Contains(k)) tied.Add(k);
                    }
                    if (ownSegs != null) foreach (object o in ownSegs)
                    {
                        ISketchLine l = o as ISketchLine; string k = IdKey(o); if (l == null || k == null || !tied.Contains(k)) continue;
                        string a = IdKey(l.GetStartPoint2()), b = IdKey(l.GetEndPoint2()); if (a != null) tied.Add(a); if (b != null) tied.Add(b);
                    }
                    if (ownPts == null) continue;
                    // A side that runs along a model edge's line from a tied end is held there by its own relations (Horizontal, Vertical,
                    // Parallel), so its other end is tied too: the far corners of a rectangle tied by one corner into a model corner. A line
                    // in a relation with such a side and on the same line (Collinear) is held there as well.
                    Dictionary<string, double[]> mpos = new Dictionary<string, double[]>();
                    foreach (object o in ownPts) { ISketchPoint q = (ISketchPoint)o; string k = IdKey(q); if (k != null) mpos[k] = Tf(mu, toModel, q.X, q.Y, q.Z); }
                    List<string[]> segs = new List<string[]>();
                    if (ownSegs != null) foreach (object o in ownSegs)
                    {
                        ISketchLine l = o as ISketchLine; if (l == null) continue;
                        string kl = IdKey(o), ka = IdKey(l.GetStartPoint2()), kb = IdKey(l.GetEndPoint2());
                        if (kl != null && ka != null && kb != null && mpos.ContainsKey(ka) && mpos.ContainsKey(kb)) segs.Add(new string[] { kl, ka, kb });
                    }
                    List<string[]> segPairs = new List<string[]>();
                    if (rels != null) foreach (object ro in rels)
                    {
                        int rt = -1; try { rt = ((ISketchRelation)ro).GetRelationType(); } catch { }
                        if (rt == 1 || rt == 2 || rt == 3 || rt == 15) continue;
                        object[] ents = null; try { ents = ((ISketchRelation)ro).GetEntities() as object[]; } catch { }
                        if (ents == null || ents.Length != 2) continue;
                        string k0 = IdKey(ents[0]), k1 = IdKey(ents[1]);
                        if (k0 != null && k1 != null && k0.StartsWith("S") && k1.StartsWith("S") && own.Contains(k0) && own.Contains(k1)) segPairs.Add(new string[] { k0, k1 });
                    }
                    HashSet<string> along = new HashSet<string>(); bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        foreach (string[] sg in segs)
                        {
                            if (along.Contains(sg[0])) continue;
                            double[] pa = mpos[sg[1]], pb = mpos[sg[2]]; bool on = false;
                            if (tied.Contains(sg[1]) || tied.Contains(sg[2]))
                                foreach (KeyValuePair<double[][], int> ln in lines) if (ln.Value < si && OnLine(pa, ln.Key, tol) && OnLine(pb, ln.Key, tol)) { on = true; break; }
                            if (!on) foreach (string[] pr in segPairs)
                            {
                                string other = pr[0] == sg[0] ? pr[1] : pr[1] == sg[0] ? pr[0] : null; if (other == null || !along.Contains(other)) continue;
                                string[] os = segs.FirstOrDefault(x => x[0] == other); if (os == null) continue;
                                double[][] oline = { mpos[os[1]], mpos[os[2]] };
                                if (OnLine(pa, oline, tol) && OnLine(pb, oline, tol)) { on = true; break; }
                            }
                            if (on) { along.Add(sg[0]); tied.Add(sg[1]); tied.Add(sg[2]); grew = true; }
                        }
                    }
                    List<string> found = new List<string>();
                    foreach (object o in ownPts)
                    {
                        ISketchPoint p = (ISketchPoint)o; string k = IdKey(p); if (k == null || tied.Contains(k)) continue;
                        pts++;
                        double[] m = Tf(mu, toModel, p.X, p.Y, p.Z);
                        string on = null;
                        foreach (KeyValuePair<double[], int> v in verts)
                            if (v.Value < si && v.Value >= 0 && isCore(live[v.Value].Name) && Math.Abs(v.Key[0] - m[0]) < tol && Math.Abs(v.Key[1] - m[1]) < tol && Math.Abs(v.Key[2] - m[2]) < tol) { on = "a vertex at " + Mm(m); break; }
                        if (on == null) foreach (KeyValuePair<double[][], int> ln in lines)
                        {
                            if (ln.Value >= si || ln.Value < 0 || !isCore(live[ln.Value].Name)) continue;
                            double[] a = ln.Key[0], b = ln.Key[1]; double[] d = { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
                            double len2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2]; if (len2 < 1e-14) continue;
                            double t = ((m[0] - a[0]) * d[0] + (m[1] - a[1]) * d[1] + (m[2] - a[2]) * d[2]) / len2; if (t < -1e-9 || t > 1 + 1e-9) continue;
                            double dx = a[0] + t * d[0] - m[0], dy = a[1] + t * d[1] - m[1], dz = a[2] + t * d[2] - m[2];
                            if (dx * dx + dy * dy + dz * dz < tol * tol) { on = "a straight edge (through " + Mm(m) + ")"; break; }
                        }
                        if (on != null) found.Add(k.Substring(1) + " on " + on);
                    }
                    if (found.Count > 0)
                        Add(r, "NOTE", "R32", "sketch '" + e.Name + "'", e.Name, (found.Count == 1 ? "a point lies" : found.Count + " points lie") + " exactly on the model with no relation tying " + (found.Count == 1 ? "it" : "them") +
                            " (" + string.Join("; ", found.Take(4).ToArray()) + (found.Count > 4 ? "; ..." : "") + "): numbers put " + (found.Count == 1 ? "it" : "them") + " there, and a change to the model leaves " + (found.Count == 1 ? "it" : "them") + " behind.",
                            "tie each with a relation to the edge or vertex it sits on (Coincident, Collinear, s.Ref(edge)), or move it off the model if it is not meant to follow it.");
                }
            }
            catch (Exception ex) { Add(r, "INFO", "R32", "part", null, "the alignment check could not run (" + ex.Message + ").", null); return; }
            r.Checked.Add("sketch points checked for accidental alignment with the core (R32): " + pts);
        }

        // ---------------------------------------------------------------- R33

        static void BlindChecks(IModelDoc2 doc, HealthReport r, List<Entry> live, Dictionary<string, int> index, Func<string, bool> isCore)
        {
            int n = 0;
            try
            {
                IMathUtility mu = (IMathUtility)((ISldWorks)Ctx.App).GetMathUtility();
                object[] bodies = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bodies == null) return;
                List<double[]> planes = new List<double[]>(); List<int> owners = new List<int>(); List<string> ownerNames = new List<string>();
                foreach (object bo in bodies)
                {
                    object[] fs = ((IBody2)bo).GetFaces() as object[]; if (fs == null) continue;
                    foreach (object fo in fs)
                    {
                        IFace2 f = (IFace2)fo; ISurface s = f.GetSurface() as ISurface; if (s == null || !s.IsPlane()) continue;
                        double[] pp = s.PlaneParams as double[]; if (pp == null) continue;
                        planes.Add(pp); owners.Add(Owner(f, index)); string on = "?"; try { on = ((IFeature)f.GetFeature()).Name; } catch { } ownerNames.Add(on);
                    }
                }
                for (int fi = 0; fi < live.Count; fi++)
                {
                    Entry e = live[fi];
                    if (e.Type != "Extrusion" && e.Type != "Boss" && e.Type != "BossThin" && e.Type != "Cut" && e.Type != "CutThin" && e.Type != "ICE") continue;
                    IExtrudeFeatureData2 d = e.F.GetDefinition() as IExtrudeFeatureData2; if (d == null) continue;
                    ISketch sk = null; try { IFeature sub = e.F.GetFirstSubFeature() as IFeature; while (sub != null && sk == null) { sk = sub.GetSpecificFeature2() as ISketch; sub = sub.GetNextSubFeature() as IFeature; } } catch { }
                    if (sk == null) continue;
                    IMathTransform toModel = (IMathTransform)sk.ModelToSketchTransform.Inverse();
                    double[] o = Tf(mu, toModel, 0, 0, 0), z = Tf(mu, toModel, 0, 0, 1);
                    double[] nrm = { z[0] - o[0], z[1] - o[1], z[2] - o[2] };
                    foreach (bool fwd in new bool[] { true, false })
                    {
                        if (!fwd) { bool both = false; try { both = d.BothDirections; } catch { } if (!both) continue; }
                        int ec = -1; double depth = 0; try { ec = d.GetEndCondition(fwd); depth = d.GetDepth(fwd); } catch { continue; }
                        if (ec != 0 || !(depth > 0)) continue;
                        n++;
                        for (int i = 0; i < planes.Count; i++)
                        {
                            if (owners[i] >= fi || !isCore(ownerNames[i])) continue;
                            double[] pp = planes[i]; double dot = pp[0] * nrm[0] + pp[1] * nrm[1] + pp[2] * nrm[2];
                            if (Math.Abs(Math.Abs(dot) - 1) > 1e-9) continue;
                            double off = (pp[3] - o[0]) * nrm[0] + (pp[4] - o[1]) * nrm[1] + (pp[5] - o[2]) * nrm[2];
                            if (Math.Abs(Math.Abs(off) - depth) > 1e-7) continue;
                            Add(r, "NOTE", "R33", "feature '" + e.Name + "'", e.Name, "has a Blind depth of " + Ctx.N(depth * 1000) + " mm, exactly the distance from its sketch plane to a face of '" + ownerNames[i] + "': it reaches that face only while the two numbers agree.",
                                "if it is meant to reach the face, end it there: Ft.UpToFace(face) or Ft.OffsetFromFace(face, mm), or Ft.ThroughAll() for a cut that goes through; keep Blind only for a depth of its own.");
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) { Add(r, "INFO", "R33", "part", null, "the end-condition check could not run (" + ex.Message + ").", null); return; }
            r.Checked.Add("Blind depths compared with the faces before them (R33): " + n);
        }
    }
}
