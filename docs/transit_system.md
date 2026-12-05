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
