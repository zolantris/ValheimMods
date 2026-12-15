# Plan: Add more water mesh shapes for use usability and make the interactive mesh placement / creation less clunky.

Let's add some preset simplified underwater cubes so it's much easier to hide water for players. 

Eg 
- Cube - (4x4x4) for underwater areas and are just box colliders. We can just generate these too unless asset bundle is cleaner.
- Plane - Horizontal (0x4x4) and vertical (4x4x0) (XYZ) That are near flat and can sit on any piece but barely expose anything. These would apply the underwater area AND the stencil buffer message part. Planes might need to use snappoints that can partially lift the plane a tad higher or lower for placement. Additionally they still need a collider otherwise Piece placement doesn't work well
- Mesh creation - still not working for hammer GUI. 
  - Instead of just the hammer placement and final accepting via pressing (E). When we start placing these temp CUBES let open a window that allows for deleting specific cubes or creating the convex hull mesh (for water displacement/zones).
  - Additional per cube controls especially for controller this might be nice
    - E / use will be retained
    - SHIFT + E allows for deletion of all cubes (eg crouch/sneak + USE action we should use builtin for this)
    - CTRL + E (aka SPRINT + USE)
