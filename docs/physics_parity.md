# Physics parity: cannon-es vs Jolt

The vehicle stack (`extensions/vehicle`, the raycast-wheel solver in `extensions/vehicle-dynamics`, crash damage) runs unchanged
on both physics backends. This harness proves it behaves the same on Jolt as on cannon, or better where cannon was physically wrong.
It lives in `webxr-demo/tests/parity/` and `webxr-demo/scripts/parity-*.mjs`; nothing in `extensions/` is modified.

## Run it

```sh
cd webxr-demo
node scripts/parity-compare.mjs                      # both backends, ~20 s, writes tests/parity/results/parity-cannon-vs-jolt.{json,md}
node scripts/parity-compare.mjs --all                # print every metric, not only the non-passes
node scripts/parity-compare.mjs --only damage,brake  # a subset (substring of "<file>.<scenario>")
node scripts/parity-compare.mjs --strict             # known issues (tests/parity/known-issues.json) fail too
node scripts/parity-run.mjs --backend jolt --only performance --out jolt.json   # one backend, raw metrics
node --test tests/parity/parity.test.js              # fast harness self-tests (also picked up by `npm test`)
```

No `npm run sync` or vendor copy is needed: `tests/parity/lib/resolve-hook.mjs` resolves `cannon-es`, `jolt-physics` and `three`
from `webxr-demo/node_modules` so the root `extensions/**` run as they are. Backends are created through the selector
`createPhysics({ backend })` in `extensions/host/physics-backends.js`. `PARITY_JOLT_OPTIONS='{"tier":"high"}'` is forwarded to the Jolt adapter.

Exit codes of `parity-compare.mjs`: **0** no regression, **1** regression beyond tolerance, **2** the candidate backend is missing or a
scenario threw (the comparison is void), **3** usage error or the baseline failed.

Backends accepted by `--baseline/--candidate/--backend`: `cannon`, `jolt`, and for self-tests and diagnosis only:
`cannon-bouncy` (cannon with restitution 0.45; proves the comparator fails on a regression: 21 regressions),
`jolt+force`, `jolt+com`, `jolt+force+com` (Jolt with the two adapter bugs below patched from outside; they must now equal plain `jolt`,
which they do: 0 regressions, same table).

## What is measured

Every scenario is headless, fixed-step (1/120 s), seeded and deterministic (bit-identical across runs on cannon, tested).
Cars are the four real `export/vehicles/*/vehicle.json` models (aster_sedan, halden_suv, mote_hatch, vireo_coupe), on an asphalt box
8.5 km long. 637 metrics per backend.

| scenario | metrics | analytic reference |
|---|---|---|
| performance | 0-60/0-100 km/h time and distance, top speed, launch squat and slip; 100-0 braking distance/time/decel/dive; reverse governor | torque/drag balance, v^2/2a |
| handling | steady cornering at 40/60 km/h (lateral g, understeer gradient, roll, sideslip, yaw rate, limit at steer 0.6); open-loop sine lane change at 60/80; closed-loop pure-pursuit lane change; lateral-force rollover (wheel-lift g); slope rest (10/20 deg brake, handbrake, free roll) and flat idle creep | linear single-track model, static stability, g sin(slope) |
| terrain | 0.15 m curb at 3/10 m/s; 14/20 degree ramps at 10/25 m/s (the stress-test geometry) | |
| damage | flat/rim tire drift, speed loss, ride drop, brake ratio (aster, halden); tire puncture on curb/side strikes; rigid wall at 30/50/60/120 km/h; thin-wall tunnelling at 120/180 km/h; car-vs-car head-on, rear-end, T-bone (mass-aware split) | wall damage curve, inelastic collision |
| stress | airborne landing, handbrake turn, kerb trip (rollover speed), determinism (repeat/chunked frames/seed), tier promotion | ballistic apex |
| adapter | force/impulse at a point, mass properties via kicks on the real chassis, bounce, friction, raycast, free fall, contact report | contract |

## Verdicts and tolerances

`pass` within tolerance | `better` outside tolerance but closer to the analytic ref, inside bounds where cannon is not, or moved in the
metric's good direction (lower creep, higher pass flag) | `info` differs but the metric is chaotic or informational | `known` listed in
`known-issues.json` | `regression` fails the run (outside tolerance in the bad direction, outside validity bounds, or missing/NaN).

Tolerances are per metric in `tests/parity/lib/specs.mjs`, each with its rationale (printed in the JSON `why` field). Classes:

| class | tolerance | why |
|---|---|---|
| booleans, API behaviour, determinism | exact | must not depend on the engine |
| float32 integrations (free fall, contact speed) | 0.1% | Jolt is float32, cannon float64 |
| steady-state (lateral g, roll, braking, top speed, squat) | 2-5% | smooth model; a COM or force-point bug showed as 13% braking |
| understeer gradient | 20% or 0.1 deg/g | difference of two large angles, depends on yaw inertia |
| transients (peak yaw rate, roll, lateral g, tracking error) | 12% | scale with inertia, which differs (see below) |
| contact outcomes (crash dv, wall damage, measured dv) | 8-15% | engines resolve contact differently |
| rollover search, tire puncture | one step (1 m/s) | search granularity |
| open-loop sine offset/heading, handbrake-turn angles, inertia | info | chaotic or a different (more correct) number |

## Current results (`feature/physics-jolt`, with the solver fixes below)

`cannon` vs `jolt`: **664 metrics: 630 pass, 27 better, 7 info, 0 known, 0 regression.** Both backends run all scenarios without error.
(The first report, at e60d0ca, had 637 metrics: 605 pass, 27 better, 5 info; the 27 new metrics are the rollover threshold on all four cars,
the slope-hold cases, the near-threshold T-bone and the top-speed validity bounds. The two new info rows are the adapters' reported delta-v for that T-bone.)

Headline numbers (cannon / Jolt, analytic ref in brackets):

| metric | aster | halden | mote | vireo |
|---|---|---|---|---|
| 0-100 km/h s | 8.575 / 8.575 | 8.40 / 8.40 | 8.867 / 8.867 | 6.133 / 6.133 |
| top speed km/h | 213.5 / 213.5 [217] | 221.8 / 221.8 [226.4] | 198.8 / 198.8 [200.5] | 275.7 / 275.7 [275.9] (was 238.6) |
| 100-0 distance m | 39.53 / 39.54 [38.1] | 39.59 / 39.59 [39.7] | 39.47 / 39.47 [39.6] | 34.69 / 34.69 [34.8] |
| lateral g at 60 km/h | 0.567 / 0.570 | 0.505 / 0.512 | 0.627 / 0.635 | 0.519 / 0.525 |
| understeer deg/g at 60 km/h | 0.43 / 0.39 | 0.83 / 0.74 [0.46] | 1.30 / 1.23 [1.17] | 0.81 / 0.74 [0.54] |
| closed-loop lane 80 km/h, max track err m | 1.02 / 0.98 | 1.16 / 1.12 | 1.05 / 1.03 | 0.95 / 0.93 |
| kerb-trip roll speed m/s | 11 / 12 | 11 / 11 | | |
| wall 50 km/h damage | 0.232 / 0.224 [0.235] | 0.232 / 0.224 [0.235] | | |
| wall 50 km/h rebound m/s [0] | 1.65 / 0.25 | 0.70 / 0.17 | | |

Car-vs-car (cannon / Jolt, momentum ref): head-on dvA 11.4 / 11.0 [15.2], dvB 9.5 / 9.2 [12.6], ratio 1.203 / 1.203 [1.203];
rear-end halden into mote dvB 10.0 / 8.9 [10.3], ratio 0.617 / 0.617; T-bone at 55 km/h dvA **28.5 / 7.8 [8.3]**, ratio 0.91 / 1.20 [1.20].

### Where Jolt is "better" than cannon (27)

* **Wall rebound.** The walls are meant to be inelastic (ref 0). Cannon keeps a residual restitution (1.1 to 7 m/s back out of the wall);
  Jolt 0.1 to 0.6 m/s. Same for `finalSpeed`. Adapter probes agree: bounce ratio 0.05 vs 0.00002.
* **Friction.** The configured mu 0.3 measures 0.300 on Jolt, 0 on cannon (box-on-box hops).
* **Reported collision impulse.** Ratio to the true reduced-mass impulse: 1.19 on cannon (it estimates `speed x reduced mass` from the
  pre-contact speed), 1.004 on Jolt.
* **T-bone damage split.** Cannon reports dv 28.5 m/s for a 15 m/s hit and destroys the sedan (health loss 1.0); Jolt reports 6.8 and 1.9% health loss.
  Jolt's A/B dv ratio equals the mass ratio (1.203); cannon's is 0.91.
* **Vireo ramp 20 deg at 25 m/s.** Cannon fails the ramp (min speed ratio -0.17, the car stops and reverses); Jolt passes.
* **Aster understeer gradient at 40 km/h** 0.43 vs analytic 0: Jolt closer.

### Informational differences (5)

* `adapter.inertia.yy/zz` (aster, halden): cannon uses the bounding box for a compound chassis (aster roll 564, yaw 3151 kg m^2); Jolt
  integrates the two real boxes (roll 835, yaw 2812). Jolt's numbers are the physical ones. This is the reason for the 2-12% shifts in the transient
  handling metrics (peak yaw/roll/lateral g in the sine lane change, understeer gradient 10 to 24% lower on Jolt, handbrake-turn angle 14.3 vs 16.2 deg, kerb-trip
  speed 11 vs 12 m/s for aster). All of these pass their tolerances.
* `halden.sine80.headingDeg` 0.82 vs -0.33 deg after an open-loop sine: heading residual of a chaotic manoeuvre.

## Adapter bugs the harness found (both fixed by Sol)

1. **`applyForce(handle, force, point)` lost the point** (eee121b). `AddForce` was called without an `EActivation`, so the force at a
   point produced no torque and the body stayed asleep. Symptoms: zero launch squat and braking dive (pitch 0), zero yaw rate in
   cornering, understeer gradients meaningless. Caught by pitch = 0 deg on every Jolt run; conformance case "force at a point produces torque".
2. **Centre of mass at the volumetric centroid** (e60d0ca). Jolt defaulted the COM of the two-box chassis to the centroid, 0.43 m above the
   body origin that the solver treats as COM (`centerM`), so every tire force had the wrong lever arm. Symptoms: 100-0 distance +13%, wrong
   dive, wrong yaw balance. Caught by the mass-properties probe (COM y 0.43 vs 0). Dynamic bodies now default `centerOfMass` to the origin.

## Solver fixes the harness led to (both backends)

The four solver findings of the first report are fixed in `extensions/vehicle-dynamics`, `extensions/vehicle-damage` and the vireo data; all four
show on cannon and Jolt alike, and the parity metrics now hold them.

| issue | before (cannon / Jolt) | after (cannon / Jolt) | what changed |
|---|---|---|---|
| Slope creep, foot brake 10 / 20 deg (m in 10 s) | aster 0.36 / 0.71 m (0.036 m/s) | aster 0.00007 / 0.0001 m at 10 deg, 0.00007 / 0.0006 m at 20 deg | static friction hold (below) |
| Handbrake at 20 deg (m in 10 s) | aster 16.4, halden 27.8 (both backends) | aster 0.0003 / 0.0001, halden 0.0003 / 0.0004 (cannon / Jolt) | same |
| Handbrake, wet asphalt (`grip` 0.7), 17 deg (30 %) / 30 deg | slides | holds (0.0 m) / slides (over 5 m) | hold capped by the friction limit |
| Rollover, lift g (halden / aster) vs static 1.17 / 1.39 | 1.62 / 1.72 g, no tip | 1.21 / 1.40 g lift, 1.24 / 1.43 g tip | the test, not the solver (below) |
| Vireo top speed | 238.6 km/h [275.9] | 275.7 km/h | shift logic and data |
| Crash damage at about 4 m/s delta-v | damage events on or off on a 0.75 m/s change | the same T-bone (40 km/h) reports 0.64 / 1.4 millihealth (Jolt / cannon), events on both | soft onset |

**Static friction hold.** The raycast tire's slip stiffness made a braked car creep until the slip force carried the slope load. A braked,
nearly stopped tire (contact-patch speed under 0.2 m/s, released above 0.6 m/s) now sticks through a stiff damped bristle anchor, capped by
`load * grip * staticGripScale` (1.1) and by the brake force, so it holds up to the friction limit and slides beyond. All rigid tiers; launch
from standstill (brake released or drive above the brake) is unchanged (0-60 identical to 0.1 %, uphill launch out of a hold within 5 %).
Details in `docs/vehicle_dynamics.md`.

**Rollover.** The solver was right and the test was wrong. The tire forces are applied at the contact patch already. The original ramp pushed
the car sideways at its centre of mass with nothing holding the heading, and a car pushed sideways is directionally unstable: it yawed through
90 degrees to face the push, rolled away in its own direction, and finally drove off the 800 m road (the "lift" at 1.62 g was the car leaving
the ground box, with a roll angle under 3 degrees). The scenario now applies the load at the wheelbase centre at COM height (where equal axle
stiffnesses react it with no yaw moment) and holds the heading with a yaw spring-damper that belongs to the rig. Then lift and tip land on the
static stability factor track / 2 / COM height, on both backends and on all four cars:

| car | static limit g | lift g (cannon / Jolt) | tip g (cannon / Jolt) |
|---|---|---|---|
| halden | 1.171 | 1.205 / 1.209 | 1.230 / 1.237 |
| aster | 1.389 | 1.401 / 1.403 | 1.429 / 1.433 |
| mote | 1.425 | 1.475 / 1.481 | 1.500 / 1.510 |
| vireo | 1.610 | 1.660 / 1.663 | 1.686 / 1.691 |

(0.05 g/s ramp; a slower 0.04 g/s ramp gives halden 1.169 / 1.171 lift.) The halden is the most rollover-prone, as its SUV proportions suggest. Bounds in the
scenario: lift within -3 / +5 %, tip -3 / +8 % of the static limit. The kerb-trip scenario (`trip.*`) is unchanged by these fixes.

**Vireo top speed.** The data, not the tires or drag: `shiftUpRpm` was 6700 while the torque curve falls to zero at 7200, so in fifth gear
the car reached drag balance at 6634 rpm, below the shift point, and never selected sixth (238.6 km/h). The shift point is now 6300 (about the
power peak) and the gearbox also shifts up as soon as the next gear delivers at least as much drive force, so a bad shift point in future data
cannot cap a car (`shiftUpRpm: 7000` still reaches 275 km/h). The other three are within 2 % of their references as before.

**Crash damage near the threshold.** `impactAmount` has a soft knee over 4 +/- 1 m/s (`crushKneeMps`, default 1, 0 restores the hard threshold) and
is exactly the old curve from 5 m/s up, so the wall 30 / 50 km/h damage (0.0451 / 0.2347) and the mass-split table are unchanged. The 40 km/h
T-bone (`crash.tbone40`, new) now reports a damage event on both backends. The reported delta-v still differs (cannon 4.75, Jolt 4.44 m/s
after the adapter's accumulation change) and is informational; the graded outcome is the health loss, within 0.5 points. See `docs/vehicle_damage.md`.

## Open discrepancies and observations

None of these is a Jolt regression; none fails the run.

1. **Adapter impulse estimate near the damage threshold.** At 40 km/h the aster-into-halden T-bone gives cannon dv 4.75 and Jolt 4.44 m/s
   (earlier, before the adapter accumulated per-tick impulses, 3.99). Both cars end with the same measured delta-v (5.28 / 5.31 m/s); the
   remaining difference is the first-contact impulse estimate. With the soft knee it no longer decides whether damage happens.
2. **Residual wall rebound on Jolt** (0.1 to 0.6 m/s, 120 km/h: 0.50 aster, 0.59 halden) is penetration recovery, not restitution.
   Tolerance for this metric is 0.5 m/s with lower-is-better, so it passes; reducing `maxPenetrationDistance`/baumgarte push-out would remove it.
3. **Solver, same on both backends.**
   * The holds assume dry or wet asphalt only through the `grip` tuning (there is no per-surface friction in the solver): wet asphalt is
     `grip` about 0.7. Facing downhill on wet asphalt the handbrake holds exactly the 17 degree (30 %) grade and slides at 18 degrees.
   * Halden idle creep on a flat road 1.2 mm cannon, 2.0 mm Jolt in the window; both effectively zero (no brake, so no hold).
   * Rollover under a lateral load needs a heading hold in the test (see above); sliding sideways with free wheels is directionally unstable by
     nature, and the solver reproduces that.
4. **Harness limits.** Damage `dvA/dvB` are the delta-v the solver reports in `vehicle:damaged`, so they only exist when damage occurred;
   `measuredDv*` is read from the bodies and is always available. The wall-rebound and friction/bounce probes grade against analytic truth,
   so on a cannon-baseline run they read as "Jolt better" by design.

## Files

```
webxr-demo/scripts/parity-run.mjs, parity-compare.mjs      CLIs
webxr-demo/tests/parity/lib/       backends (selector + diagnostic shims), rig (world, cars, ground), analytic refs,
                                   specs (tolerances + rationale), compare (verdicts, markdown), run, resolve-hook
webxr-demo/tests/parity/scenarios/ performance, handling, terrain, damage, stress, adapter
webxr-demo/tests/parity/known-issues.json                  accepted regressions: [{ "match": "regex over the metric key", "reason": "..." }]
webxr-demo/tests/parity/parity.test.js                     harness self-tests
webxr-demo/tests/parity/results/                           last report (the .json copies are git-ignored)
```
