sw_guide recipes: complete build scripts copied from passing tests, to start a new part from

Each script is one sw_exec code on a new part that has been saved once (sw_session new, then save_as) with the in-process host
loaded (sw_session load_host). They follow sw_guide modeling-rules: a dimension is a plain value in its sketch, a parameter only
holds a value used in more than one place (or one the user asked for), no dimension is an expression of others, and a thickness is
its own dimension. Change sizes afterwards in place (sw_set_dimensions, or sw_parameters for a shared value; sw_guide iterate). See
sw_guide sketch, features, pick, and parameters for the individual calls. tests/t39_recipes.py runs every script on this page.

A long build can outlast sw_exec's 120 s default: pass timeout_s (at most 600), or split it into several calls (the parameters,
the base feature, then the details), as a failure undoes only what its own call added. Scripts do not save the part: end the last
call with save: true, or call sw_session save. The image after each call shows the whole part.

1. L bracket (the bracket of tests/t13_inspect.py and t12, dimensioned to the modeling rules).
  Part.Start();
  Par.Set("thick", 4, note: "plate thickness, both legs");
  Par.Set("hole_inset", 10, note: "hole centre from the leg's end and side edges");

  SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
  SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
  p.Coincident(l.First, p.Origin);
  p.Length(l.Lines[0], "leg_a", 60);
  p.Length(l.Lines[1], "base_t", 4).Bind("thick");
  p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
  p.Length(l.Lines[5], "leg_b", 40);
  p.Close();
  Ft.Extrude("Bracket", "L profile", Ft.MidPlane(50));

  Ft.Fillet("Bend fillet", Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1), 3);

  IFace2 top = Pick.FaceAt(30, 4, 0);
  IEdge endEdge = Pick.EdgesBetween(top, Pick.FaceAt(60, 2, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
  SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
  double[] at = h.FromModel(50, 4, 15);
  SkCircle c = h.Circle(at[0], at[1], 4.5);
  h.Dia(c, "hole_d", 4.5);
  h.Dist(c.Center, h.Ref(endEdge), "hole_inset_x", 10).Bind("hole_inset");
  h.Dist(c.Center, h.Ref(sideEdge), "hole_inset_z", 10).Bind("hole_inset");
  h.Close();
  Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
  Ft.LinearPattern("Holes", "Hole", "-X", 2, 30, 2, 30, "-Z");

  IFace2 outer = Pick.Face(-1, 0, 0);
  IEdge bottomEdge = Pick.EdgesBetween(outer, Pick.Face(0, -1, 0), 1)[0];
  IEdge frontEdge = Pick.EdgesBetween(outer, Pick.Face(0, 0, 1), 1)[0];
  SkSketch q = Sk.Begin(outer, "Slot profile").For(Sk.Use.Cut);
  double[] a1 = q.FromModel(0, 17.5, 10), a2 = q.FromModel(0, 32.5, 10);
  SkSlot sl = q.Slot(a1[0], a1[1], a2[0], a2[1], 5);
  q.Length(sl.Axis, "slot_len", 15);
  q.Dist(sl.Side1, sl.Side2, "slot_w", 5);
  q.Dist(sl.Axis.Mid, q.Ref(bottomEdge), "slot_y", 25);
  q.Dist(sl.Axis.Mid, q.Ref(frontEdge), "slot_edge", 15);
  q.Close();
  Ft.Cut("Slot", "Slot profile", Ft.ThroughAll());
  Ft.LinearPattern("Slots", "Slot", "-Z", 2, 20);

  Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), 0.5);
  What it shows: Part.Start comes first (the 'Print' coordinate system, up = +Y). Two parameters only: the plate thickness, which
  both legs share, and the hole inset, used from the end and from the side; every other size is a plain value in its sketch or
  feature. Each leg's thickness is its own dimension, not the difference of two dimensions from the origin. The L is one closed
  polyline from the origin, and the mid-plane extrude makes the Front Plane its symmetry plane. The script places both face sketches
  with FromModel and dimensions them to edges of the first extrude, never to the fillet. Repeated features use patterns. Before the
  chamfer, the part volume after each feature is 19200, 19296.5708, 19232.9536, 19042.1018, 18663.562, and 18285.0222 mm3.

2. Plate with a bolt pattern (the plate of tests/t11_parameters.py, dimensioned to the modeling rules).
  SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 120, 80); s.Coincident(r.Center, s.Origin);
  s.Length(r.Bottom, "plate_w", 120); s.Length(r.Left, "plate_d", 80);
  s.Close();
  Ft.Extrude("Plate", "Base profile", Ft.Blind(6));
  SkSketch h = Sk.Begin("Top Plane", "Hole profile").For(Sk.Use.Cut);
  SkCircle a = h.Circle(-40, 0, 10), b = h.Circle(40, 0, 10);
  SkLine axis = h.CLine(a.Center, b.Center);
  h.Horizontal(axis); h.Midpoint(h.Origin, axis); h.Equal(a, b);
  h.Dia(a, "hole_d", 10);
  h.DistH(a.Center, b.Center, "hole_pitch", 80);
  h.Close();
  Ft.Cut("Holes", "Hole profile", Ft.ThroughAllBoth());
  Ft.LinearPattern("Hole rows", "Holes", "-Z", 2, 30);
  Ft.Chamfer("Top chamfer", Pick.OuterEdges(Pick.FaceAt(0, 6, 20), 4), 1);
  A centerline whose midpoint is the origin centres the hole pair, and Equal makes the second hole the first one's size: no
  parameter is needed, since no value is used twice. The hole pitch is the size that was designed (80), not the plate width less two
  insets. The pattern prints: Feature 'Hole rows' [LPattern] of 'Holes': 2 x 30 mm along model -Z.

3. Counterbored M3 holes on a rectangle (tests/t24_hole_shell.py's holes, dimensioned to the modeling rules).
  SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 40, 30); s.Coincident(r.Center, s.Origin);
  s.Length(r.Bottom, "plate_w", 40); s.Length(r.Left, "plate_d", 30);
  s.Close();
  Ft.Extrude("Plate", "Base profile", Ft.Blind(8));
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
  h.Length(b, "frame_w", 20); h.Length(lf, "frame_d", 12);
  h.Close();
  Ft.Hole("M3 counterbores", pts, Ft.Cbore("M3", 3.4, 6.2, 3.2, 0.5));
  A construction rectangle centred on the origin by its diagonals carries the four points. Ft.Hole prints: Feature 'M3 counterbores'
  [HoleWzd]: 4 counterbored M3 holes at 4 points, clearance 3.4, counterbore 6.2 x 3.2, rim chamfer 0.5 x 45 deg, through all; ...
  When several parts or features use the same screw, make its sizes parameters (screw_d, cbore_d, cbore_h) and pass their names.

4. Sheet-metal plate with one flange (tests/t19_sheet_metal.py parameters and plate, with the flange pick as in tests/t19a).
  Sm.SetIn("sm_t", 0.25, "plate thickness, 1/4 in");
  Par.Expr("sm_r", "\"sm_t\"", "placeholder: inside bend radius = sm_t until the die is chosen");
  Par.Expr("sm_k", "0.44", "placeholder: K-factor for mild steel until a test bend sets it");
  SkSketch s = Sk.Begin("Top Plane", "Plate profile").For(Sk.Use.Boss);
  SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
  s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120);
  s.Close();
  Ft.BaseFlange("Plate", "Plate profile");
  Ft.EdgeFlange("Right flange", Pick.EdgeAt(100, 0, 0), 50);
  The sheet-metal parameters are the shared ones: every flange and bend takes the thickness, radius and K-factor from them, and the
  radius placeholder refers to the thickness on purpose. The plate grows down from the Top Plane (y -6.35 to 0), so its top edge on
  the +X side runs through (100, 0, 0). See sw_guide sheet-metal for more flanges, bends, the flat, and the DXF.
