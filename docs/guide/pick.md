sw_guide pick: find faces, edges and vertices from geometry, name them, and pick again after a change

Pick finds everything from geometry by normals, positions, and which feature made a face. It never uses selection indices, so a
script reads the same after the model changes. Positions are in model mm, and a point counts as on a face, edge or vertex within
0.001 mm. Pick searches only the visible solid bodies, so it leaves out hidden bodies (a reference body, R25).

1. Faces.
   Pick.Face(nx, ny, nz) returns the one planar face whose outward normal points in that direction, and it fails and lists the
   matching faces when there is not exactly one. Pick.Face(-1, 0, 0) is the outer face of the bracket's upright.
   Pick.Faces(nx, ny, nz, count = -1) returns every planar face facing that direction with the farthest along the normal first, so
   Pick.Faces(0, 1, 0)[0] is the highest face that looks up.
   Pick.FaceAt(x, y, z) returns the face through a model point. A point on an edge touches two faces and fails, so take a point
   well inside the face. Pick.FaceAt(30, 4, 0) is the top of the bracket's base leg (y = thick 4), and Pick.FaceAt(60, 2, 0) is
   its end face.
   Pick.FacesOf(feature, count) and Pick.CylFaces(feature, count) return the faces, or the cylindrical faces, that a feature made
   (passed as its name or the IFeature). Pick.AllFaces() returns every face.

2. Edges and vertices.
   Pick.EdgesBetween(a, b, count) returns the edges two faces share. The usual way to name an edge is by the two faces it joins.
     Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1)       the inside corner of the bracket
   Pick.Edges(face, count) returns every edge of a face, and Pick.OuterEdges(face, count) returns its outer boundary without the
   edges of holes.
   Pick.Rim(cylinder, face, count) returns the circular edge where a hole or boss meets a face.
   Pick.EdgesOf(feature, parallelTo = null, count) returns the edges of a feature's faces, and setting parallelTo to "X", "-Y",
   "Z" or a vector keeps the straight edges along that direction.
   Pick.EdgeAt(x, y, z) returns the edge through a model point (a straight edge's midpoint works), and Pick.Vertex(x, y, z)
   returns the vertex at that point.
   A point that misses fails with the nearest entity and its distance ("no face passes through (x, y, z); the nearest is <d> mm
   away: the planar face ..."), and a reminder that a later feature may have taken the material at that point away (section 5).
   Pick.EdgesBetween with a count fails differently when what it found are pieces of one straight line or one circle: a later
   cut, slot or hole split the edge. Pass the count it found to take every piece (a fillet or chamfer wants them all), or take one
   piece with Pick.EdgeAt.

3. count. Each list call takes a count, and a different number fails and lists up to 12 found items in the format Pick.Describe prints:
     planar face, normal model +Y, through (x, y, z), area <a> mm2 (Bracket)
     cylindrical face {dia}4.5, axis +Y through (x, y, z), area <a> mm2 (Hole)
     line edge (x, y, z) to (x, y, z), length 50 mm;  circle edge {dia}6.2, centre (x, y, z), axis -Y;  vertex (x, y, z)
   Give the count whenever the number is known, so the script stops at the pick when the model is not what it expects instead of
   filleting the wrong edges. A single-entity call (Face, FaceAt, EdgeAt, Vertex) always expects exactly one.
   Pick.Describe(anything) prints the same line so you can check a pick before using it.

4. Where picks go.
   - Features: Ft.Fillet(name, Pick.EdgesBetween(...), r); Ft.Chamfer(name, Pick.OuterEdges(face, 4), d); Ft.Shell(name,
     Pick.Face(0, 1, 0), t); Ft.EdgeFlange(name, Pick.EdgeAt(x, y, z), h); Ft.UpToFace(face); Ft.UpToVertex(Pick.Vertex(x, y, z));
     Ft.MidPlane(name, faceA, faceB). Calls that take edges accept either a list or a single entity.
   - Sketches: Sk.Begin(face, "name") starts a sketch on a planar face, and s.Ref(edge, vertex, face or plane) references an
     entity in a relation or dimension:
       h.Dist(c.Center, h.Ref(endEdge), "hole_inset_x", 10).Bind("hole_inset");
       u.Concentric(s1, u.Ref(floor1));          floor1 = Pick.Rim(bore, floorFace, 1)[0]
     s.Convert(edges or a face) copies model edges into the sketch and ties them to the originals, so they follow the model.
   - A face sketch may be located only from model edges of early, stable features, and never from fillet or chamfer edges or
     pattern instances (sw_guide modeling-rules, step 10).

5. Picks go stale. Edges go stale after a rebuild, so pick them again. Pick right before the call that uses the result, and pick
   again after any feature that may have changed it. The T1 build reads its top face again after its cuts (top = TopFace();), with
   a helper in sw_exec's members argument that keeps the point in one place:
     static IFace2 TopFace() { return Pick.FaceAt(-15, 8.08, -15); }
   A face that a later feature removed is gone, and although a sketch on it still rebuilds, its reference face reads null (P33).
   A pick by a point finds what is at that point in the model as it is now. If a later cut or hole took the material at the
   point away, the pick fails (2026-12-12). Pick such an entity before that feature and name it (section 6), or pick it by what it
   is: Pick.Face(nx, ny, nz), Pick.FacesOf(feature), Pick.EdgesBetween(faceA, faceB).

6. Naming an entity. Pick.Name(entity, "name") names a face, edge or vertex with IPartDoc.SetEntityName and fails when SOLIDWORKS
   does not take the name (it may be in use). Pick.Named("name") finds the entity again with GetEntityByName. It tries faces, then
   edges, then vertices, and it fails when nothing has that name. The name is kept through later features and rebuilds; a feature
   that removes the entity entirely takes the name with it.

7. Own bodies only. Pick reads the active part's visible solid bodies. It never picks a body hidden as a reference (R25), and a
   kept rough sketch is not model geometry (sw_guide adopt). When the part has several bodies, Pick searches them all, so give a
   point or a count that only the intended body matches. Bodies.All() lists the visible solid bodies. Bodies.Only(why) returns the
   single visible solid body, and when there is not exactly one, it fails and names what it found.
