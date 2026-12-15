sw_guide fasteners: holes by screw size (Ft.Clear, Ft.Csk, Ft.Tap, Ft.Insert), the fastener wizard (Fast.Holes, Fast.Plan, Fast.Place), the tables behind them

A hole is made for a screw, so it is asked for by the screw's size and what the hole does (clear it, seat its head, hold its
thread, take an insert), and the diameters come from tables of the standards (lib/FastTable.cs). In the assembly the wizard reads
the holes back, works out the screw that joins the parts on one axis, and puts it in. Units are mm. Every call prints what it did;
every refusal says what is wrong and what to pass. Nothing here needs Toolbox, and nothing is downloaded.

1. A hole by what it is for. In a part script: a point of a closed sketch on a planar face says where (sw_guide recipes locates
   points), a spec says what, Ft.Hole makes it with the Hole Wizard, drilled into the part from that face.
     SkPoint[] at = { p };                                                     p = h.Point(x, y) of a sketch closed on the face
     Ft.Hole("Mount hole", at, Ft.Clear("M3"));                                clearance, normal fit, through all
     Ft.Hole("Cover hole", at, Ft.Clear("M4", "close"), Ft.Blind(6));          fit "close", "normal" or "loose"; blind 6
     Ft.Hole("Flat head", at, Ft.Csk("M4"));                                   countersunk for a flat head socket screw
     Ft.Hole("Thread", at, Ft.Tap("M3", 8, 6));                                tap drill 8 deep, 6 of full thread
     Ft.Hole("Thread through", at, Ft.Tap("M5"));                              no depth: through all, thread through
     Ft.Hole("Insert pilot", at, Ft.Insert("M3"));                             the pilot of a heat-set insert
     Ft.Hole("Cap screw", at, Ft.Cbore("M3", 3.4, 6.5, 3.4));                  counterbore: every value given (sw_guide features)
   Each prints one line with the diameters it used and the names it gave the faces:
       Feature 'Mount hole' [HoleWzd]: 1 clearance M3 hole (normal fit) at 1 point, diameter 3.4, through all; volume 7500 -> 7454.604 mm3. Faces named: 'Mount hole.axis'.
       Feature 'Flat head' [HoleWzd]: 1 countersunk M4 hole at 1 point, clearance 4.5, countersink 8.96 at 90 deg, through all; ... Faces named: 'Flat head.axis', 'Flat head.seat'.
       Feature 'Thread' [HoleWzd]: 1 tapped M3x0.5 hole at 1 point, tap drill 2.5, blind 8, thread 6 deep, cosmetic thread; ...
       Feature 'Insert pilot' [HoleWzd]: 1 insert pilot for M3 (generic, insert 5.7 long) at 1 point, diameter 4, blind 6.7, flat bottom, lead-in 0.3 x 45 deg, wall around it 1.6 or more; ... Faces named: 'Insert pilot.axis', 'Insert pilot.floor'.
   - Ft.Clear(size, fit = "normal", dia = null): ISO 273 fine, medium and coarse are "close", "normal" and "loose" (inch sizes: ASME
     B18.2.8). dia overrides the table with a number or a parameter name, which then drives the hole.
   - Ft.Csk(size, headDia = null, angle = 0, thru = null): the clearance hole at normal fit and the countersink of the table (ISO
     10642, 90 deg; inch flat heads 82 deg). Give headDia, angle and thru for anything else. A countersink smaller than the
     screw's head leaves the head proud; Fast.Plan warns by how much.
   - Ft.Tap(size, depth = null, threadDepth = null): the tap drill of the table. depth is the drill depth (none: through all).
     threadDepth defaults to 2 d, or the drill depth less one pitch when that is shorter; a thread deeper than its drill is
     refused. The thread is cosmetic: the hole in the solid has the tap drill diameter.
   - Ft.Insert(size, kind = "generic", pilot = null, length = null): the pilot diameter, the insert's length and the lead-in of
     the table's series; the hole is the insert's length + 1 mm deep with a flat bottom. The printed "wall around it" is the least
     material to leave around the pilot; it is said, not checked. For another maker's insert pass pilot and length from its sheet.
     The part keeps a record (custom property swmcp_hole:<hole>) so the wizard reads the hole as an insert pilot and not as a
     plain drilled hole.
   - Sizes: "M2", "M2.5", "M3", "M4", "M5", "M6", "M8" and "#4", "#6", "#8", "#10", "1/4" ("M3x0.5" and "1/4-20" are read as the
     same sizes). A size the tables do not hold is refused with the list.
   - Ft.Hole's end is Ft.ThroughAll() or Ft.Blind(depth); given, it wins over the depth in the spec. reverse: true drills the
     other way. Several points make several holes in one feature.
   - Named faces (R28): "<hole>.axis" is the wall, "<hole>.seat" what a head sits on (a counterbore's floor, a countersink's
     cone), "<hole>.floor" a flat blind bottom; the hole at the second point is "<hole>.2.axis" and so on, in the order the points
     were given. Mates go to these names: Asm.Comp("Plate").Face("Mount hole.axis").

2. The tables (lib/FastTable.cs). Plain numbers, the same in every script:
     FastTable.Clearance("M3", "normal")   3.4        FastTable.TapDrill("M3")      2.5       FastTable.Pitch("M3")    0.5
     FastTable.Csk("M4")                   { 8.96, 90 }  countersink diameter, angle
     FastTable.Cbore("M3")                 { 6.5, 3.4 }  counterbore diameter, depth
     FastTable.Head("M3", "shcs")          { 5.5, 3, 2.5 }  head diameter, head height, hexagon socket; also "button", "csk"
     FastTable.Nut("M4")                   { 7, 3.2 }    across flats, height
     FastTable.Washer("M4")                { 4.3, 9, 0.8 }  inner, outer, thickness
     FastTable.Lengths("M3")               5, 6, 8, 10, 12, 16, 20, 25, 30   standard lengths
     FastTable.Insert("M3")                .Length 5.7, .OD 4.6, .Pilot 4, .Lead 0.3, .MinWall 1.6
     FastTable.Thread("M3")                "M3x0.5"    FastTable.RootDia("M3")       2.3866 (d - 1.2269 P)
     FastTable.Density("18-8 Stainless Steel")   8000 kg/m3     FastTable.MaterialClass("6061 Alloy")   "aluminium"
   Sources, as the file names them: ISO 273 (clearance), ISO 2306 (tap drills), ISO 4762, 7380-1, 10642 (heads), ISO 4032 (nuts),
   ISO 7089 (washers), DIN 974-1 (counterbores), ASME B18.2.8 and B18.3 (inch), and for inserts the short knurled brass kind sold
   for printed parts. A row marked CHECK in the file was not confirmed from two agreeing sources: confirm it against the standard
   or the maker's sheet before a part depends on it. The standard sizes only: no stock list, and no check of what is on the shelf.

3. Read the holes of an assembly. In a script on the assembly:
     List<FastHole> holes = Fast.Holes();
       Holes in bracket.SLDASM: 4
         1  Block 'Nut passage': clearance M4 (normal fit), dia 4.5, through 20; at (12, 0, 0) along -Y; faces 'Nut passage.axis'
         2  Block 'Thread': tapped M3x0.5, dia 2.5, blind 12, thread 9 deep; at (-12, 0, 0) along -Y; faces 'Thread.axis'
         3  Plate 'Mount hole': clearance M3 (normal fit), dia 3.4, through 5; at (-12, 5, 0) along -Y; faces 'Mount hole.axis'
         4  Plate 'Plate': plain (no screw size read), dia 6.2, through 5; at (0, 0, 0) along +Y; no named faces
   - One line per hole of every part component: the component, the feature that made it, what it is for, its diameter, a
     counterbore, countersink or lead-in at its mouth, through or blind with the depth, the thread, then where its mouth is and
     which way it runs into the part, in the assembly's coordinates, and the names its faces carry.
   - A Hole Wizard hole says what it is itself. Any other cylinder is matched to ISO 273 within 0.1 mm and reads "clearance M5
     (normal fit, by its diameter)"; when nothing fits it is "plain (no screw size read)".
   - A through hole with nothing at either end has no mouth of its own: either end may be given as "at", with the direction to
     match. Fast.Plan sorts the holes along the axis itself.
   - Fast.Hole("Plate", "Mount hole") gives one hole by component and feature (index: 2 for the feature's second point).
   - Not read: sub-assemblies, suppressed components, and the fasteners Fast.Place put in (a washer's bore is not a hole to fill).

4. Plan the fastener. Pass the hole the head sits on:
     FastPlan plan = Fast.Plan(Fast.Hole("Plate", "Mount hole"));
       Fastener plan: shcs M3x0.5 x 12 (12 mm), head on Plate 'Mount hole' (clearance M3 (normal fit), dia 3.4), into the tapped hole Block 'Thread' (M3x0.5, thread 9 deep, hole 12 deep), pointing -Y.
         stack 5 mm: Plate 5
         engagement: 2 d in aluminium = 6 mm wanted; 12 - 5 = 7 mm goes in, 7 mm of it in thread, the tip 5 mm off the floor.
         length 12 mm: the shortest standard length that does it (8, 10, 12, 16, 20 are standard).
         Fast.Place(plan) puts it in; a vendor's part in place of a generated one: plan.ScrewPn = "<part number>" first.
     Fast.Plan(hole, head: "shcs", end: "auto", material: null, washer: false, size: null)
   - The holes on that hole's axis (within 0.05 mm and 0.5 deg) are taken in the order a screw passes them. The stack is what lies
     between the head's seat and the mouth of the thread (or the far face, for a nut), a counterbore's depth taken off.
   - What it ends in is read from the last hole: a tapped hole, an insert pilot, or, when every hole goes through, a nut.
     end: "tap", "insert" or "nut" only states what is expected, and is refused when the holes say otherwise. Two threaded or
     blind holes on one axis are refused: a screw ends in one.
   - Engagement wanted: in a tapped hole 1.0 d in steel, 2.0 d in aluminium, 2.5 d in plastic or a print, by the material of the
     tapped part (material: "steel" overrides it; a part with no material is taken as plastic, with a NOTE); in an insert its
     length less 0.5 mm; with a nut the nut's height plus 2 pitches past the stack.
   - The length is the shortest standard one that gives that and stays inside the thread and 0.5 mm off a blind floor. When none
     does, the longest that fits is taken with a WARNING naming what would give the engagement; when none fits at all, the call
     fails with the lengths near it.
   - head: "shcs", "button" or "csk". A countersunk screw needs a countersunk hole and takes no washer; a countersunk hole refuses
     the other heads. In a counterbore the head and the washer must fit its diameter, and a head standing proud is a NOTE.
   - washer: true puts a plain washer under the head, and under the nut when there is one; its thickness is in the stack line:
         stack 25 mm: Plate 5 + Block 20; washer 0.8 under the head and under the nut, so 26.6 mm under the head
         engagement: the nut's height 3.2 + 2 pitches 1.4 = 4.6 mm past the stack; the tip stands 5.2 mm past the nut.
   - size: "M3" when no hole on the axis says its screw (plain cylinders only). A gap or an overlap between two parts on the axis
     is a WARNING: mate the parts first.
   - The plan is a record to read or change before placing: plan.Size, Head, End ("tap", "insert", "nut"), Length, Stack,
     Engagement, Wanted, Tip (blind: tip to floor), Protrusion (past the nut or the far side), Washer, Holes, Warnings, and
     ScrewPn, NutPn, WasherPn (vendor part numbers, section 6). Check the numbers against the job: the factors are defaults.

5. Place it.
     Fast.Place(plan);                          the screw is named "Screw <component> <hole>"; Fast.Place(plan, "Lid screw 1") names it
       Fastener 'Screw Plate Mount hole': shcs M3x0.5 x 12 (shcs_M3x12.SLDPRT, generated) through Plate 'Mount hole' -> Block 'Thread'; 'Screw Plate Mount hole' fully placed. Check it: sw_check interference.
   - Components: "<name>", "<name> washer", "<name> nut", "<name> nut washer", "<name> insert", as the plan has them. Each gets
     three mates: "<component> seat" (its seat on the face it sits on), "<component> axis" (concentric with the hole's wall) and
     "<component> turn" (a parallel that stops it turning), so each reads fully placed and Asm.Close passes.
   - The mates go to named faces: the hole's ("Mount hole.axis", "Flat head.seat") and the generated part's ("seat", "shank";
     a nut and a washer "seat", "top", "bore"; an insert "top", "shank", "bore"). The flat face around a hole has no name, so
     that end is found by its shape and the mate line carries NOTE R28 (sw_guide vendor-parts, section 5).
   - A countersunk head is mated cone on cone; if SOLIDWORKS takes no such mate, the head is set flush with the face and a
     FASTENER NOTE line says so.
   - If anything fails, the mates and components this call made are taken out again and the message says what failed.
   - Planning again on the same axis after placing is safe: the placed parts are known by a record in the assembly (custom
     property swmcp_fastener:<name>) and are not read as holes.
   - Then check: sw_check {"action": "interference"} must read "INTERFERENCE: none". A screw longer than its hole, a head that
     does not fit its counterbore, or two parts overlapping show there. Fast.Place does not run it.

6. The parts it places.
   - Generated: a simplified part made once per size and length under the work folder, <work>\fasteners (shcs_M3x12.SLDPRT,
     button_M4x10.SLDPRT, csk_M4x16.SLDPRT, nut_M4.SLDPRT, washer_M4.SLDPRT, insert_M3x5.7_d4.SLDPRT), and reused from then on:
       Made shcs_M3x12.SLDPRT in <work>\fasteners: Socket head cap screw M3x0.5 x 12 mm (simplified: no thread, root diameter 2.387 over the threaded length), material AISI 304; 116.8359 mm3. It is reused from now on (delete the file to have it made again).
     A head and a shank, no helix. Over the threaded length (2 d + 12 from the tip, all of a short screw) the shank has the
     thread's root diameter, so a screw in a tapped hole does not read as interference with the tap drill; the plain length has
     the nominal diameter. A nut's bore is the tap drill. An insert is a sleeve of the pilot's diameter. Material: AISI 304 from
     the SOLIDWORKS library (an insert: Brass), so the mass is the stainless one.
   - The part's axis is its Z, the head toward +Z, the seat at z = 0. Made on their own:
       Fast.MakeScrew("M3", "shcs", 12);   Fast.MakeNut("M4");   Fast.MakeWasher("M4");   Fast.MakeInsert("M3");
     Fast.Place makes what is missing itself. If a part cannot be made from inside Place (a new part is opened, saved and closed
     while the assembly waits), Place inserts nothing and its message gives the one call to run in an sw_exec of its own; after
     that Place finds the file.
   - A vendor's part in place of a generated one: set the part number on the plan first.
       plan.ScrewPn = "<part number>"; plan.NutPn = "<part number>"; plan.WasherPn = "<part number>"; Fast.Place(plan);
     The file comes from the vendor library folder as Asm.InsertVendor finds it (sw_guide vendor-parts); a number with no file
     there is refused before anything is inserted. A vendor part carries no names, so its seat and its shank or bore are found
     by shape; a vendor's countersunk screw, or one with no plain cylinder to centre by, is refused with the calls to mate it by
     hand. The plan's length is not checked against the vendor's part: plan first, then pick the part number of that length.

7. A worked example: a 5 mm plate on a 20 mm aluminium block, one M3 into a blind thread and one M4 with washers and a nut.
   In the plate (a part script; p1 and p2 are points of sketches closed on its top face):
     Ft.Hole("Mount hole", new SkPoint[] { p1 }, Ft.Clear("M3"));
     Ft.Hole("Nut hole", new SkPoint[] { p2 }, Ft.Clear("M4"));
   In the block, at the same places:
     Ft.Hole("Thread", new SkPoint[] { q1 }, Ft.Tap("M3", 12, 9));
     Ft.Hole("Nut passage", new SkPoint[] { q2 }, Ft.Clear("M4"));
   In the assembly, with the plate mated onto the block (sw_guide assemblies):
     Fast.Holes();
     FastPlan a = Fast.Plan(Fast.Hole("Plate", "Mount hole"));                 shcs M3x0.5 x 12 into the thread
     FastPlan b = Fast.Plan(Fast.Hole("Plate", "Nut hole"), washer: true);     shcs M4x0.7 x 35 with a nut
     Fast.Place(a); Fast.Place(b);
     Asm.Close();
   Then sw_check {"action": "interference"}, and sw_inspect for the components:
       Screw Plate Mount hole: shcs_M3x12.SLDPRT, floating, fully placed, origin at (-12, 5, 0) mm
       Screw Plate Nut hole nut: nut_M4.SLDPRT, floating, fully placed, origin at (12, -20.8, 0) mm
   By hand, for the M4: the stack is 5 + 20 = 25, two washers of 0.8 make 26.6 under the head, the nut wants 3.2 + 2 x 0.7 = 4.6
   more, 31.2 in all, and the next standard length is 35; the tip stands 35 - 26.6 - 3.2 = 5.2 past the nut.
