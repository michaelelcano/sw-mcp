sw_guide sketch: draw a sketch with the library, from Sk.Begin to a fully defined Close

The rules a sketch follows and the intent procedure are in sw_guide modeling-rules, and this topic gives the calls. You begin and
close every sketch in the same sw_exec script inside SOLIDWORKS (the in-process host, sw_session load_host). Units are mm and
degrees in the sketch's own 2D axes.

1. Begin.
     SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
   The where argument is a plane name ("Front Plane", "Top Plane", "Right Plane" or a plane made with Ft.OffsetPlane), a plane
   feature, or a planar face (Pick.Face, Pick.FaceAt, see sw_guide pick). The name argument is a purpose name, and Sk.Begin
   refuses an empty name, a name with spaces around it, a SOLIDWORKS default name such as Sketch3 (R14), a name with @ or ", or a
   name the part already has, as a sketch or a feature at any depth of the tree; the message names which. A sketch and the feature
   made from it need two names, such as 'Window profile' and 'Window'. Calling For(Sk.Use.Boss), Cut, Pocket or Revolve tells
   Close what the profile is for (R4), and Sk.Use.Any (the default) skips that check. Begin prints the axes as "Sketch 'Plate
   sketch' begun on Top Plane: sketch x = model +X, sketch y = model -Z, normal = model +Y; mm." On a face the axes depend on the
   face, so never guess them. Call s.FromModel(x, y, z) to get the sketch point of a model point in mm, and call s.ToModel(x, y)
   to convert the other way.
   FromModel fails for a point more than Sk.LengthTol (0.0005 mm) off the sketch plane: such a point lies on another plane, so one
   of its coordinates is wrong for this sketch.

2. Draw at the final size. The library draws entities in builder mode, which infers no relation (PROBES P3). Each call below names
   the relations it adds.
   Line(x1, y1, x2, y2) and Line(a, b) (between two SkPoints) draw lines, CLine(...) draws a construction line, and Point(x, y)
   draws a point.
   Circle(cx, cy, diameter) draws a circle, and CCircle(...) draws a construction circle.
   Arc(cx, cy, x1, y1, x2, y2, ccw = true) and Arc3(x1, y1, xm, ym, x2, y2) draw arcs, and TangentArc(from, x2, y2) draws an arc
   and adds a Tangent relation.
   CornerRect(x1, y1, x2, y2) draws four lines with H/V relations, and CenterRect(cx, cy, w, h) also adds construction diagonals
   and a centre point. Their handles are Bottom, Right, Top, Left, BL, BR, TR, TL, Center and Lines.
   Polyline(closed, x1, y1, x2, y2, ...) and s.Path(x, y).LineTo(x, y).ArcTo(cx, cy, x, y, ccw).Arc3To(xm, ym, x, y).TangentTo(x,
   y).Close() join the ends and add H/V relations to axis-aligned lines. Their handles are First, Last, Lines, Arcs, Segs, Points
   and path[i]. path[i] is the i-th segment (a line or an arc), not a point. path.Points[i] is the point where segment i starts,
   and on an open path the last point is the end of the last segment. A dimension to a corner takes path.Points[i].
   Slot(x1, y1, x2, y2, width) runs from arc centre to arc centre and draws two lines, two equal tangent arcs, and a construction
   axis. Its handles are Axis, Side1, Side2, End1, End2, P1 and P2. A slot along sketch x or y gets Horizontal or Vertical on its
   axis from Slot itself, so leave those calls out; a slot at a slant needs an Angle on its axis.
   Polygon(cx, cy, sides, acrossFlats, flatAngle = -90) holds one flat level or upright. Dimension its Circle and locate its
   Center.
   Offset(entity, distance, name, reverse = false) offsets the joined chain and names the offset dimension.
   Convert(edges...) copies model edges and ties each one with an "on edge" relation. A face is converted edge by edge.
   s.Origin is the origin point, and s.Ref(x) wraps a model edge, vertex, face or plane for any relation or dimension that takes
   object.
   A line's Mid is a point held at its middle by a Midpoint relation, which the library creates the first time you use it.

3. Relations. The library checks every relation to confirm that it was added, has the right type, and does not over-define the
   sketch, and if a relation fails, the library removes it and fails the script.
   You can add Horizontal(line) or (p, q), and Vertical(line) or (p, q). Coincident(p, point or curve) merges two points of the
   sketch into one with no relation listed (PROBES P2), and checks in the sketch's point list that one of the two is gone. When
   SOLIDWORKS does not merge them (a circle's centre and a CenterRect centre stayed apart), Coincident adds a coincident relation,
   or else horizontal and vertical point relations, and prints a line that says which. A point and the origin or a curve get a
   coincident relation. When SOLIDWORKS adds no relation, the failure says why: the sketch already has that relation on those
   entities (CornerRect, CenterRect, Polyline, Path and Slot add Horizontal and Vertical themselves), or other relations already
   hold what it says (a repeated relation adds nothing, PROBES P30). You can also add Midpoint(p, line), Concentric, Coradial,
   Tangent, and Equal(a, b, ...), which makes each entity equal to the first. You can also add Parallel, Perpendicular,
   Collinear, Symmetric(a, b, centerline) (where the centerline must be a CLine), and AtIntersection(p, a, b).
   Fix(e) works only in a sketch begun with allowFix: "reason" (R2).

   Relations to the geometry of earlier features (the reference rule, sw_guide modeling-rules step 6). Wrap a model edge or vertex
   with s.Ref(...) and snap to it the way you would by hand (PROBES P97; each follows when the earlier feature changes size):
   - Coincident(p, s.Ref(edge or vertex)): a point on an edge or at a vertex. On an edge it slides along the edge's infinite line (an
     arc edge: its full circle), so give it a second constraint.
   - Coincident(s.Ref(vertex), line): the line, extended, passes through the vertex.
   - Collinear(line, s.Ref(edge)), Parallel, Perpendicular, Tangent(seg, s.Ref(round edge)), Concentric(arc, s.Ref(round edge)).
   - Midpoint(p, s.Ref(edge)): only on an edge that nothing before this sketch can split. A split moves the point to the middle of one
     piece with no error and no dangling relation, and the script prints a SKETCH NOTE saying so. For "centred on the part" use
     Symmetric about a plane or the midpoint of a sketch line.
   - Equal(line or arc, s.Ref(edge)): the line takes the edge's length, an arc the edge's radius.
   - Horizontal(p, s.Ref(vertex)) and Vertical(p, s.Ref(vertex)): level with or in line with a vertex.
   - AtIntersection(p, a, b): where two lines cross, each a sketch line or s.Ref(edge).
   An edge off the sketch plane is used through its projection, so a sketch on a standard plane can snap to the core's edges above or
   below it. Never snap to the edges of a fillet, chamfer or pattern copy (R30).

4. Dimensions. Dimension calls are Length(line, name, expect), Dist(a, b, ...), DistH, DistV, Dia(circle, ...), Rad(arc or circle,
   ...), and Angle(a, b, ...). Each returns an SkDim with Name, Value, IsAngle, and FullName = name@sketch.
   - name uses lower case letters, digits and _, starts with a letter, appears once per sketch, and is never auto_N (R17).
   - expect is the intended size. When the drawn geometry measures something else, the library deletes the dimension and fails the
     script with "the geometry was drawn at the wrong size". Pass expect because it catches a wrong coordinate. A drawn size
     within Sk.LengthTol (0.0005 mm) or Sk.AngleTol (0.005 deg) of expect is rounding in computed coordinates: it is accepted,
     and Close sets the exact value and prints "SET <name> <drawn> -> <expect>". The tolerances are half the last decimal R23
     counts (3 in mm, 2 in degrees). Failure messages print as many decimals as it takes to show the difference.
   - .Bind("plate_w") or .Bind("\"plate_w\" / 2") links the dimension to a parameter when the sketch closes. Call Bind only before
     Close, and use Par.Bind afterwards (sw_guide parameters). The expression must equal the drawn value within the same
     tolerances, or Close fails with "would move geometry".
   - .Driven() makes the dimension a reference dimension (R12), and a bound dimension cannot be driven.
   - If a dimension would over-define the sketch, the library deletes it again and fails the script.
   - The library refuses DistH or DistV between two points in line (0 mm), so use Vertical(p, q) or Horizontal(p, q).
   - DistH takes points, circles and vertical lines, and DistV takes points, circles and horizontal lines. Any other line is
     refused, because the distance to it along that axis has no single value; pass one of its points (line.Start, line.End,
     path.Points[i]). Dist between two lines needs parallel lines; for the angle between two lines use Angle.
   - Angle(a, b, name, expect, supplement = false) dimensions one of the two angles between the lines (R13). By default it is the
     angle between the rays from where the lines meet towards the middle of each line: for two lines joined end to end, the
     corner between them as drawn. supplement: true dimensions the other angle, 180 minus that. When expect equals the other
     angle, the failure says so and names supplement. Angle on parallel lines fails.

5. Close. s.Close() checks, in order, for a Fixed relation without allowFix (R2), for dangling relations (R3), and for an over
   defined or no solution status (R3). When you called For(), it checks that the profile suits the feature and that a boss, pocket
   or revolve has a closed contour (R4). It then checks that there is no auto_N dimension (R17) and that the sketch is fully
   defined (R1). Then s.Close() closes the sketch, names it, sets dimensions drawn off by rounding to their exact value (SET
   lines), writes the Bind links and checks that it is still fully defined. It prints:
     Sketch 'L outline': fully defined, 6 segments, 7 relations, 4 dimensions (...)
   The brackets list each dimension, with its link when it is bound (leg_a = "leg_a").
   SKETCH NOTE lines may follow (R7, R9, R10, R19, R20, R22, R23), and they do not fail the script unless Sk.StrictIntent = true.
   Close returns the sketch feature.

6. Fully defined. The library reads SOLIDWORKS' own status (ISketch.GetConstrainedStatus), where 3 FULLY DEFINED passes and 2
   UNDER DEFINED, 4 OVER DEFINED, 5 NO SOLUTION and 6 INVALID SOLUTION fail. When a sketch is under defined, Close prints the list
   of what is free and fails.
     Missing in 'Arc path': 9 degrees of freedom free (position 2, shape 3, size 4). Found by trial dimensions and relations, ...
       1. [position] <what moves>
            intent? <what might hold it>
   Close then reports "sketch '<name>' is UNDER DEFINED (R1): 2 degrees of freedom are free (position 2): ...". The library builds
   this list from trial dimensions and relations and removes all of them afterwards. A trial dimension costs about 1 to 1.5 s, and
   Sk.AnalysisBudgetS (60 s) caps the walk. Calling s.Missing() prints the same list before Close and changes nothing. Each line
   is a decision, so add the relation or named dimension that states it.
   Close(allowUnderDefined: "reason") accepts an under-defined sketch. It writes the reason and what is free into custom property
   swmcp_waiver:<sketch>, and sw_check health lists it as a NOTE.

7. Editing a sketch that exists. Call SkSketch s = Sk.Edit("Plate sketch") to open an existing sketch. Everything in the sketch
   gets a handle through s.Entities, s.Find("L1.1"), s.Find<SkLine>("L1.1"), or s.Dim("plate_w"), by the ids that sw_inspect
   sketch prints (L1.1, A2.1, C3.1, P4.5). Sections 2 to 4 work on an edited sketch, along with s.Delete(handle),
   s.DeleteRelation("horizontal", line) and s.DeleteDim(name), which removes its equation first. Close verifies an edited sketch
   the same way as a new sketch and prints "(edited)". sw_exec saves the part before an edit script and reopens the saved file if
   the script fails. See sw_guide iterate for when to edit a sketch rather than a value.
   To change a segment that later features or sketches use (a face it makes, an edge they snap to), draw the successor and call
   s.Replace(old, new) (Replace Entity, PROBES P98): their references move to the new segment and the old one's dimensions stay
   on it; the old segment's own relations (horizontal, tangent) go with it and are listed, so add back the ones that still hold.
   s.Delete on a segment and drawing it again breaks those references (5 of 8 relations dangled in P98), and Delete says so.

8. What fails on purpose.
   - Sk.Begin or Sk.Edit fails if called out of process, with another sketch open, or with toggle 10 or 100 on (sw_exec turns
     both off).
   - If FullyDefineSketch, AutoDimension or AutoDefine appears anywhere in the script, sw_exec refuses the script before running
     anything (R17).
   - If a sketch is still open when the script ends, sw_exec closes it and reports SKETCH LEFT OPEN as an error.
   - Using a rough sketch kept with Rough.Keep for a feature fails (R24, see sw_guide adopt).
   - sw_exec rolls back a failing script and deletes the features it added (sw_exec keep_on_error keeps them).
