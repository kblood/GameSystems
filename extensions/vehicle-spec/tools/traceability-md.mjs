// Renders extensions/vehicle-spec/traceability.json as docs/vehicle_requirements_traceability.md.
//   node extensions/vehicle-spec/tools/traceability-md.mjs [out.md]
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const home = fileURLToPath(new URL('..', import.meta.url));
const trace = JSON.parse(readFileSync(home + 'traceability.json', 'utf8'));
const classes = ['car', 'motorcycle', 'bicycle', 'boat', 'helicopter', 'plane', 'bus', 'rail'];
const out = process.argv[2] ?? fileURLToPath(new URL('../../../docs/vehicle_requirements_traceability.md', import.meta.url));

const lines = [];
lines.push('# Vehicle requirements traceability', '');
lines.push(`Generated from \`extensions/vehicle-spec/traceability.json\` by \`extensions/vehicle-spec/tools/traceability-md.mjs\`. Do not edit by hand. Source: ${trace.source}.`, '');
lines.push('Every requirement of the direction plan section 2 maps to at least one field for every one of the eight classes, or to an explicit n/a with a reason. `webxr-demo/tests/vehicle-spec.test.js` resolves each reference against the schemas, data tables and dynamics interface, so a renamed field breaks the gate.', '');
lines.push('A reference is `<doc>:<path>`:', '');
for (const [doc, text] of Object.entries(trace.refs)) lines.push(`- \`${doc}:\` ${text}`);
lines.push('', '## Summary (number of fields, or n/a)', '');
lines.push(`| id | requirement | ${classes.join(' | ')} |`, `|---|---|${classes.map(() => '---').join('|')}|`);
let cells = 0, na = 0;
for (const row of trace.requirements) {
  const cols = classes.map(c => { cells++; const cell = row.classes[c]; if (Array.isArray(cell)) return String(cell.length); na++; return 'n/a'; });
  lines.push(`| ${row.id} | ${row.text} (${row.source}) | ${cols.join(' | ')} |`);
}
lines.push('', `${trace.requirements.length} requirements x ${classes.length} classes = ${cells} cells; ${cells - na} map to fields and ${na} are n/a with a reason (listed below).`, '', '## Detail', '');
for (const row of trace.requirements) {
  lines.push(`### ${row.id} ${row.text}`, '');
  const groups = new Map();
  for (const c of classes) {
    const cell = row.classes[c];
    const key = Array.isArray(cell) ? cell.join(', ') : `n/a: ${cell.na}`;
    groups.set(key, [...(groups.get(key) ?? []), c]);
  }
  for (const [key, list] of groups) lines.push(`- **${list.join(', ')}**: ${key.startsWith('n/a') ? key : key.split(', ').map(r => `\`${r}\``).join(', ')}`);
  lines.push('');
}
writeFileSync(out, lines.join('\n'));
console.log(`wrote ${out}`);
