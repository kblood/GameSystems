// Check the weapon catalog, the exported GLB report and the generated Godot catalog in one go.
//   node extensions/weapons/tools/validate.mjs
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { validateCatalog } from '../schema.js';
import { SLOT_SOCKETS } from '../three-models.js';
import { PATHS, readSources, render, validateGodotCatalog } from './godot-catalog.mjs';

const { catalog, validation } = readSources();
const problems = [...validateCatalog(catalog).errors];
const exportDir = resolve(PATHS.validation, '..');
for (const weapon of catalog.weapons) {
  for (const file of [weapon.model.lod0, weapon.model.lod1]) {
    if (!existsSync(resolve(exportDir, file))) problems.push(`missing export/weapons/${file}`);
  }
  const report = validation?.assets?.[weapon.id];
  if (!report) { problems.push(`${weapon.id}: no entry in export/weapons/validation.json`); continue; }
  const has = name => report.markers.includes(`attach_${name}`);
  const need = ['grip_primary', 'holster'];
  if (weapon.hands === 2 || weapon.animClass === 'pistol') need.push('grip_support');
  if (weapon.firearm) need.push('muzzle', 'sight_rear', 'sight_front', 'mechanism');
  if (weapon.firearm && weapon.animClass !== 'pistol') need.push('stock');
  if (weapon.firearm?.feed === 'magazine') need.push('magazine_well', 'magazine_insert');
  if (weapon.melee) need.push('contact_base', 'contact_tip');
  for (const name of need) if (!has(name)) problems.push(`${weapon.id}: no attach_${name} (W1 section 3.6)`);
  if (weapon.firearm?.feed === 'magazine' && !report.parts.includes('part_magazine')) problems.push(`${weapon.id}: no part_magazine`);
  for (const slot of Object.keys(weapon.slots ?? {})) {
    const socket = SLOT_SOCKETS[slot];
    if (socket && !has(socket)) problems.push(`${weapon.id}: offers ${slot} parts but has no attach_${socket}`);
  }
  const length = report.bounds?.length;
  if (length && Math.abs(length - weapon.dimensions.length) / weapon.dimensions.length > 0.08) {
    problems.push(`${weapon.id}: model length ${length} m differs from the catalog ${weapon.dimensions.length} m by more than 8 %`);
  }
}
for (const attachment of catalog.attachments) {
  if (!validation?.attachments?.[attachment.id]) problems.push(`attachment ${attachment.id}: not in attachments.glb`);
}
problems.push(...validateGodotCatalog(JSON.parse(render())));
const committed = existsSync(PATHS.output) ? readFileSync(PATHS.output, 'utf8').replace(/\r\n/g, '\n') : '';
if (committed !== render()) problems.push('godot weapons.catalog.json is stale (run tools/godot-catalog.mjs)');
if (problems.length) {
  console.error(`${problems.length} weapon library problem(s):\n- ${problems.join('\n- ')}`);
  process.exit(1);
}
console.log(`Weapon library OK: ${catalog.weapons.length} weapons, ${catalog.attachments.length} attachments.`);
