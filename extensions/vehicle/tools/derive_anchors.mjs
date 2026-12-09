#!/usr/bin/env node
// Derives per-seat character interaction anchors for the shipped vehicles and writes export/vehicles/<asset>.anchors.json
// (schema gamesystems.vehicle-anchors.v1, read by extensions/vehicle/anchors.js). Inputs per asset:
//   <asset>.glb            door node mesh bounds (rear edge, sill height, belt line = door-glass bottom, window top)
//   <asset>.vehicle.json   door hinge pivot / axis / open angle (the same data the door visuals rotate by)
//   <asset>.seats.json     seat hip points, doors and entry points
// plus the small TUNING table below for what the meshes do not say (steering-wheel placement, the truck's step and grab
// handle). Car-local frame: +Y up, +Z forward, drivers on -X. Run: node extensions/vehicle/tools/derive_anchors.mjs [--check]
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '../../..');
const DIR = resolve(ROOT, 'export/vehicles');
const ASSETS = ['aster_sedan', 'vireo_coupe', 'mote_hatch', 'halden_suv', 'tolvan_box', 'p1_sedan', 'linden_saloon',
  'skarv_gt'];
const r3 = v => v.map(x => Math.round(x * 1000) / 1000);

// Per asset: what the GLB bounds cannot tell. wheel = steering wheel centre offset from the driver hip point
// [up, forward], its rim radius and column tilt from vertical; hip = hip joint height above the seat point;
// step / grab = truck cab step and grab handle (driver side, mirrored for the passenger); floorDrop = footwell floor
// below the seat point; handleY = outer handle height when it is not just under the window (high cabs: within reach).
const TUNING = {
  aster_sedan: { wheel: [0.33, 0.43, 0.185, 0.42], hip: 0.07, floorDrop: 0.24 },
  vireo_coupe: { wheel: [0.33, 0.47, 0.18, 0.5], hip: 0.06, floorDrop: 0.2 },
  mote_hatch: { wheel: [0.34, 0.42, 0.18, 0.4], hip: 0.07, floorDrop: 0.25 },
  halden_suv: { wheel: [0.34, 0.44, 0.19, 0.36], hip: 0.07, floorDrop: 0.28 },
  tolvan_box: { wheel: [0.32, 0.48, 0.22, 0.6], hip: 0.07, floorDrop: 0.42,
    step: { y: 0.66, out: 0.12, z: -0.18 }, grab: { y: 1.78, out: 0.07, z: 1.93, top: 2.25 }, handleY: 1.48 },
  // carkit (scripts/carkit/interior.py): wheel rim at seat + (.41 up, .53 forward), column at 65 deg; floor top .24
  p1_sedan: { wheel: [0.41, 0.53, 0.185, 0.44], hip: 0.07, floorDrop: 0.175 },
  // carkit, cabin raised 3 cm (seed hardpoints cabin.z): the same wheel offsets; floor top .265 under a .47 seat point
  linden_saloon: { wheel: [0.41, 0.53, 0.185, 0.44], hip: 0.07, floorDrop: 0.205 },
  // carkit, the seed's hp.cabin: hip point .30 up, wheel rim at seat + (.38 up, .47 forward); floor top .195
  skarv_gt: { wheel: [0.38, 0.47, 0.185, 0.44], hip: 0.07, floorDrop: 0.105 },
};

function glbJson(file) {
  const b = readFileSync(file), len = b.readUInt32LE(12);
  return JSON.parse(b.subarray(20, 20 + len).toString());
}
/** AABB (car-local) of mesh nodes under `nodeName` matching `filter`, translations only (door subtrees carry no rotation). */
function subtreeBounds(j, nodeName, filter) {
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  const visit = (i, p, inside) => {
    const n = j.nodes[i], t = n.translation || [0, 0, 0], q = [p[0] + t[0], p[1] + t[1], p[2] + t[2]];
    const inn = inside || n.name === nodeName;
    if (inn && n.mesh != null && filter(n.name) && !n.rotation) for (const pr of j.meshes[n.mesh].primitives) {
      const a = j.accessors[pr.attributes.POSITION];
      for (let k = 0; k < 3; k++) { min[k] = Math.min(min[k], a.min[k] + q[k]); max[k] = Math.max(max[k], a.max[k] + q[k]); }
    }
    for (const c of n.children || []) visit(c, q, inn);
  };
  for (const r of j.scenes[0].nodes) visit(r, [0, 0, 0], false);
  return Number.isFinite(min[0]) ? { min, max } : null;
}

export function deriveAnchors(asset) {
  const glb = glbJson(resolve(DIR, `${asset}.glb`));
  const vehicle = JSON.parse(readFileSync(resolve(DIR, `${asset}.vehicle.json`), 'utf8'));
  const seats = JSON.parse(readFileSync(resolve(DIR, `${asset}.seats.json`), 'utf8')).seats;
  const tune = TUNING[asset];
  const out = { schema: 'gamesystems.vehicle-anchors.v1', asset,
    derived: `derive_anchors.mjs: door mesh bounds of ${asset}.glb, door hinges of ${asset}.vehicle.json, ${asset}.seats.json, TUNING`,
    doorMounted: ['handle', 'innerHandle'], seats: {} };
  for (const seat of seats) {
    const part = vehicle.parts[seat.door], node = part.node, side = Math.sign(part.pivot[0]) || -1;
    const shell = subtreeBounds(glb, node, n => !/glass|mirror|rim/i.test(n)) || subtreeBounds(glb, node, () => true);
    const glass = subtreeBounds(glb, node, n => /glass/i.test(n));
    const outer = part.pivot[0];                                  // hinge line = outer skin
    const rear = shell.min[2], bottom = shell.min[1];
    const belt = glass ? glass.min[1] : shell.max[1] - 0.35, top = glass ? glass.max[1] : shell.max[1];
    const s = seat.position, front = seat.id.startsWith('driver') || seat.id.startsWith('front');
    const a = {
      door: seat.door, side, role: seat.id === 'driver' ? 'driver' : seat.id === 'front-passenger' ? 'passenger' : 'rear',
      hinge: r3(part.pivot), hingeAxis: part.axis, openAngle: part.openAngleRad,
      // door-mounted (door closed; anchors.js swings them with the door fraction)
      handle: r3([outer + side * 0.035, tune.handleY ?? belt - 0.085, rear + 0.1]),
      // interior pull: in the armrest, a forearm ahead of the hip (never closer than 0.3 m to the hinge)
      innerHandle: r3([outer - side * 0.09, belt - 0.2, Math.min(part.pivot[2] - 0.3, s[2] + 0.38)]),
      // body-fixed
      sill: r3([outer - side * 0.08, bottom + 0.03, s[2] + 0.05]),
      floor: r3([s[0] + side * 0.02, s[1] - tune.floorDrop, s[2] + 0.5]),
      seat: r3([s[0], s[1] + tune.hip, s[2]]),
      roofEdge: r3([outer - side * 0.05, top + 0.02, s[2] + 0.12]),
      // approach: standing spot (root on the ground) facing the door, an arm's length behind the handle;
      // exitPoint: where an exiting character stands up between the open door and the body
      approach: r3([outer + side * 0.4, 0, rear - 0.3]), approachYaw: side < 0 ? Math.PI / 2 : -Math.PI / 2,
      exitPoint: r3([outer + side * 0.26, 0, s[2] + 0.07]),
    };
    if (seat.id === 'driver' || seat.id === 'front-passenger') {
      const [up, fwd, radius, tilt] = tune.wheel;
      if (seat.id === 'driver') a.wheel = { center: r3([s[0], s[1] + up, s[2] + fwd]), radius, tilt };
      a.pedals = r3([s[0], s[1] - tune.floorDrop + 0.08, s[2] + 0.78]);
    }
    if (tune.step && front) a.step = r3([outer + side * tune.step.out, tune.step.y, s[2] + tune.step.z]);
    if (tune.grab && front) a.grab = r3([outer + side * tune.grab.out, tune.grab.y, tune.grab.z]);
    out.seats[seat.id] = a;
  }
  return out;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const check = process.argv.includes('--check');
  let stale = 0;
  for (const asset of ASSETS) {
    const file = resolve(DIR, `${asset}.anchors.json`), text = JSON.stringify(deriveAnchors(asset), null, 1) + '\n';
    // line endings ignored: a Windows checkout (core.autocrlf) has CRLF copies of the same data
    if (check) { if (!existsSync(file) || readFileSync(file, 'utf8').replace(/\r\n/g, '\n') !== text) { console.error(`stale: ${file}`); stale++; } continue; }
    writeFileSync(file, text); console.log(`wrote ${file}`);
  }
  if (stale) process.exit(1);
}
