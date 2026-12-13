# GameSystems Two Wheel

Engine-free bicycle and motorcycle dynamics for Unity. The input is the shared OpenCityUnity
`opencity-unity.two-wheel.v1` spec. `TwoWheelSpec.Parse(json)` mirrors model coordinates on X into
the GameSystems JS frame. Positive core steer and lean turn or tilt left. Pitch is positive nose-up.
Core spatial quantities are metric and angles are radians.

## Core

Construct `TwoWheelSolver(spec, rayFilter)`. Each `Tick(controls, modelPose, velocity, physics, dt, surfaceGrip)`
takes the ground-origin model pose, world-space velocity of the centre of mass, world angular velocity and an
`IVehiclePhysics` raycast implementation. `surfaceGrip` defaults to 1. `TwoWheelOutput` carries both contact
forces and points, drag and a chassis torque, with steering, lean, pitch, suspension, tyre slip, wheel spin,
powertrain and rider telemetry. `ApplyForces(physics, bodyHandle)` applies the contact and drag forces.
Apply `BodyTorqueNm` as a separate pure moment.

Each wheel is round to the road: besides the ray through the hub, rays along the tread find a kerb's edge ahead of and behind it
(up to 0.62 of the radius high), so the wheel rolls up and down a 16 cm kerb instead of stepping. Higher ground is a wall for
the host's colliders, whose undersides should stay above a kerb.

`TwoWheelAids` is optional. `aids.Apply(controls, solver.Output, surfaceGrip)` before each tick keeps all-or-nothing keys
inside the tyres' grip: it caps the lean target (by grip, and at low speed by the bars), lets it lead the lean by 0.25 rad,
and in a turn scales brakes and motorcycle throttle to a share of the friction circle that is left. Its anti-lock keeps enough
load on the rear wheel to hold its end of the lean and eases a brake that starts to lock or a rear end that steps out (full
brakes from 100 km/h: about 52 m, 7.4 m/s²). Held throttle, lean and
brakes in any order then never slide the bike out on an even road (`AidsTests`). Without it the solver's own limits apply.

The bars turn at an arm's speed (`SlowBarRateRadS` 3.5 rad/s at walking pace, easing into the angle; `BalancingBarRateRadS`
12 rad/s once the steering balances the bike), so `SteerRad` never jumps when the bike pulls away with the steering held,
stops, or goes from reverse to forward, and a rider's hands can follow the grips.

`TwoWheelReferencePhysics` offers the same tick on a planar rigid body and includes both ground rays. The
reference tests use 120 Hz. The spec supplies the static laden centre of mass. Under hard acceleration and
braking, Basalt's rider changes posture and shifts the effective centre of mass for load transfer and pitch.
Basalt v1 has no brake figures, so the reader uses 12.5 and 4.0 m/s² for the front and rear brake demand.
Both contact patches still enforce their available grip.

## Unity

Install a unit-scale Rigidbody and the host's chassis colliders at the model ground origin. Use
`TwoWheelRig.Build(specJson, physxVehiclePhysics, groundLayerMask)` and
`Place(modelOrigin, bodyRotation, signedSpeedMps)`. Keep animated nodes on a visual hierarchy. The physics
body maintains pitch and yaw while the model adds lean and the solver's contact-pivot pitch.

1. Set `Controls` and, if needed, `SurfaceGrip`. Set `Keyboard` for digital lean ramping, `Sprint` for bicycle
   sprint power, and `ManualGears` with a positive or negative `Shift` edge for manual shifting. In the core's
   control convention a right command is negative.
2. Call `Tick(1.0 / 120)`, simulate the scene for 1/120 s from the host, then call `AfterSimulate()`.
   Read `Output` for gameplay, rider animation and audio.
3. Render the root from `ModelPose(alpha)` and each animated node from
   `NodePose(node, alpha, importedLocalRestPose)`. Use the same interpolation fraction as the host clock.
   The rig supplies the model root in Unity world space and each node in its parent's local space. Suspension
   travel is relative to the spec's laden ride height.

The model leans about the ground line under the body origin. A round-section tyre rolled that way would sink
by crown x (1 - cos lean), about 4 cm for a 0.115 m crown at 0.85 rad, so `ModelPose` raises each axle by its
tyre's crown term (`FrontCrownRadiusM`, `RearCrownRadiusM`; half the tyre width unless the host sets the crown of
its own tyre mesh). The physics body never rolls; the crown lift is visual only.

The rig reports the horizontal impulse from Rigidbody collision callbacks to the core. A host relaying
contacts from elsewhere can call `ReportImpact(impulseNs, frontalFraction)`. The next tick publishes the
crash state. When the host's floating origin has moved the body with the rest of the world, `Shift(delta)` rebases the
interpolation samples; `Shift(delta, moveBody: true)` also moves the body.
