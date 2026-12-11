# Character realism tiers (character-cc)

Skin, hair, eyes, lashes and garment fabric of the CharacterCreator character (GameSystems `extensions/character-cc`) at
four cost tiers picked by **one setting**, plus a distance LOD. Own code (MIT). The textures are CC0. The audit that led
to it, with before/after screenshots and numbers, is in [CHARACTER_REALISM_AUDIT.md](CHARACTER_REALISM_AUDIT.md).

```js
import { ccCharacters } from './vendor/extensions/character-cc/index.js';
const provider = ccCharacters({ assetsURL, quality: 'MEDIUM' });              // every character
ccCharacters({ assetsURL, quality: { tier: 'LOW', player: { tier: 'HIGH' } } }); // crowds LOW, the player HIGH
// per frame (or when the distance changes; only a band change touches the meshes):
character.setViewDistance(camera.position.distanceTo(character.root.getWorldPosition(v)));
```

`'low'` / `'high'` (lower case) are the old presets and behave as before. OpenCity's `QUALITY_NAMES` are the same four
upper-case names, so a game passes its quality tier straight through.

## What each tier does

| | HIGH | MEDIUM | LOW | MINIMAL |
|---|---|---|---|---|
| Meant for | close-ups, VR, the player | third person default | crowds | weakest GPUs |
| Skin maps (AO x cavity, thinness, blood flow, oil) | yes | yes | yes | no |
| Wrap SSS per channel (red widest) | yes, red on the smooth normal | yes | yes | no |
| Back-light transmission (ears, nostrils, fingers) | yes | yes | no | no |
| Detail normal (pores + micro relief), fades 0.6-3 m | yes | yes | no | no |
| Freckles / age spots / mottling (seeded) | yes | yes | blood flow only | no |
| Oily T-zone roughness, F0 0.028 | yes | yes | yes | no |
| Dual-lobe specular + peach-fuzz rim | yes | no | no | no |
| Albedo soft knee (very light tints stay in skin range) | yes | yes | yes | no |
| Hair: Kajiya-Kay on crown-derived strand directions | 2 shifted lobes | 2 lobes | 1 lobe | no |
| Hair: alpha-to-coverage, mip alpha boost, root-tip tone | yes | yes | yes | A2C only |
| Hair collision (CharacterCreator) | yes | no | no | no |
| Eyes: lid occlusion, darker pinker sclera; thinner lower lashes; matte brows | yes | yes | yes | no |
| Fabric: weave normal + thread shading + dye heather | yes | yes | no | no |
| Fabric: fibre sheen + wrap diffuse | yes | yes | yes | no |
| Casts / receives shadows | yes / yes | yes / yes | no / yes | no / no |
| Face detail (lashes, cornea, teeth, tongue) hidden beyond | 12 m | 8 m | 5 m | 3 m |
| Stops casting shadows beyond | 35 m | 18 m | (never casts) | (never casts) |

Every material kind has **one shader program per tier** (`customProgramCacheKey`), whatever the character: skin tone,
freckles, redness, age and oil are uniforms. A game that builds one character per tier at load compiles nothing in play.
Within a tier the expensive terms (detail normal, weave) fade out with view distance inside the shader. No program switches.

## Cost per tier

Measured in the look-dev lab (`webxr-demo/character-lookdev.html`) on the RTX 3080 Ti at 1280x800, pixel ratio 1, MSAA
(antialias on), headless Chrome through `gpu-run`. GPU ms is the median `EXT_disjoint_timer_query_webgl2` time of one frame over 90 frames. Numbers are in the
audit doc's before/after table: [CHARACTER_REALISM_AUDIT.md](CHARACTER_REALISM_AUDIT.md#numbers).

Fixed costs, whatever the number of characters:

| Resource | Size | Notes |
|---|---|---|
| `data/skin_maps.png` | 1024² RGBA8, 5.6 MB on the GPU with mips | one texture for every character (glTF UVs) |
| skin detail | 256² RGBA8, 0.35 MB | made at load (`makeSkinDetailData`) |
| fabric weaves | 5 x 64² RGBA8, 0.1 MB | made at load (`weaveHeight`) |
| programs | +1 skin, +1 hair, +1 eye, +1 lash, +1 fabric per tier in use | |

There is no per-character texture memory: materials are cloned per character, textures are shared and ref-counted.

## Files

| File | What |
|---|---|
| `extensions/character-cc/realism.js` | the three.js upgrades: `realismSkin`, `realismHair`, `realismEye`, `realismLashes`, `realismFabric`, `upgradeRealism`, `loadSkinMaps`, `skinVariation`, `setSkinVariation`, `hairCrown` |
| `extensions/character-cc/realism-data.js` | tiers (`TIER_FEATURES`), parameters (`REALISM_PARAMS`), fabrics (`FABRICS`, `GARMENT_FABRIC`), texture generators. No three.js |
| `extensions/character-cc/data/skin_maps.png` | baked skin maps, CC0 |
| `extensions/character-cc/data/realism.json` | engine-neutral copy of tiers, parameters, fabrics and texture layouts (generated) |
| `extensions/character-cc/tools/bake_skin_maps.mjs` + `bake_skin_ao.py` | the skin map bake (node + Blender Cycles) |
| `extensions/character-cc/tools/export_engine_maps.mjs` | writes `data/realism.json` and the PNGs in `export/characters/realism/` |
| `export/characters/realism/` | CC0 PNGs for other engines with `licences.json` |
| `webxr-demo/character-lookdev.html`, `scripts/character-lookdev-shots.mjs` | the look-dev lab and its screenshot/measure script |
| `webxr-demo/tests/character-realism.test.js` | tier mapping, determinism, patch anchors against three r170, export formats |

## Rebuilding the data

```bash
# skin maps (Blender 5.x, GPU through the OpenCity lock; ~2 min on a 3080 Ti):
node <OpenCity worktree>/scripts/gpu-run.mjs --local --lane=<lane> -- node extensions/character-cc/tools/bake_skin_maps.mjs \
  --glb webxr-demo/public/avatar-assets/base_body.glb --out extensions/character-cc/data/skin_maps.png --preview <png>
# realism.json + engine PNGs (node only, seconds):
node extensions/character-cc/tools/export_engine_maps.mjs
```

`bake_skin_maps.mjs --skip-blender 1 --work <dir>` re-packs the masks over an earlier bake's `ao.f32`/`thin.f32`. The
masks (`SKIN_MASKS`: blood flow and oil as ellipsoids around measured hm08 landmarks, lips from `face.js`) are data at the
top of the script.

## Texture layouts

All data textures are linear (no sRGB).

**`skin_maps.png`** (1024², body TEXCOORD_0, glTF image convention: the first row is v = 0, so it is used as-is with a
glTF-imported body in any engine):

| Channel | Content |
|---|---|
| R | ambient occlusion x cavity (1 = open). Also bound as the glTF occlusion map |
| G | thinness (1 = thin: ears, nostrils, fingers, eyelids): transmission and SSS strength |
| B | blood-flow mask (cheeks, nose, ears, lips, knuckles, knees, elbows): redness |
| A | oil mask (T-zone, nose, chin, lips, inner eye corners): lower roughness |

**Skin detail** (256², tiles `detailRepeat` = 46 times over the body UVs): runtime RG = normal slope, B = mottling
(0.5 neutral), A = speckles, each with its own level so a density threshold picks how many show.
`export/characters/realism/skin_detail_normal.png` is the same normal as a unit tangent-space normal map (OpenGL / Y+),
`skin_detail_masks.png` R mottling, G speckles, `skin_detail_hdrp.png` the HDRP detail-map packing.

**Fabric weaves** (64², tile `FABRICS.*.repeat` times over the garment UVs): `fabric_<weave>_normal.png` unit normal
(OpenGL / Y+) with height in A, for twill, plain, knit, fleece and leather.

## Parameters

`REALISM_PARAMS` in `realism-data.js` (mirrored in `data/realism.json`). Values are linear.

| Group | Parameter | Value | Meaning |
|---|---|---|---|
| skin | roughness / roughnessOily | 0.52 / 0.30 | GGX roughness (perceptual) outside / inside the oil mask |
| skin | specularF0 | 0.028 | skin's reflectance at normal incidence (IOR ~1.4) |
| skin | wrap | [0.42, 0.16, 0.08] | wrap-diffuse width per RGB channel: red light bleeds furthest past the terminator |
| skin | scatter | [0.95, 0.32, 0.16] | colour of the scattered light at the terminator |
| skin | albedoMaxLuminance | 0.42 | soft knee: no skin albedo above this linear luminance |
| skin | detailRepeat / detailStrength | 46 / 0.42 | detail normal tiling and normal scale |
| skin | detailFadeNear / Far | 0.6 / 3.0 m | detail normal fades out between these view distances |
| skin | aoDirect / aoSpecular | 0.4 / 0.5 | how much of the baked AO darkens direct diffuse / specular |
| skin | dualLobe {near, far, mix} | 0.8, 1.6, 0.35 | HIGH: second GGX lobe at roughness x far, mixed in by `mix` |
| skin | fuzz | 0.35 | HIGH: peach-fuzz rim strength |
| hair | primary {strength, exponent, shift} | 0.05, 160, +0.08 | Kajiya-Kay white lobe, shifted towards the tip (~ Marschner R: Fresnel 0.046, 5 degree width) |
| hair | secondary | 0.2, 36, -0.12 | coloured lobe shifted towards the root (MEDIUM/HIGH) |
| hair | strandContrast / jitterShift | 1.0 / 0.25 | lobes broken up and shifted by the texture's strand light/dark relative to its mean (last mip) |
| hair | curly {strength, exponent, shift} | 0.3, 0.3, 0.3 | lobe multipliers for coily styles (`CURLY_HAIR` on the material name: afro, curls, locs): a dim broad sheen, no band |
| hair | wrap / roughness / envIntensity | 0.45 / 0.7 / 0.25 | diffuse wrap, IBL roughness and strength |
| hair | rootTone / tipTone / gradientLength | 0.72 / 1.1 / 0.2 | albedo factor at the root and tip, gradient length (UV) |
| hair | mipAlpha | 0.3 | alpha boost per mip level, keeps hair from thinning with distance |
| eyes | scleraTone / lidTop / lidBottom / corner | 0.82 / 0.6 / 0.3 / 0.35 | sclera albedo factor and lid occlusion |
| lashes | lowerAlpha / lowerFromV | 0.55 / 0.56 | lower lashes' alpha factor; lower lashes are at texture v > 0.56 |

Fabrics (`FABRICS`, chosen per garment id by `GARMENT_FABRIC`: jeans denim, tshirt/dress jersey, shirt poplin, hoodie
fleece, jacket/trenchcoat/shorts twill, skirt wool, shoes/boots leather, bra satin): `repeat` (weave tiles over the UVs),
`normal` (normal scale), `sheen` (fibre sheen strength), `wrap` (diffuse wrap), `heather` (dye variation).

Per character (`skinVariation(skinHex, overrides, seed)`, all 0..1): `redness`, `freckles`, `age`, `oil`, `seed`. Fair
skin freckles and flushes more often; `age` comes from the age slider. Pass overrides as `create({ options: { realism: {
freckles: 0.7 } } })`.

## Unity mapping (URP / HDRP)

The data above is engine-neutral: no Unity work is done here. A Unity port uses the glTF assets (via glTFast or
UnityGLTF), the PNGs in `export/characters/realism/` and `realism.json`.

**Import.** All realism PNGs: texture type Default with sRGB off (masks), or Normal map for `*_normal.png` (OpenGL
convention, as Unity expects; no green flip). `skin_maps.png` needs no flip with a glTF-imported body.

| Feature | HDRP | URP |
|---|---|---|
| Skin base | Lit, Material Type *Subsurface Scattering*, diffusion profile *Skin* (scattering distance ~ `wrap` ratio: red 1, green 0.38, blue 0.19) | Lit (Specular workflow) + a Shader Graph custom lighting node: wrap diffuse per channel `saturate((NdotL + w) / (1 + w))` with `w = wrap` |
| Specular | Lit specular colour = 0.028 linear (sRGB ~47); smoothness = 1 - roughness: 0.48, oil mask lerps to 0.70 | same |
| AO | `skin_maps.R` as the mask map's G (AO) | Occlusion map = `skin_maps.R` |
| Thickness / transmission | Thickness map = `skin_maps.G`, transmission on in the diffusion profile | custom node: back light `saturate(-NdotL) * G * scatter` |
| Blood flow, oil | Shader Graph: albedo x lerp(1, redTint, `B * redness`), smoothness from `A` | same |
| Detail normal | Detail map = `skin_detail_hdrp.png`, tiling 46, normal scale 0.42 | Detail normal map = `skin_detail_normal.png`, tiling 46, scale 0.42 (URP Lit detail inputs) |
| Freckles / mottling | Shader Graph: `skin_detail_masks.png`, speckle where `G > 1 - freckles` | same |
| Hair | Hair shader (Kajiya-Kay / approximate): primary smoothness 0.67 shift +0.08, secondary smoothness 0.52 shift -0.12 (exponent e -> smoothness `1 - sqrt(sqrt(2 / (e + 2)))`), alpha clip + alpha to coverage | Shader Graph: alpha clip, MSAA alpha to coverage, Kajiya-Kay custom node with the same lobes |
| Eyes | Eye shader (cornea refraction) | Lit + the lid occlusion as AO on the eyeball |
| Fabric | Fabric shader, Cotton/Wool: sheen colour = dye x `sheen`, weave as detail normal (tiling `repeat`, scale `normal`) | Lit + detail normal = `fabric_<weave>_normal.png`; sheen via a Fresnel term in Shader Graph |
| Tiers | Quality levels: HIGH/MEDIUM on HDRP SSS + Hair; LOW = Lit without detail; MINIMAL = glTF materials | same names on URP Quality levels |
| Distance LOD | LODGroup on the character, or a script: face-detail renderers off beyond `faceDetailDistance`, `shadowCastingMode` off beyond `shadowDistance` | same |

## OpenCity

OpenCity draws every character with `ccCharacters({ quality: 'low' })` today (= MINIMAL without the LOD). The hookup
needs this branch merged into GameSystems `main` first, because OpenCity's `vendor.lock.json` only locks pushed `main`
commits. Then, in an OpenCity worktree:

1. `npm run sync` (copies the character-cc modules and `character-cc/data/`, including `skin_maps.png`).
2. `src/game/combat/pedestrians.js` (`createPedestrians`, `ccCharacters({ assetsURL, quality: 'low' })`): pass the
   pedestrian tier. Suggested: `{ tier: QUALITY_NAMES[level] === 'HIGH' ? 'MEDIUM' : QUALITY_NAMES[level] }`, so rigs in
   a crowd never take HIGH.
3. In its `chooseLOD()`, which already has `distance` per actor: `actor.character?.setViewDistance?.(distance)`.
4. `src/game/city/life-view.js` (drivers): the same tier as pedestrians.
5. `src/game/player.js` (`createPlayer`): the game tier as it is (`'HIGH'` gives the player hair collision and the dual
   lobe).
6. The tier picks the shader programs when a character is created. A quality change at runtime (auto-step) keeps the
   existing characters until they are rebuilt. New rigs take the new tier.
7. Verify as the player on all four tiers (chase camera, day and evening, a crowd) before promoting.
