// GameSystems weapons extension. Reference: docs/weapons_system.md.
//
//   catalog.json      the single source of truth: weapons, ammunition, classes, attachments, finishes (gamesystems.weapons.v1)
//   schema.js         validateCatalog / assertCatalog, slot and fire-mode vocabularies, the trademark denylist
//   stats.js          indexCatalog, resolveWeapon (catalog + mounted attachments -> effective stats), statBars, compareBars
//   state.js          createWeaponState: magazine, cylinder, tube or belt; semi, burst and auto; per-round reloads
//   loadout.js        createLoadout: owned weapons, bought parts, mounted attachments and finishes, versioned save data
//   three-models.js   createWeaponModels({ THREE, index, load }): GLB instances, socket mounting, finishes, warm-up root
//   manifest.js       the engine-neutral asset manifest (export/weapons/manifest.json, gamesystems.weapon-manifest.v1):
//                     LODs, anchors, frames (W1, blade-up, Unity), parry profiles, sounds, quality tiers; docs/WEAPONS.md
//   tools/            godot-catalog.mjs (Godot export), validate.mjs (CLI check), manifest.mjs, credits.mjs; never imported at runtime
//
// Engine-free: nothing here imports three.js, the DOM or Node. Consumers read catalog.json themselves (a Vite JSON import,
// fetch, or readFileSync in Node), validate it once with assertCatalog and index it with indexCatalog.
export { SCHEMA, FIRE_MODES, ACTIONS, FEEDS, SLOTS, LICENCES, ANIM_CLASSES, HOLSTERS, MODIFIER_OPS, MODIFIABLE, TRADEMARK_WORDS, SOUND_MECHANISMS,
  trademarkHits, validateCatalog, assertCatalog } from './schema.js';
export { indexCatalog, canMount, defaultAttachments, resolveWeapon, statBars, compareBars, animProfile, soundProfile } from './stats.js';
export { createWeaponState } from './state.js';
export { createLoadout, LOADOUT_VERSION } from './loadout.js';
export { createWeaponModels, SLOT_SOCKETS } from './three-models.js';
export { MANIFEST_SCHEMA, FRAMES, TIERS, TIER_NAMES, ANCHOR_ALIASES, buildManifest, validateManifest, pickLod, anchor, toFrame,
  quaternionToUnity, parryProfile, meleeSounds, tierCosts } from './manifest.js';

/** What this extension provides, for hosts and docs that list capabilities. */
export const capabilities = Object.freeze({
  id: 'weapons',
  schema: 'gamesystems.weapons.v1',
  engineFree: true,
  provides: ['catalog-validation', 'stat-resolution', 'ammo-state', 'loadout-save', 'glb-attachments', 'finish-variants',
    'asset-manifest', 'quality-tiers', 'lod2', 'parry-profiles', 'unity-frame'],
  manifest: 'gamesystems.weapon-manifest.v1',
  tiers: ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL'],
  // W1's contract (OpenCity docs/W1_WEAPON_ANIMATION_NOTES.md section 3) plus W2's mounting sockets.
  sockets: ['grip_primary', 'grip_support', 'sight_rear', 'sight_front', 'muzzle', 'stock', 'magazine_well', 'magazine_insert',
    'mechanism', 'holster', 'contact_base', 'contact_edge', 'contact_tip', 'grip_reverse', 'optic', 'under', 'side', 'stock_mount', 'emit', 'ejection_port'],
});
