# Water system (`extensions/water`)

A standalone water layer: water bodies with real depth, one wave model shared by physics and rendering, currents,
buoyancy and flooding for rigid bodies on the host physics contract, a character swim state machine with procedural swim
clips, and a three.js renderer with quality tiers. The core is engine-free and deterministic; it runs in Node.

## Files

| File | What |
|---|---|
| `core.js` | `createWaterWorld`: bodies, beds, waves, currents, queries, disturbances, capture / restore |
| `waves.js` | Gerstner wave set, wind-driven sea state, CPU evaluation and inversion, `WAVES_GLSL` |
| `bathymetry.js` | shapes (rect, ellipse, polygon), beds (flat, plane, bowl, grid, regions, custom), `bakeGrid`, `gridHeight` |
| `buoyancy.js` | `createBuoyancy` (many-point buoyancy and drag), `createFlooding`, `boxPoints`, `capsulePoints` |
| `swim.js` | `createSwimmer`: dry, wading, swimming, diving, drowning; breath; per-region soaking |
| `swim-clips.js` | `SWIM_CLIPS` (swim, tread, dive, climb, ladder) in the avatar clip format, `WATERLINE`, `CLIMB_PHASES`, `CLIMB_EDGE` |
| `three-surface.js` | the surface: one program, tiles with distance LODs, tier features as uniforms |
| `three-bed.js` | bed / shore material hook (wet-sand band, depth tint, caustics) and bed geometry |
| `three-effects.js` | pooled splash droplets, the underwater overlay |
| `three-layer.js` | `createWaterVisuals`: everything above in one object |
| `index.js` | exports, `capabilities`, the host extension |

## The world

```js
import { createWaterWorld } from 'extensions/water/index.js';
const water = createWaterWorld({
  seed: 1704, quality: 'high', emit,
  bodies: [
    { id: 'bay', kind: 'sea', style: 'harbour', level: -2,
      shape: { type: 'polygon', points: [[248, -150], [1100, -150], [1100, 516], [248, 516]] },
      bed: { type: 'plane', origin: [248, 0], height: -9, slope: [-0.02, 0] } },
    { id: 'canal', kind: 'river', style: 'canal', level: -2, priority: 1,
      shape: { type: 'rect', min: [153, 164], max: [248, 174] }, bed: { type: 'flat', depth: 3 },
      flow: { velocity: [0.35, 0], profile: 'channel' } },
    { id: 'pond', kind: 'lake', style: 'pond', level: 0.08,
      shape: { type: 'ellipse', center: [24, 168], radius: [11, 8] }, bed: { type: 'bowl', depth: 1.6 } },
  ],
  shelter: [{ shape: { type: 'rect', min: [248, -150], max: [330, 248] }, factor: 0.3, feather: 40, murk: 0.5 }],
  obstacles: [{ type: 'segment', a: [248, -150], b: [248, 160] },        // a quay face
    { type: 'circle', center: [300, 40], radius: 1.2 }],                  // a pillar
});
water.bindWeather(weatherSystem);   // or setWind(vx, vz) / setRain(0..1)
// every fixed step: water.step(1 / 120)
```

Body fields: `id`, `kind` (`sea`, `river`, `lake`, `pool`), `style` (free label for looks: `harbour`, `canal`, `pond`,
`swamp`, …), `level` (still surface, world y), `shape`, `bed`, `density` (default 1025 for sea, else 1000), `exposure`
(0..1, how much of the open-sea wave height reaches it; default 1 for sea, 0.1 for others, 0.01 for pools), `shoreDepth`
and `shoreFloor` (waves fade to `shoreFloor` over the last `shoreDepth` metres of depth), `flow` (`velocity` [vx, vz] and
`profile` `uniform` or `channel`, or a custom `field(x, z, out)`), `priority` (overlaps: highest wins).

Shelter zones are world-level and multiply the exposure with a feathered edge, so a harbour that is part of the sea body
calms smoothly towards its quays and a canal opening off it matches at the mouth (connected water should be one body or
share a level and exposure 1, with shelter zones doing the calming; a step in exposure between two touching bodies is a
visible step in the surface). A zone's optional `murk` (0..1) is turbidity the renderer adds inside it
(`world.murk(x, z)`): a harbour basin reads greener and cloudier than the sea outside.

Obstacles are walls, moles and pillars standing in the water, given as `segment` (`a`, `b`), `rect` (`min`, `max`:
its four sides) or `circle` (`center`, `radius`). `world.edges` lists them as `[ax, az, bx, bz, radius]`; the surface
draws a foam lip along the ones nearest the camera. They do not change the waves or the queries.

## Queries (the interface boats and physics use)

All take an optional time `t` (default: the world clock) and are pure functions of the world state and `t`.

```
water.sampleSurface(xz: Float32Array, t, out: Float32Array) -> wet count   // batched: [height, nx, ny, nz] per (x, z)
water.getSurfaceHeight(x, z, t?)  -> world y (NaN where there is no water)
water.getSurfaceNormal(x, z, t?, out?) -> [x, y, z]
water.getDepth(x, z)              -> still-water depth to the bed (0 outside water)
water.getBedHeight(x, z)          -> bed world y (NaN outside water)
water.getFlow(x, z, out?)         -> [vx, vz] m/s
water.bodyAt(x, z)                -> { id, kind, style, density, level, exposure } | null
water.isUnderwater([x, y, z], t?) -> boolean (below the moving surface, above the bed)
water.immersion([x, y, z], t?)    -> metres below the moving surface (negative above; NaN outside water)
water.disturb({ x, z, radius, strength, velocity, kind: 'ring' | 'wake' | 'splash' }) -> id | null
water.buoyancy.applyPoints(handle, points, { volumePerPoint, linearDrag, quadraticDrag, angularDrag, dt, mass, id })
water.setQuality(tier)            // render budgets only: the surface is the same on every tier
water.capture() / water.restore(state)
```

**Same function as the renderer.** The surface is a sum of 12 Gerstner waves with fixed, seeded directions, wavelengths
(6–120 m) and phase offsets. Wind only eases the amplitudes (time constant `responseS`, default 25 s), so phases never
jump. A rest point `p0` with modulation `m` (exposure × shelter × shoreline) is displaced to
`p0 + m Σ s_i d_i cos θ_i` horizontally and `level + m Σ a_i sin θ_i` vertically, with `θ_i = k_i d_i·p0 − phase_i(t)`.
The phases are reduced modulo 2π in double precision on the CPU and handed to the shader as uniforms, so the GPU never
sees a large time. The vertex shader runs the same sum (`WAVES_GLSL`) with each vertex's modulation computed on the CPU
by the same function. A query at world (x, z) inverts the horizontal displacement with three Newton steps (error below
1e-6 m in the tests). The drawn surface equals the query at every vertex and is the linear interpolation between them.

**Far water is filtered, the physics is not.** A wave the mesh or the pixels cannot carry aliases into moiré, so the
surface shader weights each wave (`waveWeight` in `waves.js`, the same edges in `waterDisplaceFiltered`): the
displacement fades a wave once the vertex spacing passes 0.3 of its wavelength (gone at 0.5), and the normal also fades
it once the pixel footprint along the wave passes 0.18 of it (gone at 0.42). The spacing is the most a tile at that
distance can have (tiles take their LOD from their nearest point), so neighbouring tiles filter alike. On low, mid and
high every weight near the camera is exactly 1, so there the drawing is the query; minimal's 2 m mesh draws the
shortest (6 m) wave at about 0.8. The fragment shader fades its detail waves, rain ripples, foam lace and sun glitter by
the screen-space footprint (`dFdx`/`dFdy` of the world position) the same way.

**Tiers.** Every tier uses all 12 waves; tiers change mesh spacing (0.8 m on high to 2 m on minimal near the camera), detail
normals, foam, rain ripples, refraction, caustics and particle budgets (`WATER_BUDGETS`). A boat floats the same on every
tier; the `setQuality(tier)` the boats lane asked for exists and changes render detail only.

**Determinism.** `step(dt)` slices long steps into ≤ 1 s pieces; the amplitude easing is exponential, so 120 steps of
1/120 s and one step of 1 s agree to rounding. No `Math.random`, `performance.now` or `Date.now` in the core; seeded
streams come from `rng.js`.

**Cost.** About 5 µs per sampled point in Node (inversion, height and normal). A 16-point car at 120 Hz is about 10 ms
of CPU per second. Callers should only sample bodies near water (`bodyAt`, or a bounding check against the level).

## Buoyancy and flooding

`water.attachPhysics(adapter)` (the host extension does this when its context has `physics`) returns the helper also at
`water.buoyancy`. Call `applyPoints` before every fixed step; the adapter's `applyForce` lasts one step.

- Each point is a small cube of `volumePerPoint` (or `volumes[i]`) that is partly under the moving surface:
  `f = clamp((immersion + side/2) / side, 0, 1)`.
- Buoyancy `ρ g V f` (ρ from the body, salt or fresh), plus a quarter of it along the surface slope.
- Drag relative to the current: `−ρ V f (linearDrag + quadraticDrag |u|) u`.
- Angular drag from the submerged volume and the point spread.
- One total force and one torque go to the adapter (`applyForce` + `applyTorque`; `applyImpulse` × dt as a fallback).
- With `id`, the helper emits `water:enter` / `water:exit` and leaves a splash disturbance on entry.

`createFlooding({ id, airVolume, solidVolume, fillS, drainS, leak, emit })` models air that water replaces through inlets:
`step(dt, { inlet, intake })` with how deep the deepest inlet and the engine intake are under. `volume` is the buoyant
volume now. Events: `water:flooding`, `water:intake` (the engine-stall and water-damage hook), `water:flooded`,
`water:drained`. A 1.4 t car with 0.35 m³ of solid volume and 3.4 m³ of cabin air floats for 15–40 s and then sinks.

## Characters

`createSwimmer({ id, height, emit, world })` takes the feet position, the surface and bed heights there and the input
each fixed step, and returns the controller outputs.

- `mode` is one of `dry`, `wading`, `swimming`, `diving` or `drowning`.
- `speedScale` applies while wading. `maxSpeed` applies while swimming or diving.
- `targetFeetY` is the float height. `verticalIntent` is −1..1 while diving.
- `animation` is one of `none`, `wade`, `swim`, `tread` or `dive`.
- It also returns `breath`, `headDepth`, `drownDamage` (1 per drowning tick) and `soaked` (feet, legs, torso, arms and head, each 0..1).

Its events are:
- `water:enter` and `water:exit`;
- `swim:start` and `swim:stop`;
- `swim:dive` and `swim:surface`;
- `swim:breath-low`, `swim:drowning` and `swim:recovered`;
- `water:soaked`, the wet-clothing hook, sent whenever a region changes by 0.1.

`SWIM_CLIPS` are procedural fallbacks in the avatar clip format (`{ name, loop, duration, timing, sample, contacts }`,
canonical Pose). `swim` is a prone front crawl with body roll and a six-beat kick. `tread` is upright, sculling with an
egg-beater kick, shoulders clear. `dive` is an underwater pull and glide with a dolphin kick. `ladder` climbs a ladder
hand over hand (left hand with right knee). `climb` is a one-shot that hauls out over an edge on the fixed timeline
`CLIMB_PHASES` (`reach` 0.25 s, `press` 0.45 s, `knee` 0.25 s, `stand` 0.3 s): the hands go up onto the edge while
the body stays in the water, the body presses up past them until the shoulders are about 0.6 m over the edge, a knee
comes up onto it, and the body stands. The arms reach the hands to the edge with a two-bone solve on the rig
(`ctx.rig`), at the place `CLIMB_EDGE` gives: `reach` 1.5 m over the feet through the reach, `press` 0.85 m when the
press ends, `top` (the feet just over it) when the knee ends, and `forward` 0.45 m in front of the body's axis. Move the
body on the same timeline between those heights, steadily within each phase, and forward during `stand`, and the hands
stay on the edge. A swimmer leaves a wake: a light ring of froth every arm stroke (`strokeS`, 0.31 s; strength 0.4, 0.55 sprinting). Place the character origin so
the waterline sits `WATERLINE[clip] × hipHeight` above it. Authored or anim-graph clips can replace them by name.

## Rendering (`createWaterVisuals`)

```js
const visuals = createWaterVisuals({ THREE, scene, camera, renderer, world: water, looks });
await visuals.prewarm();                       // loading: every water program compiled (A7g)
visuals.beds.apply(sandMaterial, { level: -2 }); // shore / bed materials (MeshStandardMaterial)
visuals.beds.apply(pondBed, { level: 0.05, wetBand: 0.06, swell: pond.exposure, bank: '#718658' }); // no sea swell; lawn above the water
const geo = visuals.bedGeometry({ body: 'bay', min: [248, -344], max: [344, -150], step: 4 });
// per frame, after water.step:
visuals.setLighting({ sunDirection, sunColor, sky, horizon, sunStrength });
visuals.keepCameraClear(camera, 0.3, diving ? -1 : 0); // after the camera rig: never straddle the surface
visuals.update(dt);
visuals.applyFog(scene.fog);                   // after the game's own fog: under water it becomes the water's fog
```

The surface:
- **Geometry.** Tiles of 96 m per body, skipping tiles that are dry inside the shape. Each tile has three LODs (spacing
  ×1, ×2.5 and ×8), built lazily within a 2.5 ms per-frame budget, with 1 m skirts that hide LOD cracks. That is one
  draw call per visible tile.
- **Program.** One `ShaderMaterial` program for every style; styles only change uniforms (`WATER_LOOK`: sea, harbour,
  canal, river, lake, pond, pool, swamp).
- **Colour.** Depth colour runs from the shallow colour to the deep one. Light is absorbed per channel along the view
  ray to the bed. Reflection is Fresnel (Schlick) against an analytic sky, with a sun highlight. Without refraction
  (minimal, low) blending can only scale the frame behind by one number, so the bed passes at the weakest channel and
  the rest of its tint comes from the style's `bed` colour: pass the bed you draw through `looks` (`{ pool: { bed } }`)
  and the low tiers keep the refracting tiers' colour.
- **Foam.** Per style: `shoreFoam` (swash on a sloping shore) and `edgeFoam` (the lip at obstacle edges) in
  `WATER_LOOK`, so a pool, pond or fen has none and a canal a little. Whitecaps follow the local wave energy (the
  modulation), so a sheltered harbour has fewer than the sea beside it. Up to 12 obstacle edges nearest the camera
  (within 160 m) are uniforms each frame; a lip is at least a few pixels wide, so a far pillar keeps its ring. A
  solid line of foam runs in the last 0.2 m against each face, so a wall seen up close has a white join.
- **Murk.** A per-vertex attribute from `world.murk` pulls the scattered colour towards a silt colour and shortens the
  visibility through the column.
- **Tiers.** Detail normals: 0 on minimal, 3 on high. Shoreline swash foam, crest foam in a fresh wind, foam lips and
  foam rings around objects are on from low. Rain ripples are on from mid (fine rings close up, larger and sparser
  rings at mid distance), and rain greys the reflection; the rings also lighten towards a pale grey between the sky and
  the foam, so they show on water whose reflection is weak (a dark pond) or whose body is bright (a pool). Refraction (a framebuffer copy by the first tile drawn
  in a frame) is on mid and high. Caustics on the bed are high only.
- **No recompiles.** Every tier feature is a uniform, so changing tier or weather never compiles a program.
- **Beds.** `beds.apply` adds a wet band above the waterline that moves with the swash, a tint under water, and
  caustics on high. With `bank` set, the bed turns to that colour at the waterline, per pixel, so the edge of a lawn
  round a pond follows the bed's contour rather than the mesh's triangles. The bank runs a hand's depth under the water
  (drowned grass), so the margin reads as wet grass, not as a band of bare bed round the water. `caustics` (0..1) is the bed's share
  of the tier's caustics (little sunlight pattern reaches a murky pond's bed) and `tintDepth` the depth at which it
  has taken the water's tint in full (3 m; less for murky water). `beds.setRainWetness(w)` (0..1) darkens every bank
  above the water by up to a third, as the weather's wet-surface hook darkens a lawn: pass the game's own lawn wetness
  (the weather's `uWxWet × uWxMode.x`), so a bank never stays dry in the rain beside a darkened lawn.
- **Depth colour.** Shallow turns to deep over several metres of clear sea, faster in murky water (the rate scales with
  the look's `clarity` and `murk`), so a 1.6 m pond is darker in the middle than at its edge. The `pond` look is
  olive and clear only at the very edge and dark green beyond it; a light or clear pond reads as a sunken lawn.
- **Sheen.** A look's `sheen` (0 by default) mirrors more sky than water's F0 gives, more towards grazing:
  `F += sheen × (1 − F) × (1 − cos θ)²`. The `pond` (0.75) and `swamp` (0.25) looks have it, so from a park
  camera the far rim of a pond takes the sky, while the near side and the middle show its olive body. A sheen that does
  not fall off this steeply turns the whole pond into a pale slab. A small,
  murky body mirrors no banks or trees here, so from above it would otherwise read as a dark hole in the lawn. Open
  water keeps plain Fresnel. The `swamp` look is brown-green and opaque within a hand's depth.

The effects:
- **Splashes.** Pooled instanced droplets with ballistic motion on the GPU, spawned from `splash` and strong `wake`
  disturbances. The budget is 0 on minimal and low (they show the rings only), 128 on mid and 256 on high.
- **Underwater.** A full-screen tint and vignette while the camera is under the surface (a raw shader, so the program
  prewarm compiles serves every light, shadow and tone-mapping state), and a fog-coloured backdrop drawn first so no
  ray that misses every mesh shows the sky colour (encoded for the target it draws into, like three's fog, so it
  matches fully fogged geometry with no band at the horizon). The surface seen from below
  shows Snell's window; outside it the surface mirrors the water (total internal reflection) in the fog's colour, so
  the underside meets the fogged far water without a seam. `applyFog` swaps in the water's fog. `water:camera { underwater, depth, body }` is the
  muffled-audio hook.
- **Waterline.** `keepCameraClear(camera, band = 0.3, prefer = 0)` keeps the camera out of the band around the moving
  surface. A camera a few centimetres from the surface has it cut by the near plane, so half the view is sky and half
  underwater fog with a seam between. Inside the band the camera goes to the side `prefer` names (-1 under, for a
  diver; +1 over, for a swimmer at the surface), or with 0 keeps to the side it came from until the rig takes it past
  the band. Only y moves, and the rig's own position is remembered, so a rig that skips frames never inherits the
  offset.

## Host extension and capabilities

`waterExtension({ bodies, shelter, weather, world, visuals })` creates (or adopts) the world, follows the host tier, binds
the weather and the host physics adapter. `capabilities` (`sampleSurface`, `buoyancyPoints`, `flooding`, `currents`,
`swimming`, `tierIndependentSurface`, `disturbances`) is what a game asserts at load.

## Tests

`webxr-demo/tests/water-core.test.js` and `water-adapters.test.js` cover:
- inversion accuracy;
- determinism across step sizes and tiers;
- how the sea state builds;
- the bed types and the physics heightfield triangle match;
- batched sampling;
- shelter, murk and obstacle edges;
- disturbances and capture / restore;
- buoyancy equilibrium;
- flooding events;
- the swimmer modes and events;
- swim clip validity and loops;
- the host extension;
- surface tiles and modulation;
- LODs and tier changes without new materials;
- splashes, the underwater camera event and fog;
- the bed hook.
