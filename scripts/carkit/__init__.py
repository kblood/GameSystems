"""carkit: one library for authoring vehicles (OpenCity docs/VEHICLE_SYSTEM_DIRECTION_2026-12.md §10).

Modules
  base      shared Blender helpers from A8 (materials, objects, cutters, flanges, revolve, studio + render)
  bspline   cubic B-spline evaluation and NURBS curve I/O for design files
  design    key lines (KL_*) and graphics (GS_/GF_/GR_/GT_/GW_*) read from a design .blend
  surface   one analytic surface family (body + greenhouse) with exact normals, cut by iso-contour fields
  car       the sedan cut recipe: panels with real gaps and flanges, glass, lamps, grille, trim, parts
  closures  hinge pivots for doors, bonnet, boot lid and fuel flap (v2 node contract, Open_* actions)
  interior  cabin, engine bay and boot tub seen through an open closure
  wheels    tyre, rim, disc and caliper kit (from a8/wip)
  look      fixed camera views, clay and zebra materials

A vehicle lives in vehicles/<id>/: design.blend (the source a person edits) and seed.py (the agent-written seed that
--reseed turns into design.blend). scripts/carkit_build.py runs the pipeline.
"""
