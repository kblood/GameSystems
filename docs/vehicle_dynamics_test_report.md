# Vehicle dynamics P1 test report

Tested commit: `a2fd914` (`feature/vehicle-dynamics`) in the isolated `temp/gs-vehicle-dynamics` worktree. Runtime: Node v24.6.0 on AMD Ryzen 7 5700G. Dependencies were installed with `npm ci` in `webxr-demo`.

## Results

| Check | Result |
| --- | --- |
| Dynamics, stress, old vehicle, vehicle physics, Cannon adapter, checkpoint, and extension-boundary tests | 128/128 passed |
| Full `node --test` suite | 866 passed, 6 failed, 33 skipped out of 905 |
| Browser drive smoke (`--dev`) | Passed all 6 checks; no browser, asset, or HTTP errors |
| Dynamics benchmark | 12 cars, 60 FPS, 120 warm-up + 360 measured frames, median of 5 runs; see tier table below |
| Existing vehicle and Cannon physics tests | Unchanged by P1 and passed in the focused run |

The six full-suite failures are outside vehicle dynamics: five avatar-dependent test files cannot open `webxr-demo/public/avatar-assets/base_body.joints.json`; the backpack golden-file check differs only in CRLF versus LF output. The 33 skipped tests are environment-dependent. In particular, `tests/contracts-sync.test.js` reports all five cases skipped because the expected sibling Contracts checkout is not present at this worktree's configured relative path. I could not confirm the reported old `host/physics.js` mismatch from this isolated checkout.

The drive smoke uses the same script with its `puppeteer-core` resolver redirected to the already-installed package inside this worktree; the checked-in smoke script itself was not changed. Its six passing checks cover the actual Aster GLB spawn, acceleration/dashboard/camera, steering and handbrake input, all tiers while driving, barrier impact/damage, and absence of browser/asset/HTTP errors.

## Handling and stability probes

- HIGH reached 100 km/h in **8.62 s**. Peak recorded speed was **34.13 m/s (122.9 km/h)**. Starting at 100 km/h and braking to below 0.05 m/s took **13.87 m** on the flat Cannon track.
- Reverse input moved the car backward. A 4-second reverse test passed; a separate 10-second full-throttle run reached **−22.59 m/s**. This high reverse speed is not presently capped by the dynamics body and should be tuned for the game.
- Steady cornering at **8, 14, and 20 m/s** remained finite and upright (up-axis dot stayed above 0.85). The 13 m/s regression also stays above 0.95. A handbrake turn returned to stable upright motion after the handbrake and steering were released.
- Impacts with a wall at **30, 60, and 120 km/h** did not tunnel, produce non-finite state, or exceed the test's 1.5× incoming-speed component bound. Airborne motion and landing stayed finite and below 50 m/s and 50 rad/s.
- The 30/60/90 FPS exact-replay test passed for all four tiers. A separate irregular-dt replay matched regular 60 FPS state within `1e-8`; promotion from MINIMAL to HIGH preserved position, orientation, linear momentum, and angular momentum within `1e-8`.
- MINIMAL remained finite over an 8° tilted plane and allocated no rigid body. As documented, MINIMAL does not raycast, collide, or follow terrain; this probe verifies bounded state, not slope adhesion.
- Empty fuel and low battery/power cutoff, blocked exits, duplicate seat claims, moving-car entry refusal, damage zones, smoke/fire/destroy hooks, occupied-seat ejection, mid-drive checkpoint restore, and mutation attempts during a step were covered by the existing and added tests. `vehicle:stopped` is observed before the buffered `vehicle:destroyed` notification because the core stop callback is synchronous while dynamics events flush after the fixed tick.
- A 40-car MINIMAL run completed 600 fixed ticks at **0.206 ms/frame** on this machine. This is a lightweight kinematic load check, not a 40-car collision benchmark.

## Benchmark

Five-run median, 12 continuously driven cars on a flat Cannon track:

| Tier | Rays/car/frame | ms/frame | ms/car/frame |
| --- | ---: | ---: | ---: |
| HIGH | 8 | 0.908 | 0.0757 |
| MEDIUM | 4 | 0.579 | 0.0483 |
| LOW | 1 | 0.418 | 0.0348 |
| MINIMAL | 0 | 0.116 | 0.0096 |

## Findings

### Open

- **Medium — ramp-face traversal:** with the provided Cannon box shapes, a sedan initialized at 25 m/s and driven toward a 14° inclined slab (10 × 0.2 × 12 m, centered at `[0, 1.5, 20]`) stopped at about `z=18.2 m` instead of climbing over it. State remained finite, but the car took damage and did not clear the ramp. Reproduce with the ramp fixture in `tests/vehicle-dynamics-stress.test.js`. Validate the intended ramp collision profile or add a ramp-friendly collision shape before relying on arbitrary ramps in a game.
- **Low — reverse speed:** sustained full reverse reached 22.59 m/s (81.3 km/h) in the separate 10-second probe. The game should tune reverse gearing or add a reverse speed limit before shipping.
- **Low — event ordering:** `vehicle:stopped` precedes `vehicle:destroyed`. Consumers that coordinate VFX, audio, and mission state should tolerate that order. The behavior is now pinned by a regression assertion; no ordering contract is documented.

No small production-code defect was confirmed strongly enough to change. The new regression coverage lives in the stress test file, plus an ordering assertion in the existing dynamics test.

## Recommendation

**No-go for production use as a general open-world vehicle model yet.** The core fixed-step behavior, resource cutoff, tier transfers, basic handling, and wall collision checks are stable in this test setup, so it is suitable for a controlled prototype or a course whose ramps are individually validated. Resolve or explicitly constrain ramp traversal and tune reverse speed before using it as a dependable game-driving system. The unavailable Contracts checkout and missing avatar assets also mean the full repository suite did not produce a clean environment-wide pass.
