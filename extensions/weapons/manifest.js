// Weapon asset manifest (gamesystems.weapon-manifest.v1): the one file an engine needs to load, place and LOD a weapon.
//
// extensions/weapons/catalog.json is the hand-edited source (stats, sockets the GLB must carry, licence). The manifest
// (export/weapons/manifest.json, written by tools/manifest.mjs) joins it with what was measured on the exported GLBs:
// every LOD file with its triangles and draw calls, every anchor in model space, bounds, mass and balance, the melee parry
// profile, sound ids and the quality tiers. Three.js games and the Unity importer read the same file; nothing in it is
// engine specific except the documented frame conversions in FRAMES.
//
// Engine-free: no three.js, DOM or Node imports. Reference: docs/WEAPONS.md.

export const MANIFEST_SCHEMA = 'gamesystems.weapon-manifest.v1';

/**
 * Frames. Anchors and meshes are in the library's W1 frame (= glTF space): metres, +Y up, -Z forward (muzzle, blade tip,
 * striking end), +X to the holder's right. Each matrix maps a W1 vector to the named frame (row-major 3x3).
 *   blade-up  the blade generator's frame (BladeArena): blade +Y, edge +X, flats +-Z, origin at the grip hold point.
 *   unity     what a Unity glTF importer (glTFast, UnityGLTF) produces: it mirrors X to turn glTF's right-handed space into
 *             Unity's left-handed one. Positions (x, y, z) -> (-x, y, z); quaternions (x, y, z, w) -> (x, -y, -z, w).
 *             The muzzle and blade tip therefore point along Unity -Z (Vector3.back) in the model's local space.
 */
export const FRAMES = Object.freeze({
  w1: Object.freeze([1, 0, 0, 0, 1, 0, 0, 0, 1]),
  'blade-up': Object.freeze([0, -1, 0, 0, 0, -1, 1, 0, 0]),
  unity: Object.freeze([-1, 0, 0, 0, 1, 0, 0, 0, 1]),
});

/**
 * Quality tiers (OpenCity HIGH / MEDIUM / LOW / MINIMAL). Distances in metres from the camera:
 *   held      LOD level of a weapon in the player's (or a close NPC's) hands
 *   lod       [LOD0 until, LOD1 until, LOD2 until]; beyond the last value the weapon is not drawn (a holstered or dropped
 *             weapon far away is a few pixels)
 *   shadows   'all' | 'held' | 'none' (which weapons cast shadows)
 *   textures  largest texture edge to upload (a 1024 atlas is downscaled on LOW and MINIMAL)
 *   casings   live ejected casings (pooled, one instanced draw)
 *   attachments  whether mounted parts are drawn on world (non-held) weapons
 * The cost of each tier is computed per library in manifest.tiers[tier].cost by buildManifest().
 */
export const TIERS = Object.freeze({
  HIGH: Object.freeze({ held: 0, lod: Object.freeze([12, 45, 150]), shadows: 'all', textures: 1024, casings: 24, attachments: true }),
  MEDIUM: Object.freeze({ held: 0, lod: Object.freeze([6, 30, 90]), shadows: 'held', textures: 1024, casings: 12, attachments: true }),
  LOW: Object.freeze({ held: 0, lod: Object.freeze([3, 15, 50]), shadows: 'none', textures: 512, casings: 4, attachments: false }),
  MINIMAL: Object.freeze({ held: 1, lod: Object.freeze([0, 8, 30]), shadows: 'none', textures: 256, casings: 0, attachments: false }),
});
export const TIER_NAMES = Object.freeze(Object.keys(TIERS));

/** Anchor names a consumer can ask for, with the catalog socket each one reads. */
export const ANCHOR_ALIASES = Object.freeze({
  grip: 'grip_primary', support: 'grip_support', magazine: 'magazine_well', ejection: 'ejection_port', sight: 'sight_rear',
  tip: 'contact_tip', edge: 'contact_edge', base: 'contact_base',
});

/** Sound ids per melee kind and weight class; games map ids to their own banks (see docs/WEAPONS.md "Sounds"). */
export function meleeSounds(melee) {
  const weight = melee.mass < 0.6 ? 'light' : melee.mass < 1.2 ? 'medium' : 'heavy';
  return { swing: `melee-swing-${weight}`, impact: `melee-impact-${melee.kind}`, parry: melee.kind === 'blade' ? 'melee-parry-steel' : 'melee-parry-wood' };
}

const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const round = (v, digits = 4) => Math.round(v * 10 ** digits) / 10 ** digits;

/**
 * Parry profile of a melee weapon. An explicit catalog `melee.parry` wins (the BladeArena profiles); otherwise it is
 * derived from mass the way BladeArena's derivedParry does (light = quick and wide, heavy = slow and strong), with the
 * arming sword (1.1 kg) as the reference. Blunt weapons get a narrower window: they block well but beat poorly.
 *   window s, speed x, recovery s, strength x, skill x, cost stamina (0..1), vsCut x, riposteWindow s, riposteDamage x,
 *   thrustParry 'beat' | 'low'.
 */
export function parryProfile(melee) {
  if (melee.parry) return { ...melee.parry, derived: false };
  const m = melee.mass / 1.1;
  const blunt = melee.kind === 'blunt';
  return {
    window: round(clamp(0.2 / m ** 0.3, 0.14, 0.3) * (blunt ? 0.85 : 1), 3),
    speed: round(clamp(1 / m ** 0.35, 0.8, 1.4), 3),
    recovery: round(clamp(0.36 * m ** 0.5, 0.22, 0.6), 3),
    strength: round(clamp(m ** 0.8, 0.6, 1.6), 3),
    skill: blunt ? 0.85 : 1,
    cost: round(clamp(0.28 * m ** 0.5, 0.15, 0.45), 3),
    vsCut: 1,
    riposteWindow: 0.55,
    riposteDamage: 1.2,
    thrustParry: melee.length < 0.6 || (melee.thrust ?? 1) > 1.3 ? 'beat' : 'low',
    derived: true,
  };
}

/** Map a W1 vector into another frame (FRAMES key). */
export function toFrame(vector, frame = 'w1') {
  const m = FRAMES[frame];
  if (!m) throw new Error(`unknown frame ${frame}`);
  const [x, y, z] = vector;
  return [m[0] * x + m[1] * y + m[2] * z, m[3] * x + m[4] * y + m[5] * z, m[6] * x + m[7] * y + m[8] * z];
}

/** A W1 quaternion [x, y, z, w] in Unity's mirrored frame. */
export function quaternionToUnity([x, y, z, w]) { return [x, -y, -z, w]; }

/**
 * LOD level for a weapon at a distance under a tier: { level, file } or null when it is not drawn. A held weapon uses
 * the tier's `held` level. When the asked level is missing the next coarser one is used, then the next finer one.
 */
export function pickLod(entry, { distance = 0, tier = 'HIGH', held = false } = {}) {
  const t = TIERS[tier] ?? TIERS.HIGH;
  let level;
  if (held) level = t.held;
  else {
    level = t.lod.findIndex(limit => distance <= limit);
    if (level < 0) return null;
  }
  const levels = entry.lods.map(lod => lod.level);
  const chosen = levels.find(l => l >= level) ?? levels[levels.length - 1];
  const lod = entry.lods.find(item => item.level === chosen);
  return lod ? { level: lod.level, file: lod.file } : null;
}

/** An anchor by name or alias: { position, rotation, derived } in the requested frame, or null. */
export function anchor(entry, name, frame = 'w1') {
  const found = entry.anchors[name] ?? entry.anchors[ANCHOR_ALIASES[name]];
  if (!found) return null;
  const position = toFrame(found.position, frame);
  let rotation = found.rotation ?? [0, 0, 0, 1];
  if (frame === 'unity') rotation = quaternionToUnity(rotation);
  return { position, rotation, derived: !!found.derived };
}

function kindOf(weapon) {
  if (weapon.firearm) return 'firearm';
  if (weapon.melee) return 'melee';
  return 'throwable';
}

/** Estimate an ejection port for firearms whose GLB has no attach_ejection_port: the right side of the receiver at the
 *  mechanism socket. Flagged derived, so a consumer can tell it from an authored socket. */
function derivedEjection(anchors, bounds) {
  const mech = anchors.mechanism?.position;
  if (!mech || !bounds) return null;
  return { position: [round(Math.min(bounds.max[0], 0.02)), round(mech[1]), round(mech[2])], derived: true };
}

/**
 * Build the manifest.
 * @param catalog  extensions/weapons/catalog.json
 * @param glbs     { [file]: { triangles, drawCalls, materials, images, bytes } } measured on the exported GLBs
 * @param validation export/weapons/validation.json (sockets in model space, bounds)
 * @param credits  export/weapons/CREDITS.json (optional): { assets: { [id]: {...} } }
 */
export function buildManifest({ catalog, glbs, validation, credits = null }) {
  const classes = catalog.classes ?? {};
  const weapons = [];
  for (const weapon of catalog.weapons) {
    const asset = validation.assets?.[weapon.id];
    if (!asset) continue;
    const files = [weapon.model.lod0, weapon.model.lod1, weapon.model.lod2 ?? weapon.model.lod0.replace(/\.glb$/, '_lod2.glb')];
    const lods = [];
    files.forEach((file, level) => {
      const measured = file && glbs[file];
      if (measured) lods.push({ level, file, ...measured });
    });
    const anchors = {};
    for (const [marker, position] of Object.entries(asset.positions ?? {})) {
      const name = marker.replace(/^attach_/, '');
      anchors[name] = { position, ...(asset.rotations?.[marker] ? { rotation: asset.rotations[marker] } : {}) };
    }
    const kind = kindOf(weapon);
    if (kind === 'firearm' && !anchors.ejection_port) {
      const estimate = derivedEjection(anchors, asset.bounds);
      if (estimate) anchors.ejection_port = estimate;
    }
    const entry = {
      id: weapon.id, name: weapon.name, kind, class: weapon.class, slot: classes[weapon.class]?.slot ?? null,
      animClass: weapon.animClass ?? null, hands: weapon.hands ?? 1, holster: weapon.holster ?? null,
      licence: weapon.licence, provenance: weapon.provenance ?? null,
      credits: credits?.assets?.[weapon.id] ? `CREDITS.json#${weapon.id}` : null,
      lods, bounds: asset.bounds, anchors, parts: asset.parts ?? [],
      physics: { mass: weapon.dimensions.mass, length: weapon.dimensions.length },
    };
    if (kind === 'melee') {
      const m = weapon.melee;
      entry.physics.balance = { position: [0, 0, round(-(m.balance ?? 0))], note: 'balance point on the blade or shaft axis' };
      entry.melee = { kind: m.kind, damage: m.damage, reach: m.reach, speed: m.speed, thrust: m.thrust, cut: m.cut,
        length: m.length, ...(m.duel ? { duel: m.duel } : {}) };
      entry.parry = parryProfile(m);
      entry.sounds = meleeSounds(m);
    } else if (kind === 'firearm') {
      const f = weapon.firearm;
      entry.firearm = { ammo: f.ammo, capacity: f.capacity, feed: f.feed, action: f.action, modes: f.modes,
        defaultMode: f.defaultMode ?? f.modes[0], ...(f.burst ? { burst: f.burst } : {}), interval: f.interval,
        reload: f.reload, ...(f.reloadPerRound ? { reloadPerRound: true } : {}), damage: f.damage, pellets: f.pellets,
        range: f.range, falloff: f.falloff, impulse: f.impulse, vehicleDamage: f.vehicleDamage, tireDamage: f.tireDamage,
        spread: f.spread, recoil: f.recoil, handling: f.handling, flash: f.flash,
        mechanismAxis: f.mechanism_axis_local, magazineAxis: f.magazine_insertion_axis_local };
      const profile = catalog.soundProfiles?.[f.sound?.kind];
      entry.sounds = { shot: f.sound?.kind ?? null, bank: profile?.bank ?? null, mechanism: profile?.mechanism ?? null,
        loudness: f.sound?.loudness ?? null, casing: f.feed === 'cylinder' ? null : 'casing-tap', dry: 'dry-fire',
        // the layer mix (gunshot-audio mix.js): gains per layer, pitch and gain jitter, the far band-pass centre (Hz)
        mix: profile ? { crack: profile.crack, body: profile.body, mech: profile.mech, tail: profile.tail, pitch: profile.pitch,
          gain: profile.gain, farPop: profile.farPop } : null };
      entry.slots = weapon.slots ?? {};
    } else {
      const t = weapon.throwable;
      entry.throwable = { kind: t.kind, fuse: t.fuse, radius: t.radius, damage: t.damage, throwSpeed: t.throwSpeed };
      entry.sounds = { bounce: 'grenade-bounce', blast: 'explosion', pin: 'grenade-pin', loudness: t.loudness ?? null };
    }
    weapons.push(entry);
  }
  return {
    schema: MANIFEST_SCHEMA,
    note: 'Generated by extensions/weapons/tools/manifest.mjs from catalog.json, validation.json and the exported GLBs. Do not edit.',
    units: 'metres, kilograms, seconds, radians',
    frame: 'w1: glTF space, +Y up, -Z forward (muzzle, blade tip, striking end), +X right; origin at the weapon root',
    frames: FRAMES,
    tiers: tierCosts(weapons),
    weapons,
  };
}

/** Per-tier settings plus what they cost on this library: held weapon triangles and draw calls, and a crowd of ten
 *  NPC weapons at 10, 40 and 100 m. */
export function tierCosts(weapons) {
  const out = {};
  for (const [name, tier] of Object.entries(TIERS)) {
    const held = weapons.map(w => w.lods.find(l => l.level === pickLod(w, { tier: name, held: true })?.level)).filter(Boolean);
    const sorted = held.map(l => l.triangles).sort((a, b) => a - b);
    const crowd = {};
    for (const distance of [10, 40, 100]) {
      let triangles = 0, drawCalls = 0;
      for (const w of weapons) {
        const pick = pickLod(w, { tier: name, distance });
        const lod = pick && w.lods.find(l => l.level === pick.level);
        if (lod) { triangles += lod.triangles; drawCalls += lod.drawCalls; }
      }
      const scale = 10 / Math.max(1, weapons.length);
      crowd[`${distance}m`] = { triangles: Math.round(triangles * scale), drawCalls: Math.round(drawCalls * scale) };
    }
    out[name] = {
      ...tier,
      cost: {
        heldTriangles: { median: sorted[Math.floor(sorted.length / 2)] ?? 0, max: sorted[sorted.length - 1] ?? 0 },
        heldDrawCalls: { max: Math.max(0, ...held.map(l => l.drawCalls)) },
        tenWeaponsAt: crowd,
      },
    };
  }
  return out;
}

/** Validate a manifest object. Returns { ok, errors }. */
export function validateManifest(manifest) {
  const errors = [];
  if (manifest?.schema !== MANIFEST_SCHEMA) errors.push(`schema must be ${MANIFEST_SCHEMA}`);
  if (!Array.isArray(manifest?.weapons)) return { ok: false, errors: [...errors, 'weapons must be an array'] };
  for (const name of TIER_NAMES) if (!manifest.tiers?.[name]) errors.push(`tier ${name} missing`);
  const ids = new Set();
  for (const w of manifest.weapons) {
    const label = `weapon ${w?.id}`;
    if (ids.has(w.id)) errors.push(`${label}: duplicate id`);
    ids.add(w.id);
    if (!Array.isArray(w.lods) || !w.lods.length) { errors.push(`${label}: no LOD files`); continue; }
    if (w.lods[0].level !== 0) errors.push(`${label}: LOD0 missing`);
    for (let i = 1; i < w.lods.length; i++) {
      if (w.lods[i].triangles > w.lods[i - 1].triangles) errors.push(`${label}: LOD${w.lods[i].level} has more triangles than LOD${w.lods[i - 1].level}`);
    }
    if (!w.anchors?.grip_primary) errors.push(`${label}: grip_primary anchor missing`);
    if (w.kind === 'firearm' && !w.anchors?.muzzle) errors.push(`${label}: muzzle anchor missing`);
    if (w.kind === 'melee' && !w.anchors?.contact_tip) errors.push(`${label}: contact_tip anchor missing`);
    if (!(w.physics?.mass > 0)) errors.push(`${label}: mass must be positive`);
    if (!['MIT', 'CC0-1.0', 'CC-BY-4.0'].includes(w.licence)) errors.push(`${label}: licence ${w.licence} not allowed`);
  }
  return { ok: errors.length === 0, errors };
}
