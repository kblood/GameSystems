# transit: public transport for any engine

`extensions/transit` is engine-free (no three.js import; the boundary test enforces it). It models lines, stops and stations,
day/night timetables, vehicles that follow a path (a road route resolved by the game, or a rail spline), passenger queues,
boarding, fares, block signalling, disruption and a driver-job score. The game supplies the roads, the visuals and the people.

```js
import { compile, createTransit } from './extensions/transit/index.js';
const net = compile(def, { resolve: (line) => lanePolylineFor(line) });   // roads: the game resolves the centreline
const transit = createTransit(net, { hooks: { attach(run) { /* spawn a traffic car, return true */ }, detach(run) {} } });
transit.update(dt, { hour, observers: [{ x, z }] });                      // every frame
```

## Data (`gamesystems.transit.v1`)

`stops[]` (`id`, `name`, `at: [x, z]`, `kind: 'bus' | 'station'`, `rate` passengers per minute at demand 1) and `lines[]`
(`id`, `mode: 'bus' | 'metro' | 'tram'`, `service: { day, night, peak }` headways in seconds, `null` = no service,
`stops: [ids]`, `loop`, `path` centreline for rail, `track` offset of each direction, `vehicle`, `fare`). A line without
`path` gets its centreline from `resolve(line)` (roads). The layout (W0) replaces this JSON; the code does not change.

## Levels of detail

| level | who moves it | cost |
|---|---|---|
| `schedule` | closed form: `position = timetable(time - departure - delay)` | one binary search per run per frame |
| `sim` | the core's follower (rail): stops at platforms, obeys blocks and closures | a few arithmetic ops |
| `external` | the game (a bus as a traffic car), through `report()` | game's own cost |

Runs within `near` metres of an observer are promoted (up to `maxNear`), and handed back to the schedule with a continuous
delay when the observers leave. A run that is watched or carries a rider rolls into another cycle instead of vanishing.

## Runtime API

- `update(dt, { hour, observers })`, `period()`, `stats`, `runs`, `line(id)`, `stop(id)`, `on(type, fn)` (`spawn`, `retire`, `level`, `arrive`, `depart`, `board`, `leg`, `cycle`, `closure`, `reopen`, `suspend`).
- Buses: `report(run, { x, z, y, yaw, v })` each frame; the core detects arrival at the next stop, runs the dwell (longer with more boarding) and departs; the game reads `run.phase`, `run.next` (the target stop event `line.profile.stops[run.next]`), `run.dwellLeft`.
- Players: `board(run)`, `alight(rider)`, `skipTo(run, stopIndex)`, `etaTo(run, stopIndex)`, `arrivals(stopId, n, { ends })` (`ends` also lists the arrival that closes a loop or ends a leg), `queue(stopId)`, `setDriver(run, 'player')`, `ensureNear(run)`.
- Disruption: `closeSection(lineId, { leg, s })`, `clearClosure(id)`, `suspend(lineId, seconds)`, `holdAtStop(run, seconds)`, `delay(run, seconds)`, `aspects(lineId, leg)` for signal lamps, `authority(run)`.
- Poses: `run.pose`, `cars(run)` for multi-car trains.
- Parts: `createPath`, `buildCycleProfile`, `createFollower`, `createBlocks`, `createFares`, `createQueues`, `createShift`, `periodAt/headwayAt/demandAt`.

## Rules

- Time is simulation seconds. The hour only selects the period (night 22-5, peak 7-9:30 and 16-18:30, otherwise day) and the passenger demand.
- Deterministic for a seed (queues, boarding).
- A closure holds a run at its position by adding delay; the delay then decays at 3% so service recovers.

## Stop furniture (`shelter.js`, `shelter-view.js`)
`busStopFurniture(stop, { lines, kerb, spec, shelter })` describes a bus stop's furniture as data, for any engine: a three-bay glass
shelter (thin steel posts and rails, a flat roof plate that overhangs the kerb side with a line-colour fascia, a slatted bench on two
legs, a lean rail), an illuminated double-sided panel at the upstream end (a network map inside, an advert outside) and the stop pole
by a stopped bus's front door, with a double-sided flag and a timetable case. It returns `boxes` (oriented boxes a host draws in its
own box batch; the glass walls have hidden solid colliders) and `panes` (flat quads: 'glass', 'map', 'advert', 'flag', 'timetable').
The shelter backs onto the buildings: the right of travel when traffic keeps right (`kerb: 'right'`).

`shelter-view.js` (three.js, not exported from the index: import it directly) draws the panes: `createShelterPanes({ THREE, parent,
range })`, `add(panes, { y })` once per stop, `update(eye, { night, sky })` per frame. All panes share one instanced draw; only those
within `range` of the eye are uploaded, so the draw disappears where no stop is near. The map, adverts, flags and timetable are painted
into one canvas atlas from `SHELTER_ART` (original, generic drawings; pass `art` to replace them).
