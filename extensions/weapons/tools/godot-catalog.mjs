// Generates the Godot weapon catalog (nightfall.weapon-catalog.v1, read by godot/addons/gs_weapon_catalog) from the shared
// extensions/weapons/catalog.json, so there is one source of truth. Never edit the generated file by hand.
//
//   node extensions/weapons/tools/godot-catalog.mjs           write godot/addons/gs_weapon_catalog/weapons.catalog.json
//   node extensions/weapons/tools/godot-catalog.mjs --check   exit 1 when the committed file is stale
//
// Mapping: pistol and revolver -> "pistol"; every long gun -> "rifle"; melee classes -> "melee". Throwables have no Godot
// kind yet and are listed in `omitted`. Burst mode is not a Godot enum yet, so it is dropped (a burst default becomes
// semi, or auto when semi is not offered). GLB markers come from export/weapons/validation.json when it exists.
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { resolve } from 'node:path';

const here = fileURLToPath(new URL('.', import.meta.url));
const repo = resolve(here, '../../..');
export const PATHS = {
  catalog: resolve(here, '../catalog.json'),
  validation: resolve(repo, 'export/weapons/validation.json'),
  output: resolve(repo, 'godot/addons/gs_weapon_catalog/weapons.catalog.json'),
};
const GODOT_SCHEMA = 'nightfall.weapon-catalog.v1';
const PISTOLS = new Set(['pistol', 'revolver']);
const SHOT_LIMITS = {
  range_m: [1, 500], recoil_rad: [0, 0.2], supported_recoil_rad: [0, 0.2], recoil_recovery_rad_s: [0.01, 5],
  haptic_amplitude: [0, 1], supported_haptic_amplitude: [0, 1], haptic_duration_s: [0, 0.5], flash_duration_s: [0, 0.25],
  flash_energy: [0, 20],
};
const round = value => Math.round(value * 1e4) / 1e4;
const clamp = (value, [min, max]) => round(Math.min(max, Math.max(min, value)));

function godotKind(weapon) {
  if (weapon.melee) return 'melee';
  if (!weapon.firearm) return null;
  return PISTOLS.has(weapon.class) ? 'pistol' : 'rifle';
}

function shotProfile(f) {
  const amplitude = clamp(0.35 + 20 * f.recoil.kick, SHOT_LIMITS.haptic_amplitude);
  return {
    range_m: clamp(f.range, SHOT_LIMITS.range_m),
    recoil_rad: clamp(f.recoil.vertical, SHOT_LIMITS.recoil_rad),
    supported_recoil_rad: clamp(f.recoil.vertical * 0.5, SHOT_LIMITS.supported_recoil_rad),
    recoil_recovery_rad_s: clamp(f.recoil.recovery, SHOT_LIMITS.recoil_recovery_rad_s),
    haptic_amplitude: amplitude,
    supported_haptic_amplitude: clamp(amplitude * 0.65, SHOT_LIMITS.supported_haptic_amplitude),
    haptic_duration_s: clamp(0.04 + f.recoil.kick, SHOT_LIMITS.haptic_duration_s),
    flash_duration_s: clamp(f.flash.duration, SHOT_LIMITS.flash_duration_s),
    flash_energy: clamp(f.flash.energy, SHOT_LIMITS.flash_energy),
  };
}

function fireModes(f) {
  const modes = f.modes.filter(mode => mode === 'semi' || mode === 'auto');
  if (!modes.length) modes.push('semi');
  const fallback = modes.includes('semi') ? 'semi' : modes[0];
  return { modes, defaultMode: modes.includes(f.defaultMode) ? f.defaultMode : fallback };
}

/** Convert a validated gamesystems.weapons.v1 catalog (and an optional GLB validation report) to the Godot format. */
export function toGodotCatalog(catalog, validation = null, { assetRoot = 'res://assets/weapons/' } = {}) {
  const weapons = [], omitted = [];
  for (const weapon of catalog.weapons) {
    const kind = godotKind(weapon);
    if (!kind) { omitted.push(weapon.id); continue; }
    const report = validation?.assets?.[weapon.id] ?? null;
    const markers = report?.markers ?? [];
    const entry = {
      id: weapon.id,
      name: weapon.name,
      kind,
      source_kind: 'blender_glb',
      scene: assetRoot + weapon.model.lod0,
      attachments: markers.filter(name => name.startsWith('attach_')).sort(),
      moving_parts: (report?.parts ?? []).filter(name => name.startsWith('part_')).sort(),
    };
    if (weapon.firearm) {
      const f = weapon.firearm;
      const { modes, defaultMode } = fireModes(f);
      Object.assign(entry, {
        capacity: Math.min(128, f.capacity),
        fire_modes: modes,
        default_fire_mode: defaultMode,
        shot_interval_s: clamp(f.interval, [0.03, 2]),
        shot_profile: shotProfile(f),
      });
    } else entry.fire_modes = [];
    entry.gamesystems = {
      class: weapon.class,
      lod1: assetRoot + weapon.model.lod1,
      dimensions: weapon.dimensions,
      ...(weapon.firearm ? { ammo: weapon.firearm.ammo, damage: weapon.firearm.damage, pellets: weapon.firearm.pellets,
        reload_s: weapon.firearm.reload, modes: weapon.firearm.modes, slots: weapon.slots ?? {} } : {}),
      ...(weapon.melee ? { melee: weapon.melee } : {}),
      licence: weapon.licence,
    };
    weapons.push(entry);
  }
  return {
    schema: GODOT_SCHEMA,
    units: 'metres',
    up: '+Y',
    forward: '-Z',
    status: 'Generated from GameSystems extensions/weapons/catalog.json by extensions/weapons/tools/godot-catalog.mjs. Do not edit.',
    source: 'gamesystems.weapons.v1',
    omitted,
    weapons,
  };
}

/** The gs_weapon_catalog.gd parse rules, mirrored so a Node test catches what Godot would reject. Returns error strings. */
export function validateGodotCatalog(data) {
  const errors = [];
  if (data?.schema !== GODOT_SCHEMA) errors.push('Unsupported weapon catalog schema');
  if (data?.units !== 'metres' || data?.up !== '+Y' || data?.forward !== '-Z') errors.push('Catalog axes must be metre scale, +Y up and -Z forward');
  if (!Array.isArray(data?.weapons)) return [...errors, 'Catalog weapons must be an array'];
  const ids = new Set();
  const isNum = value => typeof value === 'number' && Number.isFinite(value);
  for (const [index, entry] of data.weapons.entries()) {
    const label = entry?.id ?? `weapon[${index}]`;
    for (const key of ['id', 'name', 'kind', 'source_kind']) if (!String(entry?.[key] ?? '').trim()) errors.push(`${label} missing ${key}`);
    if (!['pistol', 'rifle', 'melee'].includes(entry.kind)) errors.push(`${label} has unsupported kind`);
    if (!['existing_procedural', 'blender_glb'].includes(entry.source_kind)) errors.push(`${label} has unsupported source_kind`);
    if (!String(entry.scene ?? entry.source ?? '')) errors.push(`${label} has no model source`);
    const modes = entry.fire_modes ?? [];
    if (!Array.isArray(modes)) errors.push(`${label} fire modes must be an array`);
    if (!Array.isArray(entry.attachments ?? []) || !Array.isArray(entry.moving_parts ?? [])) errors.push(`${label} attachment and moving part lists must be arrays`);
    if (entry.kind === 'melee') {
      if (entry.capacity != null || (Array.isArray(modes) && modes.length)) errors.push(`${label} melee entries cannot define ammo or fire modes`);
      if ('shot_profile' in entry) errors.push(`${label} melee entries cannot define shot_profile`);
    } else {
      for (const [key, value] of Object.entries(entry.shot_profile ?? {})) {
        const limits = SHOT_LIMITS[key];
        if (!limits) errors.push(`${label} shot_profile has unknown field ${key}`);
        else if (!isNum(value) || value < limits[0] || value > limits[1]) errors.push(`${label} shot_profile.${key} out of range`);
      }
      if (!Number.isInteger(entry.capacity) || entry.capacity < 1 || entry.capacity > 128) errors.push(`${label} needs a whole-number magazine capacity from 1 to 128`);
      if (!Array.isArray(modes) || !modes.length) errors.push(`${label} needs at least one fire mode`);
      else {
        const seen = [];
        for (const mode of modes) {
          if (!['semi', 'auto'].includes(mode)) errors.push(`${label} has unsupported fire mode ${mode}`);
          if (seen.includes(mode)) errors.push(`${label} repeats fire mode ${mode}`);
          seen.push(mode);
        }
        const fallback = entry.default_fire_mode ?? 'semi';
        if (!['semi', 'auto'].includes(fallback)) errors.push(`${label} has unsupported default fire mode ${fallback}`);
        else if (!seen.includes(fallback)) errors.push(`${label} default fire mode ${fallback} is not listed in fire_modes`);
      }
      const interval = entry.shot_interval_s ?? 0.12;
      if (!isNum(interval) || interval < 0.03 || interval > 2) errors.push(`${label} shot interval must be from 0.03 to 2 seconds`);
    }
    for (const marker of entry.attachments ?? []) if (!String(marker).startsWith('attach_')) errors.push(`${label} has invalid attachment marker ${marker}`);
    for (const part of entry.moving_parts ?? []) if (!String(part).startsWith('part_')) errors.push(`${label} has invalid moving part ${part}`);
    if (entry.id) {
      if (ids.has(entry.id)) errors.push(`Duplicate weapon id: ${entry.id}`);
      ids.add(entry.id);
    }
  }
  return errors;
}

export function readSources() {
  const catalog = JSON.parse(readFileSync(PATHS.catalog, 'utf8'));
  const validation = existsSync(PATHS.validation) ? JSON.parse(readFileSync(PATHS.validation, 'utf8')) : null;
  return { catalog, validation };
}

export function render() {
  const { catalog, validation } = readSources();
  return `${JSON.stringify(toGodotCatalog(catalog, validation), null, 2)}\n`;
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const text = render();
  const problems = validateGodotCatalog(JSON.parse(text));
  if (problems.length) {
    console.error(`Godot catalog would not load:\n- ${problems.join('\n- ')}`);
    process.exit(1);
  }
  if (process.argv.includes('--check')) {
    const current = existsSync(PATHS.output) ? readFileSync(PATHS.output, 'utf8') : '';
    if (current.replace(/\r\n/g, '\n') !== text) {
      console.error(`${PATHS.output} is stale; run node extensions/weapons/tools/godot-catalog.mjs`);
      process.exit(1);
    }
    console.log('Godot weapon catalog is up to date.');
  } else {
    writeFileSync(PATHS.output, text);
    console.log(`Wrote ${PATHS.output}`);
  }
}
