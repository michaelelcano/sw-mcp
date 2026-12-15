sw_guide vendor-parts: purchased parts by part number from the vendor library folder (Asm.InsertVendor, Vendor.Info), mated by shape when they carry no names (Cyl, FlatAt)

A purchased part (a screw, a bearing, a hinge, a motor) is not modelled: its maker publishes a CAD file, and the assembly uses
that file as it is. The user gets those files from the vendor, under the vendor's terms, and keeps them in one folder on this
host, the vendor library folder, each under its part number. This server reads and inserts them. It never downloads one, never
writes one, and never hands one on, and the assistant never fetches one from a vendor's site.

1. The vendor library folder. A host setting: vendor_root in sw-mcp.json beside sw-mcp.exe, or the environment variable
   SWMCP_VENDOR_ROOT (the variable wins); with neither, vendor-library in the work folder. sw_status shows it at the end of the
   host line:
       host <name>, projects <project folder>, work <work folder> (from ...), vendor parts <vendor folder>
   A file is found by its part number at the start of its name, in the folder itself (not below it), in this order:
       <PN>_<anything>.SLDPRT     the vendor's own naming: the part number, then a description
       <PN>.SLDPRT
       <PN><anything>.step, then .stp
   The shortest name wins when several match. The part number is the plain number as the vendor writes it.

2. A part number with no file. Nothing is inserted and the call says where it looked:
       Asm.InsertVendor: there is no file for part number '<PN>' in the vendor library folder <vendor folder> (looked for
       <PN>_*.SLDPRT, <PN>.SLDPRT, <PN>*.step and <PN>*.stp in the folder itself). This server downloads nothing, and the
       assistant does not fetch vendor files: ask the user to get the part's CAD file (SLDPRT, else STEP) from the vendor for that
       part number and put it in that folder; then call again
   So: stop and tell the user which part number is missing and which folder it goes in. The user gets the SOLIDWORKS part (a STEP
   file when there is none) from the vendor, under the vendor's terms, and saves it into the vendor folder under the name the
   vendor gives it; then run the call again. The assistant does not open the vendor's site, search it or download from it, even
   in a browser, and does not offer to.

3. Insert it. In a script on the assembly:
     AsmComp screw = Asm.InsertVendor("<PN>", "M3 screw", 0, 10, 0);
       Component 'M3 screw': <PN>_<description>.SLDPRT at (0, 10, 0) mm, floating: mate it until it is fully placed (Asm.Close checks).
       Vendor part 'M3 screw': <Vendor> <PN> (<Desc1>, <Desc2>); <vendor folder>\<PN>_<description>.SLDPRT (read and inserted; never saved, never delivered). Its faces carry no names: mate it with Asm.Comp("M3 screw").Cyl(dia) and .FlatAt(axis).
   - The arguments after the part number are Asm.Insert's: a purpose name for the instance, and where its origin goes (mm).
   - A STEP file is not inserted as it is. The call fails with the two steps that convert it once: sw_session open on the STEP
     file, then sw_session save_as to <work folder>\vendor\<same name>.SLDPRT (the work folder, never the vendor folder), close
     it, and call again. The converted part is found by its name from then on, and counts as vendor material by where it is.

4. What the file says about itself. A vendor file carries custom properties (File, Properties): PartNo, Vendor, Material, Desc1,
   Desc2 and "Product Detail Link". They are all that is read; no vendor and no part number is built into the library.
     VendorInfo v = Vendor.Info(Asm.Comp("M3 screw"));          or Vendor.Info("M3 screw"), or the full path of an open file
       Vendor part 'M3 screw': <Vendor> <PN> (<Desc1>, <Desc2>); volume 98.2 mm3, mass 0.786 g at 8000 kg/m3 (18-8 Stainless Steel); <link>.
     v.PartNo, v.Vendor, v.Material, v.Desc1, v.Desc2, v.Link, v.Volume (mm3), v.Density (kg/m3), v.MassG, v.IsVendor
   - The mass is the volume of the component's bodies times a density from the table by the Material text
     (FastTable.Density; stainless, steel, brass, aluminium, nylon and the print plastics). A vendor file's own SOLIDWORKS
     material is usually not set, so SOLIDWORKS' mass for it is wrong; use this one in a bill of materials. A material the table
     does not know prints "no density in the table for '<text>', so no mass".
   - sw_inspect on the assembly shows the same on the component's line:
       M3 screw: <PN>_<description>.SLDPRT, floating, fully placed, origin at (0, 5, 0) mm, vendor <Vendor> <PN> (<Desc1>, <Desc2>)
   - A file in the vendor folder whose properties name no vendor and part number is still treated as a vendor file; its line
     reads "vendor file (its properties name no vendor and part number)".

5. Mate a part that carries no names. A vendor or imported part has no named faces, and its planes are wherever its maker put
   them. Two calls on the component find a face by its shape, in the component's own coordinates:
     screw.Cyl(3)                 the cylindrical face of diameter 3 mm (within 0.05), the longest when several
     screw.FlatAt("-Z")           the flat face facing -Z; of several, the one at that end (the lowest one facing down)
     screw.FlatAt("-Z", "+")      the flat face facing -Z that is farthest along +Z: the underside of a head that is up
     plate.FlatAt("Y")            a flat face square to Y, facing either way, at the + end ("-": the other end)
   Then the ordinary mates take them:
     Asm.Concentric("Screw in hole", screw.Cyl(3), plate.Face("Mount hole.axis"));
     Asm.Coincident("Screw head on plate", screw.FlatAt("-Z", "+"), plate.FlatAt("+Y"), flip: true);
     Asm.Parallel("Screw square", screw.Plane("Front Plane"), plate.Plane("Front Plane"));
       Mate 'Screw in hole': concentric, M3 screw cylindrical face Cyl(3) (found by shape) to Plate face 'Mount hole.axis'. ... NOTE R28: M3 screw cylindrical face Cyl(3) (found by shape) was found by shape (a part with no named faces); the mate records how.
   - R28 asks for datums and named faces because a rebuild can remake any other face. A vendor part is never rebuilt and cannot
     be given names (its file is not ours to write), so a face found by shape is the way to mate it: a NOTE, not an error. The
     mate's record keeps how the face was found. sw_check health repeats it with the call that finds the face again:
       NOTE R28 mate 'Screw in hole': it takes M3 screw cylindrical face Cyl(3) (found by shape): a face of a part that carries no names (a vendor or imported part), found by its shape, which is the way to mate such a part (Y2). If that part's file is replaced, the same call finds the face again: Asm.Comp("M3 screw").Cyl(3).
   - A part of your own gets names instead (Pick.Name in the part, Ft.Hole names a hole's faces): use comp.Face(name) there.
   - When nothing matches, the refusal lists what the part has:
       M3 screw.Cyl(4): M3 screw has no cylindrical face of diameter 4 mm (within 0.05). Its cylindrical faces: dia 2.5 (9 long), dia 5.5 (3 long). A thread modelled as a helix leaves no cylinder at the nominal diameter: take the head or another plain diameter
       M3 screw.FlatAt("+X"): M3 screw has no flat face facing +X. Its flat faces: 1 facing +Z, 2 facing -Z (the component's own axes, not the assembly's)
     A screw with a modelled thread has no cylinder at its nominal diameter: centre it by its head.
   - A concentric mate with an end found by shape takes the alignment nearer to how the part sits now, so the part keeps
     pointing the way it points: put it roughly the right way round (the seat mate first does that), then the axis.
     flip: true asks for the other alignment.
   - A screw, a nut or a washer is round: after the seat and the axis it still turns about its own axis. Stop it with a parallel
     between one of its planes and a plane of the part it sits on, or accept it: Asm.Close(allowFree: "round, may turn").
   - The fastener wizard does all of this for a screw, its washers and its nut: plan.ScrewPn = "<PN>" before Fast.Place
     (sw_guide fasteners).

6. What is never done with a vendor file.
   - It is never written: nothing renames its faces, sets its material or saves it. A script that changes the part is refused as
     for any document this server did not make. Colour and material for a picture go on the component in the assembly.
   - It is never copied to anyone: sw_session deliver puts no vendor file in the project folder. It refuses an assembly that holds
     vendor parts, naming them, and its message says what it offers instead. Whoever opens an assembly gets a vendor part from
     the vendor, by its part number.
   - It is never committed to a repository or attached to a message. Its part number, vendor and description are enough to find
     it again, and sw_inspect lists them.
   - Nothing fetches a vendor file or anything else from a vendor's site: not the server, in any call, and not the assistant.
     Only the user supplies vendor files.
