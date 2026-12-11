// Small synthetic GLBs for the kit tests, built in-test with gltf-transform (no binary fixtures in the repo).
import { Document, NodeIO } from '@gltf-transform/core';

/** UV sphere (ellipsoid with radii r) centred on the origin: positions, normals, uvs, indices. */
export function sphere(rows = 24, cols = 32, r = [1, 1, 1]) {
  const positions = [], normals = [], uvs = [], indices = [];
  for (let i = 0; i <= rows; i++) for (let j = 0; j <= cols; j++) {
    const v = i / rows, u = j / cols, theta = v * Math.PI, phi = u * Math.PI * 2;
    const n = [Math.sin(theta) * Math.cos(phi), Math.cos(theta), Math.sin(theta) * Math.sin(phi)];
    positions.push(n[0] * r[0], n[1] * r[1], n[2] * r[2]); normals.push(...n); uvs.push(u, v);
  }
  for (let i = 0; i < rows; i++) for (let j = 0; j < cols; j++) {
    const a = i * (cols + 1) + j, b = a + cols + 1;
    indices.push(a, b, a + 1, a + 1, b, b + 1);
  }
  return { positions: new Float32Array(positions), normals: new Float32Array(normals), uvs: new Float32Array(uvs), indices: new Uint32Array(indices) };
}

/** Axis-aligned box with split normals per face (hard edges): 24 vertices, 12 triangles. */
export function box([sx, sy, sz] = [1, 1, 1]) {
  const positions = [], normals = [], uvs = [], indices = [];
  const faces = [[[1, 0, 0], [0, 1, 0], [0, 0, 1]], [[-1, 0, 0], [0, 1, 0], [0, 0, -1]], [[0, 1, 0], [0, 0, 1], [1, 0, 0]],
    [[0, -1, 0], [0, 0, 1], [-1, 0, 0]], [[0, 0, 1], [0, 1, 0], [-1, 0, 0]], [[0, 0, -1], [0, 1, 0], [1, 0, 0]]];
  for (const [n, u, v] of faces) {
    const base = positions.length / 3;
    for (const [a, b] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) {
      positions.push((n[0] + u[0] * a + v[0] * b) * sx / 2, (n[1] + u[1] * a + v[1] * b) * sy / 2, (n[2] + u[2] * a + v[2] * b) * sz / 2);
      normals.push(...n); uvs.push((a + 1) / 2, (b + 1) / 2);
    }
    indices.push(base, base + 1, base + 2, base, base + 2, base + 3);
  }
  // make the winding follow the normal
  for (let t = 0; t < indices.length; t += 3) {
    const [a, b, c] = [indices[t], indices[t + 1], indices[t + 2]].map(i => positions.slice(i * 3, i * 3 + 3));
    const e1 = b.map((x, k) => x - a[k]), e2 = c.map((x, k) => x - a[k]);
    const cr = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]];
    const n = normals.slice(indices[t] * 3, indices[t] * 3 + 3);
    if (cr[0] * n[0] + cr[1] * n[1] + cr[2] * n[2] < 0) [indices[t + 1], indices[t + 2]] = [indices[t + 2], indices[t + 1]];
  }
  return { positions: new Float32Array(positions), normals: new Float32Array(normals), uvs: new Float32Array(uvs), indices: new Uint32Array(indices) };
}

function meshOf(doc, buffer, name, geometry, material) {
  const acc = (type, array) => doc.createAccessor().setType(type).setArray(array).setBuffer(buffer);
  const prim = doc.createPrimitive().setIndices(acc('SCALAR', geometry.indices)).setAttribute('POSITION', acc('VEC3', geometry.positions))
    .setAttribute('NORMAL', acc('VEC3', geometry.normals)).setAttribute('TEXCOORD_0', acc('VEC2', geometry.uvs)).setMaterial(material);
  return doc.createMesh(name).addPrimitive(prim);
}

/**
 * A toy car with the names the vehicle contract uses:
 *   Car
 *   ├─ Body            (Paint, big ellipsoid)
 *   ├─ Door_FL         (pivot; child Door_FL_Mesh, Paint)
 *   ├─ Lamp_Head_L     (emissive Lamp_LED_White)
 *   ├─ Trim_A/B/C      (Trim), Trim_D (Chrome): static, mergeable
 *   ├─ Spoiler         (Paint, static leaf: must never be merged)
 *   ├─ Interior        (Interior_Fabric, inside the body)
 *   ├─ Antenna         (tall thin box above the roof: defines the top of the bounds)
 *   ├─ Grille          (optional: flat-shaded triangle soup, Trim; resists the attribute-aware simplifier)
 *   └─ Marker          (optional: __marker material, far behind the car; helper geometry)
 */
/** A flat-shaded ellipsoid as a triangle soup (every corner split): the attribute-aware simplifier barely reduces it. */
export function flatSoup(r = [0.3, 0.2, 0.1]) {
  const s = sphere(16, 24, r);
  const P = [], N = [], U = [], I = [];
  for (let t = 0; t < s.indices.length; t += 3) {
    const v = [s.indices[t], s.indices[t + 1], s.indices[t + 2]];
    const p = v.map(i => [s.positions[i * 3], s.positions[i * 3 + 1], s.positions[i * 3 + 2]]);
    const e1 = p[1].map((x, k) => x - p[0][k]), e2 = p[2].map((x, k) => x - p[0][k]);
    let n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]];
    if (Math.hypot(...n) < 1e-12) n = p[0]; // degenerate pole triangle: point outward
    const l = Math.hypot(...n) || 1;
    for (let k = 0; k < 3; k++) { P.push(...p[k]); N.push(n[0] / l, n[1] / l, n[2] / l); U.push(s.uvs[v[k] * 2], s.uvs[v[k] * 2 + 1]); I.push(I.length); }
  }
  return { positions: new Float32Array(P), normals: new Float32Array(N), uvs: new Float32Array(U), indices: new Uint32Array(I) };
}

export function toyCar({ antenna = true, grille = false, marker = false } = {}) {
  const doc = new Document();
  const buffer = doc.createBuffer();
  const mat = (name, color, extra = m => m) => extra(doc.createMaterial(name).setBaseColorFactor([...color, 1]));
  const paint = mat('Paint', [0.1, 0.25, 0.5]);
  const trim = mat('Trim', [0.05, 0.05, 0.05]);
  const chrome = mat('Chrome', [0.8, 0.8, 0.8], m => m.setMetallicFactor(1));
  const led = mat('Lamp_LED_White', [1, 1, 1], m => m.setEmissiveFactor([1, 1, 1]));
  const fabric = mat('Interior_Fabric', [0.3, 0.2, 0.1]);
  const node = (name, mesh, t = [0, 0, 0]) => doc.createNode(name).setTranslation(t).setMesh(mesh ?? null);
  const car = doc.createNode('Car');
  car.addChild(node('Body', meshOf(doc, buffer, 'Body', sphere(40, 56, [0.9, 0.6, 2.2]), paint), [0, 0.7, 0]));
  const door = doc.createNode('Door_FL').setTranslation([-0.85, 0.7, 0.6]);
  door.addChild(node('Door_FL_Mesh', meshOf(doc, buffer, 'Door_FL_Mesh', sphere(24, 32, [0.08, 0.35, 0.55]), paint), [0, 0, -0.5]));
  door.addChild(node('Door_FL_Handle', meshOf(doc, buffer, 'Door_FL_Handle', sphere(8, 12, [0.03, 0.02, 0.08]), chrome), [-0.06, 0.1, -0.8]));
  door.addChild(node('Door_FL_Trim', meshOf(doc, buffer, 'Door_FL_Trim', sphere(8, 12, [0.03, 0.03, 0.3]), chrome), [-0.06, -0.2, -0.5]));
  car.addChild(door);
  car.addChild(node('Lamp_Head_L', meshOf(doc, buffer, 'Lamp_Head_L', sphere(16, 24, [0.15, 0.1, 0.05]), led), [-0.5, 0.75, 2.15]));
  car.addChild(node('Trim_A', meshOf(doc, buffer, 'Trim_A', sphere(12, 16, [0.2, 0.05, 0.05]), trim), [0, 0.3, 2.2]));
  car.addChild(node('Trim_B', meshOf(doc, buffer, 'Trim_B', sphere(12, 16, [0.2, 0.05, 0.05]), trim), [0, 0.3, -2.2]));
  car.addChild(node('Trim_C', meshOf(doc, buffer, 'Trim_C', sphere(12, 16, [0.05, 0.05, 1.5]), trim), [0.9, 0.3, 0]));
  car.addChild(node('Trim_D', meshOf(doc, buffer, 'Trim_D', sphere(12, 16, [0.05, 0.05, 1.5]), chrome), [-0.9, 0.3, 0]));
  car.addChild(node('Spoiler', meshOf(doc, buffer, 'Spoiler', sphere(12, 16, [0.7, 0.04, 0.15]), paint), [0, 1.25, -1.9]));
  car.addChild(node('Interior', meshOf(doc, buffer, 'Interior', sphere(20, 28, [0.6, 0.35, 1.2]), fabric), [0, 0.75, 0]));
  if (antenna) car.addChild(node('Antenna', meshOf(doc, buffer, 'Antenna', box([0.02, 1.6, 0.02]), chrome), [0.3, 2.0, -1.0]));
  if (grille) car.addChild(node('Grille', meshOf(doc, buffer, 'Grille', flatSoup(), trim), [0, 0.5, 2.3]));
  // a helper volume the game never draws, sticking far out (carkit's cargo marker)
  if (marker) car.addChild(node('Marker', meshOf(doc, buffer, 'Marker', box([0.5, 0.5, 0.5]), mat('__marker', [1, 0, 1])), [0, 0.5, -4]));
  doc.createScene('Scene').addChild(car);
  return doc;
}

/**
 * A boxy shell with a door shut line: side panels at x = +-0.9 split into front / rear doors with a 4 cm gap at z = 0,
 * roof, floor, nose and tail, and a cabin (Interior) behind the gap. LOD0 shows the cabin through the shut lines; a
 * level that drops the cabin shows the background there.
 */
export function slitVan() {
  const doc = new Document();
  const buffer = doc.createBuffer();
  const paint = doc.createMaterial('Paint').setBaseColorFactor([0.1, 0.25, 0.5, 1]);
  const trim = doc.createMaterial('Trim_Black').setBaseColorFactor([0.02, 0.02, 0.02, 1]);
  const fabric = doc.createMaterial('Interior_Fabric').setBaseColorFactor([0.3, 0.2, 0.1, 1]);
  const van = doc.createNode('Van');
  const part = (name, size, at, material) => van.addChild(doc.createNode(name).setTranslation(at).setMesh(meshOf(doc, buffer, name, box(size), material)));
  for (const [side, x] of [['L', -0.9], ['R', 0.9]]) {
    part(`Door_F${side}`, [0.04, 1.0, 1.48], [x, 0.8, 0.76], paint);
    part(`Door_R${side}`, [0.04, 1.0, 1.48], [x, 0.8, -0.76], paint);
  }
  part('Roof', [1.84, 0.04, 3.6], [0, 1.32, 0], paint);
  part('Floor', [1.84, 0.04, 3.6], [0, 0.28, 0], trim);
  part('Nose', [1.84, 1.08, 0.04], [0, 0.8, 1.52], paint);
  part('Tail', [1.84, 1.08, 0.04], [0, 0.8, -1.52], paint);
  van.addChild(doc.createNode('Interior').setTranslation([0, 0.8, 0]).setMesh(meshOf(doc, buffer, 'Interior', sphere(20, 28, [0.8, 0.49, 1.45]), fabric)));
  doc.createScene('Scene').addChild(van);
  return doc;
}

export async function writeGlb(doc, path) {
  await new NodeIO().write(path, doc);
  return path;
}
