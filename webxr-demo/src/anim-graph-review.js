// Review page for the anim-graph extension's vehicle actions (anim-graph.html): a CharacterCreator character walks up
// to a car, enters, idles on the wheel, exits; a carjack pair; the same clips on other bodies of car. Everything runs on
// the GameSystems extensions (anim-graph, vehicle anchors, avatar locomotion clips, character-cc); this page only owns the
// scene, the door visuals and the controls. Scenarios are deterministic functions of time (fixed 60 Hz steps), so the
// timeline scrubs by re-simulating. window.__review exposes the controls for the screenshot script
// (scripts/anim-graph-review-shots.mjs).
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { ccCharacters } from './character-select.js';
import { prepareRig } from './vendor/extensions/avatar/rigdata.js';
import { makeContext, CLIPS } from './vendor/extensions/avatar/clips.js';
import * as AG from './vendor/extensions/anim-graph/index.js';
import { createVehicleAnchors } from './vendor/extensions/vehicle/anchors.js';

const $ = id => document.getElementById(id);
const DT = 1 / 60, CAR_YAW = 0.35;
const message = text => { $('message').textContent = text; $('message').style.display = text ? '' : 'none'; };
message('Loading characters…');

// ---------------------------------------------------------------- scene
const renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
document.body.prepend(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x1d272c);
const camera = new THREE.PerspectiveCamera(40, innerWidth / innerHeight, 0.05, 100);
const controls = new OrbitControls(camera, renderer.domElement);
controls.enableDamping = true;
scene.add(new THREE.HemisphereLight(0xdde8ee, 0x3a3430, 1.2));
const sun = new THREE.DirectionalLight(0xffffff, 2.2);
sun.position.set(-4, 7, 3); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, { left: -5, right: 5, top: 5, bottom: -5 });
scene.add(sun);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(40, 40), new THREE.MeshStandardMaterial({ color: 0x4b5357, roughness: 0.95 }));
ground.rotation.x = -Math.PI / 2; ground.receiveShadow = true; scene.add(ground);
const grid = new THREE.GridHelper(20, 40, 0x667177, 0x566064); grid.position.y = 0.002; scene.add(grid);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });

// ---------------------------------------------------------------- car
const carRoot = new THREE.Group();
carRoot.rotation.y = CAR_YAW;
scene.add(carRoot);
const frame = { position: new Float32Array(3), quaternion: new Float32Array([0, 0, 0, 1]) };
const syncFrame = () => { carRoot.updateMatrixWorld(true); frame.position.set(carRoot.position.toArray()); frame.quaternion.set(carRoot.quaternion.toArray()); };
syncFrame();
const loader = new GLTFLoader(), gltfCache = new Map();
const car = { asset: null, model: null, doors: {}, anchors: null, wheel: null };

async function loadCar(asset) {
  if (car.asset === asset) return;
  message(`Loading ${asset}…`);
  if (car.model) carRoot.remove(car.model);
  if (!gltfCache.has(asset)) {
    const [g, vj, aj] = await Promise.all([loader.loadAsync(`./assets/export/vehicles/${asset}.glb`),
      fetch(`./assets/export/vehicles/${asset}.vehicle.json`).then(r => r.json()), fetch(`./assets/export/vehicles/${asset}.anchors.json`).then(r => r.json())]);
    g.scene.traverse(o => { if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; } });
    gltfCache.set(asset, { scene: g.scene, vehicle: vj, anchors: aj });
  }
  const c = gltfCache.get(asset);
  car.asset = asset; car.model = c.scene; carRoot.add(c.scene);
  car.anchors = createVehicleAnchors(c.anchors);
  car.doors = {};
  for (const [id, part] of Object.entries(c.vehicle.parts || {})) {
    if (!id.startsWith('door_')) continue;
    const o = c.scene.getObjectByName(part.node);
    if (o) car.doors[id] = { o, rest: (o.userData.rest ??= o.quaternion.clone()), axis: new THREE.Vector3(...part.axis), angle: part.openAngleRad };
  }
  for (const d of Object.values(car.doors)) d.o.quaternion.copy(d.rest);
  buildWheel();
  buildAnchorMarkers();
  message('');
}
const qTmp = new THREE.Quaternion();
function setDoor(id, f) {
  const d = car.doors[id];
  if (d) d.o.quaternion.copy(d.rest).multiply(qTmp.setFromAxisAngle(d.axis, d.angle * Math.max(0, Math.min(1, f))));
}
/** Steering wheel stand-in (the car models have no wheel node): rim + spoke at the anchors' wheel, turned by steer. */
function buildWheel() {
  if (car.wheel) carRoot.remove(car.wheel.tilt);
  const w = car.anchors.forSeat('driver').data.wheel;
  if (!w) { car.wheel = null; return; }
  const tilt = new THREE.Group(), spin = new THREE.Group(), mat = new THREE.MeshStandardMaterial({ color: 0x222628, roughness: 0.6 });
  tilt.position.set(...w.center); tilt.rotation.x = -w.tilt;
  spin.add(new THREE.Mesh(new THREE.TorusGeometry(w.radius, 0.014, 8, 40), mat));
  const spoke = new THREE.Mesh(new THREE.BoxGeometry(w.radius * 2, 0.03, 0.012), mat); spin.add(spoke);
  const hub = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 0.04, 16), mat); hub.rotation.x = Math.PI / 2; spin.add(hub);
  tilt.add(spin); carRoot.add(tilt);
  car.wheel = { tilt, spin };
}
const setSteer = s => { if (car.wheel) car.wheel.spin.rotation.z = -s; };

// ---------------------------------------------------------------- debug overlay: anchors + IK targets
const overlay = new THREE.Group(); overlay.visible = false; scene.add(overlay);
const anchorGroup = new THREE.Group(); overlay.add(anchorGroup);
let anchorMarkers = [];
const COLORS = { handle: 0xffb347, innerHandle: 0xffd27a, sill: 0x7fd1ff, floor: 0x5aa9e6, seat: 0xff6b9a, roofEdge: 0xb388ff, approach: 0x8eea8e,
  exitPoint: 0x4fd18b, pedals: 0x6fa8dc, step: 0x9fd3ff, grab: 0xc9a0ff, wheelL: 0xffffff, wheelR: 0xffffff, hinge: 0x999999 };
function label(text, color) {
  const c = document.createElement('canvas'); c.width = 256; c.height = 48;
  const g = c.getContext('2d'); g.font = '26px system-ui'; g.fillStyle = '#000a'; g.fillRect(0, 0, g.measureText(text).width + 12, 36);
  g.fillStyle = '#' + color.toString(16).padStart(6, '0'); g.fillText(text, 6, 27);
  const s = new THREE.Sprite(new THREE.SpriteMaterial({ map: new THREE.CanvasTexture(c), depthTest: false }));
  s.scale.set(0.32, 0.06, 1); s.center.set(0, 0); s.renderOrder = 10; return s;
}
function buildAnchorMarkers() {
  anchorGroup.clear(); anchorMarkers = [];
  const seat = scenarioSeat();
  if (!seat) return;
  for (const name of seat.names) {
    if (name === 'wheel') continue;
    const color = COLORS[name] ?? 0xcccccc;
    const m = new THREE.Mesh(new THREE.SphereGeometry(0.022, 12, 8), new THREE.MeshBasicMaterial({ color, depthTest: false }));
    m.renderOrder = 9; const l = label(name, color); l.position.set(0.03, 0.01, 0); m.add(l);
    anchorGroup.add(m); anchorMarkers.push({ name, m });
  }
}
const targetMarkers = Array.from({ length: 16 }, () => {
  const m = new THREE.Mesh(new THREE.SphereGeometry(0.035, 12, 8), new THREE.MeshBasicMaterial({ color: 0xff3355, wireframe: true, depthTest: false }));
  m.renderOrder = 11; overlay.add(m); return m;
});
const v3 = new THREE.Vector3(), aTmp = [0, 0, 0];
function updateOverlay(seat, state) {
  if (!overlay.visible || !seat) return;
  for (const { name, m } of anchorMarkers) {
    if (!seat.point(name, state, aTmp)) { m.visible = false; continue; }
    m.visible = true; m.position.copy(carRoot.localToWorld(v3.set(aTmp[0], aTmp[1], aTmp[2])));
  }
  let k = 0;
  for (const a of actors) {
    const r = a.runner; if (!a.visible || !r.active) continue;
    for (let i = 0; i < r.targetCount && k < targetMarkers.length; i++, k++) {
      const t = r.targets[i], m = targetMarkers[k];
      m.visible = true; m.position.set(t.world[0], t.world[1], t.world[2]); m.scale.setScalar(0.4 + t.weight);
      m.material.color.set(t.effector.endsWith('Foot') ? 0x33c3ff : t.effector === 'head' ? 0xffee55 : 0xff3355);
    }
  }
  for (; k < targetMarkers.length; k++) targetMarkers[k].visible = false;
}

// ---------------------------------------------------------------- actors
let tier = 'HIGH', limitsOn = true, showViolations = true;
const provider = ccCharacters({ assetsURL: new URL('avatar-assets/', location.href).href, quality: { npc: { cloth: false, skinUpgrade: true, shadows: true } } });
const locoMachine = loco => AG.createStateMachine({ states: { move: { node: AG.blend1D({ samples: [{ clip: loco.idle, at: 0 },
  { clip: loco.walk, at: loco.walk.speed }], param: 'speed', matchSpeed: true }) } }, params: { speed: 0 } });
async function makeActor(options) {
  const character = await provider.create({ kind: 'npc', options });
  scene.add(character.root);
  character.root.traverse(o => { if (o.isMesh) { o.castShadow = true; o.frustumCulled = false; } });
  const rig = prepareRig(character.restHeads()), skel = AG.createSkeleton(rig), ctx = makeContext(rig);
  const loco = { idle: AG.fromAvatarClip(CLIPS.idle, ctx, { skeleton: skel }), walk: AG.fromAvatarClip(CLIPS.walk, ctx, { skeleton: skel }) };
  const sm = locoMachine(loco);
  const animator = AG.createAnimator({ skeleton: skel, stateMachine: sm, tier });
  // two bakes: clamped to the joint limits at bake time (default) and raw, for the limits toggle
  const baked = { on: AG.bakeVehicleActions(skel), off: AG.bakeVehicleActions(skel, { limits: false }) };
  const actor = { character, skel, loco, sm, animator, runner: animator.runner, binding: AG.bindCharacter(character),
    get actions() { return limitsOn ? baked.on : baked.off; },
    root: { position: [0, 0, 0], yaw: 0 }, approach: AG.createApproach(), mode: 'loco', visible: true, scratch: AG.createPose(),
    measure: AG.limitsFor(skel).view('all'), report: new Float32Array(AG.JOINT_COUNT), markers: violationMarkers(AG.limitsFor(skel).view('all').list) };
  return actor;
}
// ---------------------------------------------------------------- joint-limit violations
// Per limited joint a marker sized and coloured by how far the pose was outside its limits: with limits on, what the final
// clamp pass corrected this frame (the IK already solved inside the limits); with limits off, how far the raw pose is out.
function violationMarkers(limited) {
  const g = new THREE.Group(); scene.add(g);
  const list = [];
  for (const j of limited) {
    const m = new THREE.Mesh(new THREE.SphereGeometry(0.03, 12, 8), new THREE.MeshBasicMaterial({ color: 0xffcc33, transparent: true, opacity: 0.85, depthTest: false }));
    m.renderOrder = 12; m.visible = false; g.add(m); list.push({ j, name: AG.JOINT_NAMES[j], m });
  }
  return { g, list };
}
const VIOLATION_DEG = 1.5, RAD2DEG = 180 / Math.PI;
/** Fill a.report for the presented pose and place the markers; returns { count, worst, worstDeg }. */
function updateViolations(a, pose) {
  const rep = a.report;
  if (limitsOn) rep.set(a.mode === 'runner' ? a.runner.limitReport : a.animator.limitReport);
  else a.measure.apply({ q: pose.q }, rep, true);
  let count = 0, worst = '', worstDeg = 0;
  for (const { j, name, m } of a.markers.list) {
    const deg = rep[j] * RAD2DEG;
    const on = a.visible && showViolations && deg > VIOLATION_DEG;
    m.visible = on;
    if (deg > VIOLATION_DEG) { count++; if (deg > worstDeg) { worstDeg = deg; worst = name; } }
    if (!on) continue;
    const bone = a.character.humanoid?.bones?.[name];
    if (!bone) { m.visible = false; continue; }
    bone.getWorldPosition(m.position);
    m.scale.setScalar(0.7 + Math.min(2, deg / 15));
    m.material.color.set(deg > 15 ? 0xff3344 : deg > 6 ? 0xff8a33 : 0xffd84a);
  }
  a.violations = { count, worst, worstDeg };
  return a.violations;
}
const [driver, other] = await Promise.all([makeActor({ sex: 'male', hair: 'short02' }), makeActor({ sex: 'male', hair: 'short02', skin: 0.35, hairColor: '#6b3a1e' })]);
const actors = [driver, other];

const yawQ = new Float32Array(4), wq = new THREE.Quaternion();
const yawOf = q => Math.atan2(2 * (q[0] * q[2] + q[3] * q[1]), 1 - 2 * (q[0] * q[0] + q[1] * q[1]));
/** Write an actor's current pose + root to its three.js character. */
function present(a) {
  a.character.root.visible = a.visible;
  if (!a.visible) return;
  const actionPose = a.mode === 'runner' ? a.runner.pose : a.animator.pose;
  a.binding.apply(actionPose);
  if (a.mode === 'runner' || (a.mode === 'loco' && a.animator.actionActive)) a.binding.place(a.runner.position, a.runner.quaternion, actionPose);
  else { AG.qyaw(yawQ, 0, a.root.yaw); a.binding.place(a.root.position, yawQ, actionPose); }
}
const worldOf = p => carRoot.localToWorld(v3.set(p[0], p[1], p[2])).toArray();
const carYaw = () => yawOf(frame.quaternion);

// ---------------------------------------------------------------- scenarios
// Each: { seat: [id], door, setup(), step(dt) -> door fraction source }. They drive actors through the animator
// (locomotion + playAction) or raw runners (paired actions).
const S = { name: 'sequence', t: 0, events: [], steer: 0, door: 0, doorId: 'door_fl', seatId: 'driver', state: { doorFraction: 0, steer: 0 }, phase: '', duration: 10 };
function scenarioSeat() { return car.anchors?.forSeat(S.seatId) ?? null; }
const logEvent = who => e => S.events.push(`${S.t.toFixed(2)}s ${who}${e.name}`);
const playOn = (a, clip, opts = {}) => {
  const seat = scenarioSeat();
  a.animator.playAction(clip, { anchors: seat.provider(S.state), frame, onEvent: logEvent(a === driver ? '' : 'B:'), ...opts });
};
function placeAt(a, p, yaw) { a.root.position = [...p]; a.root.yaw = yaw; }
function standAtApproach(a, back = 0, side = 0) {
  const seat = scenarioSeat(), ap = seat.point('approach'), yaw = carYaw() + seat.data.approachYaw;
  const w = worldOf([ap[0] + seat.side * side, 0, ap[2] - back]);
  placeAt(a, w, yaw);
  return { position: w, yaw };
}
/** Fresh state machine + animator per reset, so a scrub (re-simulation from 0) is deterministic. */
function resetActor(a, visible) {
  a.visible = visible; a.mode = 'loco'; a.approach.cancel();
  a.sm = locoMachine(a.loco);
  a.animator = AG.createAnimator({ skeleton: a.skel, stateMachine: a.sm, tier, limits: limitsOn });
  a.runner = a.animator.runner;
  a.animator.reportLimits = true; a.runner.reportLimits = true;
}
const SCENARIOS = {
  sequence: {
    label: 'Walk up + enter', seatId: 'driver',
    setup() {
      const seat = scenarioSeat(), ap = seat.point('approach');
      placeAt(driver, worldOf([ap[0] - 2.6, 0, ap[2] - 2.4]), carYaw() + 0.6);
      driver.approach.begin({ position: worldOf(ap), yaw: carYaw() + seat.data.approachYaw });
      S.phase = 'walk';
    },
    step(dt) {
      if (S.phase === 'walk') {
        const speed = driver.approach.update(dt, driver.root);
        driver.sm.set('speed', speed);
        if (driver.approach.arrived) { playOn(driver, driver.actions.enter, { from: driver.root, blend: 0.35 }); S.phase = 'enter'; }
      }
      driver.animator.update(dt);
      return S.phase === 'enter' ? driver.runner : null;
    },
    done: () => S.phase === 'enter' && driver.runner.done,
  },
  enter: single('Enter', 'driver', a => a.actions.enter),
  passenger: single('Passenger enter', 'front-passenger', a => a.actions.enterPassenger.mirrored),
  idle: {
    label: 'Seated idle', seatId: 'driver',
    setup() { playOn(driver, driver.actions.driveIdle, { blend: 0 }); },
    step(dt) { S.state.steer = Math.sin(S.t * 0.9) * 0.6 * Math.min(1, S.t); driver.animator.update(dt); return null; },
    done: () => S.t > 8,
  },
  exit: {
    label: 'Exit', seatId: 'driver',
    setup() { playOn(driver, driver.actions.driveIdle, { blend: 0 }); S.phase = 'idle'; },
    step(dt) {
      if (S.phase === 'idle' && S.t > 0.6) { playOn(driver, driver.actions.exit, { blend: 0.3 }); S.phase = 'exit'; }
      driver.animator.update(dt);
      return S.phase === 'exit' ? driver.runner : null;
    },
    done: () => S.phase === 'exit' && driver.runner.done,
  },
  full: {
    label: 'Enter → idle → exit', seatId: 'driver',
    setup() { standAtApproach(driver); playOn(driver, driver.actions.enter, { from: driver.root, blend: 0 }); S.phase = 'enter'; S.t1 = 0; },
    step(dt) {
      if (S.phase === 'enter' && driver.runner.done) { playOn(driver, driver.actions.driveIdle, { blend: 0.25 }); S.phase = 'idle'; S.t1 = S.t; }
      if (S.phase === 'idle') S.state.steer = Math.sin((S.t - S.t1) * 1.2) * 0.5;
      if (S.phase === 'idle' && S.t - S.t1 > 3) { S.state.steer = 0; playOn(driver, driver.actions.exit, { blend: 0.3 }); S.phase = 'exit'; }
      driver.animator.update(dt);
      return S.phase === 'idle' ? null : driver.runner;
    },
    done: () => S.phase === 'exit' && driver.runner.done,
  },
  jack: pair('Carjack (driver)', 'driver', false),
  jackPassenger: pair('Pull-out (passenger)', 'front-passenger', true),
};
function single(label, seatId, clipOf) {
  return {
    label, seatId,
    setup() { const from = standAtApproach(driver); playOn(driver, clipOf(driver), { from, blend: 0 }); },
    step(dt) { driver.animator.update(dt); return driver.runner; },
    done: () => driver.runner.done,
  };
}
/** Carjack: the attacker (driver actor) pulls the seated occupant (other actor) out, then gets in himself. */
function pair(label, seatId, passenger) {
  let p = null;
  return {
    label, seatId,
    setup() {
      other.visible = true;
      const A = driver.actions, V = other.actions, m = c => (passenger ? c.mirrored : c);
      driver.mode = other.mode = 'runner';
      // raw runners (no animator pass around them): they clamp themselves
      driver.runner.deferLimits = other.runner.deferLimits = false;
      const seat = scenarioSeat(), prov = seat.provider(S.state);
      p = AG.createPairedAction(driver.runner, other.runner, { leaderClip: m(A.jack), followerClip: m(passenger ? V.jackedPassenger : V.jacked), anchors: prov, frame });
      const from = standAtApproach(driver);
      p.start({ leader: { from, blend: 0, onEvent: logEvent('') }, follower: { blend: 0, onEvent: logEvent('B:') } });
      S.phase = 'jack';
    },
    step(dt) {
      p.update(dt);
      if (S.phase === 'jack' && driver.runner.done && !passenger) {
        // chain into the entry from the moment the attacker stands in the opening
        AG.copyPose(driver.scratch, driver.runner.pose);
        const from = { position: Array.from(driver.runner.position), yaw: yawOf(driver.runner.quaternion) };
        driver.runner.start(driver.actions.enter, { anchors: scenarioSeat().provider(S.state), frame, from, startAt: driver.actions.enter.meta.sitFrom ?? 1.5,
          fromPose: driver.scratch, blend: 0.35, onEvent: logEvent('') });
        S.phase = 'enter';
      }
      return driver.runner;
    },
    done: () => (passenger ? driver.runner.done : S.phase === 'enter' && driver.runner.done) && other.runner.done,
  };
}

function reset(name) {
  const sc = SCENARIOS[name];
  S.name = name; S.t = 0; S.events = []; S.state.doorFraction = 0; S.state.steer = 0; S.phase = ''; S.seatId = sc.seatId;
  S.doorId = car.anchors.forSeat(sc.seatId).data.door;
  for (const d of Object.keys(car.doors)) setDoor(d, 0);
  resetActor(driver, true); resetActor(other, false);
  sc.setup();
  step(0); S.t = 0;   // place everything at t = 0 (the runners have no root before their first update)
}
function step(dt) {
  const sc = SCENARIOS[S.name];
  const src = sc.step(dt);
  if (src) S.state.doorFraction = src.curve('door', S.state.doorFraction);
  S.t += dt;
}
/** Re-simulate the scenario from 0 to t (fixed steps), then present. */
function seek(t) {
  reset(S.name);
  const n = Math.round(t / DT);
  for (let i = 0; i < n; i++) step(DT);
  presentAll();
}
function measureDuration(name) {
  reset(name);
  let n = 0;
  while (!SCENARIOS[name].done() && n < 60 * 30) { step(DT); n++; }
  return n * DT + 0.5;
}
function presentAll() {
  setDoor(S.doorId, S.state.doorFraction); setSteer(S.state.steer);
  for (const a of actors) present(a);
  for (const a of actors) updateViolations(a, a.mode === 'runner' ? a.runner.pose : a.animator.pose);
  updateOverlay(scenarioSeat(), S.state);
}

// ---------------------------------------------------------------- cameras + UI
const CAMS = {
  side: { pos: [-3.6, 1.7, 0.6], at: [-0.6, 0.9, 0.2] },
  rear: { pos: [-2.4, 1.6, -3.4], at: [-0.7, 0.9, 0.3] },
  front: { pos: [-1.9, 1.5, 3.4], at: [-0.6, 0.9, 0.2] },
  top: { pos: [-1.6, 4.4, 0.2], at: [-0.7, 0.6, 0.2] },
  inside: { pos: [0.35, 1.25, -0.35], at: [-0.5, 0.95, 0.4] },
};
const CAM_ORDER = Object.keys(CAMS);
let camName = 'side';
function setCamera(name) {
  camName = name;
  const c = CAMS[name], seatSide = S.seatId === 'front-passenger' ? -1 : 1, tall = car.asset === 'tolvan_box';
  const off = car.anchors ? car.anchors.forSeat(S.seatId).data.seat : [0, 0, 0];
  const map = p => worldOf([p[0] * seatSide * (tall && name !== 'inside' ? 1.45 : 1), p[1] + (tall ? 1.0 : 0), p[2] + (off[2] ?? 0) * (name === 'inside' ? 1 : 0.6) + (tall ? (name === 'side' ? -0.6 : 1.7) : 0)]);
  camera.position.fromArray(map(c.pos)); controls.target.fromArray(map(c.at)); controls.update();
  $('cam').textContent = `Camera: ${name}`;
}

let playing = true, speed = 1;
const readout = () => {
  const r = driver.runner, b = other.runner;
  const lines = [`${SCENARIOS[S.name].label} · ${car.asset} · ${tier}`, `t ${S.t.toFixed(2)} s / ${S.duration.toFixed(1)} · door ${S.state.doorFraction.toFixed(2)} · steer ${S.state.steer.toFixed(2)}`];
  if (r.active) lines.push(`A: ${r.clip?.name} @ ${r.t.toFixed(2)}`);
  if (other.visible && b.active) lines.push(`B: ${b.clip?.name} @ ${b.t.toFixed(2)}`);
  for (const a of actors) {
    if (!a.visible || !a.violations) continue;
    const v = a.violations, who = a === driver ? 'A' : 'B';
    lines.push(limitsOn ? `${who} limits on · final pass clamped ${v.count}${v.count ? ` · worst ${v.worst} ${v.worstDeg.toFixed(0)}°` : ''}`
      : `${who} limits OFF · ${v.count} joints outside${v.count ? ` · worst ${v.worst} ${v.worstDeg.toFixed(0)}°` : ''}`);
  }
  lines.push(`anim cost ${cost.toFixed(0)} µs/frame (both characters)`);
  lines.push(...S.events.slice(-7));
  $('readout').textContent = lines.join('\n');
  $('timeline').value = String(S.t / S.duration);
};
let cost = 0;
async function play(name, { autoplay = true } = {}) {
  S.name = name;
  for (const b of document.querySelectorAll('[data-act]')) b.classList.toggle('on', b.dataset.act === name);
  S.duration = measureDuration(name);
  buildAnchorMarkers();
  reset(name);
  setCamera(camName);
  presentAll();
  playing = autoplay; $('pause').textContent = playing ? 'Pause' : 'Play';
}
for (const b of document.querySelectorAll('[data-act]')) b.onclick = () => play(b.dataset.act);
$('replay').onclick = () => play(S.name);
$('pause').onclick = () => { playing = !playing; $('pause').textContent = playing ? 'Pause' : 'Play'; };
$('step').onclick = () => { playing = false; $('pause').textContent = 'Play'; step(DT); presentAll(); };
$('speed').oninput = e => { speed = +e.target.value; $('speedv').textContent = `${speed.toFixed(2)}×`; };
$('tier').onchange = e => { tier = e.target.value; seek(S.t); };
$('anchors').onclick = () => { overlay.visible = !overlay.visible; $('anchors').classList.toggle('on', overlay.visible); presentAll(); };
const setLimits = on => { limitsOn = !!on; $('limits').textContent = `Joint limits: ${limitsOn ? 'on' : 'off'}`; $('limits').classList.toggle('on', limitsOn); };
$('limits').onclick = () => { setLimits(!limitsOn); seek(S.t); };
$('violations').onclick = () => { showViolations = !showViolations; $('violations').classList.toggle('on', showViolations); presentAll(); };
$('cam').onclick = () => setCamera(CAM_ORDER[(CAM_ORDER.indexOf(camName) + 1) % CAM_ORDER.length]);
$('timeline').oninput = e => { playing = false; $('pause').textContent = 'Play'; seek(+e.target.value * S.duration); };
$('car').onchange = async e => { await loadCar(e.target.value); await play(S.name); };

const params = new URLSearchParams(location.search);
await loadCar(params.get('car') || 'aster_sedan');
$('car').value = car.asset;
if (params.has('anchors')) { overlay.visible = true; $('anchors').classList.add('on'); }
if (params.get('tier')) { tier = params.get('tier').toUpperCase(); $('tier').value = tier; }
if (params.get('cam')) camName = params.get('cam');
if (params.get('limits') === 'off') setLimits(false);
await play(params.get('act') || 'sequence');

let acc = 0, last = performance.now();
renderer.setAnimationLoop(now => {
  const real = Math.min(0.1, (now - last) / 1000); last = now;
  if (playing) {
    acc += real * speed;
    const t0 = performance.now();
    while (acc >= DT) { step(DT); acc -= DT; }
    if (S.t > S.duration) { S.t = S.duration; playing = false; $('pause').textContent = 'Play'; }
    cost = cost * 0.9 + (performance.now() - t0) * 1000 * 0.1;
    presentAll();
  }
  readout();
  controls.update();
  renderer.render(scene, camera);
});

window.__review = {
  ready: true, scene, camera, controls, renderer,
  play: (name, o) => play(name, o), seek: t => { playing = false; seek(t); renderer.render(scene, camera); },
  setCar: async a => { await loadCar(a); $('car').value = a; await play(S.name, { autoplay: false }); },
  setCamera, setAnchors: on => { overlay.visible = !!on; presentAll(); }, setTier: t => { tier = t; },
  setLimits: on => { setLimits(on); seek(S.t); renderer.render(scene, camera); },
  setViolations: on => { showViolations = !!on; $('violations').classList.toggle('on', showViolations); presentAll(); },
  violations: () => actors.filter(a => a.visible).map(a => ({ ...a.violations })),
  setView: (pos, at) => { camera.position.fromArray(worldOf(pos)); controls.target.fromArray(worldOf(at)); controls.update(); },
  state: () => ({ name: S.name, t: S.t, duration: S.duration, door: S.state.doorFraction, events: [...S.events], car: car.asset,
    hips: actors.map(a => a.character.root.visible ? a.character.humanoid.bones.hips?.getWorldPosition(new THREE.Vector3()).toArray() : null) }),
  render: () => { controls.update(); renderer.render(scene, camera); },
};
