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

(Filled in from `test-results/character-lookdev/after`.)

## Commands

```bash
cd <GameSystems worktree>/webxr-demo
# assets for the lab: every hair style and garment
CONTRACTS_DIR=<Contracts checkout> AVATAR_ASSETS=all node scripts/sync-helpers.mjs
# before (baseline + cc) and after (realism) shots, one GPU job each, through the shared lock:
node <OpenCity worktree>/scripts/gpu-run.mjs --local --lane=<lane> -- node <abs>/webxr-demo/scripts/character-lookdev-shots.mjs \
  --gpu --looks baseline,cc --tier HIGH --light day,evening --out character-lookdev/before
node <OpenCity worktree>/scripts/gpu-run.mjs --local --lane=<lane> -- node <abs>/webxr-demo/scripts/character-lookdev-shots.mjs \
  --gpu --looks realism --tier HIGH,MEDIUM,LOW,MINIMAL --light day,evening --out character-lookdev/after
```
