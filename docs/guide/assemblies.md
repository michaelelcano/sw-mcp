sw_guide assemblies: put parts together with Asm, mate them to datums until each is fully placed, check, share parameters, deliver

An assembly is built in sw_exec scripts like a part, with the Asm calls of the library (lib/Asm.cs) on the active assembly. Units
are mm and degrees in the assembly's own axes. Every call prints one line saying what it did; every failure says what happened,
what is free or wrong, and the call that fixes it. No call leaves anything selected. The calls that change the assembly (Insert,
the mates, DeleteMate, Close with allowFree, Shared, LinkAll) work only on the document the script started on or on one this server
made; if the script has activated another document, they refuse and change nothing.

1. Start the assembly and insert the parts.
     sw_session {"action": "new", "kind": "assembly"}, then sw_session save_as into the work or project folder.
     AsmComp plate = Asm.Insert(@"<folder>\plate.SLDPRT", "Base plate");
     AsmComp pin   = Asm.Insert(@"<folder>\pin.SLDPRT", "Pin", 0, 30, 0);
   - Insert takes the full path of a saved .SLDPRT (or .SLDASM) and a purpose name for the instance, and puts the part's origin at
     (x, y, z) mm with no rotation (AddComponents3, PROBES P70; the part need not be open). The name is set on the component's
     FeatureManager node, so the tree and every message read "Pin", not "pin-1". A name already used by a component, a mate or any
     other feature is refused, and so are SOLIDWORKS' own names (pin-1, Coincident3) and names with @ " / \ < > | : * ?.
   - SOLIDWORKS resets every renamed component to its file-based name (pin-3) whenever a component is inserted through the API
     (PROBES P79); Insert puts the names back at once and stops if one cannot be. A raw-API AddComponents3 in a script does not:
     use Asm.Insert.
   - While the name is set, SOLIDWORKS' option "Allow component files to be renamed from FeatureManager tree" is held off and put
     back after, so the part's file keeps its name. If the component's file path changes anyway, the component is taken out again
     and the script stops. If SOLIDWORKS does not take out a component that could not be named or fixed, the message says so.
   - The first component of an empty assembly goes at the origin and is fixed there, its planes on the assembly's:
       Component 'Base plate': plate.SLDPRT, the first in the assembly, so it is fixed at the origin with its planes on the assembly's.
     It takes no (x, y, z). Every other component floats where it was put until mates place it:
       Component 'Pin': pin.SLDPRT at (0, 30, 0) mm, floating: mate it until it is fully placed (Asm.Close checks).
   - A part the user made may be inserted: the assembly only refers to it, and nothing writes to it (Asm.LinkAll refuses it by
     name). deliver copies only assemblies whose parts this server made, so put a copy in the work folder in its place (sw_session
     save_as with copy true) when the assembly is to be delivered.
   - In a later script, Asm.Comp("Pin") gives the instance again.

2. Mate to datums (R28). A mate takes two entities already in the assembly. Use the component's datums, which a rebuild never
   replaces:
     pin.Plane("Top Plane"), pin.Axis("Axis1"), pin.Origin, and Asm.Plane("Front Plane") / Asm.Axis(...) for the assembly's own.
   A face may be mated only by a name given to it in the part: in a script on the part, Pick.Name(Pick.CylFaces("Pin", 1)[0],
   "Pin side") (sw_guide pick), save the part, then pin.Face("Pin side") in the assembly. A face found by position or picked by
   hand can be remade by a rebuild of the part, and the mate then loses it; such an entity is still accepted, with an R28 NOTE on
   the mate at Close and in sw_check health. A plain string names an assembly plane: "Front Plane" is Asm.Plane("Front Plane").
   Never a face, edge or vertex of a fillet, chamfer or pattern copy (R34): a change to its radius or count removes or remakes it,
   and the mate breaks. Asm refuses one by name of the feature that made it, and sw_check health reports one made by hand as
   ERROR A4. Mate to the component's planes, origin, axes or core faces. Stability order for mate targets, most stable first:
   component planes and origin, axes, core faces; never a detail's face when a plane says the same thing.
   An axis comes from the part (Ft.Axis there). The Origin and named faces are taken into the assembly with
   IComponent2.GetCorresponding, which PROBES P78 confirmed on this install for a named face and for the Origin feature's sketch
   point; if one fails on another install, the call says so: mate the part's planes instead. pin.Origin takes only the origin's
   sketch point: when SOLIDWORKS gives anything else for it, the call fails and says to mate the planes.

3. The mates. Each takes a purpose name first, refused if taken, and rebuilds at once.
     Asm.Coincident("Pin on plate centre X", pin.Plane("Right Plane"), plate.Plane("Right Plane"));
     Asm.Coincident("Pin on plate centre Z", pin.Plane("Front Plane"), "Front Plane");          flip: true faces them opposite
     Asm.Concentric("Pin in hole", pin.Face("Pin side"), plate.Face("Hole wall"));             two cylindrical faces or axes
     Asm.Distance("Pin lift", pin.Plane("Top Plane"), plate.Plane("Top Plane"), 2, "lift");     mm; param optional; flip: true
     Asm.Distance("Bearing gap", hub.Face("Hub seat"), base.Face("Bearing face"), 0.5, opposed: true);  two faces that look at
                                                                   each other across the gap (DistanceLimit takes opposed too)
     Asm.Angle("Lid open", lid.Plane("Front Plane"), box.Plane("Top Plane"), 30, "lid_angle");  degrees
     Asm.Parallel("Pin square", pin.Plane("Front Plane"), plate.Plane("Front Plane"));        holds turning only
     Asm.Perpendicular("Arm square", arm.Plane("Front Plane"), base.Plane("Top Plane"));      holds one turn only
     Asm.Tangent("Roller on rail", roller.Face("Roller side"), rail.Face("Rail top"));        a cylinder on a face; flip: true
     Asm.Concentric("Knob on shaft", knob.Face("Bore"), shaft.Face("Shaft side"), lockRotation: true);  also holds the turn
     Asm.Width("Key in slot", body.Face("Slot left"), body.Face("Slot right"), key.Face("Key left"), key.Face("Key right"));
                                                                   the key centred between the slot's faces, one mate
     Asm.ProfileCenter("Cap on boss", cap.Face("Cap seat"), boss.Face("Boss top"));            face to face, outlines centred;
                                                                   offset: mm, lockRotation, flip: true for facing the same way
     Asm.Symmetric("Jaws even", jawA.Face("Jaw face"), jawB.Face("Jaw face"), body.Plane("Right Plane"));  faces, edges or points
     Asm.DistanceLimit("Drawer travel", drawer.Plane("Front Plane"), cabinet.Plane("Front Plane"), 0, 0, 400);  mm, min, max
     Asm.AngleLimit("Lid stop", lid.Plane("Top Plane"), box.Plane("Top Plane"), 30, 0, 110);   deg, min, max
     Asm.Lock("Nut on bolt", nut, bolt);                                                       two components, as they are now
     Asm.DeleteMate("Pin lift");                                                               with its parameter link
   - Coincident and Distance are confirmed (PROBES P71). Concentric, Angle, Parallel and Lock are set through their typed mate
     data, which PROBES P78 confirmed: CreateMateData gives the typed data, its members take their values, and each mate made reads
     back as a mate with both ends (an angle mate's value reads in radians). Width, ProfileCenter, Symmetric,
     Tangent, Perpendicular, Concentric with lockRotation and the two limits are confirmed by PROBES P99 and test t37.
   - Which way a mate turns a part. Two datum planes or axes: flip false keeps them looking the same way, flip true opposite.
     Two faces of solids: Coincident with flip false leaves them flush (side by side, looking the same way), and a seat, one
     part face on face on the other, is flip: true; the call says so when both ends are faces. A gap between two faces that
     look at each other is Distance with opposed: true. Concentric with a face at either end keeps the part pointing the way
     it points now (a cylinder's axis direction is SOLIDWORKS' choice), so insert the part the right way up first; two datum
     axes are aligned as their parts define them.
   - Width and ProfileCenter leave a half turn open: Width let a jaw turn end for end in its slot, and ProfileCenter came back
     turned 180 deg on a later rebuild (a 20-part test assembly, 2026-12-15). Hold the direction with one more mate (two mid-planes
     Coincident, or a Parallel mate), or use plane mates instead.
   - A limit mate holds no freedom, yet SOLIDWORKS reads the component as fully placed. The mate's line, sw_inspect and
     Asm.Close say "moves within the limit mate ... (range ...)" when nothing else holds that motion.
   - Mate by intent, as a sketch is related by intent: "centred in the slot" is Width, not two distances kept equal; "sits
     centred on the boss" is ProfileCenter; "mirror images" is Symmetric; "must not spin" is lockRotation; "slides between stops"
     is a limit, which holds no freedom (the component still moves within the range) and prints its range.
   - Symmetric with two component planes is refused: SOLIDWORKS makes no symmetric mate from them (P99); give the faces.
   - DeleteMate refuses a mate whose value another equation uses ("gap" = "D1@Pin lift" - 1), naming that equation: a deleted
     mate's dimension left in an equation breaks the equation table (PROBES P8). Change or delete the equation first.
   - Each mate prints its kind, value, parameter, the two entities, and then where each floating component it touches stands:
       Mate 'Pin on plate centre X': coincident, Pin Right Plane to Base plate Right Plane. Pin is not fully placed yet: it still slides along Y and Z and turns about X.
       Mate 'Pin lift': distance 2 mm = lift, Pin Top Plane to Base plate Top Plane. Pin is fully placed.
     "Fully placed" is SOLIDWORKS' own reading (GetConstrainedStatus 3); what is still free is worked out from the mates' datums,
     one mate at a time, as a guide.
   - A mate that SOLIDWORKS reads in error, or that over-defines a component, is deleted again and the script stops, naming the
     mate it fights (the one that turned to a warning):
       mate 'Pin flush' over-defines Pin: it fights mate 'Pin lift' (SOLIDWORKS error 47 on 'Pin flush', warning 46 on 'Pin lift'),
       so it was deleted. Each freedom of a component is held by one mate ... Change 'Pin lift' (its value, or its parameter with
       Par.Set), or delete it first with Asm.DeleteMate("Pin lift") and add 'Pin flush' again.
     If SOLIDWORKS does not delete the mate, the message says it is still in the assembly and gives the Asm.DeleteMate call.
   - When SOLIDWORKS makes no mate at all, the message names the two entities and their kinds (a plane, a planar face, a
     cylindrical face, an axis, a point) and what that mate takes.

4. Close: the assembly check, like a sketch's Close.
     Asm.Close();
       Assembly asm.SLDASM: 2 components, 3 mates; every component is fully placed, no mate is in error.
   - Every component must be fully placed and no mate may be in error or over-define anything. Otherwise Close fails with each
     problem, as sw_check health gives it (both use AsmRead.Problems), joined by " | ":
       assembly asm.SLDASM is not finished (Asm.Close), 1 error: A1 component 'Pin': Pin has 2 mates (Pin on plate centre X, Pin on plate centre Z) and is not fully placed: it still slides
       along Y. Fix: add a Distance or Coincident from Pin's Top Plane (it faces Y) to a plane facing Y of a placed component or to
       the assembly's Top Plane, for example Asm.Distance("<purpose>", Asm.Comp("Pin").Plane("Top Plane"), Asm.Plane("Top
       Plane"), <mm>); or Asm.Close(allowFree: "reason") when it is meant to move.
     A component with no mates "moves freely"; one turning about an axis gets a Parallel or Coincident to stop it.
   - A component meant to move (a hinge leaf, a slider): Asm.Close(allowFree: "the lid swings on its hinge") records the reason
     in the assembly for each component that is not fully placed now; sw_check health then reports it as NOTE A1 with the reason.
     A Close that fails records nothing: the waivers it wrote are taken out again. A component inserted under a name that had a
     waiver (a component deleted since) starts with none.
   - The rules: A1 component not fully placed, A2 mate in error or component over defined, A3 component file missing (ERROR) or
     suppressed (NOTE), R28 mate to an entity that is not a datum or a named face (NOTE).

5. Bind a mate's value to a parameter. Make the parameter in the assembly first, then pass its name with the same value:
     Par.Set("lift", 2);
     Asm.Distance("Pin lift", pin.Plane("Top Plane"), plate.Plane("Top Plane"), 2, "lift");
   The value must already equal the parameter (as Par.Bind: nothing moves when the link is made). The link is the equation
   "D1@Pin lift" = "lift". From then on Par.Set("lift", 3) in a script, or sw_parameters {"action": "set", "name": "lift",
   "value": 3}, moves the pin at the next rebuild.

6. One equation file for the project (X5, M26). The values parts and assembly share live in one text file; the document that owns
   a value writes it, the others link to the file (sw_guide parameters, Par.Share and Par.Link).
     Asm.Shared(@"<project folder>\<project>.equations.txt", "lift");    the assembly writes its own lift into the file
     Asm.LinkAll(@"<project folder>\<project>.equations.txt");           links the assembly and every part the server made
   - Asm.Shared writes as Par.Share does: a new file, or one this server wrote before, never at the root of a drive or share.
   - LinkAll links each part through its component's document (no window opens, PROBES P75), rebuilds the documents it linked or
     read again, then the assembly; parts it left out are not rebuilt. A document with its own variable of a name the file has
     owns that value and is left as it is; so is one linked to another file.
       LinkAll ...\<project>.equations.txt: linked Base plate, Pin; not linked because they own values of the file (they share, the others link): the assembly (lift). ...
   - A part this server did not make is refused by name before anything is linked: Asm.LinkAll(path, "Bracket") leaves it out.
     A link goes into the part's document, which every instance of the file shares, so leaving out one instance leaves out the
     others of the same file too; the line says so for each.
   - The links are in the documents in memory. sw_session deliver saves the server's changed parts with the assembly. Call
     LinkAll last in a script: a later failure in the same script does not undo a link.

7. Read it back. sw_inspect on an assembly lists (AsmRead.Lines):
       Base plate: plate.SLDPRT, fixed, origin at (0, 0, 0) mm
       Pin: pin.SLDPRT, floating, fully placed, origin at (0, 3, 0) mm
       mate 'Pin lift': distance 3 mm = lift, Pin Top Plane to Base plate Top Plane, ok
       equation file ...\<project>.equations.txt: linked into Base plate, Pin; it holds lift = 3mm
   sw_check {"action": "health"} on the assembly gives the Close rules as ERROR and NOTE lines.
   What Asm keeps in the assembly: two kinds of custom property (File, Properties in SOLIDWORKS), saved with the assembly.
     swmcp_mate:<mate>                 one per mate made by Asm: its kind and the component and datum at each end. SOLIDWORKS'
                                       mate data does not name the datums, so the read-back (what is still free, the mate lines
                                       of sw_inspect) uses this record. Asm.DeleteMate removes it with the mate.
     swmcp_waiver:component:<name>     written by Asm.Close(allowFree): the reason the component may move and what was free
                                       then. sw_check health reports it as NOTE A1 instead of ERROR A1.
   Leave them as they are: a mate without its record is read from SOLIDWORKS' mate data only (its components, not its datums), and
   a component without its waiver is an ERROR A1 again.

8. Interference and clearance.
     sw_check {"action": "interference"}                    every pair of components that overlaps, with the volume
     sw_check {"action": "clearance", "min_mm": 0.3}        every pair closer than 0.3 mm
   Run them after Close: mates place parts, they do not stop one passing through another. sw_guide checks has the details.

9. Save and deliver. sw_session save on an assembly first saves every part it uses that this server made and that has unsaved
   changes (a link or a value changed through the assembly is otherwise in memory only), then the assembly; the reply names them.
   SOLIDWORKS refuses to save a part whose equations changed while an assembly that uses it is open (PROBES P93): those parts are
   saved with the assembly closed, and the assembly is opened again with its component names put back; a part still not saved is
   named and left open with its changes. A part the user made that has unsaved changes stops the save (save writes no user file
   without user_file_ok, given only when the user asked). sw_session save_as writes the assembly file only (copy true leaves the
   open document as it is); its parts keep their own files and are saved on their own. sw_session {"action": "deliver", "path": "{projects}<project>\\"} copies the assembly with the parts this server made into
   that project's folder inside the project folder by Pack and Go, saving the server's parts that changed first (the links LinkAll made), and
   opens the delivered copy read-only to check every component found its file. It refuses an assembly that uses a file the user
   made, naming it. Delivering again into the same folder needs overwrite true, and is refused for any file there that changed
   in the project folder since this server delivered it (the user edited it: deliver to a new folder). Files that appear in the folder
   beside the listed ones are reported, not claimed. A large assembly takes longer: pass timeout_s (default 240).

10. A worked example: a 60 x 40 x 6 plate with a 6.2 hole, and a 6 x 20 pin standing in the hole 2 mm above the plate's top plane.
    In the plate (a part script, then save_as plate.SLDPRT):
      Par.Set("plate_w", 60); Par.Set("plate_d", 40); Par.Set("plate_t", 6); Par.Set("hole_d", 6.2);
      SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
      SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
      s.Length(r.Bottom, "plate_w", 60).Bind("plate_w"); s.Length(r.Left, "plate_d", 40).Bind("plate_d");
      SkCircle h = s.Circle(0, 0, 6.2); s.Coincident(h.Center, s.Origin); s.Dia(h, "hole_d", 6.2).Bind("hole_d");
      s.Close();
      Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));
      Pick.Name(Pick.CylFaces("Plate", 1)[0], "Hole wall");
    In the pin (then save_as pin.SLDPRT):
      Par.Set("pin_d", 6); Par.Set("pin_h", 20);
      SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
      SkCircle c = s.Circle(0, 0, 6); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 6).Bind("pin_d");
      s.Close();
      Ft.Extrude("Pin", "Pin sketch", Ft.Blind("pin_h"));
      Pick.Name(Pick.CylFaces("Pin", 1)[0], "Pin side");
    In a new assembly saved as asm.SLDASM:
      AsmComp plate = Asm.Insert(@"<folder>\plate.SLDPRT", "Base plate");
      AsmComp pin = Asm.Insert(@"<folder>\pin.SLDPRT", "Pin", 0, 30, 0);
      Par.Set("lift", 2, note: "pin top plane above the plate's top plane");
      Asm.Concentric("Pin in hole", pin.Face("Pin side"), plate.Face("Hole wall"));
      Asm.Distance("Pin lift", pin.Plane("Top Plane"), plate.Plane("Top Plane"), 2, "lift");
      Asm.Parallel("Pin square", pin.Plane("Front Plane"), plate.Plane("Front Plane"));
      Asm.Close();
    The concentric holds the pin on the hole's axis, the distance holds its height, and the parallel stops it turning about that
    axis; without the parallel, Close says "it still turns about Y" and names the plane that would hold it. The confirmed form of
    the same placement is two coincident plane mates (Right/Right, Front/Front) and the distance (tests/t28_assembly.py).
