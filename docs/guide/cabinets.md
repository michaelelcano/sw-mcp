sw_guide cabinets: a cabinet as one master part with a body per panel, 32 mm boring, the cut list, panel DXFs and the assembly

A cabinet is ONE multibody part, the master. Every panel is a body of its own, made from its own fully defined sketch and placed
from the cabinet's datums, and every size is a global variable: change cab_h and every panel moves, the rows of system holes get
longer and their count changes. The cut list, the panel DXFs and the parts of the assembly are all read from the master's bodies,
so they cannot drift from it. The calls are Cab.* (lib/Cab.cs) and Ft.LineBore / Ft.HingeCup (lib/FtBore.cs) in sw_exec, the
cutlist section of sw_inspect, and sw_export with table cutlist, bodies and per_body. Units are mm. Every call prints one line
saying what it did; every refusal says what is wrong and the call that fixes it. Probe P46 (docs/PROBES.md) is the ground for the
count equation, the body names and the Save Bodies call.

1. The master and its datums.
     sw_session {"action": "new", "kind": "part"}, then sw_session save_as into the work or project folder.
     Cab.Start();                              // or Cab.Start(w: 800, h: 720, d: 560, ply: 18, back: 6)
   - The origin is the cabinet's back, bottom, left corner. X is the width (left to right), Y the height (floor up), Z the depth
     (back to front). Every call names the cabinet's sides left, right, bottom, top, back, front (-X, +X, -Y, +Y, -Z, +Z).
   - Start sets 17 global variables, each with a note, and prints them:
       Cabinet parameters set (17): cab_w 600, cab_h 720, cab_d 560, ply_t 18, back_t 6, toe_h 100, reveal 2; system holes dia 5 x
       13 deep on a 32 mm pitch, 37 from the front edge, first at 37 (a full-height row has 21 holes); hinge cup dia 35 x 13 deep,
       boring distance 5, 100 from the door's ends. Datums: origin at the back, bottom, left corner; X width (left to right), ...
   - The variables, with the argument of Start that sets each and its default:
       cab_w (w 600), cab_h (h 720), cab_d (d 560)    outside width, height and depth; the depth is without the door
       ply_t (ply 18), back_t (back 6)                sheet thickness of the carcass panels and of the back
       toe_h (toe 100), reveal (reveal 2)             toe kick height; the gap around a door or drawer front
       sys_pitch (pitch 32)                           system hole pitch
       sys_setback (setback 37)                       a row of system holes from the panel's front edge
       sys_first (first 37), sys_last (last 37)       the first hole from the bottom edge; the least room left above the last
       pin_d (pinD 5), pin_depth (pinDepth 13)        system hole diameter and depth
       hinge_cup_d (hingeCupD 35)                     hinge cup diameter
       hinge_bore (hingeBore 5)                       boring distance: the door's edge to the cup's edge
       hinge_depth (hingeDepth 13)                    cup depth
       hinge_inset (hingeInset 100)                   cup centre from the door's top and bottom ends
     The hardware numbers are defaults, not your hardware: take the pin depth, the boring distance and the cup depth from the
     maker's sheet and pass them. toe_h and reveal may be 0; the rest must be positive.
   - Sizes the cabinet needs beyond these (a shelf's height, the door's gap) are variables of the script's own, set the same way:
       Par.Set("shelf_setback", 20, note: "shelf front behind the carcass front");
       Par.Expr("shelf_y", "\"toe_h\" + (\"cab_h\" - \"toe_h\") / 2", note: "shelf underside above the floor");

2. Panels: one body each.
     Cab.Panel("Side left", "X", 0, 0, 0, "ply_t", "cab_h", "cab_d", material: "birch plywood", band: "front");
     Cab.Panel("Side right", "X", "\"cab_w\" - \"ply_t\"", 0, 0, "ply_t", "cab_h", "cab_d", material: "birch plywood", band: "front");
     Cab.Panel("Bottom", "Y", "ply_t", "toe_h", "back_t", "\"cab_w\" - 2 * \"ply_t\"", "ply_t", "\"cab_d\" - \"back_t\"");
     Cab.Panel("Back", "Z", "ply_t", "toe_h", 0, "\"cab_w\" - 2 * \"ply_t\"", "\"cab_h\" - \"toe_h\"", "back_t", grain: "none");
   - Panel(name, thin, x, y, z, sizeX, sizeY, sizeZ, material, grain, lengthAxis, band) makes a box with its low corner at
     (x, y, z) and the three sizes; thin is the axis of the sheet thickness, "X", "Y" or "Z". Each of the six values is a number, a
     parameter name or an expression with quoted names. A parameter or an expression is bound to the sketch dimension (Bind), so
     the panel follows it; a number is a plain driving dimension.
   - What it makes: sketch '<name> profile' with one rectangle, on the base plane facing thin when the panel starts at 0 along
     thin, else on the plane '<name> panel plane' offset from it by that start (the offset is bound too). The rectangle's corner
     nearest the datums is held by a relation to the origin where its start is 0 and by the dimensions from_left, from_floor or
     from_back where it is not; its sizes are the dimensions width, height and depth (named for X, Y and Z). The sketch is closed
     fully defined. The extrude '<name>' is blind, its depth bound to the thickness, with merge off, so the panel is a body of its
     own even where it touches another.
   - A start of 0 is the number 0. An expression that is 0 now is refused before anything is made, because a 0 mm dimension
     cannot be created (the same rule as s.DistH in sw_guide sketch):
       Cab.Panel 'Kick': the start along Z, "cab_d" - "cab_d", is 0 mm now, and SOLIDWORKS makes no 0 mm dimension. Pass the number 0
       for a panel on the datum (a relation holds it there), or give the parameter a value above 0 first.
   - After the extrude the body's box is read and compared with the box asked for; a panel that solved on the other side of a
     datum, or was extruded the other way, stops the script with both boxes and the Ft.Delete that removes it.
   - Nothing checks that two panels do not overlap. Panels that touch are the normal case; an overlap shows in sw_check
     interference on the assembly (section 8).
   - material is free text ("birch plywood"); the cut list sums sheet area by material and thickness. grain is "L" (along the
     panel's length, the default), "W" (across it) or "none". lengthAxis is the model axis of the panel's length L, "X", "Y" or
     "Z"; left out, it is the longer of the panel's two in-plane sizes at the time it is built, and it is stored as an axis, so
     L does not swap with W when a parameter change makes the other side longer. band lists the banded edges by cabinet side,
     each with an optional tape after a colon: "front" or "left, right, top:0.5 PVC". A side that is the panel's face, not an
     edge, is refused.
   - The line it prints:
       Panel 'Side left': 18 x 720 x 560 mm (X x Y x Z) from (0, 0, 0), 18 thick along X on 'Right Plane'; body 1 of the part;
       birch plywood, grain L, length along Y, banded front; linked to ply_t, cab_h, cab_d.
   - The record. A body cannot be renamed (its name is the last feature that changed it, P46), so a panel is known by the feature
     that made it, the first of IBody2.GetFeatures(), and its material, grain, length axis and banding are a custom property of
     the part named swmcp_panel:<name>, for example "material=birch plywood; grain=L; length=Y; thin=X; band=front". The cut list
     and the exports read it. Renaming the extrude afterwards loses the record: the body then reads as one with no panel record.
   - Reading the panels in a later script:
       Cab.Panels()                              the panel names, in tree order
       Cab.Body("Side left")                     the body
       Cab.Face("Side left", "right")            its largest planar face looking toward that cabinet side: the left side's inside
       Cab.Edge("Side left", "right", "front")   the straight outer edge of that face on its front side
     A model axis ("+X", "-Z") is taken where a side is. These hold after bores are cut: the face is found by its direction and
     size, the edge among the face's outer edges.

3. System holes and hinge cups.
     Ft.LineBore("Left front bores", Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "front"));
     Ft.LineBore("Left rear bores",  Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "back"));
   - LineBore(name, panelFace, frontEdge, setback, pitch, dia, depth, first, last, length, bottomEdge, reverse) drills a row of
     holes into panelFace, along frontEdge and setback in from it. An argument left out is the cabinet parameter (sys_setback,
     sys_pitch, pin_d, pin_depth, sys_first, sys_last, and cab_h for length); a given one is a number, a parameter name or an
     expression. Without Cab.Start the parameters do not exist and the call says which argument to pass.
   - What it makes: sketch '<name> sketch' with one circle, dimensioned setback from the front edge, first from the bottom edge
     and dia, each bound; the blind cut '<name> seed'; and the linear pattern '<name>' of that cut, pitch apart, along the model
     axis the row runs. The cut goes into the panel whichever way the sketch faces.
   - The count is an equation on the pattern, so it follows the parameters:
       count = int(("cab_h" - "sys_first" - "sys_last") / "sys_pitch") + 1
     The first hole is first above the bottom edge, the holes follow one pitch apart, and the last keeps at least last below
     the far end. At cab_h 720 that is 21 holes and at 800 it is 23 (P46).
       Line bore 'Left front bores': 21 holes dia 5 x 13 mm deep on a 32 mm pitch along model +Y, 37 mm from the front edge, the
       first 37 mm from the bottom edge, the last 43 mm from the far end; count = int(("cab_h" - "sys_first" - "sys_last") /
       "sys_pitch") + 1 (seed cut 'Left front bores seed', sketch 'Left front bores sketch').
   - length is the expression of the panel's size along the row, and it must equal the front edge's length now. For a panel
     that is not the cabinet's full height pass it: length: "\"cab_h\" - \"toe_h\"". A wrong one is refused before anything is made:
       Ft.LineBore 'Short row': length cab_h is 720 mm, and the front edge is 616 mm long. length is the expression of the panel's
       size along the row (it sets the hole count): pass length: "cab_h" - "toe_h" or whatever this panel's height is.
   - A rear row is the same call with the face's back edge as frontEdge. bottomEdge is the edge the first hole is measured from;
     left out, it is the edge at the lower end (model Y) of a vertical front edge, and a row that is not vertical must name it.
   - Refused: a row with room for fewer than 2 holes (SOLIDWORKS makes no pattern of one); a depth greater than the panel's
     thickness (the cut would go on into the next panel; for a through bore pass "ply_t"); a hole that breaks out of an edge; a
     diameter that is not less than the pitch.

     Ft.HingeCup("Door hinge cups", Cab.Face("Door", "back"), Cab.Edge("Door", "back", "left"));
   - HingeCup(name, face, edge, cupD, boringDistance, depth, inset, both, reverse) cuts the cups of a door's concealed hinges
     into the door's inside face, along its hinge edge. Left out, the arguments are hinge_cup_d, hinge_bore, hinge_depth and
     hinge_inset. boringDistance is the door's edge to the cup's EDGE, as hinge makers give it, so the cup's centre is
     boringDistance + cupD / 2 from the hinge edge, and that dimension is bound to the same expression. inset is the cup's
     centre from the door's end; both: false makes one cup, at the edge's lower end.
   - What it makes: sketch '<name> sketch' with one or two circles (dimensions edge_to_centre, inset and cup_d; the second cup
     has edge_to_centre_2 and inset_2 and is equal to the first), and the blind cut '<name>'.
       Hinge cups 'Door hinge cups': 2 cups dia 35 x 13 mm deep, centre 22.5 mm from the hinge edge (boring distance 5 + half the
       cup), 100 mm from each end of the 616 mm edge; the door keeps 5 mm under the cup (sketch 'Door hinge cups sketch').
   - Refused: a cup as deep as the door is thick; an inset that puts the cup over the door's end; two cups that do not fit the
     edge.
   - Any other bore (a dowel hole in a shelf's edge, a cam housing) is a sketch on Cab.Face(...) and Ft.Cut, as in any part.
     Dimension it from Cab.Edge(...) through s.Ref, so it follows the panel.

4. Changing a size.
     sw_parameters {"action": "set", "name": "cab_h", "value": 800}
   - Every panel whose start or size uses cab_h follows, and each full-height row of holes now has 23. Check it the way the tests
     do: print Bodies.BoxText(Cab.Body("Top")) for the panels that should have moved, Expect.Holes(5, 92), Expect.Bodies(7),
     Expect.FullyDefined(), and read the cut list again.
   - Change the parameters, not the panel sketches: every sketch dimension that matters is bound to one.

5. The cut list.
     sw_inspect {"sections": ["cutlist"]}
     sw_export {"path": "<folder>\\cutlist.csv", "table": "cutlist"}
   - One row per panel body, identical bodies together. Two bodies are identical when L, W and T agree within 0.01 mm, their
     volume and face count agree, and their material, grain and banding agree; a left and a right side are one row with
     quantity 2 (mirror images cut from the same blank).
   - A panel is measured in its own frame. T is across its face, L along its recorded length axis, W the third. The face is
     the one with the most hole openings among the body's largest planar faces, then the one looking into the cabinet. The sizes
     are the body's extreme points along those three directions, so they are exact and include nothing but the body.
   - Holes are read from the body's cylindrical faces: a hole is a closed cylinder with a rim that opens in a planar face
     square to its axis. Each is listed by diameter, depth and how it enters: (face) opens on the panel's face, (back) on the
     opposite face, (edge) on an edge, (angled) anything else. A closed cylinder with no such rim is counted and reported as
     not read, never dropped silently.
       Cut list of cabinet.SLDPRT: 7 panels in 5 rows (L x W x T mm; T across the largest face, L along the panel's recorded
       length axis, the grain's when grain is L):
         2 x Side left, Side right: 720 x 560 x 18 mm, birch plywood, grain L (L along Y), banded front (L 720); 42 holes: 42 x
         dia 5 x 13 deep (face)
         1 x Back: 620 x 564 x 6 mm, hardboard, no grain (L along Y), no banding; no holes
         1 x Door: 616 x 596 x 18 mm, birch plywood, grain L (L along Y), banded left (L 616), right (L 616), top (W 596), bottom
         (W 596); 2 holes: 2 x dia 35 x 13 deep (face)
         Sheet area (L x W, no kerf or waste): birch plywood 18 mm 2.1 m2; hardboard 6 mm 0.35 m2; edge banding 5.556 m.
   - Banding reads back with the edge it is on: "front (L 720)" is the front edge, which runs along L and is 720 long. The
     total is the sum of those lengths, with no allowance for trimming.
   - The sheet area is L x W per material and thickness: no kerf, no waste, no nesting. It is a quantity to order from, not a
     cutting plan.
   - A body that Cab.Panel did not make has no record: it is listed with "no panel record", L its longer side.
   - The CSV has one line per row: qty, panels, length_mm, width_mm, thickness_mm, material, grain, length_axis, banding,
     banding_mm, holes, volume_mm3. The same lines as above are printed with it. On a part saved from the master (one panel,
     section 8) the sizes and holes read the same, with no panel record: the record stays in the master.

6. Panel DXFs for the router.
     sw_export {"path": "<folder>\\panel.dxf", "dxf_mode": "face", "per_body": true}
     sw_export {"path": "<folder>\\door.dxf", "dxf_mode": "face", "bodies": ["Door"]}
   - bodies names panels (by the feature that made each); per_body with no bodies means every body. A DXF is always one
     panel's: one named body goes to the path given, several or per_body go to <file name>-<panel>.dxf beside it. The part
     must be saved first.
   - The file is the outline of the panel's face, the face the cut list measures from; pass dxf_normal [x, y, z] to take the
     largest face looking another way.
   - Layers. Every curve is on CUT, and each circle that is a hole opening on the face is on DRILL_<diameter>_D<depth>, for
     example DRILL_5_D13 and DRILL_35_D13 (a through hole carries the panel's thickness as its depth). Text, which is the
     licence watermark on some seats, is left as it is and reported.
   - Checks, per file. The extents of the geometry against the panel's L x W, 1:1; and every opening of the face against a
     circle of its radius at its place:
       Mode: outline of body 'Side left', its planar face of ... mm2 with normal (1, 0, 0); the body is 720 x 560 x 18 mm.
       MATCH 1:1 with the model (body 'Side left' 720 x 560 mm).
       Layers: CUT 4 entities (the outline); DRILL_5_D13 42 circles.
       Hole check: 42 of 42 openings of the face are circles at their places, 1:1.
     A file that fails a check is still written, the result says EXPORT WRITTEN BUT FAILED ITS CHECK and is an error.
   - Holes the face cannot show (edge bores, holes from the other face, angled ones) go to <file>.holes.csv beside the DXF,
     one line each: panel, entry, x_mm, y_mm, z_mm (where it opens, model axes), axis_x, axis_y, axis_z (into the material),
     dia_mm, depth_mm, through, along_l_mm, along_w_mm, below_face_mm (the opening in the panel's own frame, from the corner
     of the face). A panel with none gets no such file, and the result says so.
   - sw_export of a part without bodies or per_body is unchanged: the face DXF of a single-body part, the flat pattern of a
     sheet-metal part.

7. STEP and STL of named bodies.
     sw_export {"path": "<folder>\\doors.step", "bodies": ["Door"]}
     sw_export {"path": "<folder>\\panel.stl", "per_body": true}
   - With bodies, the file holds the named bodies only; with per_body, one file per body, <file name>-<panel>.<ext>.
     coordinate_system works as in any export.
   - Checked: a STEP's solid count against the number of bodies named and its vertices against the bodies' box; an STL's
     triangle box against the bodies' box. "SOLID COUNT DIFFERS" or "MISMATCH" means SOLIDWORKS wrote more than the bodies
     named: do not use the file.

8. The assembly.
     Cab.Assemble(@"<folder>\cabinet", "base cabinet", new string[] { "Door" });
   - Run it on the saved master, with every panel and bore made. It saves each body as a part, <folder>\<panel>.SLDPRT, and
     makes <folder>\<name>.SLDASM of them with one Save Bodies feature, 'Save panels', at the end of the master's tree (P46).
     Each part is a derived part: it holds its body by reference to the master and follows it.
   - The folder is a local one that exists. A file already there is refused; overwrite: true replaces files this server made
     and that are not open. A master that already has a Save Bodies feature is refused: the parts follow on their own.
   - Each part gets the waiver "top-down: <master file>" on its first feature (custom property swmcp_waiver:<that feature>):
     its geometry is an outside reference on purpose, which is R5's one waiver class.
   - The components sit where their bodies are and are fixed there. The panels named in moving (doors, drawer fronts) are left
     floating for a mate. Components keep SOLIDWORKS' names (Door-1): a purpose name would not survive a reopen (P94).
       Assembly base cabinet.SLDASM in <folder>\cabinet: 7 parts saved from the bodies of cabinet.SLDPRT by feature 'Save panels'
       (...), each with the waiver 'top-down: cabinet.SLDPRT' (R5). 6 components are fixed where their bodies are; floating for
       a mate: Door-1 (for example Asm.Coincident("Door height", Asm.Comp("Door-1").Plane("Top Plane"), "Top Plane"), then
       Asm.Close(allowFree: "the door swings on its hinges")). The assembly is now the active document. Save the master ...
   - The assembly is the active document afterwards, saved, with the parts' own windows closed. The master is NOT saved by
     the call: activate it and save it (sw_session activate, then save), or the parts refer to a feature the file does not have.
   - The door. In the next script, on the assembly, mate it with the Asm calls (sw_guide assemblies) and close the assembly:
       Asm.Coincident("Door height", Asm.Comp("Door-1").Plane("Top Plane"), "Top Plane");
       Asm.Close(allowFree: "the door swings on its hinges");
     A derived part's planes are the master's, so its Top Plane is the cabinet's floor. One mate holds the door's height; the
     freedoms left are accepted with the reason, which is stored as the waiver sw_check health prints. Mate it fully instead
     (three plane mates) when the door should not move.
   - After a change to the master. With the master and the assembly both open, change the parameter in the master, activate the
     assembly, and run
       Cab.Follows(@"<folder>\cabinet.SLDPRT");
     It rebuilds the assembly and compares each component's body with the master's panel of the same file name: volume and box
     for a fixed component, volume and sizes for a floating one.
       Assembly base cabinet.SLDASM follows cabinet.SLDPRT: after a rebuild, 7 of 7 components match their panel bodies in volume
       and box (Door-1 floating: volume and size).
     A component that differs stops the script with both volumes and boxes.
   - Then sw_check health, interference and clearance on the assembly, as for any assembly.

9. Limits.
   - Panels are rectangles. A notch, a toe-kick cutout or a scribe is an Ft.Cut on the panel afterwards, dimensioned from its
     edges; the cut list still reads the body's L, W and T from its extreme points.
   - LineBore drills blind holes on one pitch from one end. It has no count override and no second pitch; a row on a panel
     shorter than the cabinet needs length.
   - The cut list does not nest, add kerf or pick sheets, and it does not use the SOLIDWORKS weldment cut list.
   - Hardware (hinges, pins, slides) is not inserted. sw_guide vendor-parts and fasteners cover parts from a supplier.
   - A part whose equations change while its assembly is open may refuse to save until the assembly is closed (P93, open). The
     panels' parts carry no equations of their own, and the master is not a component, but save the master before the assembly
     when both changed.
