import * as C from 'cannon-es';

export const dt = 1 / 120;
const xyz = v => [v.x, v.y, v.z];
const jxyz = v => [v.GetX(), v.GetY(), v.GetZ()];

export function cannon(gravity) {
  const world = new C.World({ gravity: new C.Vec3(0, gravity, 0), allowSleep: true });
  world.broadphase = new C.SAPBroadphase(world);
  world.broadphase.useBoundingBoxes = true;
  world.solver.iterations = 8;
  world.defaultContactMaterial.friction = 0;
  world.defaultContactMaterial.restitution = 0;
  return {
    box(size, mass, p, vx) {
      const body = new C.Body({
        mass, position: new C.Vec3(...p), velocity: new C.Vec3(vx, 0, 0),
        linearDamping: 0, angularDamping: 0,
        shape: new C.Box(new C.Vec3(...size.map(x => x / 2))),
      });
      world.addBody(body);
      return body;
    },
    position: b => xyz(b.position),
    velocity: b => xyz(b.velocity),
    rotation: b => b.quaternion.toArray(),
    push: (b, impulse, lateral = 0) => b.applyImpulse(new C.Vec3(impulse, 0, lateral)),
    hitch(a, b, point) {
      const axis = new C.Vec3(0, 1, 0);
      world.addConstraint(new C.HingeConstraint(a, b, {
        pivotA: new C.Vec3(point - a.position.x, 0, 0),
        pivotB: new C.Vec3(point - b.position.x, 0, 0),
        axisA: axis, axisB: axis, collideConnected: false,
      }));
    },
    step: () => world.step(dt),
    asleep: b => b.sleepState === C.Body.SLEEPING,
    close() {},
  };
}

export function rapier(R, gravity) {
  const world = new R.World({ x: 0, y: gravity, z: 0 });
  world.timestep = dt;
  return {
    box(size, mass, p, vx, ccd) {
      const desc = mass ? R.RigidBodyDesc.dynamic() : R.RigidBodyDesc.fixed();
      desc.setTranslation(...p).setLinvel(vx, 0, 0).setCcdEnabled(ccd);
      const body = world.createRigidBody(desc);
      world.createCollider(R.ColliderDesc.cuboid(...size.map(x => x / 2))
        .setMass(mass).setFriction(0).setRestitution(0), body);
      return body;
    },
    position: b => xyz(b.translation()),
    velocity: b => xyz(b.linvel()),
    rotation: b => [...xyz(b.rotation()), b.rotation().w],
    push: (b, impulse, lateral = 0) => b.applyImpulse({ x: impulse, y: 0, z: lateral }, true),
    hitch(a, b, point) {
      const anchor = body => ({ x: point - body.translation().x, y: 0, z: 0 });
      const joint = world.createImpulseJoint(
        R.JointData.revolute(anchor(a), anchor(b), { x: 0, y: 1, z: 0 }), a, b, true);
      joint.setContactsEnabled(false);
    },
    step: () => world.step(),
    asleep: b => b.isSleeping(),
    close: () => world.free(),
  };
}

export function jolt(J, gravity) {
  const settings = new J.JoltSettings();
  settings.mMaxWorkerThreads = 0;
  const pairs = new J.ObjectLayerPairFilterTable(2);
  pairs.EnableCollision(0, 1);
  pairs.EnableCollision(1, 1);
  const broad = new J.BroadPhaseLayerInterfaceTable(2, 2);
  for (const i of [0, 1]) {
    const layer = new J.BroadPhaseLayer(i);
    broad.MapObjectToBroadPhaseLayer(i, layer);
    J.destroy(layer);
  }
  settings.mObjectLayerPairFilter = pairs;
  settings.mBroadPhaseLayerInterface = broad;
  settings.mObjectVsBroadPhaseLayerFilter = new J.ObjectVsBroadPhaseLayerFilterTable(broad, 2, pairs, 2);
  const world = new J.JoltInterface(settings);
  J.destroy(settings);
  const system = world.GetPhysicsSystem();
  const g = new J.Vec3(0, gravity, 0);
  system.SetGravity(g);
  J.destroy(g);
  const bodies = system.GetBodyInterface();
  const handles = [];
  const constraints = [];
  const listeners = [];
  return {
    box(size, mass, p, vx, ccd) {
      const half = new J.Vec3(...size.map(x => x / 2));
      const shape = new J.BoxShape(half, Math.min(0.02, ...size.map(x => x / 4)));
      const position = new J.RVec3(...p);
      const rotation = new J.Quat(0, 0, 0, 1);
      const desc = new J.BodyCreationSettings(shape, position, rotation,
        mass ? J.EMotionType_Dynamic : J.EMotionType_Static, mass ? 1 : 0);
      desc.mLinearDamping = 0;
      desc.mAngularDamping = 0;
      desc.mFriction = 0;
      desc.mRestitution = 0;
      desc.mMotionQuality = ccd ? J.EMotionQuality_LinearCast : J.EMotionQuality_Discrete;
      if (mass) {
        desc.mOverrideMassProperties = J.EOverrideMassProperties_CalculateInertia;
        desc.mMassPropertiesOverride.mMass = mass;
        const velocity = new J.Vec3(vx, 0, 0);
        desc.mLinearVelocity = velocity;
        J.destroy(velocity);
      }
      const body = bodies.CreateBody(desc);
      bodies.AddBody(body.GetID(), mass ? J.EActivation_Activate : J.EActivation_DontActivate);
      handles.push(body);
      for (const temp of [desc, rotation, position, half]) J.destroy(temp);
      return body;
    },
    position: b => jxyz(b.GetPosition()),
    velocity: b => jxyz(b.GetLinearVelocity()),
    rotation(b) {
      const q = b.GetRotation();
      return [...jxyz(q), q.GetW()];
    },
    hitch(a, b, point) {
      const constraint = new J.HingeConstraintSettings();
      const p = typeof point === 'number' ? new J.RVec3(point, 0, 0) : new J.RVec3(...point);
      const axis = new J.Vec3(0, 1, 0);
      const normal = new J.Vec3(1, 0, 0);
      constraint.mPoint1 = p;
      constraint.mPoint2 = p;
      constraint.mHingeAxis1 = axis;
      constraint.mHingeAxis2 = axis;
      constraint.mNormalAxis1 = normal;
      constraint.mNormalAxis2 = normal;
      const hinge = constraint.Create(a, b);
      system.AddConstraint(hinge);
      constraints.push(hinge);
      for (const temp of [constraint, p, axis, normal]) J.destroy(temp);
    },
    wheels(body, axles, driven) {
      body.SetFriction(0.9);
      const settings = new J.VehicleConstraintSettings();
      const controllerSettings = new J.WheeledVehicleControllerSettings();
      controllerSettings.mEngine.mMaxTorque = 2400;
      for (let axle = 0; axle < axles.length; axle++) {
        for (const x of [-1.12, 1.12]) {
          const wheel = new J.WheelSettingsWV();
          const p = new J.Vec3(x, -0.5, axles[axle]);
          wheel.mPosition = p;
          J.destroy(p);
          wheel.mRadius = 0.53;
          wheel.mWidth = 0.3;
          wheel.mSuspensionMinLength = 0.15;
          wheel.mSuspensionMaxLength = 0.45;
          wheel.mMaxSteerAngle = driven && axle === 0 ? 0.45 : 0;
          wheel.mMaxBrakeTorque = 6000;
          settings.mWheels.push_back(wheel);
        }
        if (driven && axle > 0) {
          const differential = new J.VehicleDifferentialSettings();
          differential.mLeftWheel = axle * 2;
          differential.mRightWheel = axle * 2 + 1;
          differential.mEngineTorqueRatio = 1 / (axles.length - 1);
          controllerSettings.mDifferentials.push_back(differential);
          J.destroy(differential);
        }
      }
      settings.mController = controllerSettings;
      const vehicle = new J.VehicleConstraint(body, settings);
      vehicle.SetVehicleCollisionTester(new J.VehicleCollisionTesterRay(1));
      J.destroy(settings);
      const listener = new J.VehicleConstraintStepListener(vehicle);
      system.AddConstraint(vehicle);
      system.AddStepListener(listener);
      constraints.push(vehicle);
      listeners.push(listener);
      const controller = J.castObject(vehicle.GetController(), J.WheeledVehicleController);
      return {
        input: (throttle, steer, brake) => controller.SetDriverInput(throttle, steer, brake, 0),
        grounded: () => Array.from({ length: axles.length * 2 }, (_, i) =>
          vehicle.GetWheel(i).HasContact()).filter(Boolean).length,
      };
    },
    push(b, impulse, lateral = 0) {
      const v = new J.Vec3(impulse, 0, lateral);
      bodies.AddImpulse(b.GetID(), v);
      J.destroy(v);
    },
    step: () => world.Step(dt, 1),
    asleep: b => !b.IsActive(),
    close() {
      for (const listener of listeners) {
        system.RemoveStepListener(listener);
        J.destroy(listener);
      }
      for (const constraint of constraints.toReversed()) system.RemoveConstraint(constraint);
      for (const body of handles) {
        const id = body.GetID();
        bodies.RemoveBody(id);
        bodies.DestroyBody(id);
      }
      J.destroy(world);
    },
  };
}
