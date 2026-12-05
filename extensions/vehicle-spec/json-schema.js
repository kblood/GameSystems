// A small, dependency-free JSON Schema validator for the vehicle specs. It implements the draft 2020-12 subset the schemas
// in ./schemas use, so the same .schema.json files also work unchanged with ajv or Python jsonschema in the Blender tools.
//
// Supported: $id, $ref (by id, "#/$defs/x" or "id#/$defs/x"), $defs, type, enum, const, properties, required,
// additionalProperties, patternProperties, propertyNames, items, prefixItems, minItems, maxItems, uniqueItems, minimum,
// maximum, exclusiveMinimum, exclusiveMaximum, minLength, maxLength, pattern, minProperties, maxProperties, allOf, anyOf,
// oneOf, not, if/then/else. Annotation keywords (title, description, default, examples, $comment, format) are ignored.
// An unknown validation keyword throws when the validator is built, so a typo in a schema cannot pass silently.

const ANNOTATIONS = new Set(['$schema', '$id', '$defs', '$comment', 'title', 'description', 'default', 'examples', 'format',
  'deprecated', 'readOnly']);
const KEYWORDS = new Set([...ANNOTATIONS, '$ref', 'type', 'enum', 'const', 'properties', 'required', 'additionalProperties',
  'patternProperties', 'propertyNames', 'items', 'prefixItems', 'minItems', 'maxItems', 'uniqueItems', 'minimum', 'maximum',
  'exclusiveMinimum', 'exclusiveMaximum', 'minLength', 'maxLength', 'pattern', 'minProperties', 'maxProperties', 'allOf',
  'anyOf', 'oneOf', 'not', 'if', 'then', 'else']);

const typeOf = value => value === null ? 'null' : Array.isArray(value) ? 'array' : typeof value;
const isType = (value, type) => type === 'integer' ? Number.isInteger(value) :
  type === 'number' ? typeof value === 'number' && Number.isFinite(value) : typeOf(value) === type;

function equal(a, b) {
  if (a === b) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || !a || !b) return false;
  if (Array.isArray(a) !== Array.isArray(b)) return false;
  const ka = Object.keys(a), kb = Object.keys(b);
  return ka.length === kb.length && ka.every(k => Object.hasOwn(b, k) && equal(a[k], b[k]));
}

function check(schema, path) {
  if (typeof schema === 'boolean') return;
  if (!schema || typeof schema !== 'object' || Array.isArray(schema)) throw new TypeError(`Schema at ${path} must be an object`);
  for (const key of Object.keys(schema)) if (!KEYWORDS.has(key)) throw new RangeError(`Unsupported schema keyword "${key}" at ${path}`);
  for (const key of ['properties', 'patternProperties', '$defs']) {
    for (const [name, child] of Object.entries(schema[key] ?? {})) check(child, `${path}/${key}/${name}`);
  }
  for (const key of ['items', 'additionalProperties', 'propertyNames', 'not', 'if', 'then', 'else']) {
    if (schema[key] !== undefined) check(schema[key], `${path}/${key}`);
  }
  for (const key of ['allOf', 'anyOf', 'oneOf', 'prefixItems']) {
    (schema[key] ?? []).forEach((child, i) => check(child, `${path}/${key}/${i}`));
  }
}

function pointer(root, fragment) {
  let node = root;
  for (const raw of fragment.split('/').slice(1)) {
    const key = raw.replaceAll('~1', '/').replaceAll('~0', '~');
    if (node === undefined || node === null || typeof node !== 'object') return undefined;
    node = node[key];
  }
  return node;
}

/**
 * Build a validator over a set of schemas that reference each other by `$id`.
 * @param {object[]} schemas every schema document (each needs a unique `$id`)
 * @returns {{ validate(id: string, data: unknown): { ok: boolean, errors: { path: string, message: string }[] }, ids: string[] }}
 */
export function createSchemaValidator(schemas) {
  const byId = new Map();
  for (const schema of schemas) {
    if (typeof schema?.$id !== 'string') throw new TypeError('Every schema needs a string $id');
    if (byId.has(schema.$id)) throw new Error(`Duplicate schema id ${schema.$id}`);
    check(schema, schema.$id);
    byId.set(schema.$id, schema);
  }
  const patterns = new Map();
  const regex = source => {
    let re = patterns.get(source);
    if (!re) patterns.set(source, re = new RegExp(source, 'u'));
    return re;
  };

  function resolve(ref, base) {
    const [idPart, fragment = ''] = ref.split('#');
    const root = idPart ? byId.get(idPart) : base.root;
    if (!root) throw new Error(`Unresolved $ref ${ref}`);
    const target = fragment ? pointer(root, fragment) : root;
    if (target === undefined) throw new Error(`Unresolved $ref ${ref}`);
    return { schema: target, root };
  }

  function run(schema, data, path, ctx, errors) {
    if (schema === true || schema === undefined) return;
    if (schema === false) { errors.push({ path, message: 'is not allowed' }); return; }
    const fail = message => errors.push({ path, message });

    if (schema.$ref !== undefined) {
      const target = resolve(schema.$ref, ctx);
      run(target.schema, data, path, { root: target.root }, errors);
    }
    if (schema.type !== undefined) {
      const types = Array.isArray(schema.type) ? schema.type : [schema.type];
      if (!types.some(type => isType(data, type))) { fail(`must be ${types.join(' or ')}, got ${typeOf(data)}`); return; }
    }
    if (schema.const !== undefined && !equal(schema.const, data)) fail(`must equal ${JSON.stringify(schema.const)}`);
    if (schema.enum !== undefined && !schema.enum.some(v => equal(v, data))) fail(`must be one of ${JSON.stringify(schema.enum)}`);

    if (typeof data === 'number') {
      if (schema.minimum !== undefined && data < schema.minimum) fail(`must be >= ${schema.minimum}`);
      if (schema.maximum !== undefined && data > schema.maximum) fail(`must be <= ${schema.maximum}`);
      if (schema.exclusiveMinimum !== undefined && data <= schema.exclusiveMinimum) fail(`must be > ${schema.exclusiveMinimum}`);
      if (schema.exclusiveMaximum !== undefined && data >= schema.exclusiveMaximum) fail(`must be < ${schema.exclusiveMaximum}`);
    }
    if (typeof data === 'string') {
      if (schema.minLength !== undefined && data.length < schema.minLength) fail(`must have at least ${schema.minLength} characters`);
      if (schema.maxLength !== undefined && data.length > schema.maxLength) fail(`must have at most ${schema.maxLength} characters`);
      if (schema.pattern !== undefined && !regex(schema.pattern).test(data)) fail(`must match ${schema.pattern}`);
    }
    if (Array.isArray(data)) {
      if (schema.minItems !== undefined && data.length < schema.minItems) fail(`must have at least ${schema.minItems} items`);
      if (schema.maxItems !== undefined && data.length > schema.maxItems) fail(`must have at most ${schema.maxItems} items`);
      if (schema.uniqueItems && data.some((v, i) => data.findIndex(w => equal(v, w)) !== i)) fail('items must be unique');
      const prefix = schema.prefixItems ?? [];
      data.forEach((item, i) => {
        if (i < prefix.length) run(prefix[i], item, `${path}/${i}`, ctx, errors);
        else if (schema.items !== undefined) run(schema.items, item, `${path}/${i}`, ctx, errors);
      });
    }
    if (typeOf(data) === 'object') {
      const keys = Object.keys(data);
      if (schema.minProperties !== undefined && keys.length < schema.minProperties) fail(`must have at least ${schema.minProperties} properties`);
      if (schema.maxProperties !== undefined && keys.length > schema.maxProperties) fail(`must have at most ${schema.maxProperties} properties`);
      for (const name of schema.required ?? []) if (!Object.hasOwn(data, name)) errors.push({ path: `${path}/${name}`, message: 'is required' });
      for (const key of keys) {
        const child = `${path}/${key}`;
        let matched = false;
        if (schema.properties && Object.hasOwn(schema.properties, key)) {
          matched = true; run(schema.properties[key], data[key], child, ctx, errors);
        }
        for (const [source, sub] of Object.entries(schema.patternProperties ?? {})) {
          if (regex(source).test(key)) { matched = true; run(sub, data[key], child, ctx, errors); }
        }
        if (!matched && schema.additionalProperties !== undefined) {
          if (schema.additionalProperties === false) errors.push({ path: child, message: 'is not an allowed property' });
          else run(schema.additionalProperties, data[key], child, ctx, errors);
        }
        if (schema.propertyNames !== undefined) {
          const sub = [];
          run(schema.propertyNames, key, child, ctx, sub);
          if (sub.length) errors.push({ path: child, message: `has an invalid name: ${sub[0].message}` });
        }
      }
    }

    for (const sub of schema.allOf ?? []) run(sub, data, path, ctx, errors);
    if (schema.anyOf || schema.oneOf) {
      for (const [key, list] of [['anyOf', schema.anyOf], ['oneOf', schema.oneOf]]) {
        if (!list) continue;
        const attempts = list.map(sub => { const e = []; run(sub, data, path, ctx, e); return e; });
        const passed = attempts.filter(e => !e.length).length;
        if (passed === 0) {
          const best = attempts.reduce((a, b) => b.length < a.length ? b : a);
          fail(`matches none of the ${key} alternatives`);
          errors.push(...best);
        } else if (key === 'oneOf' && passed > 1) fail('matches more than one of the oneOf alternatives');
      }
    }
    if (schema.not !== undefined) {
      const e = [];
      run(schema.not, data, path, ctx, e);
      if (!e.length) fail('must not match the "not" schema');
    }
    if (schema.if !== undefined) {
      const e = [];
      run(schema.if, data, path, ctx, e);
      if (!e.length) { if (schema.then !== undefined) run(schema.then, data, path, ctx, errors); }
      else if (schema.else !== undefined) run(schema.else, data, path, ctx, errors);
    }
  }

  return {
    ids: [...byId.keys()],
    validate(id, data) {
      const root = byId.get(id);
      if (!root) throw new Error(`Unknown schema ${id}`);
      const errors = [];
      run(root, data, '', { root }, errors);
      return { ok: errors.length === 0, errors };
    },
    schema: id => byId.get(id),
  };
}
