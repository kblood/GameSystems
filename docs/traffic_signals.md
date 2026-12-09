# traffic-signals: actuated junction control for any engine

`extensions/traffic-signals` is engine-free (a test enforces it). One `createSignalController(plan)` runs one junction as a single-ring
sequence of stages. The game builds detector readings from its own lanes, advances the controller, and reads the phase back for traffic,
pedestrians and the signal heads.

```js
const controller = createSignalController({
  rest: 'x',                                   // where the signal rests with no demand ('last': the stage it is on)
  stages: [
    { id: 'x',   green: 'x',   min: 8, max: 20, gap: 2, clear: 2.3, recall: true },   // main street: called every cycle
    { id: 'x:1', green: 'x:1', min: 3, max: 3,  gap: 0, clear: 1 },                    // protected left, on call, fixed time
    { id: 'z',   green: 'z',   min: 5, max: 12, gap: 2, clear: 2.3 },                  // side street, on call, gaps out
  ],
  pedestrian: { walk: 5, clear: 1, lockout: 24 },                                      // exclusive interval, on a pedestrian call
  coordination: { cycle: 50, offset: 12, yield: 22, stage: 'x' },                      // optional green wave
});
controller.advance(now, { z: { call: true }, x: { extend: true } }, pedestrianWaiting);
controller.phase();          // { green, pedestrian, stage, interval: 'green'|'clear'|'ped'|'pedclear', remaining }
```

- **Timing.** `min` is the shortest green (queue discharge). After it, the green ends when nothing extended it for `gap` seconds (gap-out),
  or `max` seconds after the first conflicting call (force-off). `clear` is the all-red after the stage. A stage with `recall` is called
  every cycle; others need a `call`. With nothing else wanted the signal rests on `rest` (or where it is), so an empty main street stays green.
- **Readings.** `readings[stageId] = { call, extend }`: `call` latches until the stage is served, `extend` restarts the gap timer (a vehicle in
  the approach, the dilemma zone included). `pedestrian` latches a call for the exclusive pedestrian interval, at most one per `lockout`.
- **Determinism.** Time is an integer count of `step` seconds (0.1). The same readings on the same update times give the same phases on
  every machine, and `advance` gives the same result at any update rate for readings that only change on ticks.
- **Save / load.** `snapshot()` is plain JSON, `restore(snapshot)` continues exactly. A junction nobody advanced for `maxCatchUp` (120 s)
  restarts at rest rather than replaying the gap.
- **History.** `stateAt(time)` and `sinceGreen(group, now)` answer from the last 48 changes, for red-light checks and replays.
- **Coordination.** The coordinated stage hands the green on only after the local clock `(time + offset) mod cycle` has passed `yield`;
  other stages start only after it and are forced off at the wrap. Offsets staggered by the travel time between junctions give a green wave.

OpenCity's use: `src/systems/traffic/actuated.js` (plans per junction, detectors from the lanes) and `docs/evidence/sig-1/README.md` there.
