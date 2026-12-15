sw_guide features: the Ft calls that make and change features, their end conditions, names and parameter links

Every Ft creator works the same way. It takes the feature's purpose name first, and that name follows the sketch name rules (no
default name such as Boss-Extrude2 (R14), no @ or ", and not already in the part as a sketch or a feature; the refusal names
which one has it, so a sketch and its feature are named apart: 'Window profile' and 'Window'). A length, angle or count is a
number, a parameter name or an expression, and passing a name or expression links the feature's own dimension to it (sw_guide
parameters).
Each creator names the feature's own dimensions (depth, radius, count, ...), so sw_set_dimensions and the outline find them. Each
call fails while a sketch is open and prints one line. A solid feature checks that material was added or removed and ends its line
with the volume change, and a solid feature built from a sketch refuses a kept rough sketch (R24). If an extrude or cut fails its
check, the call deletes the feature again and leaves its sketch, so a script that catches the failure can retry with the same
name. Planes and axes print where they lie.

1. Extrude and cut.
     Ft.Extrude(name, sketch, end, reverse = false, merge = true, end2 = null, draft = null, start = null, draftOutward = false)
     Ft.Cut(name, sketch, end, reverse = false, end2 = null, draft = null, start = null, draftOutward = false)
   Pass sketch as its name or feature. An extrude goes along the sketch normal and a cut goes against it (a cut from a face sketch
   runs into the material, P21), and reverse: true flips either direction. Passing merge: false makes a separate body. The end2
   argument sets the second direction's end, draft sets the angle in degrees and tapers inward unless draftOutward is true, and
   start takes Ft.StartOffset(d).
   The feature's own dimensions are depth, depth2, start and draft. A cut that removes nothing fails with a hint to reverse, and
   an extrude that adds nothing fails. The first boss reads [Extrusion], and later bosses and every cut read [ICE].
   When an extrude or cut is not created or has a rebuild error (its swFeatureError_e name and code), the failure also
   lists where a sketch circle or arc touches a line, another circle or a face of the part along a single line: the feature would
   have zero thickness there, which SOLIDWORKS does not build. Circles drawn exactly tangent to a wall did this (2026-12-12).
   Leave a gap or an overlap of 0.01 mm or more. Tangent joins at shared end points (a slot, a path's tangent arc) are not listed.
     Feature 'Bracket' [Extrusion] from 'L profile': mid plane 50 mm on both sides of the sketch plane, depth@Bracket = "width";
     volume 0 -> 19200 mm3.

2. End conditions. Pick the one that says the intent (R15): Through All for anything that must go through; Up To Surface or Offset
   From Surface when the end is flush with, or a set distance from, a core face, so it follows the face; Mid Plane for a symmetric
   boss; Blind only for a depth of its own. Avoid Up To Next: it follows whatever face happens to come next. Health R33 notes a
   Blind depth that equals the distance to a face.
   The end conditions: Ft.Blind(depth), Ft.MidPlane(depth), Ft.ThroughAll() and Ft.ThroughAllBoth() (cuts only).
   Ft.UpToNext() runs to the next face that covers the whole profile, and the material must lie ahead or else you must pass
   reverse: true.
   Ft.UpToFace(face or plane name) runs to that face or plane, and Ft.OffsetFromFace(face, offset, flip = false) stops offset
   short of the face (or on its other side when flip is true).
   Ft.UpToVertex(vertex) runs to the plane through the vertex parallel to the sketch.
   Ft.StartOffset(offset, flip = false) starts the feature off the sketch plane. R16's last resort: sketch where the feature starts.

3. Revolve. Ft.Revolve(name, sketch, axis, angle = null, cut = false, reverse = false, merge = true) revolves a closed profile
   about a sketch centerline, a model edge or an axis (Ft.Axis). The angle defaults to 360, cut: true removes material, and the
   feature's own dimension is angle.
     Ft.Axis("Hub axis", "Front Plane", "Right Plane");  Ft.Revolve("Hub", "Hub profile", "Hub axis");

4. Fillet and chamfer. Edges come from Pick (sw_guide pick).
   Ft.Fillet(name, edges, radius, propagate = true) has the own dimension radius.
   Ft.Chamfer(name, edges, distance, angle = null, propagate = true) measures distance along the first face, defaults angle to 45,
   and has the own dimensions distance and angle.
     Ft.Fillet("Bend fillet", Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1), "fillet_r");

5. Reference geometry. Ft.OffsetPlane(name, basePlane, offset, flip = false) creates an offset plane (own dimension offset), and
   Ft.AnglePlane(name, basePlane, axis, angle, flip = false) creates an angled plane (own dimension angle). Ft.MidPlane(name, a,
   b) creates a plane midway between two parallel planes or faces (it takes three arguments, whereas the one-argument
   Ft.MidPlane(depth) is the end condition). Ft.Axis(name, a, b = null) creates an axis where two planes meet, or through a
   cylindrical face when given alone.

6. Patterns and mirror (under R10, repeated holes are a pattern, not copied circles).
   In Ft.LinearPattern(name, features, direction, count, spacing, count2 = null, spacing2 = null, direction2 = null, flip = false,
   flip2 = false), count includes the original and spacing is between neighbours. The direction is a model axis such as "X" or
   "-Z" (the call checks the direction after the pattern is made and flips it if the copies went the other way), or a straight
   edge, sketch line, axis or plane (which flip reverses). Its own dimensions are count, spacing, count2 and spacing2, and the
   printed line says where the copies went.
     Ft.LinearPattern("Holes", "Hole", "-X", 2, "hole_px", 2, "hole_pz", "-Z");
   A pattern of one instance is a rebuild error, so when a count parameter can reach 1, switch the pattern off by an equation.
     Ft.SuppressWhen("Slots", "\"slot_n\" < 2");   adds "Slots" = IIF("slot_n" < 2, "suppressed", "unsuppressed")
   Ft.CircularPattern(name, features, axis, count, angle = null, flip = false) spaces instances equally over angle (360 by
   default), and its own dimensions are count and angle.
   Ft.Mirror(name, features, plane) accepts one feature name or a list such as new string[] { "Bolt hole", "Bolt holes" }.

7. Holes and shell.
   Ft.Hole(name, points, Ft.Cbore(size, thru, cboreD, cboreH, chamfer = null), end = null, reverse = false) creates Hole Wizard
   counterbores for ISO socket head cap screws ("M3") at SkPoints of a sketch closed on a planar face (not the origin). The end
   argument is Ft.ThroughAll() (default) or Ft.Blind(depth). Sizes given as parameters link "Thru Hole Dia.", "C'Bore Dia.",
   "C'Bore Depth" (and "Thru Hole Depth"), and a rim chamfer is made at 45 deg with its diameter named rim_chamfer_d and linked so
   it keeps its size when the counterbore changes. The call fails when the hole count differs from the point count. sw_check
   health lists Hole Wizard's own sketches as INFO wizard sketch, and sw_guide recipes covers locating the points.
   Ft.Shell(name, facesToRemove, thickness, outward = false) places walls inside unless outward is true, and its own dimension is
   thickness.
     Feature 'Hollow' [Shell]: walls 2 mm inside, 1 open face, thickness@Hollow = "wall"; volume 24000 -> 7152 mm3.

8. Changing a feature in place. Ft.Edit(name, end, reverse, angle, radius, distance) edits a feature so that it keeps its name,
   place, children and dimension names.
   - For extrude and cut, Ft.Edit changes end (Blind, MidPlane, ThroughAll, and ThroughAllBoth for cuts) and reverse.
   - For revolve it changes angle and reverse, for fillet it changes radius, and for chamfer it changes distance and angle.
   - Ft.Edit refuses a plain number on a dimension linked to a parameter (change the parameter instead), whereas a parameter name
     or expression re-links it, as in Ft.Edit("Top chamfer", distance: "\"edge_c\" * 2").
   - Ft.Edit refuses different edges, so call Ft.Delete on the fillet or chamfer and make it again.
   - Ft.Edit refuses a change whose result would fail (ModifyDefinition returns false, P19), and for a cut that would remove
     nothing the message says reverse: true cuts the other way.
   Most changes are one parameter (sw_guide iterate).

9. Deleting and suppressing. Ft.Delete(name, withSketch = true, withChildren = false) first removes the links on the dimensions it
   deletes. It refuses to delete a feature that other features depend on and names those dependents ("'Hole' has features that
   depend on it: 'Holes'. Delete them first, or pass withChildren: true to delete them too."). Ft.Suppress(name) and
   Ft.Unsuppress(name) print the volume change.

10. Order and folders.
   The order a part is built in (sw_guide modeling-rules step 15): reference geometry; the core (base, main bosses, shell; a fillet
   that must keep an even wall goes before the shell, as the stated exception, and is named in Ft.Core so R30 and sw_check
   suppress treat it as core); details, each tied to the core only; draft;
   patterns and mirrors; fillets and chamfers last, largest first, with nothing built on them (R30, R31). Ft.Core("Base", "Shell")
   names the core when it is more than the first body feature and the shells. sw_check suppress tests the order: each detail is
   suppressed in turn, and one that takes another feature with it is tied where it should not be.
   - Ft.RollTo("End chamfer", delegate { ... }) rolls back to above the feature, runs the block there so new features go in before
     it, and rolls to the end again even when the block fails. Ft.RollTo(name) alone and Ft.RollToEnd() move the bar, and sw_exec
     moves a bar left up back to the end after the script and says ROLLED TO THE END.
   - Ft.MoveAfter(name, after) refuses to move a feature above a feature it is built on, or below a feature built on it.
   - Ft.Folder("Stop block", "Stop", ...) files features in a folder that it creates on first use. SOLIDWORKS refuses to move a
     feature into a folder that already holds its parent (P22).
   Ft.Edit, Delete, Suppress, Unsuppress, RollTo, MoveAfter and Folder are edits, so sw_exec saves the part before the script and
   reopens the saved file if the script fails.
