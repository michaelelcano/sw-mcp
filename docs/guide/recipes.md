sw_guide recipes: complete build scripts copied from passing tests, to start a new part from

Each script is one sw_exec code on a new part that has been saved once (sw_session new, then save_as) with the in-process host
loaded (sw_session load_host). Change sizes afterwards through the parameters (sw_guide iterate). See sw_guide sketch, features,
pick, and parameters for the individual calls.

A long build can outlast sw_exec's 120 s default: pass timeout_s (at most 600), or split it into several calls (the parameters,
the base feature, then the details), as a failure undoes only what its own call added. Scripts do not save the part: end the last
call with save: true, or call sw_session save. The image after each call shows the whole part.

1. L bracket (tests/t13_inspect.py, t12's bracket started with Part.Start).
  Part.Start();
  Par.Set("leg_a", 60, note: "base leg length, along X");
  Par.Set("leg_b", 40, note: "upright height, along Y");
  Par.Set("width", 50, note: "bracket width, along Z");
  Par.Set("thick", 4, note: "plate thickness");
  Par.Set("fillet_r", 3, note: "inside bend radius");
  Par.Set("hole_d", 4.5, note: "base leg hole diameter");
  Par.Set("hole_inset", 10, note: "hole centre from the leg's end and side edges");
  Par.Set("hole_px", 30, note: "hole pitch along the leg");
  Par.Expr("hole_pz", "\"width\" - 2 * \"hole_inset\"", note: "hole pitch across the leg");
  Par.Set("slot_w", 5); Par.Set("slot_len", 15, note: "slot end centre to end centre");
  Par.Set("slot_y", 25, note: "slot centre height"); Par.Set("slot_edge", 15, note: "first slot centre from the front edge");
  Par.SetCount("slot_n", 2); Par.Set("slot_pitch", 20);
  Par.Set("edge_c", 0.5, note: "chamfer on the base leg's end");

  SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
  SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
  p.Coincident(l.First, p.Origin);
  p.Length(l.Lines[0], "leg_a", 60).Bind("leg_a");
  p.Length(l.Lines[1], "base_t", 4).Bind("thick");
  p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
  p.Length(l.Lines[5], "leg_b", 40).Bind("leg_b");
  p.Close();
  Ft.Extrude("Bracket", "L profile", Ft.MidPlane("width"));

  Ft.Fillet("Bend fillet", Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1), "fillet_r");

  IFace2 top = Pick.FaceAt(30, 4, 0);
  IEdge endEdge = Pick.EdgesBetween(top, Pick.FaceAt(60, 2, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
  SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
  double[] at = h.FromModel(50, 4, 15);
  SkCircle c = h.Circle(at[0], at[1], 4.5);
  h.Dia(c, "hole_d", 4.5).Bind("hole_d");
  h.Dist(c.Center, h.Ref(endEdge), "hole_inset_x", 10).Bind("hole_inset");
  h.Dist(c.Center, h.Ref(sideEdge), "hole_inset_z", 10).Bind("hole_inset");
  h.Close();
  Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
  Ft.LinearPattern("Holes", "Hole", "-X", 2, "hole_px", 2, "hole_pz", "-Z");

  IFace2 outer = Pick.Face(-1, 0, 0);
  IEdge bottomEdge = Pick.EdgesBetween(outer, Pick.Face(0, -1, 0), 1)[0];
  IEdge frontEdge = Pick.EdgesBetween(outer, Pick.Face(0, 0, 1), 1)[0];
  SkSketch q = Sk.Begin(outer, "Slot profile").For(Sk.Use.Cut);
  double[] a1 = q.FromModel(0, 17.5, 10), a2 = q.FromModel(0, 32.5, 10);
  SkSlot sl = q.Slot(a1[0], a1[1], a2[0], a2[1], 5);
  q.Length(sl.Axis, "slot_len", 15).Bind("slot_len");
  q.Dist(sl.Side1, sl.Side2, "slot_w", 5).Bind("slot_w");
  q.Dist(sl.Axis.Mid, q.Ref(bottomEdge), "slot_y", 25).Bind("slot_y");
  q.Dist(sl.Axis.Mid, q.Ref(frontEdge), "slot_edge", 15).Bind("slot_edge");
  q.Close();
  Ft.Cut("Slot", "Slot profile", Ft.ThroughAll());
  Ft.LinearPattern("Slots", "Slot", "-Z", "slot_n", "slot_pitch");

  Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
  What it shows: Part.Start comes first (the 'Print' coordinate system, up = +Y). The L is one closed polyline from the origin, and the
  mid-plane extrude makes the Front Plane its symmetry plane. The script places both face sketches with FromModel and dimensions them
  to edges of the first extrude, never to the fillet. Repeated features use patterns. Before the chamfer, the part volume after each
  feature is 19200, 19296.5708, 19232.9536, 19042.1018, 18663.562, and 18285.0222 mm3. tests/t12e_expect.py runs this build without
  edge_c and the chamfer, and ends it with:
  Expect.Volume(18285.0222); Expect.Box(60, 40, 50); Expect.Bodies(1); Expect.Holes(4.5, 4); Expect.FullyDefined(); Expect.Healthy();

2. Plate with a bolt pattern (tests/t11_parameters.py, without its two unused parameters).
  Par.Set("plate_w", 120, note: "plate width, along X"); Par.Set("plate_d", 80, note: "plate depth, along Z");
  Par.Set("plate_t", 6, note: "plate thickness, along Y"); Par.Set("hole_d", 10, note: "hole diameter");
  Par.Set("hole_inset", 20, note: "hole centre from the short edge");
  Par.Expr("hole_pitch", "\"plate_w\" - 2 * \"hole_inset\"", note: "hole centre to centre");
  Par.SetCount("row_n", 2, note: "hole rows along Z"); Par.Set("edge_c", 1, note: "top edge chamfer");
  SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 120, 80); s.Coincident(r.Center, s.Origin);
  s.Length(r.Bottom, "plate_w", 120).Bind("plate_w"); s.Length(r.Left, "plate_d", 80).Bind("plate_d");
  s.Close();
  Ft.Extrude("Plate", "Base profile", Ft.Blind("plate_t"));
  SkSketch h = Sk.Begin("Top Plane", "Hole profile").For(Sk.Use.Cut);
  SkCircle a = h.Circle(-40, 0, 10), b = h.Circle(40, 0, 10);
  SkLine axis = h.CLine(a.Center, b.Center);
  h.Horizontal(axis); h.Midpoint(h.Origin, axis); h.Equal(a, b);
  h.Dia(a, "hole_d", 10).Bind("hole_d");
  h.DistH(a.Center, b.Center, "hole_pitch", 80).Bind("hole_pitch");
  h.Close();
  Ft.Cut("Holes", "Hole profile", Ft.ThroughAllBoth());
  Ft.LinearPattern("Hole rows", "Holes", "-Z", "row_n", "\"plate_d\" / 2 - 10");
  Ft.Chamfer("Top chamfer", Pick.OuterEdges(Pick.FaceAt(0, 6, 20), 4), "edge_c");
  A centerline whose midpoint is the origin centres the hole pair. The pattern prints: Feature 'Hole rows' [LPattern] of 'Holes':
  2 x 30 mm along model -Z; count@Hole rows = "row_n", spacing@Hole rows = "plate_d" / 2 - 10.

3. Counterbored M3 holes on a rectangle (tests/t24_hole_shell.py). First call Par.Set for screw_d 3.4, cbore_d 6.2, cbore_h 3.2,
  rim_c 0.5, frame_w 20, and frame_d 12, and build a 40 x 30 x 8 plate as in recipe 2 (centred rectangle, Blind extrude).
  SkSketch h = Sk.Begin(Pick.Faces(0, 1, 0)[0], "Hole positions");
  SkLine b = h.CLine(-10, -6, 10, -6);
  SkLine rt = h.CLine(b.End, h.Point(10, 6));
  SkLine t = h.CLine(rt.End, h.Point(-10, 6));
  SkLine lf = h.CLine(t.End, b.Start);
  h.Horizontal(b); h.Horizontal(t); h.Vertical(lf); h.Vertical(rt);
  SkLine d1 = h.CLine(b.Start, rt.End), d2 = h.CLine(b.End, t.End);
  SkPoint c = h.Point(0, 0); h.Coincident(c, d1); h.Coincident(c, d2); h.Coincident(c, h.Origin);
  SkPoint[] pts = { h.Point(-10, -6), h.Point(10, -6), h.Point(10, 6), h.Point(-10, 6) };
  h.Coincident(pts[0], b); h.Coincident(pts[0], lf); h.Coincident(pts[1], b); h.Coincident(pts[1], rt);
  h.Coincident(pts[2], t); h.Coincident(pts[2], rt); h.Coincident(pts[3], t); h.Coincident(pts[3], lf);
  h.Length(b, "frame_w", 20).Bind("frame_w"); h.Length(lf, "frame_d", 12).Bind("frame_d");
  h.Close();
  Ft.Hole("M3 counterbores", pts, Ft.Cbore("M3", "screw_d", "cbore_d", "cbore_h", "rim_c"));
  A construction rectangle centred on the origin by its diagonals carries the four points. Ft.Hole prints: Feature 'M3 counterbores'
  [HoleWzd]: 4 counterbored M3 holes at 4 points, clearance 3.4, counterbore 6.2 x 3.2, rim chamfer 0.5 x 45 deg, through all; ...

4. Sheet-metal plate with one flange (tests/t19_sheet_metal.py parameters and plate, with the flange pick as in tests/t19a).
  Sm.SetIn("sm_t", 0.25, "plate thickness, 1/4 in");
  Par.Expr("sm_r", "\"sm_t\"", "placeholder: inside bend radius = sm_t until the die is chosen");
  Par.Expr("sm_k", "0.44", "placeholder: K-factor for mild steel until a test bend sets it");
  Par.Set("plate_w", 200, note: "plate width, along X"); Par.Set("plate_d", 120, note: "plate depth, along Z");
  Par.Set("flange_h", 50, note: "+X flange height, from the outer virtual sharp");
  SkSketch s = Sk.Begin("Top Plane", "Plate profile").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
  s.Length(r.Bottom, "plate_w", 200).Bind("plate_w"); s.Length(r.Left, "plate_d", 120).Bind("plate_d");
  s.Close();
  Ft.BaseFlange("Plate", "Plate profile");
  Ft.EdgeFlange("Right flange", Pick.EdgeAt(100, 0, 0), "flange_h");
  The plate grows down from the Top Plane (y -6.35 to 0), so its top edge on the +X side runs through (100, 0, 0). See sw_guide
  sheet-metal for more flanges, bends, the flat, and the DXF.
