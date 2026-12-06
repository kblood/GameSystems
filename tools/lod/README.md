# tools/lod: generated LODs

A level of detail is the **same model with fewer triangles**: meshoptimizer's attribute-aware simplifier (normals and UVs weigh
in, under an error bound) applied to every primitive of the full model. Node hierarchy, node names, meshes, materials, UVs,
skins (JOINTS_0/WEIGHTS_0) and animations are kept, so game code that finds wheels, doors, lamps or bones by name works at every
level. Nothing is hand-modelled; there are no box or silhouette stand-ins. Far away, an octahedral impostor baked from the same
model takes over (`extensions/impostors`).

Ported from IWSDK `tools/assetctl` (`lod.mjs`, `optimize.mjs`): gltf-transform 4.4.1, meshoptimizer 0.25.0, sharp.

```
cd tools/lod && npm install
node lod.mjs --manifest vehicles --report tests/out/lod/vehicles.json   # every car LOD from its LOD0
node lod.mjs --in a.glb --out a_lod1.glb --profile car|person|prop --level 1 [--ratio 0.3] [--error 0.01]
npm test
```

Profiles live in `extensions/lod/simplify.js` (`LOD_PROFILES`), shared with the run-time `geometryLODs` (index-only levels of a
three.js geometry; the vertex buffers, skin weights and morph targets are shared, so a person's LODs cost only index memory).
Checks per output: structure preserved, bounds drift <= 3 %, each level smaller than the one before; exit code 2 on failure.

| Profile | Ratio per level | Error per level | Notes |
|---|---|---|---|
| car | 1, 0.30, 0.08 | 0, 0.8 %, 2.5 % | `Permissive` + `Prune`; glass, lamps, badges and plates keep 2x; textures 1024 / 512 px |
| person | 1, 0.42, 0.16 | 0, 0.8 %, 2.4 % | garment borders locked; skin weights kept |
| prop | 1, 0.5, 0.25 | 0, 1 %, 3 % | |
