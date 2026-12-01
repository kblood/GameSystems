# Vehicle dynamics P1 test report

The initial test run used `a2fd914` (`feature/vehicle-dynamics`) in the isolated `temp/gs-vehicle-dynamics` worktree. The follow-up results appear under Findings. Runtime was Node v24.6.0 on AMD Ryzen 7 5700G. Dependencies were installed with `npm ci` in `webxr-demo`.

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
- Reverse input moved the car backward. A 4-second reverse test passed, and a separate 10-second full-throttle run reached **−22.59 m/s** before the follow-up added the governor.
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

- **Low — event ordering:** `vehicle:stopped` precedes `vehicle:destroyed`. Consumers that coordinate VFX, audio, and mission state should tolerate that order. The behavior is now pinned by a regression assertion; no ordering contract is documented.

### Resolved in the follow-up

- **Ramp traversal:** the original 14° fixture faced approaching traffic with its high end, about 3 m above the road. Approaching a slab from a driveable 0.15 m lip also reproduced the stoppage on the baseline. The chassis snagged the slab before suspension could raise it. The revised chassis clearance, lookahead and compression support let all four tiers clear 14° and 20° ramps with 0.15 m entry lips and connected crests at both 10 and 25 m/s. All four tiers also crossed a 0.15 m curb at 3 and 10 m/s. The traversal cases emitted zero damage events. The rigid chassis still stopped and emitted damage on true walls.
- **Reverse speed:** in 12-second full-throttle runs, the rigid tiers peaked at 11.975 m/s and MINIMAL at 12.000 m/s. With `reverseLimitMps: 7.5`, the peaks were 7.478 and 7.500 m/s respectively.
- **Braking:** a trace of the baseline showed the chassis nose hit the road during a stop from 100 km/h, which explains the 13.87 m stop. The revised chassis stays supported by the tires and stops in 39.53 m.

### Follow-up verification

The vehicle-dynamics, stress, core vehicle, Cannon adapter, vehicle physics, checkpoint, and extension-boundary suites passed **151/151**. The drive smoke passed **6/6** checks in both dev and production builds using the local Puppeteer package. The full suite reported **868 passed, 6 failed, and 33 skipped** out of 907. The six failures were the same five missing avatar-joint asset cases and the backpack CRLF/LF golden comparison.

The table compares back-to-back five-run median benchmarks before and after the fix on the same flat track with 12 cars at 60 FPS. The baseline uses `1e66b82`. Each run uses 120 warm-up frames and 360 measured frames.

| Tier | Rays/car/frame before | Rays/car/frame after | ms/frame before | ms/frame after | ms/car/frame after |
| --- | ---: | ---: | ---: | ---: | ---: |
| HIGH | 8 | 16 | 0.882 | 1.355 | 0.1129 |
| MEDIUM | 4 | 8 | 0.546 | 0.829 | 0.0691 |
| LOW | 1 | 2 | 0.410 | 0.570 | 0.0475 |
| MINIMAL | 0 | 2 | 0.118 | 0.227 | 0.0190 |

## Recommendation

The follow-up clears the ramp traversal and reverse-speed blockers for the tested geometry. The fixed-step replay, resource cutoff, tier transfers, basic handling, and wall collision checks are stable in the Cannon setup. Validate game-authored roads and ramps in the target physics adapter, especially narrow features and larger ledges. The full repository suite still needs the Contracts avatar assets and consistent golden-file line endings for a clean environment-wide pass.
