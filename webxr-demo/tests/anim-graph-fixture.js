// Shared fixture for the anim-graph tests: the CharacterCreator base body rig, its flat skeleton and the vehicle anchors.
import { readFileSync } from 'node:fs';
import { prepareRig } from '../src/vendor/extensions/avatar/rigdata.js';
import { headsFromSidecar } from '../src/vendor/extensions/humanoid/index.js';
import { createSkeleton } from '../src/vendor/extensions/anim-graph/index.js';
import { createVehicleAnchors } from '../src/vendor/extensions/vehicle/anchors.js';

export const rig = prepareRig(headsFromSidecar(JSON.parse(readFileSync(new URL('../public/avatar-assets/base_body.joints.json', import.meta.url), 'utf8'))));
export const skel = createSkeleton(rig);
export const ASSETS = ['aster_sedan', 'vireo_coupe', 'mote_hatch', 'halden_suv', 'tolvan_box'];
export const anchorsDoc = asset => JSON.parse(readFileSync(new URL(`../../export/vehicles/${asset}.anchors.json`, import.meta.url), 'utf8'));
export const vehicleAnchors = asset => createVehicleAnchors(anchorsDoc(asset));
