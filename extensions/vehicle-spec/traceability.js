// Resolves the field references of traceability.json. A reference is "<doc>:<path>"; the doc names where to look, the path is
// dot separated and "*" stands for any key or array item. Every cell of every class must resolve, so renaming a field in a
// schema or data table breaks the traceability gate until the table is updated.
import { SCHEMAS } from './schemas.js';
import { CLASSES, MODIFIERS } from './data.js';
import { SCHEMA_IDS } from './validate.js';
import { componentsFor } from './components.js';
import { interfaceFor } from './interface.js';

const byId = new Map(SCHEMAS.map(s => [s.$id, s]));
const DOC_SCHEMAS = { platform: 'platform', vehicle: 'vehicle', seats: 'seats', build: 'build', modifiers: 'modifiers', components: 'components' };
export const REF_DOCS = Object.freeze(['platform', 'vehicle', 'seats', 'build', 'modifiers', 'components', 'component', 'param', 'dynamics', 'class', 'iface', 'pose']);

function deref(node, home) {
  let guard = 0;
  while (node && node.$ref && guard++ < 20) {
    const [id, pointer = ''] = node.$ref.split('#');
    const doc = id ? byId.get(id) : home;
    if (!doc) return { node: null, home };
    home = doc;
    node = pointer.split('/').filter(Boolean).reduce((n, key) => n?.[key], doc);
  }
  return { node, home };
}

/** Child schema nodes for one path segment. */
function children(node, home, segment) {
  const out = [];
  const visit = (n, h) => {
    const { node: d, home: dh } = deref(n, h);
    if (!d || typeof d !== 'object') return;
    for (const key of ['allOf', 'oneOf', 'anyOf']) for (const branch of d[key] ?? []) visit(branch, dh);
    if (Array.isArray(d.type) || d.type === 'array' || d.items) {
      if (d.items) { if (segment === '*') out.push({ node: d.items, home: dh }); else visit(d.items, dh); }
      return;
    }
    if (segment === '*') {
      for (const child of Object.values(d.properties ?? {})) out.push({ node: child, home: dh });
      if (d.additionalProperties && typeof d.additionalProperties === 'object') out.push({ node: d.additionalProperties, home: dh });
      for (const child of Object.values(d.patternProperties ?? {})) out.push({ node: child, home: dh });
    } else {
      if (d.properties?.[segment]) out.push({ node: d.properties[segment], home: dh });
      for (const [pattern, child] of Object.entries(d.patternProperties ?? {})) if (new RegExp(pattern).test(segment)) out.push({ node: child, home: dh });
      if (!d.properties?.[segment] && d.additionalProperties && typeof d.additionalProperties === 'object' && d.propertyNames === undefined) out.push({ node: d.additionalProperties, home: dh });
    }
  };
  visit(node, home);
  return out;
}

function schemaHas(kind, path, cls) {
  const home = byId.get(SCHEMA_IDS[DOC_SCHEMAS[kind]]);
  let frontier = [{ node: home, home }];
  const segments = path.split('.');
  for (let i = 0; i < segments.length; i++) {
    const segment = segments[i];
    const next = [];
    for (const f of frontier) {
      // a platform's package is class specific (its $defs/pkg_<class>)
      if (kind === 'platform' && segment === 'package' && f.node === home) { const pkg = home.$defs?.[`pkg_${cls}`]; if (pkg) next.push({ node: pkg, home }); continue; }
      next.push(...children(f.node, f.home, segment));
    }
    if (!next.length) return false;
    frontier = next;
  }
  return true;
}

function dataHas(root, path) {
  let frontier = [root];
  for (const segment of path.split('.')) {
    const next = [];
    for (const n of frontier) {
      if (n === null || typeof n !== 'object') continue;
      if (segment === '*') next.push(...Object.values(n));
      else if (Object.hasOwn(n, segment)) next.push(n[segment]);
    }
    if (!next.length) return false;
    frontier = next;
  }
  return true;
}

/** Does this reference exist for the class? */
export function refResolves(ref, cls) {
  const colon = ref.indexOf(':');
  if (colon < 0) return false;
  const doc = ref.slice(0, colon), path = ref.slice(colon + 1);
  const info = CLASSES.classes[cls];
  if (!info || !path) return false;
  switch (doc) {
    case 'platform': case 'vehicle': case 'seats': case 'build': case 'modifiers': case 'components': return schemaHas(doc, path, cls);
    case 'component': return componentsFor(cls).some(c => c.id === path);
    case 'param': return Object.hasOwn(MODIFIERS[cls].params, path);
    case 'dynamics': return Object.hasOwn(byId.get(SCHEMA_IDS.dynamics).$defs[info.dynamicsDef].properties, path);
    case 'class': return dataHas(info, path);
    case 'iface': return interfaceFor(cls).methods.includes(path) || interfaceFor(cls).events.includes(path);
    case 'pose': return info.seatPoses.includes(path);
    default: return false;
  }
}

/** Every unresolved reference of a traceability document: [{ requirement, class, ref }]. */
export function unresolvedRefs(trace) {
  const out = [];
  for (const row of trace.requirements) {
    for (const cls of Object.keys(CLASSES.classes)) {
      const cell = row.classes?.[cls];
      if (!Array.isArray(cell)) continue;
      for (const ref of cell) if (!refResolves(ref, cls)) out.push({ requirement: row.id, class: cls, ref });
    }
  }
  return out;
}
