// Per-metric tolerance specs. The first matching rule wins; the key is matched without its model prefix
// (aster. / halden. / mote. / vireo.), e.g. "corner60.usGradDegPerG".
//
// rule fields
//   re        RegExp over the prefix-stripped metric key
//   rel, abs  tolerance: |jolt - cannon| <= max(abs, rel * max(|cannon|, |jolt|)) is a pass
//   dir       'lower' | 'higher' (that direction is better, so moving that way beyond tolerance is "better")
//             'target' (better = closer to the analytic ref, only used where a ref exists)
//             'info'   (reported, never a verdict)
//   trust     true when the analytic ref is physics (not a heuristic), so being closer to it is "better" even when it moves
//   bounds    metrics with absolute validity bounds are judged on those first (see compare.mjs)
//   why       rationale, printed in the report
//
// The tolerance classes follow how each metric is measured:
//   exact       things that must not depend on the engine at all (flags, determinism, finite checks)
//   steady      steady-state quantities of a smooth model (lateral g, roll, accel): 5% = integrator/inertia noise
//   transient   peaks of closed-loop or sideslip transients: sensitive to inertia, 12%
//   contact     impact-resolution outputs: engines resolve restitution/friction differently, 15%
//   threshold   thresholded outputs (rollover speed, puncture): one search step either way
const exact = { abs: 0, rel: 0 };

export const RULES = [
  { re: /^truck\.impact\..*DeltaV$/, rel: 0.15, abs: 0.4, why: 'Compound chassis contact resolution varies across engines.' },
  { re: /^truck\.impact\..*Damage$/, abs: 0.06, why: 'Health loss reflects the difference in estimated crash impulse.' },
  { re: /^truck\.rollover\.tipSpeedMps$/, abs: 2, why: 'Two speed increments allow for compound chassis roll inertia.' },
  // adapter probes: analytic truths of the host contract
  { re: /^adapter\.(force|impulse)\.(omega|linear)Ratio$/, rel: 0.02, trust: true, dir: 'target', why: 'Contract: a force at a point is linear force + torque r x F; analytic ratio 1. 2% for float32.' },
  { re: /^adapter\.(mass|com|inertia)\./, rel: 0.05, abs: 1e-3, dir: 'info', why: 'Mass properties: Jolt computes true composite inertia, cannon uses the bounding box; informational, effects show in handling metrics.' },
  { re: /^adapter\.bounce\.ratio$/, abs: 0.02, dir: 'target', trust: true, why: 'Restitution of the shipped materials is 0; analytic ref 0 (cannon retains a residual bounce).' },
  { re: /^adapter\.friction\.mu$/, rel: 0.1, abs: 0.02, dir: 'target', trust: true, why: 'Measured sliding friction; analytic ref is the configured mu 0.3 (cannon box-on-box hops and measures 0).' },
  { re: /^adapter\.contact\.impulseRatio$/, rel: 0.1, abs: 0.05, dir: 'target', trust: true, why: 'Reported collision impulse vs the true m_reduced * v_n; cannon estimates speed*reduced mass.' },
  { re: /^adapter\.contact\.pointY$/, abs: 0.1, dir: 'info', why: 'Contact point height: informational.' },
  { re: /^adapter\.(fall|contact)\./, rel: 1e-3, abs: 1e-4, why: 'Free-fall velocity/drop and contact-report speed are float32 integrations of the same physics: 0.1%.' },
  { re: /^adapter\./, ...exact, why: 'API behaviour (raycast hit/normal/mask/ignore flags, surfaces, handles) must be identical.' },

  // determinism and numeric health
  { re: /^determinism\.(repeat|chunking)Error$/, abs: 1e-9, why: 'Same seed, same world: bit-identical; chunked frames consume the same fixed ticks (bounds also enforce 1e-9/1e-6).' },
  { re: /^determinism\.seedSensitivity$/, dir: 'info', why: 'Different seeds must differ (bounds enforce); the value itself is informational.' },
  { re: /^tier\.promotionError$/, abs: 1e-4, why: 'MINIMAL -> HIGH hand-off must preserve pose and momentum (bounds enforce 1e-4).' },
  { re: /\.(passed|followedGrade|crossed|completed|upright|finite)$/, ...exact, dir: 'higher', why: 'Pass flags (1 = good): must match; passing where cannon fails is better.' },
  { re: /\.(damagedEvents|impact)$/, ...exact, why: 'Event flags: must match.' },
  { re: /\.tunneled$/, ...exact, dir: 'lower', why: 'Tunnelling flag: must match; not tunnelling is better.' },
  { re: /\.strike\./, ...exact, why: 'Tire puncture outcomes: must match.' },
  { re: /\.events$/, ...exact, why: 'Damage event count on obstacles: must match.' },

  // performance
  { re: /^accel\.(t0_60|t0_100|d0_100)$/, rel: 0.03, why: 'Launch performance is set by the engine/tire model, not the physics engine, so it must barely move: 3%.' },
  { re: /^accel\.topKmh$/, rel: 0.02, trust: true, dir: 'target', why: 'Top speed from the torque/drag balance; analytic ref available. 2%.' },
  { re: /^accel\.launchPitchDeg$/, rel: 0.05, abs: 0.05, why: 'Squat angle: steady-state of the suspension, 5%.' },
  { re: /^accel\.launchSlip$/, rel: 0.1, abs: 0.01, why: 'Peak wheel slip at launch: 10%.' },
  { re: /\.driftM$|\.yawDeg$|\.minRootY$|\.settledYawRate$/, abs: 0.05, why: 'Symmetry residual: must stay at numeric zero (5 cm / <0.05 deg of drift).' },
  { re: /^brake100\.(distanceM|timeS|peakDecelG)$/, rel: 0.03, trust: true, dir: 'target', why: 'Braking distance vs analytic stop; 3% (a COM or force-point error showed as 13%).' },
  { re: /^brake100\.pitchDeg$/, rel: 0.05, abs: 0.05, why: 'Dive angle: steady state, 5%.' },
  { re: /^reverse\./, rel: 0.03, abs: 0.05, why: 'Reverse speed governor: cap is a hard limit (bounds), 3% on the approach.' },

  // handling
  { re: /^corner\d+\.latG$/, rel: 0.05, why: 'Steady-state lateral g: tire model, 5%.' },
  { re: /^corner\d+\.usGradDegPerG$/, rel: 0.2, abs: 0.1, dir: 'target', trust: true, why: 'Understeer gradient is the difference of two large angles; Jolt\'s true yaw inertia shifts it. 20%, judged against the linear single-track ref.' },
  { re: /^corner\d+\.(rollDeg|limitRollDeg|yawRate|limitLatG)$/, rel: 0.05, abs: 0.02, why: 'Steady-state cornering responses: 5%.' },
  { re: /^corner\d+\.sideslipDeg$/, rel: 0.15, abs: 0.05, why: 'Sideslip at steady state is a small angle: 15% / 0.05 deg.' },
  { re: /^corner\d+\.speedErrMps$/, abs: 0.05, why: 'Speed hold on the circle: within 0.05 m/s.' },
  { re: /^(sine|lane)\d+\.(peakYawRate|peakRollDeg|peakLatG|peakSideslipDeg)$/, rel: 0.12, abs: 0.1, why: 'Transient peaks scale with yaw/roll inertia, which differs (bounding-box vs true composite): 12%.' },
  { re: /^sine\d+\.(offsetM|headingDeg)$/, rel: 0.3, abs: 1.0, dir: 'info', why: 'Open-loop sine steer is chaotic in heading; informational beyond 30% / 1 m.' },
  { re: /^lane\d+\.(maxTrackErrM|overshootM|endErrM)$/, rel: 0.12, abs: 0.05, why: 'Closed-loop tracking error: 12% or 5 cm.' },
  { re: /^rollover\.(liftG|tipG)$/, rel: 0.05, abs: 0.02, trust: true, dir: 'target', why: 'Lateral g at which two wheels lift and at which the car tips over: the static stability factor track / 2 / COM height (bounds: -3/+5 % lift, -3/+8 % tip) on both backends, 5% between them.' },
  { re: /^rollover\.(stableRollDeg|comHeightM)$/, rel: 0.05, abs: 0.02, why: 'Roll angle before lift and COM height: 5%.' },
  { re: /^slope\d+\.(brakedCreepM|handbrakeCreepM|brakedSpeed|downhillHandbrakeCreepM)$|^wet17\.handbrakeCreepM$|^flat\.idleCreepM$/, abs: 0.02, dir: 'lower', why: 'Resting on a slope: creep below 2 cm is zero; less creep is better (static friction hold: brake and handbrake hold 20 deg dry and 17 deg wet).' },
  { re: /^wet30\.handbrakeSlideM$/, dir: 'info', why: 'Beyond the friction limit (30 deg on wet asphalt) the handbrake must let the car slide: bounds require at least 5 m in 10 s; the exact slide is informational.' },
  { re: /^slope\d+\.freeRollAccel$/, rel: 0.03, abs: 0.02, trust: true, dir: 'target', why: 'Free roll acceleration g*sin(slope) minus drag: 3%.' },
  { re: /^hbturn\.(turnedDeg|peakSlideDeg)$/, rel: 0.25, abs: 2, dir: 'info', why: 'Handbrake turn is a breakaway transient (inertia dependent): informational beyond 25% / 2 deg.' },
  { re: /^hbturn\.recoveredSpeed$/, rel: 0.05, why: 'Speed regained after recovery: 5% (bounds require >= 2 m/s).' },
  { re: /^hbturn\.tilt$/, abs: 0.01, why: 'Body tilt after the manoeuvre must stay near zero (bounds: < 0.1).' },
  { re: /^trip\.rollSpeedMps$/, abs: 1.01, why: 'Rollover search is in 1 m/s steps: one step either way is the same threshold.' },
  { re: /^trip\.rollAt9Deg$/, rel: 0.2, abs: 3, dir: 'info', why: 'Roll angle at a sub-threshold slide: informational.' },

  // terrain
  { re: /^(curb\d+)\.(minSpeedRatio|rootLiftM)$/, rel: 0.05, abs: 0.01, why: 'Curb traversal: speed retained / lift: 5%.' },
  { re: /^curb\d+\.(peakPitchDeg|peakVertAccelG)$/, rel: 0.08, abs: 0.1, why: 'Curb impulse peaks: 8%.' },
  { re: /^ramp\d+_\d+\.(minSpeedRatio)$/, rel: 0.08, abs: 0.03, dir: 'higher', why: 'Speed retained over the ramp: 8%, more is better.' },
  { re: /^ramp\d+_\d+\.(peakAngRate|peakPitchDeg)$/, rel: 0.12, abs: 0.1, why: 'Ramp transition peaks: 12%.' },
  { re: /^ramp\d+_\d+\.airtimeS$/, abs: 0.1, rel: 0.2, dir: 'info', why: 'Airtime at the crest: informational (0.1 s).' },
  { re: /^ramp\d+_\d+\.damage$/, abs: 0.01, dir: 'lower', why: 'Damage taken on the ramp: within 1%, less is better.' },

  // tires
  { re: /^(flat|rim|healthy)\.driftM$/, rel: 0.1, abs: 0.1, why: 'Lateral drift with a flat tire: 10% / 10 cm.' },
  { re: /^(flat|rim)\.speedLossMps$/, rel: 0.1, abs: 0.1, why: 'Speed lost to the punctured tire: 10%.' },
  { re: /^(flat|rim)\.rideDropM$/, rel: 0.1, abs: 0.005, why: 'Ride height drop: 10% / 5 mm.' },
  { re: /^(flat|rim)\.brakeRatio$/, rel: 0.05, why: 'Stopping distance ratio vs healthy: 5%.' },

  // damage
  { re: /^wall\d+\.maxZ$/, rel: 0.05, abs: 0.1, why: 'Crush depth: 5% / 10 cm (bounds require staying in front of the wall).' },
  { re: /^wall\d+\.damage$/, rel: 0.08, abs: 0.005, trust: true, dir: 'target', why: 'Damage vs the solver\'s own rigid-wall curve: 8%.' },
  { re: /^wall\d+\.(reboundMps|finalSpeed)$/, abs: 0.5, dir: 'lower', trust: true, why: 'Walls are inelastic: ref rebound 0. Cannon keeps a residual restitution, so lower is better.' },
  { re: /^wall\d+\.velocitySpikeRatio$/, rel: 0.15, abs: 0.05, why: 'Peak velocity/impact velocity: 15% (bounds < 1.5).' },
  { re: /^crash\.tbone40\.(dvA|dvB|dvRatioAB)$/, dir: 'info', why: 'Reported delta-v just above the crush threshold: the adapters estimate the first-contact impulse differently (cannon 4.75, Jolt 4.0 m/s for the 40 km/h T-bone), which is an adapter reporting difference, not a damage one. Informational; the health loss below is the graded outcome.' },
  { re: /^crash\.tbone40\.(healthLossA|healthLossB)$/, abs: 0.005, dir: 'lower', why: 'Near the 4 m/s crush threshold the damage curve is smooth: a 0.75 m/s difference of reported delta-v between the backends moves the health loss by about 0.1 percentage point, not from none to some (both must also report the damage event: bounds).' },
  { re: /^crash\.\w+\.(dvA|dvB|healthLossA|healthLossB)$/, rel: 0.15, abs: 0.35, trust: true, dir: 'target', why: 'Reported crash delta-v/damage: 15% / 0.35 m/s. Near the 4 m/s damage threshold both engines may report no damage.' },
  { re: /^crash\.\w+\.dvRatioAB$/, rel: 0.05, dir: 'target', trust: true, why: 'Mass-aware damage split: delta-v ratio A/B equals the mass ratio B/A (momentum). Closer to it is better.' },
  { re: /^crash\.\w+\.measured/, rel: 0.12, abs: 0.4, trust: true, dir: 'target', why: 'Measured post-impact delta-v of each car: 12% / 0.4 m/s.' },
  { re: /^crash\.\w+\.momentumErr$/, rel: 0.2, abs: 0.02, dir: 'lower', why: 'Momentum conservation error across the impact: lower is better.' },
  { re: /^crash\./, rel: 0.15, abs: 0.35, dir: 'info', why: 'Crash: informational.' },

  // stress
  { re: /^\w*\.?landing\.peakHeightM$|^landing\./, rel: 0.05, abs: 0.05, why: 'Airborne landing: ballistic apex and recovery: 5%.' },
];

const FALLBACK = { rel: 0.05, abs: 1e-6, why: 'Default: 5% relative.' };

export function specFor(key) {
  const stripped = key.replace(/^(aster|halden|mote|vireo)\./, '');
  const rule = RULES.find(r => r.re.test(stripped));
  return { ...FALLBACK, ...(rule ?? {}), id: stripped, matched: Boolean(rule) };
}

export function allowed(spec, a, b) {
  const rel = spec.rel ?? 0, abs = spec.abs ?? 0;
  return Math.max(abs, rel * Math.max(Math.abs(a), Math.abs(b)));
}

export function describeTolerance(spec) {
  if (spec.dir === 'info') return 'info';
  const parts = [];
  if (spec.rel) parts.push(`${+(spec.rel * 100).toFixed(1)}%`);
  if (spec.abs) parts.push(`${spec.abs}`);
  return parts.length ? parts.join(' or ') : 'exact';
}
