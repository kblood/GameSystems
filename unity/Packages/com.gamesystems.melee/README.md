# GameSystems Melee

Fists, street weapons, combos, guard, sidestep, takedowns, stagger and NPCs that fight in turns, without an engine
reference. It is a port of the browser kit `extensions/melee` and of the fight rules in OpenCity's
`src/game/combat/melee.js` and `pedestrians.js`. Deterministic for a seed, no allocation per tick, no gore: a fight ends
with someone on the ground, who gets up again unless the host's health says otherwise.

The arena decides *what happens*; the host owns bodies, health, animation, sound, witnesses and the wanted level.

## Use

```csharp
var arena = new MeleeArena(capacity: 32, world, new MeleeConfig { MaxNpcFighters = MeleeTier.Of("HIGH").Fighters }, seed);
FighterId me = arena.Add(FighterSetup.Player(tag: 0), x, y, z, yaw);
FighterId him = arena.Add(FighterSetup.Civilian(tag: walker, BrainProfile.Regular), x2, y2, z2, yaw2);

// on input
arena.Press(me, MeleeInput.Light);          // Heavy, Butt, Takedown; Dodge with side -1 left, +1 right, 0 either
arena.Guard(me, held);

// every frame
arena.SetPose(me, x, y, z, bodyYaw, cameraYaw, grounded);   // and everyone else
arena.Tick(dt);
for (int i = 0; i < arena.EventCount; i++) { ref readonly MeleeEvent e = ref arena.Event(i); /* health, sound, witnesses */ }
arena.View(him, out MeleeView v);           // clip and time, facing, wanted walk, body state
```

Metres, seconds, radians, feet positions, y up. Forward is (sin yaw, cos yaw) and + side is (cos yaw, -sin yaw): Unity's
own frame (`yaw = eulerAngles.y * Deg2Rad`, + is right). Doubles throughout.

| Type | What |
|---|---|
| `MeleeMove` | An attack as data: `WindUp`, `Active`, `Recovery`, `Reach`, `Arc`, `Damage`, `Impulse` (stagger), `Height`, `Cost`. Make one with `Strike` (phases) or `Timed` (window), `Takedown`, `Dodge`; `With(weapon)` scales it |
| `MoveSet` | The light chain, heavy, butt, dodge and takedowns of a pair of hands: `Fists`, `Firearm` (gun butt only), `For(MeleeWeapon)` (the browser: fists with a tool in them), and (0.2) `Swung(MeleeWeapon)`, `Bat`, `Crowbar`: across, back across, down from over the head |
| `MeleeWeapon` | `Bat`, `Crowbar`, `Pipe`, `Knife` with the ids, clip families and scales of `export/weapons/manifest.json` |
| `MeleeArena` | Everyone near a fight. `Add` `Remove` `SetPose` `Shift` (floating origin) `Press` `Guard` `CycleTarget` `SetMoves` `SetAware` `SetOut` `Interrupt` `Engage` `Disengage` `CanTakedown` `ReportContact` `ResistingArrest` `Tick` `Event` `View` |
| `FighterSetup` | Who someone is: `Player`, `Civilian`, `Officer`, or your own (team, brain, moves, reactions, damage share) |
| `MeleePoses`, `MeleeClip` | (0.2) The motions as body keys: every move, stance, guard, cover, stagger, both sides of the hold, getting up. `MeleePoses.Of(move, moves).Sample(move, v.MoveTime, pose)` fills a `float[PoseChannel.Count]` (hips, spine, wrists, elbows, ankles, tool) without allocating; the limb is out exactly when the contact window opens. The host turns it into bones with its own two-bone IK and aims the contact at the body it meets |
| `BrainProfile` | How an NPC fights: `Regular`, `Police`. No profile: a bystander who only gets hit |
| `MeleeConfig` | Every tunable; the comments say which ones the browser does not have |
| `MeleeFighter`, `FightBrain`, `MeleeGeometry` | The parts, for a host that wants its own arena |

A `FighterId` goes stale when its fighter is removed; calls with a stale id do nothing. `HitReaction` comes from
`com.gamesystems.hitreact`. If the host already runs one for a person, pass it as `SharedReaction`: the arena hits and
reads it, and the host keeps updating it.

### Rules

- **Moves** (damage, stamina, reach): jab 11, 9, 1.24 m; cross 16, 14, 1.32 m; hook 22, 21, 1.19 m; kick 25, 28, 1.58 m;
  gun butt 20, 19, 1.21 m; ground takedown 16, 24; sidestep costs 16. One contact a swing.
- **Combo**: light presses less than 1.1 s apart go jab, cross, hook. A press waits up to 0.17 s for the move under way.
- **Stamina** 100, 30 a second back after 0.42 s. Too little for a move: `Exhausted`.
- **Guard** covers about 69 degrees to each side, lets 12 % through and costs 8 + 0.92 x damage. At zero it breaks: 72 %
  of the damage and 0.64 s of stagger.
- **Soft lock**: within 4 m and 66 degrees of the view, the nearest with the angle counted in. Blows go at the lock;
  with `SnapFacing = false` they go where the body faces.
- **Takedowns**: on someone who is down, or (new) a hold from behind on someone unaware, which leaves them down for 12 s
  without damage. The first needs clear room and walkable ground to kneel on. Both stop when the attacker is staggered,
  or when the victim gets up, notices or leaves.
- **NPCs**: a few fight at once (4, 3, 2, 1 by tier), and only one strikes at a time (`AttackersAtOnce`). The others wait
  further out, spread round. Whoever waited longest is next.
- **Crimes**: the player's blows raise `Assault`, at most every 10 s for each victim, with `OnPolice` and `SelfDefence`
  (the victim struck first in the last 30 s). `ResistingArrest` is the browser's rule for officers.

### Different from the browser

- Fair play pauses: 0.15 s between two NPCs' blows, 0.45 s after one landed, 0.6 s after getting up
  (`TurnGap`, `HitGrace`, `GetUpGrace`; 0 each is the browser).
- NPCs waiting for a turn stand 0.85 m further out and keep 1 m apart (`WaitBack`, `Elbow`).
- A weapon's `Speed` changes how long a blow takes; the browser reads it but does not use it.
- The hold from behind and the self-defence flag are new.
- Blows landing in the same step all count, so nobody wins a trade by being first in a list.

## What the Unity lane supplies

**Bodies.** Turn the body to `FaceYaw` when `HasFace`. Walk an NPC by `Forward` and `Side` (m/s in the frame of
`FaceYaw`) through its normal mover, so it still avoids walls. Add the player's `Forward`/`Side` during a sidestep. Cap
walking while `Slowed`, none while `Immobile`. During a ground takedown move the attacker to `AnchorX`, `AnchorZ`: the
blow does not land if the bodies stay closer than 1.03 m. Give a moved origin to `Shift`.

**Hit shapes.** `IMeleeWorld.Blocked`: a ray against walls, cars and street furniture (never people), with the host's
surface code. `CanStand`: walkable ground at a place. The kit's own reach and arc test then needs no colliders. For fists
and weapon shapes from the animated bones, set `HostContacts` and call `ReportContact` while `Phase` is `Active`.

**Who takes part.** Add the player and people within about 8 m; remove them when they are far and not `Engaged` (a fight
ends by itself at 16 m, 38 m for an officer). `SetAware(id, false)` for people who
have not noticed the player (or no hold from behind is possible). `SetOut(id, true)` for the dead, cuffed or seated.
`SetMoves` when the weapon in hand changes. `Engage` when an NPC decides to fight; people with a profile hit back by
themselves, and those without should flee on `Hit`.

**Health.** On `Hit`, `Blocked` and `GuardBroken` take `Damage` from `Target` (`PersonHealth`, `Vitals`; `DamageTaken` is
already counted in) and call `SetOut` when someone is out of the fight.

**Animations.** Pick the clip by `Move.Id` and `Moves.AnimClass`, and set its time from `MoveTime` so that the contact
frame falls in the active window; `MoveSerial` changes with every new move. Needed:

| Clip | Active window (s) of length (s) |
|---|---|
| jab, cross, hook | 0.145-0.218 of 0.42; 0.195-0.282 of 0.52; 0.268-0.36 of 0.64 |
| kick | 0.335-0.437 of 0.81 |
| whip (gun butt) | 0.25-0.334 of 0.59 |
| dodge left and right | safe 0.035-0.255 of 0.39 |
| takedown (kneel by someone lying down) | 0.36-0.44 of 0.94 |
| subdue (hold from behind, both bodies) | 1.0-1.1 of 1.6 |
| ready stance, guard, blocked blow, broken guard | loops and short reactions |
| light and heavy stagger, fall, lying, get up | by `Body`, `Fall`, `GetUp` (or the ragdoll) |
| swings with `bat`, `sword`, `knife` in hand | the light and heavy moves, times divided by the weapon's `Speed` |

**Sounds.** `Swing` whoosh; `Hit`, `Blocked`, `GuardBroken` by `Moves.Weapon` (`Blunt` or not); `Surface` by its code;
`KnockedDown` a body fall; `Exhausted` a breath.

**Inputs.** The browser's keys: left mouse light, right mouse guard, N kick, comma sidestep, period next target, C
takedown, I gun butt. On foot these letters looked free in OpenCityUnity in December 2026 (comma, period and C are used
in vehicles). Left and right mouse are fire and aim, so they mean melee only without a gun in hand. A gamepad needs a
layout; RB looked free on foot.

**Police and witnesses.** `Assault` is the crime: send it to `com.gamesystems.wanted` as `Crimes.Assault`, or
`Crimes.PoliceAssault` with `OnPolice`, with the place for witnesses. Whether `SelfDefence` is excused is the game's
choice. Officers may use force on someone while `ResistingArrest`. Let bystanders notice `Swing` and `KnockedDown`.

## Animation candidates (CC0)

Licences read on the pages in December 2026. Nothing is copied here; record what a game takes in its asset ledger.

| Pack | Useful for |
|---|---|
| [Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html) by Quaternius ([itch.io](https://quaternius.itch.io/universal-animation-library)) | Punch_Jab, Punch_Cross, PunchKick_Enter/Exit, Dodge_Left/Right, Hit_Chest, Hit_Head, Hit_Stomach, Hit_Shoulder_L/R, Hit_Knockback, Sword_Attack |
| [Universal Animation Library 2](https://quaternius.com/packs/universalanimationlibrary2.html) by Quaternius ([itch.io](https://quaternius.itch.io/universal-animation-library-2)) | Melee_Hook, Melee_Uppercut, Melee_Knee, Melee_Combo, Sword_Block, light to heavy sword swings for bat, bar and pipe |
| [KayKit Character Animations](https://kaylousberg.itch.io/kaykit-character-animations) by Kay Lousberg | One and two handed, unarmed, blocking, getting hit; made for stylised proportions |
| [Humane Basics](https://oudarya.itch.io/human-basics) by oudarya | Melee attacks, blocks, impacts, falls |

The clip names come from Quaternius' [animation viewer](https://quaternius.com/animviewer.html); which library, and which of
its free or paid downloads, holds each one was not checked. No CC0 clip was found for the two paired moves (`takedown`,
`subdue`). The browser's keyed poses in `extensions/melee/poses.js` (original, MIT) cover the ground takedown.

## Tests

`cd unity/dotnet/GameSystems.Melee.Tests && dotnet test`. `Goldens/melee.json` holds runs of the browser kit; make it again
with `node Goldens/generate.mjs`. The brawl test prints its timing: 200 people fighting and 200 looking on.
