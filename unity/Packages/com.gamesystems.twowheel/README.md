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

The rig reports the horizontal impulse from Rigidbody collision callbacks to the core. A host relaying
contacts from elsewhere can call `ReportImpact(impulseNs, frontalFraction)`. The next tick publishes the
crash state. Use `Shift(delta)` to rebase the body and its interpolation samples with the rest of the world.
