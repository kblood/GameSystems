# Perception, social and barks

Three engine-free extensions that let ambient people notice things, treat each other and the player differently, and speak short voiced lines ("barks"). OpenCity is the first host (lane V2, `src/game/social/`). Nothing here imports three.js, touches the DOM, reads a clock or calls `Math.random`. Randomness is injected, and time advances through `step(dt)`. The one exception is `barks/web-audio.js`, which uses the Web Audio context the host passes in.

| Extension | Depends on | Pure | Files |
|---|---|---|---|
| `perception` | `ai` (sight model), `host` (default host extension only) | yes | `core.js`, `spatial.js`, `stimuli.js`, `index.js` |
| `social` | none | yes | `temperament.js`, `memory.js`, `interaction.js`, `conversation.js`, `follow.js`, `initiative.js`, `dialogue.js`, `index.js` |
| `barks` | none | yes, except `web-audio.js` | `categories.js`, `manifest.js`, `voices.js`, `scheduler.js`, `web-audio.js`, `index.js` |

Tests: `webxr-demo/tests/perception-social-barks.test.js` (20 cases, including a fake `AudioContext`) and `webxr-demo/tests/social-dialogue.test.js` (10 cases for talks).

## perception: one stimulus channel for every NPC kind

Pedestrians, officers, drivers and animals all notice the world through one system, so it is not built again for each kind.

```js
import { createPerceptionSystem } from '.../perception/index.js';
const perception = createPerceptionSystem({ quality: 'mid', raycast: (from, to) => blocked, onPerceive });
perception.addPerceiver('ped-12', { x, y, z, yaw, profile: 'pedestrian', data });
perception.move('ped-12', x, y, z, yaw);
perception.emit({ kind: 'gunshot', position: [x, y, z], sourceId: 'player' });
perception.emit({ kind: 'weapon', x, y, z, sourceId: 'player', key: 'player:weapon' });   // continuous: re-emit each tick
perception.step(dt);                                                                      // visits a slice of perceivers
perception.witnesses(x, z, 30, { kind: 'gunshot', within: 10 });                          // who saw or heard it
```

**Stimuli** (`STIMULUS_KINDS`). Each kind has a hearing radius, a sight distance, salience, threat, duration, `occlude` (walls muffle it) and `crime` (a witness may report it). The kinds are gunshot, explosion, scream, crash, impact, carjack, assault, body, weapon, aim, near_miss, bump, yell, insult, honk, siren, lightning and presence.

A stimulus with a `key` is continuous: emitting the same key again refreshes the live stimulus rather than adding a new one. A one-shot stimulus notifies each perceiver once. A continuous one notifies it again only after the profile's `repeat` seconds.

**Profiles** (`PERCEIVER_PROFILES`):

| Profile | Sight range (m) | Half angle (°) | Hearing | Threshold |
|---|---|---|---|---|
| pedestrian | 30 | 75 | ×1 | 0.12 |
| police | 42 | 85 | ×1.15 | 0.08 |
| animal | 24 | 140 | ×1.6 | 0.05 |
| driver | 36 | 60 | ×0.55 | 0.15 |

**Senses.**

- Sight uses the `ai` extension's `sightRate` (the guard model), scaled by `setEnvironment({ light, visibility })`, so a pedestrian witness and a guard judge distance, periphery and darkness the same way.
- Hearing is `1 − d / radius`. Through a wall it is multiplied by the ai extension's `occludedHearing`.
- A notice above the profile threshold calls `onPerceive({ perceiver, stimulus, strength, sense, distance })` and becomes a short memory record that `witnesses()` and `recall()` read.

**Cost.** Perceivers live in a flat uniform-grid hash (`createSpatialHash`, integer cell keys, reused buckets). `step()` visits a round-robin slice each call under a per-tier ray budget. A check deferred for lack of rays is retried on the next step, never dropped. Tiers change latency, never what a visit decides.

| Tier | Perceivers per step | Rays per step | Max stimuli |
|---|---|---|---|
| minimal | 6 | 2 | 24 |
| low | 10 | 4 | 32 |
| mid | 16 | 6 | 48 |
| high | 24 | 10 | 64 |

The default export is a host extension. It listens to `stimulus:emit` on the host bus and steps with the host.

**For police and fauna.** Police response can read `witnesses()` for "who saw it" instead of keeping its own line-of-sight list. A fauna lane registers animals with the `animal` profile and reacts in its own `onPerceive`.

## social: temperament, verbs, witnesses, conversations, following, initiative

**Temperament and mood.**

- `rollTemperament(random, { age, build, district })` returns `{ boldness, nerves, warmth, temper, chattiness, label }`. The label is one of timid, friendly, chatty, reserved, grumpy, tough or hothead.
- `createMood()` returns `{ fear, anger, rapport, suspicion, annoyance }`. `stepMood` decays it, and `moodFromStimulus` raises fear or anger by threat and temperament.

**Session memory only.** `createShortMemory({ limit: 8, ttl: 180 })` keeps a bounded list of recent events: who insulted me, who I saw with a gun. Nothing is permanent per person. A host makes lasting consequences through its own systems, such as a wanted level.

**Player verbs.** `respond(person, verb, ctx, now, random)` takes `verb` = greet, compliment or insult. `ctx` = `{ by, armed, aiming, inVehicle, night, wanted, district, distance }`. It returns `{ outcome, bark, state, hold, intensity, report, reason }`.

| Outcome | State | Hold (s) | Bark |
|---|---|---|---|
| smile | friendly | 3 | greeting |
| nod | neutral | 2 | greeting |
| ignore | neutral | 0 | none |
| brush_off | annoyed | 1.5 | mind_your_business |
| retort | annoyed | 3 | insult_reply |
| threaten | hostile | 4 | threaten |
| fight | hostile | 0 | threaten |
| flee | afraid | 0 | flee |
| cower | afraid | 4 | gunfire_panic |
| call_police | afraid | 5 | call_police |

Escalation follows from temperament, mood and short memory:

- Being aimed at, or high fear, makes a person cower or flee, and they report `menacing`.
- Three greetings inside 20 s earn a brush-off.
- Insults build a score. A hothead fights on the second insult. From a car, a fight is clamped to a threat.
- A timid person flees, or calls the police and reports `harassment`.

`report` is a hint for the host's wanted system, not a crime record.

**Witnesses.** `witnessReaction(person, stimulus, ctx)` returns `{ action, bark, look }`. The action is one of flee, cower, call_police, step_aside, comment, look or none. The same drawn weapon makes a nervous person step aside and a bold one stare or comment. An unarmed stranger at most gets a glance, or a hello from the warm and chatty.

**Conversations.**

- `createConversation(a, b)` and `stepConversation(c, dt)` alternate turns, asking for a `smalltalk` line with `{ pair, role }`, so packs with question and answer pairs keep them together. The host calls `spoke(c, seconds)` when a line's length is known.
- `observeConversation(c, distance, speed, dt)` tracks an eavesdropper. Inside 9 m the conversation can be overheard. Lingering inside 3.6 m at a walk builds up. After 5 s the bolder speaker says "mind your business" (`warn`), and after 10 s they break it up (`leave`).

**Following.** `updateFollow(tracker, person, follower, dt, temperament, random)` builds a score while the follower stays behind the person (inside 70° of their back), 1.5–14 m away, and keeps pace. A follow that began while the person walked carries on through their stops at the full range. Near someone who has stood still all along, only lurking within 4.5 m (`lurkDistance`) counts, so a bystander waiting near a bus queue or a bench is not following anyone. The phases are:

1. `glance` at 4.
2. `uneasy` at 9: a suspicious remark and a faster walk.
3. `react` at 16: confront, flee or call the police, chosen by temperament.

After reacting there is a 30 s rest.

**Talks the player starts** (`dialogue.js`). A short exchange with one person, answered by temperament, mood, short memory and the situation.

```js
const o = openTalk(person, { role: 'clerk', armed, aiming, wanted, night, rain, injured }, now, random);
if (o.open) {
  talkChoices(o.session);                               // ['directions', 'rumour', 'chat', 'flirt', 'threaten', 'help']
  const r = answerTalk(person, o.session, 'flirt', ctx, now, random);
  // r = { bark, stance, effect, report, outcome, end, endBark, reason }
}
stepTalk(o.session, dt, { distance });                  // ends it when the player walks off or keeps them waiting
closeTalk(person, o.session);                           // { bark: 'talk_bye_warm' | 'talk_bye_curt' }
```

- **Roles.** `civilian`, `clerk`, `passenger` and `police` pick different openers and answers. A clerk is paid to be pleasant; an officer arrests a wanted player and never gossips.
- **Opening.** A gun decides first (aimed at: cower or flee, report `menacing`). A nervous person who saw the player commit a crime (`saw:<kind>` in short memory, the last 180 s) flees; a bold one talks, wary. A grudge (a recent insult or threat) refuses or threatens; a fourth talk inside 30 s is brushed off. Otherwise a score from warmth, rapport, suspicion, annoyance, anger, chattiness, night, a drawn weapon and the wanted level gives the stance: `warm`, `neutral` or `wary`, or a refusal.
- **Opening lines by situation.** `talk_open_armed`, `talk_open_wanted`, `talk_open_witnessed`, `talk_open_night`, `talk_open_warm`, `talk_open_wary`, `talk_open`, and the role openers `talk_clerk_open`, `talk_passenger_open`, `talk_police_open`, `talk_police_armed`.
- **Choices.**

| Choice | Answer | Effect for the host |
|---|---|---|
| directions | `talk_directions` (or `talk_no_info` when wary) | `{ kind: 'directions', to }` (`to`: null, `atm`, `police`, `medical`) |
| rumour | `talk_rumour` when they know (chattiness, rapport), else `talk_no_info`; an officer warns instead | `{ kind: 'rumour' }` |
| chat | `talk_chat`, `talk_chat_rain`, `talk_chat_night` or a role chat; builds rapport | none |
| flirt | `talk_flirt_yes` / `maybe` / `no`; asking again costs; a timid person pestered three times calls the police | a clerk who likes it: `{ kind: 'discount', factor: 0.9, seconds: 600 }` once |
| threaten | a bold hothead defies (`fight` or `threaten`); others comply and may report (`harassment`, or `menacing` when armed); an officer: `arrest` + `menacing` | clerk: discount 0.8; armed: `{ kind: 'gift', amount }`; else a rumour |
| help | money from the kind (once), cover when wanted (`talk_help_hide`), a clinic when injured | `gift`, `cover`, `directions` |

- **Ending.** Each person has a patience (2 to 7 turns by chattiness and stance). A stance that turns hostile or afraid ends it. `stepTalk` ends it after `leaveDistance` (6 m) or `idleTimeout` (14 s).
- **No new memory.** Talks note `talk` and `talk:<choice>` in the same session memory; lasting results go through the host's own systems (wanted, prices, money, the map).

**Initiative.** `pickInitiative(person, ctx, dt, random)` is a Poisson draw scaled by chattiness. It can produce:

- a comment on a weapon, an injury or a car;
- weather small talk, or "aww" at an animal;
- begging (people the host marks as beggars);
- trouble (hot-tempered and bold people, more at night).

The host rate-limits city-wide.

## barks: voice packs, voice choice, scheduling, playback

**Categories** (`BARK_CATEGORIES`, including the `talk_*` lines, each with a fallback to an older category so a small pack still answers). Each has a priority, a city-wide cooldown, a per-speaker cooldown, a range, an optional `fallback` category, and an accessibility `caption` used when a line has no text. `categoryChain` follows fallbacks without cycles.

**Manifest** (`parseVoiceManifest`, `loadVoiceManifest(url, fetchJSON)`). A pack is `<voice>/<category>/<line>.<ext>` plus `manifest.json`. These shapes are accepted, so a generated pack drops in without code changes:

```json
{ "voices": [ { "id": "f_young_1", "sex": "female", "age": 0.25, "build": "slim", "tags": [],
                "lines": { "greeting": [ { "file": "l01.opus", "text": "Hi!", "duration": 0.8 }, "l02.opus" ] } } ] }
{ "voices": { "f_young_1": { "sex": "female", "age": "young", "categories": { "greeting": ["l01.opus"] } } } }
{ "voices": [ { "id": "m_old_1", "lines": [ { "category": "greeting", "file": "m_old_1/greeting/l01.opus" } ] } ] }
{ "files": [ "f_young_1/greeting/l01.opus" ], "voices": { "f_young_1": { "sex": "female" } } }
```

**Field values.**

- **Age**: a number from 0 to 1, years (any value above 1), or a word: child, young, adult, middle or old.
- **Build**: a number from −1 to 1, or a word: slim, average, heavy or muscular.
- **Sex, age and build from the id**: when the manifest leaves them out, they are taken from words in the id, for example `m_old_heavy`.
- **Smalltalk pairs**: set `{ pair, role }` on the line, or name the file like `pair03_a.opus`.
- **Problems**: listed in `problems`, never thrown.

**Voices.** `pickVoice(manifest, { sex, age, build, tag, seed })` makes a deterministic, scored choice. The same person (seed) keeps one voice, and look-alikes spread over every voice within `spread` of the best score. Police-tagged voices are kept for uniforms.

**Scheduler.** `createBarkScheduler({ resolve, random, quality, noRepeat, refDistance, onStart, onEnd })` handles `request({ speakerId, voice, category, x, y, z, priority, self, interrupt, delay, text })`. It checks these rules, in order:

1. Unknown category.
2. The speaker is already talking.
3. The city-wide cooldown.
4. The per-speaker cooldown.
5. Range from the listener (the player's own `self` lines ignore range).
6. Concurrency: a request preempts the lowest-priority active bark below its own priority, else the request gets `busy`.

Line choice avoids the voice's last `noRepeat` lines in that category and the last few texts anyone said. Gain falls off with a smoothstep from `refDistance` to the category's range.

Concurrency per tier (`BARK_TIERS`): minimal 1, low 2, mid 3, high 4. A line without audio still runs as a caption, with a duration estimated from its text.

**Player** (`createBarkPlayer({ context, output, maxBytes, maxLoads })`).

- **Lazy.** Lines are fetched and decoded on first use, de-duplicated, with at most `maxLoads` in flight. A line not ready within `lateness` is skipped; its caption still shows.
- **Bounded.** Memory is a byte-bounded LRU over decoded PCM, and lines that are playing are never evicted.
- **Envelope.** Each line gets an amplitude envelope (30 frames per second, one byte per frame) computed once. `handle.level()` is a table lookup a host can use to bob a head or move a jaw without an `AnalyserNode` per voice.
