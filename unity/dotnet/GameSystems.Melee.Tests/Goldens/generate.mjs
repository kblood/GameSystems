// Goldens for com.gamesystems.melee from the browser kit: node unity/dotnet/GameSystems.Melee.Tests/Goldens/generate.mjs
import { writeFileSync } from 'node:fs';
import { createFightBrain, createMelee, MELEE_TIERS, MOVES, selectMeleeTarget } from '../../../../extensions/melee/index.js';

const STEP = 1 / 180;
function mulberry32(seed) {
  let a = seed | 0;
  return () => {
    a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const strikes = ['jab', 'cross', 'hook', 'kick', 'whip'], kinds = Object.keys(MOVES);

const moves = Object.entries(MOVES).map(([id, m]) => ({ id, duration: m.duration, open: m.events[0].t, close: m.events[1].t,
  cost: m.cost, reach: m.reach ?? 0, arc: m.arc ?? 0, damage: m.damage ?? 0, impulse: m.impulse ?? 0, height: m.height ?? 0 }));

// One fighter, a random script of calls; ops: [step, 's', kind, side, ok] start, ['g', held] guard, ['r', kind, facing, defence, damage, impulse]
// receive, ['i', seconds] interrupt. states: [step, stamina, move time or -1, guarding, staggered]. contacts: steps with a contact query.
function fighterRun(seed, steps) {
  const random = mulberry32(seed), ops = [], states = [], contacts = [];
  let step = 0, landAt = 0;
  const f = createMelee({ contact: () => { contacts.push(step); return --landAt <= 0; } });
  for (step = 1; step <= steps; step++) {
    const roll = random();
    if (roll < .02) {
      const kind = kinds[Math.floor(random() * kinds.length)], side = random() < .5 ? -1 : 1;
      landAt = 1 + Math.floor(random() * 20);
      ops.push([step, 's', kind, side, f.start(kind, side), landAt]);
    } else if (roll < .035) { const held = random() < .7; f.guard(held); ops.push([step, 'g', held]); }
    else if (roll < .05) {
      const kind = strikes[Math.floor(random() * strikes.length)], facing = random() * 2 - 1, r = f.receive(MOVES[kind], facing);
      ops.push([step, 'r', kind, facing, r.evaded ? 1 : r.blocked ? 2 : r.broken ? 3 : 0, r.damage, r.impulse]);
    } else if (roll < .052) { const seconds = random() * .4; f.interrupt(seconds); ops.push([step, 'i', seconds]); }
    f.update(STEP);
    if (step % 9 === 0 || ops.at(-1)?.[0] === step) states.push([step, f.stamina, f.action?.t ?? -1, f.blocking, f.staggered]);
  }
  return { seed, steps, ops, states, contacts };
}

// frames: [distance, stamina, busy, threat, canAttack]; intents: [frame, advance, side, guard, move or null, move side]
function brainRun(seed, profile, count) {
  const inputs = mulberry32(seed + 1000), think = createFightBrain(mulberry32(seed), profile), frames = [], intents = [];
  let distance = 3, threat = 0, serial = 0;
  for (let i = 0; i < count; i++) {
    distance = Math.max(.6, Math.min(3, distance + (inputs() - .53) * .12));
    if (inputs() < .04) threat = threat ? 0 : ++serial;
    const frame = [distance, 20 + inputs() * 80, inputs() < .15, threat, inputs() < .7];
    frames.push(frame);
    const intent = think((i + 1) / 60, { distance, stamina: frame[1], busy: frame[2], opponent: threat ? { id: threat } : null, canAttack: frame[4] });
    if (intent) intents.push([i, intent.advance, intent.side, intent.guard, intent.move, intent.move === 'dodge' ? intent.side : 0]);
  }
  return { seed, profile, frames, intents };
}

function targetCase(random) {
  const people = Array.from({ length: 1 + Math.floor(random() * 6) }, (_, id) => ({ id, position: { x: random() * 9 - 4.5, z: random() * 9 - 4.5 } }));
  const yaw = random() * 6.28 - 3.14, current = random() < .6 ? Math.floor(random() * people.length) : -1, cycle = random() < .5;
  return { people: people.map(p => [p.position.x, p.position.z]), yaw, current, cycle,
    want: selectMeleeTarget(people, { x: 0, z: 0 }, yaw, current, cycle)?.id ?? -1 };
}
const random = mulberry32(99);
const golden = { source: 'extensions/melee (controller.js, brain.js)', tiers: MELEE_TIERS, moves,
  fighters: [1, 1704, 20261222].map(seed => fighterRun(seed, 3000)),
  brains: [brainRun(5, { aggression: .6, guardChance: .46 }, 1500), brainRun(1704, { aggression: .9, guardChance: .62 }, 1500)],
  targets: Array.from({ length: 300 }, () => targetCase(random)) };
writeFileSync(new URL('./melee.json', import.meta.url), JSON.stringify(golden) + '\n');
console.log(golden.fighters.map(f => [f.ops.length, f.contacts.length]), golden.brains.map(b => b.intents.filter(i => i[4]).length),
  golden.targets.filter(t => t.want >= 0).length);
