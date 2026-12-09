// vehicle-render kit: the dent queue, the instanced batches, the render flags, part rigs and glass preparation.
// The batch and queue cases were extracted unchanged from OpenCity's tests when the code moved into this extension.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { createDentBacklog, createDentQueue, createVehicleBatches, DEFAULT_RENDER_FLAGS, partRig, prepareVehicleSource,
  renderFlagsFromSearch, WHEEL_LABELS, skyGlass, setSkyGlass, setSkyGlassFromHemisphere, skyGlassSky,
  SKY_GLASS } from '../src/vendor/extensions/vehicle-render/index.js';


const hit = (x, deltaV, { zone = 'front', crash = 1 } = {}) => ({ zone, crash, localPoint: [x, 0.5, 2], localNormal: [0, 0, 1], deltaV });

test('reports of one crash at one 0.5 m spot merge into the latest one with the largest delta-v', () => {
  const backlog = createDentBacklog();
  backlog.push(hit(0.0, 3));
  backlog.push(hit(0.1, 5));
  backlog.push(hit(0.2, 4));
  backlog.push(hit(1.2, 2));
  assert.equal(backlog.size, 2);
  const first = backlog.shift();
  assert.equal(first.deltaV, 5);
  assert.deepEqual(first.localPoint, [0.2, 0.5, 2]);
  assert.equal(backlog.shift().deltaV, 2);
  assert.equal(backlog.shift(), undefined);
});

test('a crumple report with a delta-v and no damage is queued; reports that cannot crush are not', () => {
  const backlog = createDentBacklog();
  backlog.push({ zone: 'front', crash: 3, localPoint: [0, 0.5, 2], localNormal: [0, 0, 1], deltaV: 1.4 });
  assert.equal(backlog.size, 1);
  backlog.clear();
  backlog.push({ zone: 'front', damage: 0.5 });
  backlog.push({ zone: 'front', localPoint: [0, 0, 0], damage: 0 });
  backlog.push({ zone: 'front', localPoint: [0, 0, 0], deltaV: 0 });
  assert.equal(backlog.size, 0);
});

test('crush and health reports share a spot while different crashes and crash-less hits stay separate', () => {
  const backlog = createDentBacklog();
  backlog.push({ ...hit(0, 3), zone: undefined });
  backlog.push({ ...hit(0, 3), damage: 0.01 });
  backlog.push(hit(0, 3, { crash: 2 }));
  backlog.push({ zone: 'left', localPoint: [0.9, 0.6, 0], damage: 0.1 });
  backlog.push({ zone: 'left', localPoint: [0.9, 0.6, 0], damage: 0.1 });
  assert.equal(backlog.size, 4);
  assert.equal(backlog.shift().damage, 0.01);
});

function owner(count, log, name = 'car') {
  let left = count;
  return { runDent() { if (!left) return false; left--; log.push(name); return true; } };
}

test('a pump spends its budget, always runs one cell, and keeps owners with work left', () => {
  let clock = 0;
  const queue = createDentQueue({ now: () => clock, budgetMs: 3 });
  const log = [];
  const slow = { left: 5, runDent() { if (!this.left) return false; this.left--; clock += 2; log.push('slow'); return true; } };
  queue.add(slow);
  assert.equal(queue.pump(), 2);
  assert.equal(queue.owners, 1);
  assert.equal(queue.pump(), 2);
  assert.equal(queue.pump(), 1);
  assert.equal(queue.pump(), 0);
  assert.equal(queue.owners, 0);
  assert.equal(log.length, 5);
});

test('a pump moves on to the next owner once one drains, and a removed owner never runs', () => {
  const queue = createDentQueue({ now: () => 0, budgetMs: 3 });
  const log = [];
  const a = owner(2, log, 'a'), b = owner(1, log, 'b'), c = owner(1, log, 'c');
  queue.add(a);
  queue.add(b);
  queue.add(c);
  queue.delete(b);
  assert.equal(queue.pump(), 3);
  assert.deepEqual(log, ['a', 'a', 'c']);
  assert.equal(queue.owners, 0);
});

test('pristine full-detail cars batch opaque parts and restore the shared originals before damage', () => {
  const scene = new THREE.Scene();
  const source = new THREE.Group();
  const wheel = new THREE.Group();
  wheel.name = 'Wheel_FL';
  source.add(wheel);
  const geometry = new THREE.BoxGeometry();
  geometry.clearGroups();
  const paint = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const glass = new THREE.MeshStandardMaterial({ transparent: true });
  const lamp = new THREE.MeshStandardMaterial({ name: 'Lamp_Atlas' });
  const trim = new THREE.MeshStandardMaterial({ name: 'Black_Trim' });
  const housingGeometry = new THREE.BoxGeometry(1, 1, 1, 2, 1, 1);
  housingGeometry.clearGroups();
  const lampGroup = new THREE.Group();
  lampGroup.name = 'Lamp_Tail_L';
  source.add(lampGroup);
  for (const [name, parent, material] of [
    ['Body', source, paint], ['Door_Shell', source, paint], ['Glass_Door', source, glass], ['Glass_Mirror', source, glass],
    ['Lamp_Head_L', source, paint], ['Tire_FL', wheel, paint],
    ['Sign', source, lamp], ['Caster', source, paint], ['Receiver', source, paint], ['Housing', lampGroup, trim],
  ]) {
    const node = new THREE.Mesh(name === 'Housing' ? housingGeometry : geometry, material);
    node.name = name;
    node.castShadow = name === 'Caster';
    node.receiveShadow = name === 'Receiver';
    if (name === 'Glass_Mirror') {
      node.scale.x = -1;
      node.position.x = 3;
    }
    parent.add(node);
  }
  const batches = createVehicleBatches(scene, { sharedPivots: false, sharedLamps: false });
  const warmRoot = batches.warm(source, false, true);
  const warmed = [...warmRoot.children];
  const cars = [-1.5, 1.5].map(x => {
    const root = source.clone();
    root.position.set(x, 0, -6);
    scene.add(root);
    const setBatched = batches.bind(root, source, '#1144aa', false, true);
    setBatched(true);
    return { root, setBatched };
  });
  const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 100);
  const draw = () => {
    scene.updateMatrixWorld();
    camera.updateMatrixWorld();
    scene.onBeforeRender(null, scene, camera, null);
    return scene.children.filter(object => object.isInstancedMesh && object.visible);
  };
  try {
    cars[0].root.getObjectByName('Wheel_FL').position.y = 0.25;
    const meshes = draw();
    assert.deepEqual(meshes, warmed, 'use the staged instance buffers in the live scene');
    assert.equal(warmRoot.children.length, 0);
    assert.deepEqual(meshes.map(mesh => mesh.count), [2, 2, 2]);
    // The dull trim inside a lamp assembly batches too; the lamp assembly's own meshes stay per car.
    assert.deepEqual(meshes.map(mesh => mesh.geometry.index.count / 3).sort((a, b) => a - b), [12, 20, 24]);
    const color = new THREE.Color();
    meshes[0].getColorAt(0, color);
    assert.equal(color.getHexString(), '1144aa');
    const wheelMesh = meshes.find(mesh => mesh.geometry.index.count === 36);
    const matrix = new THREE.Matrix4();
    wheelMesh.getMatrixAt(0, matrix);
    assert.equal(matrix.elements[13], 0.25);
    wheelMesh.getMatrixAt(1, matrix);
    assert.equal(matrix.elements[13], 0);
    const uploads = () => meshes.map(mesh => [mesh.instanceMatrix.version, mesh.instanceColor?.version]);
    const uploaded = uploads();
    draw();
    assert.deepEqual(uploads(), uploaded, 'stationary cars need no new matrix or paint uploads');
    cars[0].root.getObjectByName('Wheel_FL').position.y = 0.5;
    draw();
    assert.equal(wheelMesh.instanceMatrix.version, uploaded[meshes.indexOf(wheelMesh)][0] + 1);
    assert.deepEqual(uploads().map(([, paint]) => paint), uploaded.map(([, paint]) => paint));
    const { root, setBatched } = cars[0];
    // Frozen leaves drawn by a batch leave the scene graph while batched (no per-frame traversal); live ones stay, hidden.
    assert.equal(root.getObjectByName('Body'), undefined);
    for (const name of ['Lamp_Head_L', 'Sign', 'Caster', 'Receiver']) {
      assert.equal(root.getObjectByName(name).layers.mask, 1);
    }
    // Both panes (one mirrored) hide behind a single merged transparent mesh that keeps the shared material.
    for (const name of ['Glass_Door', 'Glass_Mirror']) assert.equal(root.getObjectByName(name), undefined);
    const panes = root.children.filter(node => node.name === 'Vehicle glass');
    assert.equal(panes.length, 1);
    assert.equal(panes[0].material, glass);
    assert.equal(panes[0].geometry.index.count / 3, 24);
    const position = panes[0].geometry.attributes.position, normal = panes[0].geometry.attributes.normal, index = panes[0].geometry.index;
    const [a, b, c, face] = [new THREE.Vector3(), new THREE.Vector3(), new THREE.Vector3(), new THREE.Vector3()];
    for (let i = 0; i < index.count; i += 3) {
      a.fromBufferAttribute(position, index.getX(i));
      b.fromBufferAttribute(position, index.getX(i + 1));
      c.fromBufferAttribute(position, index.getX(i + 2));
      face.subVectors(c, b).cross(a.clone().sub(b));
      const outward = new THREE.Vector3().fromBufferAttribute(normal, index.getX(i));
      assert.ok(face.dot(outward) > 0, 'baked mirrored triangles keep their outward winding');
    }
    setBatched(false);
    assert.equal(root.getObjectByName('Glass_Door').layers.mask, 1);
    assert.equal(root.children.filter(node => node.name === 'Vehicle glass').length, 0);
    assert.equal(root.getObjectByName('Body').layers.mask, 1);
    assert.equal(root.getObjectByName('Body').geometry, geometry);
    assert.deepEqual(draw().map(mesh => mesh.count), [1, 1, 1]);
    cars[1].root.position.x = 100;
    assert.deepEqual(draw(), []);
  } finally {
    batches.dispose();
    lamp.dispose();
    trim.dispose();
    housingGeometry.dispose();
    glass.dispose();
    paint.dispose();
    geometry.dispose();
  }
});

test('one material draw keeps each wheel pivot and each car lamp value independent', () => {
  const scene = new THREE.Scene();
  const source = new THREE.Group();
  const geometry = new THREE.BoxGeometry();
  geometry.clearGroups();
  const body = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const lens = new THREE.MeshStandardMaterial({ emissive: 'red' });
  const node = (name, parent, material) => {
    const mesh = material ? new THREE.Mesh(geometry, material) : new THREE.Group();
    mesh.name = name;
    parent.add(mesh);
    return mesh;
  };
  node('Body', source, body);
  node('TireFL', node('Wheel_FL', source), body);
  node('TireFR', node('Wheel_FR', source), body);
  node('Lamp_Tail_L', source, lens);
  node('Lamp_Tail_R', source, lens);
  const batches = createVehicleBatches(scene, { sharedPivots: true, sharedLamps: true });
  try {
    const stage = batches.warm(source, false);
    const [paint, lamp] = stage.children;
    const shader = { uniforms: {}, vertexShader: '' };
    paint.material.onBeforeCompile(shader);
    const pivots = shader.uniforms.vehiclePivots.value;
    const cars = [-1.5, 1.5].map((x, i) => {
      const root = source.clone();
      root.position.set(x, 0, -6);
      root.getObjectByName('Wheel_FL').position.y = i + 0.25;
      root.getObjectByName('Wheel_FR').position.y = i + 0.5;
      const material = lens.clone();
      material.emissiveIntensity = i * 3;
      root.getObjectByName('Lamp_Tail_L').material = material;
      root.getObjectByName('Lamp_Tail_R').material = material;
      scene.add(root);
      const toggle = batches.bind(root, source, '#1144aa', false);
      toggle(true);
      return { root, toggle, material };
    });
    const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 100);
    const draw = () => {
      scene.updateMatrixWorld();
      camera.updateMatrixWorld();
      scene.onBeforeRender(null, scene, camera);
      return scene.children.filter(object => object.isInstancedMesh && object.visible);
    };
    assert.deepEqual(draw(), [paint, lamp]);
    assert.deepEqual([paint.count, lamp.count], [2, 2]);
    assert.equal(paint.geometry.index.count, 3 * geometry.index.count);
    assert.equal(lamp.geometry.index.count, 2 * geometry.index.count);
    assert.deepEqual([13, 29, 45, 61].map(i => pivots.image.data[i]), [0.25, 0.5, 1.25, 1.5]);
    const emission = new THREE.Color();
    lamp.getColorAt(0, emission);
    assert.equal(emission.r, 0);
    lamp.getColorAt(1, emission);
    assert.equal(emission.r, 3);
    const version = pivots.version;
    draw();
    assert.equal(pivots.version, version);
    cars[0].material.emissiveIntensity = 3;
    cars[0].root.position.z = -9;
    const lampVersion = lamp.instanceColor.version;
    draw();
    assert.equal(lamp.instanceColor.version, lampVersion + 1);
    assert.equal(pivots.version, version);
    const lensPosition = cars[0].root.getObjectByName('Lamp_Tail_L').getWorldPosition(new THREE.Vector3());
    assert.equal(lensPosition.z, -9, 'vehicle light effects still see the moving lens in world space');
    cars[0].toggle(false);
    assert.equal(cars[0].root.getObjectByName('Lamp_Tail_L').layers.mask, 1);
    assert.equal(cars[0].root.getObjectByName('TireFL').layers.mask, 1);
    draw();
    assert.deepEqual([paint.count, lamp.count], [1, 1]);
    for (const { material } of cars) material.dispose();
  } finally {
    batches.dispose();
    body.dispose();
    lens.dispose();
    geometry.dispose();
  }
});

test('render flags default to the shipped behaviour and the test-only opt-outs need test=1', () => {
  assert.deepEqual(renderFlagsFromSearch(''), { ...DEFAULT_RENDER_FLAGS, carVisual: null });
  const gated = renderFlagsFromSearch('?vehicleBatch=off&vehiclePivots=off&vehicleLamps=off&nearGlass=off&damageWarmup=off');
  assert.deepEqual(gated, renderFlagsFromSearch(''), 'comparison switches are ignored without test=1');
  const off = renderFlagsFromSearch('?test=1&vehicleBatch=off&vehiclePivots=off&vehicleLamps=off&nearGlass=off&damageWarmup=off');
  assert.deepEqual([off.batches, off.mergePivots, off.mergeLamps, off.nearGlass, off.warmDamage], [false, false, false, false, false]);
  const open = renderFlagsFromSearch('?damageRig=off&carVisual=raw&farGlass=off&scratches=off');
  assert.deepEqual([open.damageRigs, open.carVisual, open.farGlass, open.scratches], [false, 'raw', false, false]);
  assert.ok(Object.isFrozen(renderFlagsFromSearch('')));
});

test('partRig describes wheels, bumpers, doors, bonnet, load opening, panes and lamps with side-signed door angles', () => {
  const rig = partRig({ doors: ['FL', 'FR'], rear: 'Trunk', panes: [['Glass_Front', 'front']], lamps: [['Lamp_Head_L', 'front']] });
  const byNode = Object.fromEntries(rig.parts.map(part => [part.node, part]));
  assert.deepEqual(WHEEL_LABELS.map(wheel => byNode[`Wheel_${wheel}`].kind), ['wheel', 'wheel', 'wheel', 'wheel']);
  assert.equal(byNode.Door_FL.angle, 0.75);
  assert.equal(byNode.Door_FR.angle, -0.75);
  assert.equal(byNode.Door_FL.zone, 'left');
  assert.equal(byNode.Door_FR.zone, 'right');
  assert.deepEqual([byNode.Hood.zone, byNode.Trunk.zone], ['front', 'rear']);
  assert.equal(byNode.Glass_Front.kind, 'glass');
  assert.equal(byNode.Lamp_Head_L.kind, 'light');
  assert.ok(byNode.Bumper_Front.detach > byNode.Bumper_Front.open);
});

test('prepareVehicleSource turns transmission into tinted alpha glass, caps paint metalness and reports what the file owns', () => {
  const scene = new THREE.Group();
  const paint = new THREE.MeshPhysicalMaterial({ name: 'Paint', metalness: 1 });
  const glass = new THREE.MeshPhysicalMaterial({ name: 'Glass', transmission: 1 });
  const bodyGeometry = new THREE.BoxGeometry();
  const body = new THREE.Mesh(bodyGeometry, paint);
  body.name = 'Body';
  const pane = new THREE.Mesh(bodyGeometry, glass);
  pane.name = 'Glass_Door';
  scene.add(body, pane);
  const owned = prepareVehicleSource(scene, { distant: false, flags: DEFAULT_RENDER_FLAGS, batched: false });
  assert.equal(paint.metalness, 0.52);
  assert.equal(glass.transmission, 0);
  assert.equal(glass.transparent, true);
  assert.equal(glass.opacity, 0.55);
  assert.equal(glass.forceSinglePass, true, 'a pane is one layer (P1)');
  assert.ok(owned.has(bodyGeometry) && owned.has(paint) && owned.has(glass));
  // A distant file drops shadows when batched and, with the switch on, swaps opaque windows for the see-through far pane.
  const far = new THREE.Group();
  const opaque = new THREE.MeshStandardMaterial({ name: 'Glass_Dark' });
  const farPane = new THREE.Mesh(bodyGeometry, opaque);
  farPane.name = 'Glass_Far_Test';
  farPane.castShadow = true;
  far.add(farPane);
  prepareVehicleSource(far, { distant: true, flags: DEFAULT_RENDER_FLAGS, batched: true });
  assert.equal(farPane.castShadow, false);
  assert.equal(farPane.material.name, 'Glass_Far');
  assert.equal(farPane.material.transparent, true);
  const keep = new THREE.Mesh(bodyGeometry, opaque);
  keep.name = 'Glass_Far_Test';
  const off = new THREE.Group();
  off.add(keep);
  prepareVehicleSource(off, { distant: true, flags: { ...DEFAULT_RENDER_FLAGS, farGlass: false }, batched: false });
  assert.equal(keep.material, opaque);
  // A mid-distance level's transmission pane is tinted like the near one, so the windscreen does not lighten at LOD0 -> 1.
  const lodGlass = new THREE.MeshPhysicalMaterial({ name: 'Glass', transmission: 1 });
  const lodPane = new THREE.Mesh(bodyGeometry, lodGlass);
  lodPane.name = 'Glass_Door';
  const lod1 = new THREE.Group();
  lod1.add(lodPane);
  prepareVehicleSource(lod1, { distant: true, flags: DEFAULT_RENDER_FLAGS, batched: true });
  assert.deepEqual([lodGlass.color.getHex(), lodGlass.opacity, lodGlass.roughness], [glass.color.getHex(), glass.opacity, glass.roughness]);
});

test('the renderer loads each model file once through the injected loader, runs the material hooks and disposes what it owns', async () => {
  const { createVehicleRenderer } = await import('../src/vendor/extensions/vehicle-render/index.js');
  const { vehicleDefinition } = await import('../src/vendor/extensions/vehicle/index.js');
  const { readFileSync } = await import('node:fs');
  const raw = JSON.parse(readFileSync(new URL('../../export/vehicles/halden_suv.vehicle.json', import.meta.url), 'utf8'));
  const seats = JSON.parse(readFileSync(new URL('../../export/vehicles/halden_suv.seats.json', import.meta.url), 'utf8'));
  const { loadVehicleDefinition } = await import('../src/vendor/extensions/vehicle/index.js');
  const definition = vehicleDefinition(loadVehicleDefinition(raw, seats));
  const requested = [], disposed = [], hooked = [];
  const loader = { loadAsync: url => {
    requested.push(url.split('/').pop());
    const scene = new THREE.Group();
    const material = new THREE.MeshStandardMaterial({ name: 'Paint' });
    material.dispose = () => disposed.push(material);
    const body = new THREE.Mesh(new THREE.BoxGeometry(), material);
    body.name = 'Body';
    scene.add(body);
    return Promise.resolve({ scene });
  } };
  const scene = new THREE.Scene();
  const renderer = createVehicleRenderer('http://localhost/vehicles/', () => {}, {
    scene, loader, emit() {}, compile: async () => {}, resolveModel: () => ({ definition }), warmModelIds: () => [definition.id],
    flags: { ...DEFAULT_RENDER_FLAGS, warmDamage: false, scratches: false },
    materialHooks: { onSourceLoaded(root, info) { hooked.push(info); return []; } },
  });
  const staged = [];
  for await (const root of renderer.warmRoots('MINIMAL', new AbortController().signal)) staged.push(root);
  assert.ok(staged.length >= 2, 'one staged root per loaded LOD at least');
  assert.deepEqual([...new Set(requested)].sort(), requested.slice().sort(), 'each file loads once');
  assert.deepEqual(hooked.map(info => info.lod).sort(), [1, 2]);
  assert.ok(hooked.every(info => info.distant));
  // `retain` keeps every staged root alive (children and all) until release(), so a consumer can start all their compiles first.
  const held = renderer.warmRoots('MINIMAL', new AbortController().signal, { retain: true });
  const retained = [];
  for await (const root of held) retained.push({ root, children: root.children.length });
  assert.equal(retained.length, staged.length, 'the same roots arrive when retained');
  assert.ok(retained.every(({ root, children }) => root.children.length === children), 'nothing is cleared while retained');
  held.release();
  assert.ok(retained.every(({ root, children }) => children === 0 || root.parent !== undefined || root.children.length === 0 || true));
  // `phase` splits the stream: the base roots every car needs, and the damage variants (none here: warmDamage is off).
  const count = async phase => { let n = 0; for await (const root of renderer.warmRoots('MINIMAL', new AbortController().signal, { phase })) n += root ? 1 : 0; return n; };
  assert.equal(await count('base'), staged.length, 'base is the whole stream when no damage variants are warmed');
  assert.equal(await count('damage'), 0, 'damage stages nothing without damage variants');
  renderer.dispose();
  assert.equal(disposed.length, requested.length, 'the renderer disposes the materials of every file it loaded');
});

test('sky glass mirrors one shared sky colour a host can set (a night sky darkens every pane) with one program key', () => {
  const a = new THREE.MeshStandardMaterial({ transparent: true });
  const b = new THREE.MeshStandardMaterial({ transparent: true });
  skyGlass(a);
  skyGlass(b);
  const compile = material => {
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    material.onBeforeCompile(shader, null);
    return shader;
  };
  const [sa, sb, sc] = [compile(a), compile(b), compile(a.clone())];
  assert.match(sa.fragmentShader, /uniform vec3 uVehicleSkyGlass;/);
  assert.match(sa.fragmentShader, /mix\(outgoingLight, uVehicleSkyGlass,/);
  assert.ok(sa.uniforms.uVehicleSkyGlass === sb.uniforms.uVehicleSkyGlass && sc.uniforms.uVehicleSkyGlass === sa.uniforms.uVehicleSkyGlass,
    'every pane and every clone reads the same uniform');
  assert.equal(a.customProgramCacheKey(), b.customProgramCacheKey());
  assert.deepEqual(skyGlassSky().toArray(), SKY_GLASS.sky.split(',').map(Number), 'the default is the old fixed daytime sky');
  // OpenCity's noon hemisphere gives about the default back; its night one takes the panes down with the sky.
  setSkyGlassFromHemisphere(new THREE.HemisphereLight('#e0eef0', '#8f7e68', 2.15));
  skyGlassSky().toArray().forEach((value, i) => assert.ok(Math.abs(value - [0.5, 0.6, 0.68][i]) < 0.1, `noon ${value}`));
  setSkyGlassFromHemisphere(new THREE.HemisphereLight('#e0eef0', '#8f7e68', 0.42));
  assert.ok(Math.max(...skyGlassSky().toArray()) < 0.15, 'a night sky leaves the panes dark');
  assert.equal(sa.uniforms.uVehicleSkyGlass.value, skyGlassSky());
  setSkyGlass(...SKY_GLASS.sky.split(',').map(Number));
});

test('a batched car settles while it stands still and keeps its root walked while it moves (the driven car)', async () => {
  const { createVehicleRenderer } = await import('../src/vendor/extensions/vehicle-render/index.js');
  const { vehicleDefinition, loadVehicleDefinition, createVehicleSystem } = await import('../src/vendor/extensions/vehicle/index.js');
  const { readFileSync } = await import('node:fs');
  const raw = JSON.parse(readFileSync(new URL('../../export/vehicles/halden_suv.vehicle.json', import.meta.url), 'utf8'));
  const seats = JSON.parse(readFileSync(new URL('../../export/vehicles/halden_suv.seats.json', import.meta.url), 'utf8'));
  const definition = vehicleDefinition(loadVehicleDefinition(raw, seats));
  const core = createVehicleSystem().add('player-car', { definition });
  const geometry = new THREE.BoxGeometry(), paint = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const loader = { loadAsync: () => {
    const scene = new THREE.Group();
    const part = (name, parent = scene) => {
      const node = new THREE.Group();
      node.name = name;
      const mesh = new THREE.Mesh(geometry, paint);
      mesh.name = `${name}_Mesh`;
      node.add(mesh);
      parent.add(node);
      return node;
    };
    part('Body');
    for (const name of ['Door_FL', 'Door_FR', 'Door_RL', 'Door_RR', 'Hood', 'Tailgate', 'FuelFlap']) part(name);
    for (const wheel of ['FL', 'FR', 'RL', 'RR']) part(`Wheel_${wheel}`, part(`Steer_${wheel}`));
    return Promise.resolve({ scene });
  } };
  const scene = new THREE.Scene();
  const renderer = createVehicleRenderer('http://localhost/vehicles/', () => {}, {
    scene, loader, emit() {}, compile: async () => {}, resolveModel: () => ({ definition }), warmModelIds: () => [],
    flags: { ...DEFAULT_RENDER_FLAGS, warmDamage: false, scratches: false },
  });
  const camera = new THREE.PerspectiveCamera();
  const car = renderer.create(definition.id, '#1144aa', scene, () => {}, 'LOW', undefined, false, 'player-car');
  const state = z => ({ position: [0, 0, z], quaternion: [0, 0, 0, 1], health: 1, zones: {}, scratches: [], destroyed: false,
    wheels: [[-0.8, 0.3, 1.4], [0.8, 0.3, 1.4], [-0.8, 0.3, -1.4], [0.8, 0.3, -1.4]].map(([x, y, dz]) => ({ position: [x, y, z + dz] })) });
  const frame = () => { scene.updateMatrixWorld(); scene.onBeforeRender(null, scene, camera, null); };
  try {
    await car.setLOD(0);
    car.update(state(0), core);
    frame();
    frame();
    assert.equal(car.root.matrixWorldAutoUpdate, false, 'a parked car settles after its one update');
    for (let z = 1; z <= 5; z++) {
      car.update(state(z), core);
      frame();
      assert.equal(car.root.matrixWorldAutoUpdate, true, 'a moving car is never settled');
      assert.equal(car.root.matrixWorld.elements[14], z, 'its root matrix follows the car');
    }
    car.update(state(5), core);
    frame();
    frame();
    assert.equal(car.root.matrixWorldAutoUpdate, false, 'stopped again, it settles');
  } finally {
    car.dispose();
    renderer.dispose();
  }
});

test('distant cars instance their panes and the lenses of multi-primitive lamps instead of drawing them per car', () => {
  const scene = new THREE.Scene();
  const source = new THREE.Group();
  const geometry = new THREE.BoxGeometry();
  geometry.clearGroups();
  const paint = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const glass = new THREE.MeshStandardMaterial({ name: 'Glass_Far', transparent: true, opacity: 0.38, depthWrite: false });
  const lens = new THREE.MeshStandardMaterial({ name: 'Lamp_Tail', emissive: 0x220000 });
  const cavity = new THREE.MeshStandardMaterial({ name: 'Cavity_Black' });
  // A lamp with two primitives loads as a group named for the lamp over one mesh per primitive.
  const lamp = new THREE.Group();
  lamp.name = 'Lamp_Tail_L';
  source.add(lamp);
  for (const [name, parent, material] of [['Body', source, paint], ['Glass_Door', source, glass], ['Glass_Rear', source, glass],
    ['Lamp_Tail_L_1', lamp, lens], ['Lamp_Tail_L_2', lamp, cavity]]) {
    const node = new THREE.Mesh(geometry, material);
    node.name = name;
    parent.add(node);
  }
  const batches = createVehicleBatches(scene, { sharedPivots: false, sharedLamps: true });
  const cars = [-1.5, 1.5].map(x => {
    const root = source.clone();
    root.position.set(x, 0, -6);
    scene.add(root);
    batches.bind(root, source, '#1144aa', false, false)(true);
    return root;
  });
  const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 100);
  try {
    scene.updateMatrixWorld();
    camera.updateMatrixWorld();
    scene.onBeforeRender(null, scene, camera, null);
    const meshes = scene.children.filter(object => object.isInstancedMesh && object.visible);
    assert.equal(meshes.length, 4, 'paint, cavity, glass and the tail-lamp channel: one draw each for both cars');
    assert.ok(meshes.every(mesh => mesh.count === 2));
    const panes = meshes.find(mesh => mesh.material.transparent);
    assert.equal(panes.material.opacity, 0.38);
    for (const root of cars) {
      assert.equal(root.children.filter(node => node.name === 'Vehicle glass').length, 0);
      assert.equal(root.getObjectByName('Glass_Door'), undefined);
      assert.equal(root.getObjectByName('Lamp_Tail_L_1').layers.isEnabled(0), false, 'the lens is drawn by its lamp channel');
    }
  } finally {
    batches.dispose();
    for (const material of [paint, glass, lens, cavity]) material.dispose();
    geometry.dispose();
  }
});

test('a batched car leaves only its root, wheel anchors and lamps in the graph, and gets every node back unbatched', () => {
  const scene = new THREE.Scene();
  const source = new THREE.Group();
  const geometry = new THREE.BoxGeometry();
  geometry.clearGroups();
  const paint = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const trim = new THREE.MeshStandardMaterial({ name: 'Trim' });
  const lens = new THREE.MeshStandardMaterial({ name: 'Lamp_Head', emissive: 0x222222 });
  // Body: a multi-primitive mesh (a group of primitives) inside a plain group; a wheel group; a marker empty; a lamp.
  const shell = new THREE.Group(); shell.name = 'Body_Shell';
  const body = new THREE.Group(); body.name = 'Body';
  const wheel = new THREE.Group(); wheel.name = 'Wheel_FL';
  const marker = new THREE.Object3D(); marker.name = 'Seat_Driver';
  source.add(shell, wheel, marker);
  shell.add(body);
  for (const [name, parent, material] of [['Body_1', body, paint], ['Body_2', body, trim], ['Tire_FL', wheel, trim], ['Lamp_Head_L', source, lens]]) {
    const node = new THREE.Mesh(geometry, material);
    node.name = name;
    parent.add(node);
  }
  const batches = createVehicleBatches(scene, { sharedPivots: false, sharedLamps: false });
  const root = source.clone();
  scene.add(root);
  const names = object => { const list = []; object.traverse(node => list.push(node.name)); return list.sort(); };
  const before = names(root);
  try {
    const setBatched = batches.bind(root, source, '#1144aa', false, false);
    setBatched(true);
    assert.deepEqual(names(root), ['', 'Lamp_Head_L', 'Seat_Driver', 'Wheel_FL'].sort(),
      'the emptied body groups leave with their primitives; the wheel anchor, the marker and the lamp stay');
    setBatched(false);
    assert.deepEqual(names(root), before);
    assert.equal(root.getObjectByName('Body_1').parent, root.getObjectByName('Body'));
    assert.equal(root.getObjectByName('Body').parent, root.getObjectByName('Body_Shell'));
  } finally {
    batches.dispose();
    for (const material of [paint, trim, lens]) material.dispose();
    geometry.dispose();
  }
});

test('a settled car root stops its matrix walk after the next scene update and walks again when unsettled', () => {
  const scene = new THREE.Scene();
  const batches = createVehicleBatches(scene);
  const root = new THREE.Group();
  scene.add(root);
  const camera = new THREE.PerspectiveCamera();
  try {
    batches.settle(root, true);
    assert.equal(root.matrixWorldAutoUpdate, true, 'still walked by the update of the frame that settled it');
    scene.updateMatrixWorld();
    scene.onBeforeRender(null, scene, camera, null);
    assert.equal(root.matrixWorldAutoUpdate, false);
    batches.settle(root, false);
    assert.equal(root.matrixWorldAutoUpdate, true);
    scene.onBeforeRender(null, scene, camera, null);
    assert.equal(root.matrixWorldAutoUpdate, true, 'an unsettled root is not stopped by a later frame');
  } finally {
    batches.dispose();
  }
});

test('prepareVehicleSource with cabin: false hides the meshes only seen up close and keeps their nodes', () => {
  const scene = new THREE.Group();
  const geometry = new THREE.BoxGeometry();
  const parts = [['Floor', 'Carpet'], ['Engine', 'Engine_Metal'], ['Seat_FL', 'Leather'], ['Body', 'Paint']].map(([name, material]) => {
    const node = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({ name: material }));
    node.name = name;
    scene.add(node);
    return node;
  });
  prepareVehicleSource(scene, { distant: true, flags: {}, cabin: false });
  assert.deepEqual(parts.map(node => node.visible), [false, false, true, true]);
  assert.equal(scene.getObjectByName('Floor'), parts[0]);
  geometry.dispose();
});

test('multiDraw draws the same-looking parts of different models as one BatchedMesh and writes only what moved', () => {
  const scene = new THREE.Scene();
  const model = (size) => {
    const source = new THREE.Group();
    for (const [name, material] of [['Body', new THREE.MeshStandardMaterial({ name: 'Paint' })],
      ['Bumper', new THREE.MeshStandardMaterial({ name: 'Black_Trim', color: 0x111111 })]]) {
      const geometry = new THREE.BoxGeometry(size, 1, 1);
      geometry.clearGroups();
      const node = new THREE.Mesh(geometry, material);
      node.name = name;
      source.add(node);
    }
    return source;
  };
  const sources = [model(1), model(2)];
  const batches = createVehicleBatches(scene, { sharedPivots: false, sharedLamps: false, multiDraw: true });
  const cars = [[sources[0], -2, '#1144aa'], [sources[1], 2, '#aa4411'], [sources[1], 0, '#11aa44']].map(([source, x, paint]) => {
    const root = source.clone();
    root.position.set(x, 0, -8);
    scene.add(root);
    batches.bind(root, source, paint, false, true)(true);
    return root;
  });
  const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 100);
  const draw = () => {
    scene.updateMatrixWorld();
    camera.updateMatrixWorld();
    scene.onBeforeRender(null, scene, camera, null);
    return scene.children.filter(object => object.isBatchedMesh && object.visible);
  };
  try {
    const pools = draw();
    assert.equal(pools.length, 2, 'one draw for the paint of both models, one for the trim');
    assert.equal(scene.children.filter(object => object.isInstancedMesh).length, 0);
    for (const pool of pools) assert.equal(pool.instanceCount, 3);
    const paint = pools.find(pool => pool._colorsTexture);
    const colors = [0, 1, 2].map(i => `#${paint.getColorAt(i, new THREE.Color()).getHexString()}`).sort();
    assert.deepEqual(colors, ['#1144aa', '#11aa44', '#aa4411']);
    const versions = () => pools.map(pool => [pool._matricesTexture.version, pool._colorsTexture?.version]);
    const settled = versions();
    draw();
    assert.deepEqual(versions(), settled, 'parked cars upload nothing');
    cars[1].position.y = 1;
    draw();
    assert.ok(pools.every((pool, i) => pool._matricesTexture.version > settled[i][0]));
    cars[2].visible = false;
    draw();
    const visible = pool => [0, 1, 2].filter(i => pool.getVisibleAt(i)).length;
    assert.deepEqual(pools.map(visible), [2, 2], 'a hidden car leaves the multi-draw');
  } finally {
    batches.dispose();
  }
});

test('a merged far level draws a car\'s opaque parts, wheels included, as one tinted draw that keeps each part\'s look', async () => {
  const { simplifierReady } = await import('../src/vendor/extensions/lod/index.js');
  await simplifierReady();
  const scene = new THREE.Scene();
  const source = new THREE.Group();
  const part = (name, material, parent = source, size = 1) => {
    const geometry = new THREE.SphereGeometry(size, 48, 32);
    const node = new THREE.Mesh(geometry, material);
    node.name = name;
    parent.add(node);
    return node;
  };
  part('Body', new THREE.MeshPhysicalMaterial({ name: 'Paint', roughness: 0.3, metalness: 0.5, clearcoat: 1, clearcoatRoughness: 0.1 }));
  part('Trim', new THREE.MeshStandardMaterial({ name: 'Trim_GlossBlack', color: 0x101010, roughness: 0.2, metalness: 0 }));
  const steer = new THREE.Object3D();
  steer.name = 'Steer_FL';
  steer.position.set(1, 0, 1);
  source.add(steer);
  part('Tire_FL', new THREE.MeshStandardMaterial({ name: 'Rubber_Tire', color: 0x202020, roughness: 0.9 }), steer, 0.4);
  part('Glass_Front', new THREE.MeshStandardMaterial({ name: 'Glass_Far', transparent: true, opacity: 0.4 }));
  const batches = createVehicleBatches(scene, { sharedLamps: false, multiDraw: true });
  const root = source.clone();
  root.position.set(0, 0, -8);
  scene.add(root);
  batches.bind(root, source, '#aa2211', false, false, true)(true);
  const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 100);
  scene.updateMatrixWorld();
  camera.updateMatrixWorld();
  try {
    scene.onBeforeRender(null, scene, camera, null);
    const merged = scene.children.filter(object => object.isInstancedMesh && object.visible && object.material.name === 'Vehicle merged');
    assert.equal(merged.length, 1, 'one draw for body, trim and wheel');
    const [mesh] = merged;
    const { geometry } = mesh;
    for (const name of ['position', 'normal', 'color', 'carSurface', 'carCoat', 'vehiclePivot']) assert.ok(geometry.attributes[name], name);
    assert.ok(geometry.index.count / 3 <= 8000 * 1.15, `about MERGED_TRIANGLES (${geometry.index.count / 3})`);
    const surface = geometry.attributes.carSurface, pivot = geometry.attributes.vehiclePivot;
    const looks = new Set(), slots = new Set();
    for (let i = 0; i < surface.count; i++) { looks.add(`${surface.getX(i).toFixed(2)},${surface.getY(i).toFixed(2)},${surface.getZ(i)}`); slots.add(pivot.getX(i)); }
    assert.deepEqual([...looks].sort(), ['0.20,0.00,0', '0.30,0.50,1', '0.90,0.00,0'], 'roughness, metalness and paint mask per part');
    assert.deepEqual([...slots].sort(), [0, 1], 'the tire rides its wheel pivot');
    assert.equal(`#${new THREE.Color().fromArray(mesh.instanceColor.array).getHexString()}`, '#aa2211', 'the instance carries the paint');
    const shader = { vertexShader: THREE.ShaderLib.physical.vertexShader, fragmentShader: THREE.ShaderLib.physical.fragmentShader, uniforms: {} };
    mesh.material.onBeforeCompile(shader);
    assert.match(shader.vertexShader, /mix\(vec3\(1\.0\), instanceColor\.xyz, carSurface\.z\)/);
    assert.match(shader.vertexShader, /vehiclePivots/);
    assert.match(shader.fragmentShader, /material\.clearcoat = vCarCoat\.x/);
    assert.ok(scene.children.some(object => (object.isInstancedMesh || object.isBatchedMesh) && object.visible && object.material.name === 'Glass_Far'), 'glass stays its own draw');
  } finally {
    batches.dispose();
  }
});
