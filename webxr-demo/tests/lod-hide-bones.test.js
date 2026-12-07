// lod kit: hideBones hides the bone branches a render pass has no reason to visit, and keeps attachments drawn.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { hideBones } from '../src/vendor/extensions/lod/hide-bones.js';

function rig() {
  const root = new THREE.Group(), hips = new THREE.Bone(), spine = new THREE.Bone(), head = new THREE.Bone();
  const leg = new THREE.Bone(), foot = new THREE.Bone(), arm = new THREE.Bone(), hand = new THREE.Bone(), hat = new THREE.Mesh();
  hips.add(spine, leg); leg.add(foot); spine.add(head, arm); arm.add(hand); head.add(hat);
  root.add(hips, new THREE.SkinnedMesh());
  return { root, hips, spine, head, leg, foot, arm, hand, hat };
}

const drawn = root => { const out = []; root.traverseVisible(node => out.push(node)); return out; };

test('bone branches with nothing but bones are hidden; the chain to an attachment stays', () => {
  const r = rig();
  const undo = hideBones(r.root);
  assert.deepEqual([r.leg, r.arm].map(b => b.visible), [false, false]);
  assert.deepEqual([r.hips, r.spine, r.head].map(b => b.visible), [true, true, true]);
  assert.ok(drawn(r.root).includes(r.hat));
  // A weapon in the hand shows the arm again; dropping it hides it again.
  const gun = new THREE.Mesh();
  r.hand.add(gun);
  assert.equal(r.arm.visible, true);
  assert.ok(drawn(r.root).includes(gun));
  gun.removeFromParent();
  assert.equal(r.arm.visible, false);
  // Taking the hat off hides the whole skeleton from the render pass.
  r.hat.removeFromParent();
  assert.equal(r.hips.visible, false);
  undo();
  assert.ok([r.hips, r.leg, r.arm].every(b => b.visible));
  r.hand.add(gun);
  assert.equal(r.arm.visible, true, 'no longer managed');
});
