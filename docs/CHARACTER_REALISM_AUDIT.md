# Character realism audit (character-cc, December 2026)

What the CharacterCreator characters (GameSystems `extensions/character-cc`, used by OpenCity for the player and every
pedestrian) looked like before the realism tiers, what changed, and what still looks wrong. The tiers themselves are
described in [CHARACTER_REALISM.md](CHARACTER_REALISM.md).

## How it was measured

- **Lab:** `webxr-demo/character-lookdev.html` (GameSystems). A lineup of eight people (both sexes, ages 0.05 to 0.8,
  skin from the game's lightest tone `#ecc3a8` to `#3b2519`, eight hair styles, every garment), and a crowd of 32 on a
  street out to ~34 m. Day and evening light (sun, hemisphere, a PMREM sky, an evening street lamp), ACES tone mapping,
  shadows by tier, as in OpenCity.
- **Cameras** (the same in every run): `face` (head close-up, per person), `face34` (three-quarter), `bust`, `full`,
  `group` (the lineup at 4 m), `gta` (the GTA chase distance, ~7 m behind and above), `street` (the crowd).
- **Looks:** `baseline` = what OpenCity draws today: `ccCharacters({ quality: 'low' })` for everyone, which means the
  plain glTF materials, no shadows. `cc` = CharacterCreator's own skin/hair upgrade (`'high'`), which OpenCity does not
  use. `realism` = the new tiers.
- **Numbers:** `webxr-demo/scripts/character-lookdev-shots.mjs` through OpenCity's `gpu-run.mjs` (shared GPU lock) on the
  RTX 3080 Ti, headless Chrome (ANGLE D3D11), 1280x800, pixel ratio 1, antialias on. Draw calls and triangles from
  `renderer.info` for one frame (including the shadow pass), GPU ms the median of 90 frames
  (`EXT_disjoint_timer_query_webgl2`).
- Screenshots are written to `webxr-demo/test-results/character-lookdev/<before|after>/` (gitignored, regenerate with the
  script). Commands at the end.

## Before: what was wrong (honest)

Looked at: every lineup close-up in both lights for baseline and cc, the group and GTA shots, and the crowd street.

**Skin (worst).**
- Flat and waxy. One albedo texture with a normal map and a single roughness: no ambient occlusion in the eye
  sockets, nostrils, ears or under the jaw, so faces look lit from everywhere at once.
- No colour variation: no redness on cheeks, nose, ears or knuckles, no freckles, no blotches.
- The lightest skin tone (`#ecc3a8`, linear luminance ~0.6) renders as white-pink mannequin plastic, well above
  real skin albedo. In the crowd, pale people read as white figures from 20 m.
- Age shows only in the body shape: an old character (p7, age 0.8) has the skin of a 20-year-old. Bald heads are smooth
  eggs.
- `cc` (`'high'`) adds a little subsurface tint and makes almost no visible difference at play distance, for 1.5-2x the
  triangles in shadow passes.

**Hair (second worst).**
- Plastic helmets. The MakeHuman hair is textured shells/cards with standard GGX specular, so it shines like
  painted plastic, with grey-blue smears (afro, short styles).
- Hairlines are hard and jagged where the alpha cut-off hits.
- No strand-direction highlight, no root-to-tip variation. Long hair thins out and shimmers with distance.

**Eyes, lashes, teeth.**
- The sclera is pure white and evenly lit, so eyes look stuck on, especially on deep skin tones.
- There is no lid shadow on the eyeball.
- The lower eyelashes read as black stitches under the eye in every close-up.
- Teeth are 7.1k triangles per character even at 30 m.

**Clothes.** Better than skin and hair: the CharacterCreator garments have painted stitching, folds and jeans fades and
read well at bust distance. But:
- The fabric is the same smooth GGX everywhere (cotton, denim and leather shoes differ only in roughness).
- There is no weave or fibre sheen, so close up they look printed on.
- At play distance they are fine. No clipping problems were seen in the lab poses.

**Lighting integration.**
- Baseline NPCs cast no shadows, so characters float on the pavement in the street shot.
- In evening light the flat skin turns grey-orange without any warmth in the shadow terminator.

**At GTA / crowd distance** the baseline is acceptable-to-toy-like: silhouettes, clothes colours and hair shapes read;
the faces do not matter much. The problem there is mostly the over-bright pale skin, the missing contact shadows and the
plastic hair shine.

## Numbers

Before (RTX 3080 Ti, 1280x800, see above):

| Look / tier | Scene / camera | Draw calls | Triangles | GPU ms (median) | Programs |
|---|---|---|---|---|---|
| baseline (OpenCity today) | lineup, face | 122 | 300k | 4.5-6.3 | 12 |
| baseline | lineup, gta | 124-127 | 300k | 3.5-5.8 | 12 |
| baseline | crowd street (32 people) | 445 | 1.20M | 11.6-17.1 | 12 |
| cc `'high'` | lineup, face | 187 | 579k | 5.3-8.8 | 18 |
| cc `'high'` | lineup, gta | 189-192 | 579k | 6.4-10.7 | 18 |
| cc `'high'` | crowd street | 705 | 2.31M | 23.2-24.6 | 18 |

Ranges are day vs evening (same geometry). The GPU timer was noisy on this shared machine (p95 up to 3x the median),
so compare medians in the same run, not across runs.

After: see the table in the next section.

## After

Same lab, cameras, cast and lights; the `realism` look at every tier. There were two runs:
- `after`: the first parameters.
- `after2`: after looking at `after`, the hair highlights were dimmed and broken up, and coily styles got a broad sheen
  (commit `aac2c89`).

Draw calls, triangles, programs and texture memory are identical in both runs: the hair change touched only uniforms
and one texture fetch. The GPU ms below are from `after`, when the machine was quiet (page loads of 3-7 s).
- `after2` ran while the PC was heavily loaded by other lanes: page loads took 16-98 s, and the job took 1324 s instead
  of 63 s.
- Its GPU ms came out 1.5-2x higher and in no consistent order (MEDIUM face 3.0 ms but MEDIUM group 7.6 ms), so they are
  not used.

Both lights were shot; the numbers are the day light.

### Numbers, before → after per tier

Here "before" is `baseline`, what OpenCity draws today, at the same lab tier. Same scene, same frame. MB is texture memory.

| Tier | Camera | Draw calls | Triangles | GPU ms (median) | Programs | MB |
|---|---|---|---|---|---|---|
| HIGH | lineup face | 122 → 171 | 300k → 519k | 4.5-6.3 → 4.32 | 12 → 21 | 126.5 → 132.6 |
| HIGH | lineup gta | 124 → 173 | 300k → 519k | 3.5-5.8 → 3.97 | 12 → 21 | |
| HIGH | crowd street | 445 → 519 | 1.20M → 1.75M | 11.6-17.1 → 10.93 | 12 → 21 | |
| MEDIUM | lineup face | 122 → 171 | 300k → 519k | 4.15 → 4.22 | 12 → 21 | |
| MEDIUM | lineup gta | 124 → 141 | 300k → 447k | 2.30 → 2.69 | | |
| MEDIUM | crowd street | 445 → 405 | 1.20M → 1.28M | 11.57 → 10.08 | | |
| LOW | lineup face | 122 → 110 | 300k → 274k | 3.94 → 1.99 | 12 → 17 | |
| LOW | lineup gta | 124 → 92 | 300k → 229k | 3.55 → 1.60 | | |
| LOW | crowd street | 445 → 317 | 1.20M → 913k | 11.26 → 7.75 | | |
| MINIMAL | lineup face | 120 → 100 | 300k → 256k | 1.97 → 2.11 | 9 → 9 | 126.5 → 126.5 |
| MINIMAL | lineup gta | 122 → 90 | 300k → 229k | 1.86 → 1.46 | | |
| MINIMAL | crowd street | 436 → 308 | 1.20M → 913k | 8.33 → 5.21 | | |

**HIGH and MEDIUM.** These tiers add the characters' own shadow pass. Characters cast shadows up to 35 m on HIGH and
18 m on MEDIUM, which is where the extra calls and triangles come from.

**Why LOW and MINIMAL draw less than today.** The face-detail meshes are hidden past a distance: past 5 m on LOW and
3 m on MINIMAL. These meshes are teeth (7.1k tris), cornea, tongue and lashes: together 4 draw calls and 8.9k triangles
per character. MEDIUM uses the same distance LOD, but at the close-up camera everyone is inside its 8 m.

**GPU time is noisy.**
- The 3080 Ti is shared, and in the same baseline run LOW gta (3.55 ms) came out slower than MEDIUM gta (2.30 ms).
- So differences under ~1.5 ms are noise.
- What holds:
  - the close-ups cost about the same as today;
  - the crowd frame is cheaper than today on MEDIUM, LOW and MINIMAL;
  - HIGH costs about what today's frame does, while adding shadows.
- The skin/hair/fabric shader time was not isolated: the lab times whole frames. A full-screen face close-up is the upper
  bound for it.

**Texture memory.** Every non-MINIMAL tier adds a fixed +6.1 MB, whatever the number of characters:
- `skin_maps.png`: 5.6 MB with mips;
- skin detail: 0.35 MB;
- weaves: 0.1 MB.

### What got better (seen in the shots)

**Skin.**
- AO in the eye sockets, nostrils, ears and under the jaw.
- Blood-flow redness on cheeks, nose, lips and ears.
- Red-tinted wrap at the terminator, and red back-light in the ears.
- Faint pores and oily highlights on the nose and forehead close up.
- p0's freckles and redness show at face distance.
- The lightest tones are less white: `#e0b294` reads as fair skin instead of white plaster.
- In the evening the terminator is warm instead of grey.

**Hair.**
- `after` had a strand-direction highlight band and root-to-tip tone, but the white primary lobe was too strong:
  - grey-white smears on black hair;
  - a white headband on p1 at street distance;
  - blotches on the afro.
- `after2` dims it to a physically sized lobe and breaks it up along the texture strands.
- The afro's white blotches are gone; it now reads as dark coily hair with a soft sheen.
- On p1's short black hair the band is softer and greyer, but at street distance it still reads as a light band along the
  front hairline. That is where the strands run perpendicular to the half vector, so the highlight belongs there, but it
  is too even.
- `primary.strength` 0.03 would make black hair more matte. This was not tried, because the queue for the shared GPU
  was hours long.

**Eyes.**
- Lid shadow on the eyeball and a less white sclera.
- The lower lashes no longer read as stitches.
- The brows are matte: the grey brows were turning blue in the sky light.

**Clothes.**
- The twill weave is visible on the jacket at bust distance.
- Fibre sheen lightens the silhouettes.
- Jeans and leather have their own relief.
- On t-shirts and shirts the change is barely visible.

**Shadows (the biggest change at play distance).**
- On HIGH and MEDIUM, characters stand on the pavement: contact shadows in the GTA and street shots, and long evening
  shadows on the wall.
- LOW and MINIMAL still float, as today.

### What still looks bad (honest)

**Hair is still shells.**
- Helmet silhouettes, a hard hairline, and long hair that is one smooth sheet.
- The afro texture itself has grey smears.
- The shader cannot fix this: it needs new hair cards (more, thinner, layered) or strands. That is asset work.

**Pale skin under strong frontal sun.**
- The lightest tones still look pale and mannequin-like in this lab's bright key light.
- Their albedo is now inside measured skin range (luminance ≤ ~0.47 after the knee), so the rest is lighting and
  exposure.
- The knee (`albedoMaxLuminance` 0.42) could go to ~0.38, but that greys the fair tones.

**No wrinkles or age lines.** Age shows only as spots, mottling and the body shape. The MakeHuman CC0 set has no
wrinkle maps.

**Bald heads and hairlines.** A bald scalp is still an egg: no stubble, no hairline shading.

**Eyes, teeth and brows.**
- The eyes have a grey ring at the limbus (the iris mesh edge).
- There is no cornea refraction and no wet line.
- Teeth and tongue are unchanged.
- The brows show pixel stairs from their low-resolution alpha.

**Clothes.**
- No wear, dirt or AO under collars and cuffs.
- The leather weave looks a little blocky close up.
- Clipping was only checked in the idle poses.

**Crowds.**
- Every person is still a full rig with all garments.
- character-cc has no body LOD or proxy mesh; OpenCity's pedestrians have their own impostors far away.

## Next steps (by visible gain per cost)

1. **Hair cards.** New CC0 hair in MakeHuman's format: layered cards with strand textures, tangents along the strands
   (then Kajiya-Kay can use real tangents instead of the crown guess), a soft hairline card row, and stubble/hairline
   decals for short and bald styles. This is the biggest remaining gap at every distance.
2. **Soft brows and lashes.** Their alpha is a soft brush (about 90 % of the covered texels are partial), but the 0.5
   alpha test turns it into pixel stairs. Raw-alpha alpha-to-coverage (`alphaTest` 0) makes them soft, but only with
   MSAA: without it the quads turn opaque. So it needs a renderer check (`getContextAttributes().antialias` or the target's
   samples) at upgrade time.
3. **Crowd body LOD.** A ~5k-triangle proxy (body and garments baked into one mesh and one material) past ~25 m, in
   character-cc rather than per game. Today every pedestrian is a full rig with 10-15 draw calls.
4. **Eyes.** Iris parallax/refraction under the cornea, a wet line on the lower lid, and fix the limbus ring.
5. **Age.** Wrinkle normal maps (forehead, crow's feet, nasolabial), blended by age. The procedural detail cannot fake
   these.
6. **Clothes.** AO under collars, cuffs and the jacket hem; wear on the knees and elbows; smoother leather grain;
   clipping checked in walk, run and ragdoll poses.

## Commands

```bash
cd <GameSystems worktree>/webxr-demo
# assets for the lab: every hair style and garment
CONTRACTS_DIR=<Contracts checkout> AVATAR_ASSETS=all node scripts/sync-helpers.mjs
# before (baseline + cc) and after (realism) shots, one GPU job each, through the shared lock:
node <OpenCity worktree>/scripts/gpu-run.mjs --local --lane=<lane> -- node <abs>/webxr-demo/scripts/character-lookdev-shots.mjs \
  --gpu --looks baseline,cc --tier HIGH --light day,evening --out character-lookdev/before
node <OpenCity worktree>/scripts/gpu-run.mjs --local --lane=<lane> -- node <abs>/webxr-demo/scripts/character-lookdev-shots.mjs \
  --gpu --looks realism --tier HIGH,MEDIUM,LOW,MINIMAL --light day,evening --out character-lookdev/after2
```

Each run writes `report-<looks>-<tiers>.json` next to its shots. A hung GPU page fails after 3 minutes, and a page error
before ready (no WebGL context) fails at once, so a bad run does not hold the shared lock.
