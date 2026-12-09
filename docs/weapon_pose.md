# weapon-pose: procedural weapon handling over any base pose

`extensions/weapon-pose` poses a humanoid holding a firearm or a melee weapon. It is layered on top of whatever the
base animation is (locomotion, idle, a vehicle seat) and owns the upper body: spine aim, clavicles, both arms, hands,
fingers, neck and head. It is engine-free and depends only on `anim-graph`. It imports no three.js and needs no
animation clips: every stance is procedural (IK from hand frames), so the same data fits every body that
`prepareRig()` reads. No mocap, Mixamo or clip library is used.

OpenCity's look target and rubric are in OpenCity `docs/W1_WEAPON_ANIMATION_NOTES.md`. The weapon library is in
`docs/weapon_catalog.md` (W2).

## Frames

- **Character frame** (anim-graph): +X is the character's left, +Y up, +Z forward, origin at the feet.
- **Weapon frame**: metres, +Y up, −Z forward (muzzle, blade tip or striking end), +X right.
- **Hand frame**: F points from the wrist to the middle knuckle, D is the back of the hand. `palm = [along, depth]` is
  the palm point as a fraction of hand length along F, and metres below the back of the hand.

## Use

```js
import { createWeaponPose, weaponDescriptor } from '../extensions/weapon-pose/index.js';

const rifle = weaponDescriptor(catalogEntry, socketsFromGlb);   // attach_* nodes; missing ones fall back per class
const wp = createWeaponPose(rig, { tier: 'HIGH', seed: npcId });  // rig: avatar prepareRig()
wp.select(rifle);                                                 // holster the current weapon, draw this one

// every frame, after the base pose:
const out = wp.update(basePose, { mode: 'ads', aim: targetInCharacterFrame, running, trigger }, dt);
// out.pose  canonical pose for the anim-graph three-binding (or out.flat: flat pose)
// out.weapon.position / .quaternion: weapon transform in the character frame (state 'hand' | 'holster' | 'none')
// out.muzzle.position / .direction: shoot from here, along this
// out.magazine: where the magazine is during a reload (state 'weapon' | 'hand' | 'none')
// out.events: 'magOut', 'magGrab', 'magIn', 'rack', 'reloaded' this frame
// out.ready: in the hand and free; out.busy: the pose still changes without new input (a draw, holster, reload or
// swing, or the stance weights and the support hand still blending in). select(), reload() and swing() set busy at once,
// so a host that animates an idle body only while the layer is busy starts the motion and lets it finish.
wp.fire();                      // recoil impulse (returns false for melee)
wp.reload({ empty: true });     // empty reload adds the slide or charging-handle rack
wp.setStance('weaver');         // pistol: isosceles (default) or weaver

// melee
const sw = wp.swing('cut');     // { kind, duration, contact: [start, end] s } or null (not melee, not drawn, already swinging)
wp.update(basePose, { mode: 'guard', aim, block: 0..1 }, dt);
// out.swing: { kind, u, active, contact, block }; contact is true inside the hit window, so test hits only then
// out.events: 'windup', 'contact', 'contactEnd', 'follow', 'swingEnd'
// out.muzzle.position is the blade or bat tip (attach_contact_tip) for melee
```

`mode` is one of `carry` (low ready), `hip`, `ads` or `guard` (melee). With `running` set in carry, the stance blends to
the run carry. The blends are critically damped followers, so a mode can flip on any frame without a pop.

## What it does

| Part | How |
| --- | --- |
| Grip | Right hand on `attach_grip_primary`, left hand on `attach_grip_support`. Limb IK with a pole per class and stance, and limit-aware elbow choice on HIGH. Wrist ulnar deviation is widened to 45° for the pistol grip angle (`WEAPON_LIMIT_OVERRIDES`). |
| Pistol ADS | The rear sight is placed on the line from the dominant (right) eye to the target, `eye` m ahead of it. In isosceles the head drops forward and the shoulders roll forward. Weaver adds a chest turn and a bladed support arm. |
| Rifle ADS | The stock sits in the shoulder pocket (`pocket`, 3 cm high for an upright head). The cheek weld turns the neck and head so the right eye lies on the sight line, within the joint limits. What the head cannot cover moves the rifle, never the sights. |
| Aim | Yaw and pitch are spread over spine, chest and upperChest (`SPINE_SHARE`). The head looks at the target. The muzzle is re-aimed through the target after every correction, and is exact while the hand stays within 7° of its planned rotation. |
| Recoil | A damped spring (ζ 0.7) on muzzle rise, sideways jitter and rearward kick, plus a slow climb that recovers over `recover` s. Rifles pass some of it into the chest and right shoulder. Seeded per character. |
| Reload | Keyed support-hand paths per mechanism: pistol (mag out, pouch, insert, slide rack when empty) and rifle (strip, pouch, insert, charging handle). The keys live in the support, weapon, magwell, mechanism or hip space, so they follow the weapon. The weapon tilts into a reload workspace and the head looks at the magwell. |
| Draw / holster | From `MOUNTS` (`hip-right`, `thigh-right`, `back` sling, `belt-left`), driven by the class `draw`/`stow` times. The weapon leaves the mount only as the hand pulls it. |
| Melee | Knife and sword: hammer grip with the free hand up as a guard (`offGuard`). Bat: two hands, tip up and back over the right shoulder in guard, resting on the shoulder in carry. |
| Swings | Keyed per class in `swings` (knife slash and thrust, sword cut and thrust, bat swing): hand point, blade pitch / yaw / roll, torso twist and lean, and a pelvis turn, interpolated by a Catmull-Rom Hermite between keys, from the guard and back to it. The pelvis turns first on planted feet (leg IK re-plants both feet and turns the knees half as far), the chest follows, so the wind-up coils the shoulders against the hips and the contact releases them. A weapon heavier than the class reference (`massKg`) swings slower by the square root of the mass ratio, clamped to 0.85–1.25. Melee arms solve without joint limits: the keys are authored inside the reach. |
| Block | `input.block` (0..1) blends the guard into the class `block` stance: knife forearm up, sword blade across above the head, bat held across the face with the barrel to the right. A swing cancels it. |

## Data

- `CLASSES` (`classes.js`): one table per pose class (pistol, rifle, knife, sword, bat), with stances `carry`, `run`,
  `hip`, `ads`, `weaver`, `guard`, `block` and `reloadSpace`, plus poles, holster mount, draw/stow times and the recoil
  profile. Melee classes add `swings` (`{ dur, endYaw?, keys: [{ u, ev?, at, pitch, yaw, roll, twist, lean, hips }] }`,
  fields left out are held from the key before; torso-frame angles, + yaw to the left, + pitch down) and the default
  `swing`.
  `opts.tune` merges per-class overrides without editing the tables.
- `CLASS_ALIASES` map catalog classes onto pose classes: smg, shotgun, carbine and all rifles → rifle; revolver →
  pistol; machete and crowbar → sword; club and pipe → bat; a held throwable → knife grip.
- `weaponDescriptor(entry, sockets)` reads `attach_*` sockets as arrays or `{ position, quaternion }`. A socket
  rotation overrides the class hand frame (−Z fingers, +Y back of the hand). W2 catalog entries work as they are:
  `firearm.reload`, `firearm.mechanism_axis_local`, `firearm.magazine_insertion_axis_local`, `dimensions.mass` and
  `holster`. Every socket that fell back to class proportions is listed in `descriptor.fallbacks`.

## Quality tiers

| Tier | Limit IK | Fingers | Cheek weld | Look-at | Body recoil | Hips lead (melee) | µs per update (rifle ADS, Node 24, 40 NPCs) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| HIGH | yes | yes | yes | yes | yes | yes | ~110–125 |
| MEDIUM | no | yes | yes | yes | yes | yes | ~100 |
| LOW | no | no | yes | yes | no | yes | ~55–70 |
| MINIMAL | no | no | no | no | no | no | ~40–60 |

Arm IK always runs while a weapon is held, because it keeps the hands on the weapon. Far NPCs should also update at a
lower rate. The pose holds between updates.

## Tests

`node --test tests/weapon-pose.test.js` runs from the repo root, with no sync and no npm install. It uses the CC0 base
body joints in `tests/fixtures`. It covers:

- palms within 1.5 cm on both grips;
- the pistol rear sight within 1.5 cm of the eye line, and the rifle eye within 1.5 cm of the sight line;
- stock within 4 cm of the pocket;
- muzzle within 1.5° of the target on HIGH, MEDIUM and LOW, for targets ahead, high, low, left and right;
- neck and head inside the joint limits during the weld;
- low-ready muzzle angle;
- smooth ADS blends;
- recoil peak, settle and climb;
- reload event order and magazine travel;
- draw, switch and holster without jumps;
- melee guards;
- melee swings on every tier: wind-up before contact, events in order, the tip at contact in front of the body and
  toward the target, the hand on the grip within 2 cm, both feet within 2 cm of where they stood, the hips turning
  (except on MINIMAL);
- melee weight: bat slower than sword slower than knife, a heavier bat slower than the reference, no swing for
  firearms or while drawing;
- blocks for knife, sword and bat with both hands on the weapon, cancelled by a swing;
- every W2 catalog entry;
- finite poses on every tier.
