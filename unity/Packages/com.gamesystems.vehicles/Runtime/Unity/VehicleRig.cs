using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// A car on PhysX driven by the ported chassis solver (extensions/vehicle-dynamics). This GameObject is the rigid body: its
    /// origin is the centre of mass (model root + rotate(q, CenterM)), its colliders are <see cref="ChassisShape.Boxes"/>, its
    /// inertia is set from the same boxes. The host owns the clock: each tick it calls <see cref="Step"/> (the solver applies the
    /// suspension and tyre forces), then steps the PhysX scene once, then calls <see cref="AfterSimulate"/> (crash bookkeeping, the
    /// pose for interpolation). <see cref="ModelPose"/> gives the model root pose interpolated between the last two ticks.
    /// Contacts arrive through OnCollisionEnter/Stay (inside the physics step), which only copy them; <see cref="AfterSimulate"/>
    /// reports them as index.js onContact, with Jolt's EstimateCollisionResponse impulse over each face manifold
    /// (<see cref="CollisionEstimate"/>) and, against static geometry, the crash's delta-v bounded by the closing speed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleRig : MonoBehaviour
    {
        public DynamicsTuning Tuning { get; private set; }
        public VehicleChassis Chassis { get; private set; }
        public Rigidbody Body { get; private set; }
        public PhysxVehiclePhysics Physics { get; private set; }
        public readonly CrashTracker Crashes = new CrashTracker();
        public readonly DamageState Damage = new DamageState();
        /// <summary>The crumples of the last tick (filled by <see cref="AfterSimulate"/>).</summary>
        public readonly List<CrumpleEvent> Crumples = new List<CrumpleEvent>();
        public readonly List<BoxCollider> Colliders = new List<BoxCollider>();

        /// <summary>Wheel spin angle (radians) about the axle, as the vehicle core's wheelAngle.</summary>
        public double WheelAngle { get; private set; }
        /// <summary>Static spring sag (m): the compression at rest, which the wheel visuals subtract.</summary>
        public double StaticSagM { get; private set; }
        public double DistanceM { get; private set; }
        public long Ticks { get; private set; }
        /// <summary>The deepest a chassis collider has been inside something (m), from contact separations (negative = overlap).</summary>
        public float WorstPenetrationM { get; private set; }

        Vector3 previousPosition, currentPosition;
        Quaternion previousRotation, currentRotation;
        long tick;

        /// <summary>
        /// Builds the body on this GameObject on <paramref name="layer"/>. The wheel and impact rays skip this car's own body
        /// and, by default, the whole of <paramref name="layer"/>; a host that keeps every car on one shared vehicle layer (so
        /// traffic and pedestrians can sense them) passes its own <paramref name="rayMask"/>, which other cars stay in.
        /// </summary>
        public void Build(DynamicsTuning tuning, PhysxVehiclePhysics physics, DynamicsTier tier, PhysicsMaterial material, int layer,
            int? rayMask = null)
        {
            Tuning = tuning.Clone().Validate();
            Physics = physics;
            Chassis = new VehicleChassis(Tuning, tier) { MassKg = Tuning.MassKg };
            gameObject.layer = layer;
            Body = gameObject.GetComponent<Rigidbody>() ?? gameObject.AddComponent<Rigidbody>();
            foreach (ChassisBox box in ChassisShape.Boxes(Tuning))
            {
                var c = gameObject.AddComponent<BoxCollider>();
                c.size = new Vector3((float)box.Size.X, (float)box.Size.Y, (float)box.Size.Z);
                c.center = JsMirror.ToUnity(box.Offset);
                c.sharedMaterial = material;
                Colliders.Add(c);
            }
            Body.mass = (float)Tuning.MassKg;
            Body.linearDamping = 0;
            Body.angularDamping = 0.25f;
            Body.useGravity = true;
            Body.interpolation = RigidbodyInterpolation.None; // the host interpolates the model from ModelPose
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.maxDepenetrationVelocity = 3f;
            Body.automaticCenterOfMass = false;
            Body.centerOfMass = Vector3.zero;
            var principal = ChassisShape.Principal(Tuning, Tuning.MassKg);
            Body.automaticInertiaTensor = false;
            Body.inertiaTensor = new Vector3((float)principal.x, (float)principal.y, (float)principal.z);
            Body.inertiaTensorRotation = Quaternion.AngleAxis((float)(principal.angle * Mathf.Rad2Deg), Vector3.right);
            Body.sleepThreshold = 0.005f;
            foreach (BoxCollider c in Colliders)
            {
                float r = (c.center + c.size * 0.5f).magnitude;
                if (r > cornerRadius) cornerRadius = r;
            }
            Chassis.Body = physics.Register(Body);
            int mask = rayMask ?? ~(1 << layer);
            Chassis.WheelRay = new RayFilter { Mask = mask, Ignore = Chassis.Body };
            Chassis.ImpactRay = new RayFilter { Mask = mask, Ignore = Chassis.Body };
            StaticSagM = Tuning.MassKg * 9.81 / (4 * Tuning.SpringNPerM);
            SnapPose();
        }

        /// <summary>Puts the car with its model root at <paramref name="root"/>, at rest.</summary>
        public void Place(Vector3 root, Quaternion rotation)
        {
            Vector3 center = root + rotation * JsMirror.ToUnity(Tuning.CenterM);
            Body.position = center;
            Body.rotation = rotation;
            transform.SetPositionAndRotation(center, rotation);
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Crashes.Clear();
            touching.Clear();
            pending.Clear();
            pendingPoints.Clear();
            UnityEngine.Physics.SyncTransforms();
            SnapPose();
        }

        /// <summary>The origin moved (floating origin): carry the interpolation poses along.</summary>
        public void Shift(Vector3 delta)
        {
            previousPosition += delta;
            currentPosition += delta;
        }

        public void SnapPose()
        {
            previousPosition = currentPosition = Body.position;
            previousRotation = currentRotation = Body.rotation;
        }

        /// <summary>Signed speed along the car's heading (m/s).</summary>
        public double SignedSpeed => VehicleDynamics.LongitudinalSpeed(JsMirror.ToJs(Body.linearVelocity), JsMirror.ToJs(Body.rotation));

        /// <summary>One solver tick before the physics step: suspension, gearbox, tyres (forces for the coming step).</summary>
        public void Step(VehicleControls controls, bool running, double powerScale, double dt, double surfaceGrip = 1)
        {
            preLinear = Body.linearVelocity;
            preAngular = Body.angularVelocity;
            preCentre = Body.worldCenterOfMass;
            var pose = new BodyPose(JsMirror.ToJs(Body.position), JsMirror.ToJs(Body.rotation));
            var velocity = new BodyVelocity(JsMirror.ToJs(Body.linearVelocity), JsMirror.AxialToJs(Body.angularVelocity));
            Chassis.SignedSpeed = VehicleDynamics.LongitudinalSpeed(velocity.Linear, pose.Rotation);
            double throttle = controls.Throttle * controls.Gear * powerScale;
            ChassisSolver.StepChassis(Chassis, pose, velocity, Physics, controls, running, throttle, dt, tick, surfaceGrip);
            ScaleContactOffset(dt);
        }

        /// <summary>Chassis contact offset floor and cap (m); PhysX's default is 1 cm.</summary>
        public const float MinContactOffsetM = 0.02f, MaxContactOffsetM = 0.3f;
        float contactOffset = -1f;
        /// <summary>The chassis boxes' contact offset now (m), and how many times it changed (each change re-registers the shapes).</summary>
        public float ContactOffset => contactOffset;
        public int ContactOffsetChanges { get; private set; }
        /// <summary>Colliders the body is pushing against now.</summary>
        public int Touching => touching.Count;

        /// <summary>
        /// Grows the chassis boxes' contact offset with this tick's travel (linear plus the swing of the farthest corner), so PhysX
        /// makes the wall contact before the box crosses the face rather than pushing it back out afterwards. Linear CCD alone
        /// misses the corner that swings in as the car yaws and pitches on impact. Contacts inside the offset that carry no impulse
        /// are not reported as crashes (see Contact).
        /// </summary>
        void ScaleContactOffset(double dt)
        {
            float travel = (Body.linearVelocity.magnitude + Body.angularVelocity.magnitude * cornerRadius) * (float)dt;
            float wanted = Mathf.Clamp(travel * 1.25f + 0.01f, MinContactOffsetM, MaxContactOffsetM);
            if (Mathf.Abs(wanted - contactOffset) < 0.005f) return;
            contactOffset = wanted;
            ContactOffsetChanges++;
            foreach (BoxCollider c in Colliders) c.contactOffset = wanted;
        }

        float cornerRadius;

        /// <summary>After the physics step: crashes of this tick, odometer, wheel spin, the poses for interpolation.</summary>
        public void AfterSimulate(double dt)
        {
            stepSeconds = dt;
            ProcessContacts();
            Crumples.Clear();
            Crashes.EndTick(tick, Tuning.MassKg, Tuning, Crumples);
            foreach (CrumpleEvent e in Crumples)
            {
                if (e.Damage <= 0 || Damage.Health <= 0) continue;
                Vec3 local = LocalModelPoint(JsMirror.ToUnity(e.Point));
                Vec3 normal = JsMirror.ToJs(Quaternion.Inverse(Body.rotation) * JsMirror.ToUnity(e.Normal));
                VehicleDamage.Accumulate(Damage, e.Damage, local, normal, Tuning.ChassisSizeM);
            }
            previousPosition = currentPosition;
            previousRotation = currentRotation;
            currentPosition = Body.position;
            currentRotation = Body.rotation;
            double signed = SignedSpeed;
            WheelAngle += signed * dt / Tuning.RadiusM;
            Vector3 moved = currentPosition - previousPosition;
            DistanceM += Mathf.Sqrt(moved.x * moved.x + moved.z * moved.z);
            tick++;
            Ticks = tick;
        }

        /// <summary>A world point in the model frame (JS frame, origin at the model root), as damage and crumple use.</summary>
        public Vec3 LocalModelPoint(Vector3 world) =>
            JsMirror.ToJs(Quaternion.Inverse(Body.rotation) * (world - Body.position)) + Tuning.CenterM;

        /// <summary>The model root pose between the last two ticks (<paramref name="alpha"/> 0 = previous tick, 1 = latest).</summary>
        public void ModelPose(float alpha, out Vector3 position, out Quaternion rotation)
        {
            Vector3 center = Vector3.LerpUnclamped(previousPosition, currentPosition, alpha);
            rotation = Quaternion.SlerpUnclamped(previousRotation, currentRotation, alpha);
            position = center - rotation * JsMirror.ToUnity(Tuning.CenterM);
        }

        public void ResetPenetration() => WorstPenetrationM = 0;

        readonly List<ContactPoint> contactBuffer = new List<ContactPoint>(16);

        void OnCollisionEnter(Collision collision) => Contact(collision, false);
        void OnCollisionStay(Collision collision) => Contact(collision, true);
        void OnCollisionExit(Collision collision)
        {
            touching.Remove(collision.collider);
            lastGap.Remove(collision.collider);
        }

        /// <summary>Colliders this body has reported a pushing contact with since they last separated.</summary>
        readonly HashSet<Collider> touching = new HashSet<Collider>();

        /// <summary>
        /// Jolt's speculative contact distance (m): its manifolds hold the points of a shape pair within this of touching. PhysX
        /// hands over every point inside the (speed-scaled, up to 0.3 m) contact offset, so far points are dropped to match.
        /// </summary>
        public const float ManifoldSlackM = 0.02f;

        /// <summary>Closing speeds (m/s) closer than this are a tie between manifolds; the first PhysX listed stands.</summary>
        public const float TieMps = 0.01f;

        /// <summary>
        /// The combined friction and restitution of the crash impulse estimate (<see cref="CollisionEstimate"/>): what Jolt's contact
        /// settings carry for the pair. physics-jolt.js defaults to friction 0.3 and restitution 0; a host whose browser world sets
        /// another friction (OpenCity: 0.65 on every body, combined as their geometric mean) passes it here.
        /// </summary>
        public float ContactFriction = 0.3f, ContactRestitution = 0f;

        /// <summary>A chassis contact point as <see cref="Contact"/> saw it (model frame), for hosts that study a crash.</summary>
        public struct ContactRecord
        {
            public long Tick;
            public int Box;
            public Vec3 Point;
            public float Separation;
            public bool Kept, Chosen;
            /// <summary>The other shape's face the point lies on (<see cref="FindFace"/>), model frame; Triangle below 0 off a mesh.</summary>
            public Vec3 FaceMin, FaceMax;
            public int Triangle;
        }

        /// <summary>While true, the pushing contacts' points go to <see cref="ContactLog"/> (at most <see cref="ContactLogCap"/>).</summary>
        public bool RecordContacts;
        Vector3 preLinear, preAngular, preCentre;
        public readonly List<ContactRecord> ContactLog = new List<ContactRecord>();
        public const int ContactLogCap = 512;

        /// <summary>Main-thread milliseconds the last tick's contacts took to turn into crash reports (in <see cref="AfterSimulate"/>).</summary>
        public double LastContactMs { get; private set; }
        /// <summary>Contact pairs the last tick reported (pushing ones, after the offset filter).</summary>
        public int LastContactPairs { get; private set; }
        /// <summary>The impulse estimate of the last pushing pair (N s), summed over its manifolds, and its points.</summary>
        public double LastEstimateNs { get; private set; }
        public int LastEstimatePoints { get; private set; }

        /// <summary>A pushing contact pair as PhysX reported it inside the step, read once the step is over.</summary>
        struct PendingContact
        {
            public Collider Collider;
            public Rigidbody Other;
            public bool Continuation;
            public Vector3 RelativeVelocity;
            public int First, Count;
        }

        readonly List<PendingContact> pending = new List<PendingContact>(8);
        readonly List<ContactPoint> pendingPoints = new List<ContactPoint>(64);
        static readonly System.Diagnostics.Stopwatch contactClock = new System.Diagnostics.Stopwatch();

        /// <summary>
        /// The contact callback, inside the physics step: it only copies the pair's points (PhysX's contact report) and keeps the
        /// touching set. The faces, manifolds, closing speeds and the impulse estimate run after the step (<see cref="ProcessContacts"/>),
        /// so none of that work lands inside Physics.Simulate.
        /// </summary>
        void Contact(Collision collision, bool continuation)
        {
            int n = collision.GetContacts(contactBuffer);
            if (n == 0) return;
            float deepest = float.MaxValue;
            for (int i = 0; i < n; i++) deepest = Mathf.Min(deepest, contactBuffer[i].separation);
            if (deepest < -WorstPenetrationM && deepest < 0) WorstPenetrationM = -deepest;
            // a contact still inside the (speed-scaled) offset that pushed nothing is not a crash yet; the first one that pushes is
            // the onset even when PhysX already reported the pair (OnCollisionEnter) while it was only near
            if (deepest > 0f && collision.impulse.sqrMagnitude == 0f) return;
            continuation = continuation && touching.Contains(collision.collider);
            touching.Add(collision.collider);
            int first = pendingPoints.Count;
            for (int i = 0; i < n; i++) pendingPoints.Add(contactBuffer[i]);
            pending.Add(new PendingContact
            {
                Collider = collision.collider, Other = collision.rigidbody, Continuation = continuation,
                RelativeVelocity = collision.relativeVelocity, First = first, Count = n,
            });
        }

        /// <summary>The step's pushing contact pairs to crash reports (index.js onContact), in the order PhysX reported them.</summary>
        void ProcessContacts()
        {
            LastContactPairs = pending.Count;
            if (pending.Count == 0) { LastContactMs = 0; return; }
            contactClock.Restart();
            try
            {
                foreach (PendingContact p in pending) Report(p);
            }
            finally
            {
                pending.Clear();
                pendingPoints.Clear();
                contactClock.Stop();
                LastContactMs = contactClock.Elapsed.TotalMilliseconds;
            }
        }

        readonly List<Vector3> manifold = new List<Vector3>(8);
        readonly List<Vec3> estimatePoints = new List<Vec3>(8);
        // Jolt's manifold reduction, per body pair: each merged manifold's first normal, its summed normal, and the points of
        // every manifold merged into it (reducedOf: the merged manifold a point belongs to)
        readonly List<Vector3> reducedFirst = new List<Vector3>(4), reducedNormal = new List<Vector3>(4);
        readonly List<Vec3> reducedPoints = new List<Vec3>(16);
        readonly List<int> reducedOf = new List<int>(16);

        /// <summary>
        /// Jolt's PhysicsSettings.mContactNormalCosMaxDeltaRotation (cos 5°): with manifold reduction (a body's default) the
        /// manifolds of one body pair whose normals agree this well are merged into one before the contact listener sees it.
        /// </summary>
        public const float ManifoldReductionCos = 0.9961947f;

        /// <summary>
        /// Per other collider: the tick of its last pushing report and the smallest gap (m) of the points kept then. PhysX's
        /// speculative contact lets the car close that gap within the next step (gap / dt), so a wall stop that Jolt's estimate
        /// predicted in full on the first tick is still closing on the second; <see cref="Report"/> takes that much closing speed
        /// out of the next tick's estimate so it is not counted twice. Jolt mostly finds the contact already touching and stops
        /// it at once, so its later ticks add little (the browser's wall crashes gain 0.1–0.2 m/s after the first tick).
        /// </summary>
        readonly Dictionary<Collider, (long tick, float gap)> lastGap = new Dictionary<Collider, (long, float)>();
        double stepSeconds = 1.0 / 120.0;

        void Report(PendingContact pair)
        {
            int start = pair.First, end = pair.First + pair.Count;
            Collider otherCollider = pair.Collider;
            Rigidbody other = pair.Other;
            // physics-jolt.js: one report per touching shape pair (a manifold), at the centroid of its points (a flat nose touching
            // along a face lands mid-face, not on a corner), with the closing speed of the two bodies there; of a body pair's
            // manifolds the fastest closing one stands for the pair, and the pair's impulse is the sum of Jolt's collision response
            // estimate over its manifolds. Here a manifold is one chassis box's points within ManifoldSlackM of its deepest, clipped
            // to each face of the other shape they lie on. ContactPoint.normal points from the other collider towards this body; the
            // crash normal points out of the car. Jolt reduces a pair's manifolds before the listener runs: those whose normals
            // agree (ManifoldReductionCos) become one, so the two triangles of a flat wall give one estimate, not one each (summing
            // both took every wall crash's delta-v to its cap, 12.83 m/s, where Jolt's estimate gives 12.36 to 12.58).
            Vector3 bestPoint = default, bestOutward = default;
            float bestSpeed = float.NegativeInfinity;
            Collider bestBox = null;
            double estimate = 0;
            int estimated = 0;
            reducedFirst.Clear();
            reducedNormal.Clear();
            reducedPoints.Clear();
            reducedOf.Clear();
            // the closing speed PhysX let through for last tick's gap (lastGap), and this tick's gap for the next
            float gap = float.MaxValue;
            for (int i = start; i < end; i++) gap = Mathf.Min(gap, pendingPoints[i].separation);
            float allowance = pair.Continuation && lastGap.TryGetValue(otherCollider, out var last) && last.tick == tick - 1 && last.gap > 0f
                ? last.gap / (float)stepSeconds : 0f;
            lastGap[otherCollider] = (tick, gap);
            CollisionEstimate.Body self = EstimateBody(Body, preLinear, preAngular), them = default;
            bool themReady = false;
            for (int i = start; i < end; i++)
            {
                Collider box = pendingPoints[i].thisCollider;
                bool seen = false;
                for (int j = start; j < i && !seen; j++) seen = pendingPoints[j].thisCollider == box;
                if (seen) continue;
                float boxDeepest = float.MaxValue;
                for (int j = i; j < end; j++)
                    if (pendingPoints[j].thisCollider == box) boxDeepest = Mathf.Min(boxDeepest, pendingPoints[j].separation);
                Vector3 point = Vector3.zero, normal = Vector3.zero;
                int kept = 0;
                for (int j = i; j < end; j++)
                {
                    ContactPoint c = pendingPoints[j];
                    if (c.thisCollider != box || c.separation > boxDeepest + ManifoldSlackM) continue;
                    point += c.point;
                    normal += c.normal;
                    kept++;
                }
                point /= kept;
                Vector3 outward = -normal.normalized;
                // Jolt's sub-shapes: a city collider merges many solids into one mesh, where Jolt sees each solid's face as its
                // own shape, and a mesh shape each triangle. Each kept point names the triangle it lies on; each gives a manifold.
                faces.Clear();
                if (box is BoxCollider)
                {
                    for (int j = i; j < end; j++)
                    {
                        ContactPoint c = pendingPoints[j];
                        if (c.thisCollider != box || c.separation > boxDeepest + ManifoldSlackM) continue;
                        Face face = FindFace(otherCollider, c.point, outward);
                        bool known = false;
                        foreach (Face f in faces)
                            known |= f.Triangle >= 0 ? f.Triangle == face.Triangle
                                : face.Triangle < 0 && (f.Bounds.center - face.Bounds.center).sqrMagnitude < 1e-4f;
                        if (!known) faces.Add(face);
                    }
                }
                if (faces.Count == 0) faces.Add(new Face { Triangle = -1 });
                foreach (Face face in faces)
                {
                    manifold.Clear();
                    Vector3 at = box is BoxCollider b && (face.Triangle >= 0 || face.Bounds.size != Vector3.zero)
                        ? FeatureCentroid(b, outward, face, point) : point;
                    if (manifold.Count == 0) manifold.Add(at);
                    // the closing speed before the step solved it: the pair's linear relative velocity (as before) plus this
                    // body's own spin at the point (a car yawing into a wall closes faster at its leading corner)
                    float speed = Mathf.Abs(Vector3.Dot(pair.RelativeVelocity, outward)) +
                        Vector3.Dot(Vector3.Cross(preAngular, at - preCentre), outward);
                    // manifolds whose speeds differ by spin over a few centimetres only (under TieMps) keep the first one listed
                    if (speed > bestSpeed + TieMps) { bestSpeed = speed; bestPoint = at; bestOutward = outward; bestBox = box; }
                    if (!themReady) { them = OtherBody(other, pair.RelativeVelocity, outward); themReady = true; }
                    // the manifold joins the pair's first merged one within 5° of its normal (the triangle's, else the box's)
                    Vector3 faceNormal = FaceNormal(face, outward);
                    int group = -1;
                    for (int g = 0; g < reducedFirst.Count && group < 0; g++)
                        if (Vector3.Dot(faceNormal, reducedFirst[g]) >= ManifoldReductionCos) group = g;
                    if (group < 0) { group = reducedFirst.Count; reducedFirst.Add(faceNormal); reducedNormal.Add(Vector3.zero); }
                    reducedNormal[group] += outward;
                    foreach (Vector3 m in manifold) { reducedPoints.Add(new Vec3(m.x, m.y, m.z)); reducedOf.Add(group); }
                }
            }
            // Jolt's estimate once per merged manifold, over all its points, along its mean normal (Jolt first prunes a merged
            // manifold of more than 4 points to 4; every point stays here: a box edge clipped to two triangles gives 4 anyway, and
            // more points on one face share the same impulse rather than add to it)
            for (int g = 0; g < reducedFirst.Count; g++)
            {
                estimatePoints.Clear();
                for (int k = 0; k < reducedPoints.Count; k++) if (reducedOf[k] == g) estimatePoints.Add(reducedPoints[k]);
                Vector3 n = reducedNormal[g].normalized;
                CollisionEstimate.Body mover = self;
                if (allowance > 0f)
                    mover.Linear = new Vec3(self.Linear.X - n.x * allowance, self.Linear.Y - n.y * allowance, self.Linear.Z - n.z * allowance);
                double impulse = CollisionEstimate.Total(mover, them, estimatePoints, new Vec3(n.x, n.y, n.z), ContactFriction, ContactRestitution);
                if (impulse > 0 && !double.IsNaN(impulse)) { estimate += impulse; estimated += estimatePoints.Count; }
            }
            if (RecordContacts)
                for (int i = start; i < end && ContactLog.Count < ContactLogCap; i++)
                {
                    ContactPoint c = pendingPoints[i];
                    float boxDeepest = float.MaxValue;
                    for (int j = start; j < end; j++) if (pendingPoints[j].thisCollider == c.thisCollider) boxDeepest = Mathf.Min(boxDeepest, pendingPoints[j].separation);
                    Face face = FindFace(otherCollider, c.point, -c.normal);
                    ContactLog.Add(new ContactRecord
                    {
                        Tick = Ticks, Box = Colliders.IndexOf(c.thisCollider as BoxCollider), Point = LocalModelPoint(c.point),
                        Separation = c.separation, Kept = c.separation <= boxDeepest + ManifoldSlackM, Chosen = c.thisCollider == bestBox,
                        FaceMin = LocalModelPoint(face.Bounds.min), FaceMax = LocalModelPoint(face.Bounds.max), Triangle = face.Triangle,
                    });
                }
            bool dynamicOther = other != null && !other.isKinematic;
            // physics-jolt.js: the estimate when it is positive, else the closing speed times the reduced mass; nothing to report
            // without either. A tick whose estimate found nothing past PhysX's speculative allowance has nothing left to stop.
            double reduced = dynamicOther ? Tuning.MassKg * other.mass / (Tuning.MassKg + other.mass) : Tuning.MassKg;
            double total = estimate > 0 ? estimate : allowance > 0f ? 0 : Mathf.Max(0f, bestSpeed) * reduced;
            if (!(total > 0)) return;
            LastEstimateNs = estimate;
            LastEstimatePoints = estimated;
            Crashes.Report(new CrashContact
            {
                Other = other,
                Point = JsMirror.ToJs(bestPoint),
                Normal = JsMirror.ToJs(bestOutward),
                Speed = bestSpeed,
                Impulse = total,
                OtherMass = dynamicOther ? other.mass : (double?)null,
                Continuation = pair.Continuation,
                // a static other: the crash can never take more delta-v than the speed it hit at (Jolt's estimate, restitution 0)
                MaxDeltaV = other == null ? (1 + ContactRestitution) * Mathf.Max(0f, bestSpeed) : (double?)null,
            }, Tuning.MassKg);
        }

        /// <summary>A rigid body for the impulse estimate: velocities before the step, the world inverse inertia now.</summary>
        static CollisionEstimate.Body EstimateBody(Rigidbody body, Vector3 linear, Vector3 angular)
        {
            Quaternion q = body.rotation * body.inertiaTensorRotation;
            Vector3 inertia = body.inertiaTensor;
            var inverse = new Vector3(inertia.x > 0 ? 1f / inertia.x : 0f, inertia.y > 0 ? 1f / inertia.y : 0f, inertia.z > 0 ? 1f / inertia.z : 0f);
            Vector3 c0 = q * Vector3.Scale(inverse, Quaternion.Inverse(q) * Vector3.right);
            Vector3 c1 = q * Vector3.Scale(inverse, Quaternion.Inverse(q) * Vector3.up);
            Vector3 c2 = q * Vector3.Scale(inverse, Quaternion.Inverse(q) * Vector3.forward);
            Vector3 centre = body.worldCenterOfMass;
            return new CollisionEstimate.Body
            {
                InverseMass = body.mass > 0 ? 1.0 / body.mass : 0,
                InverseInertia = new Mat3(c0.x, c1.x, c2.x, c0.y, c1.y, c2.y, c0.z, c1.z, c2.z),
                Centre = new Vec3(centre.x, centre.y, centre.z),
                Linear = new Vec3(linear.x, linear.y, linear.z),
                Angular = new Vec3(angular.x, angular.y, angular.z),
            };
        }

        /// <summary>
        /// The other body of a pair for the estimate: static (no mass, at rest) for a collider without a body, kinematic (its
        /// velocity, no mass), or dynamic. Its velocity before the step is this car's less the pair's closing velocity.
        /// </summary>
        CollisionEstimate.Body OtherBody(Rigidbody other, Vector3 relative, Vector3 outward)
        {
            if (other == null) return CollisionEstimate.Body.Static;
            Vector3 closing = Vector3.Dot(relative, outward) >= 0f ? relative : -relative;
            if (other.isKinematic)
            {
                Vector3 centre = other.worldCenterOfMass, v = other.linearVelocity, w = other.angularVelocity;
                return new CollisionEstimate.Body
                {
                    InverseInertia = Mat3.Zero, Centre = new Vec3(centre.x, centre.y, centre.z),
                    Linear = new Vec3(v.x, v.y, v.z), Angular = new Vec3(w.x, w.y, w.z),
                };
            }
            return EstimateBody(other, preLinear - closing, other.angularVelocity);
        }

        readonly Vector3[] corners = new Vector3[8];

        /// <summary>
        /// Where Jolt puts a box's manifold: it clips the box's supporting feature (the corners within
        /// <see cref="ManifoldSlackM"/> of the furthest along <paramref name="outward"/>: a corner, an edge or a face) against the
        /// other shape's face, and reports the clipped points. PhysX instead hands over points where the other mesh's triangles
        /// cross that feature (a box edge against a wall gave points at 0.90, 1.13 and 1.46 m where Jolt's edge runs from the
        /// sill to the roof line). Jolt's mesh shapes make each triangle a sub-shape with its own manifold, so on a mesh the
        /// feature is clipped to <paramref name="face"/>'s triangle (in its plane), else to its bounds; <paramref name="fallback"/>
        /// when nothing is left. The manifold's points (the impulse estimate's) are left in <c>manifold</c> (empty on a fallback).
        /// </summary>
        Vector3 FeatureCentroid(BoxCollider box, Vector3 outward, Face face, Vector3 fallback)
        {
            Transform t = box.transform;
            Vector3 h = box.size * 0.5f;
            float furthest = float.NegativeInfinity;
            for (int k = 0; k < 8; k++)
            {
                corners[k] = t.TransformPoint(box.center + new Vector3(
                    (k & 1) != 0 ? h.x : -h.x, (k & 2) != 0 ? h.y : -h.y, (k & 4) != 0 ? h.z : -h.z));
                furthest = Mathf.Max(furthest, Vector3.Dot(corners[k], outward));
            }
            poly.Clear();
            Vector3 mid = Vector3.zero;
            for (int k = 0; k < 8; k++)
                if (Vector3.Dot(corners[k], outward) >= furthest - ManifoldSlackM) { poly.Add(corners[k]); mid += corners[k]; }
            if (poly.Count == 0) return fallback;
            mid /= poly.Count;
            if (face.Triangle < 0)
            {
                Bounds bounds = face.Bounds;
                bounds.Expand(2f * ManifoldSlackM);
                Vector3 sum = Vector3.zero;
                foreach (Vector3 p in poly)
                {
                    Vector3 q = bounds.ClosestPoint(p);
                    sum += q;
                    manifold.Add(q);
                }
                return sum / poly.Count;
            }
            // a face (4 corners) as a polygon: corners in turn round their middle, seen along the normal
            if (poly.Count > 2)
            {
                Vector3 u = Vector3.Cross(outward, Mathf.Abs(outward.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 v = Vector3.Cross(outward, u);
                for (int k = 1; k < poly.Count; k++) // insertion sort by angle, no allocation inside the step
                {
                    Vector3 p = poly[k];
                    float angle = Mathf.Atan2(Vector3.Dot(p - mid, v), Vector3.Dot(p - mid, u));
                    int j = k - 1;
                    while (j >= 0 && Mathf.Atan2(Vector3.Dot(poly[j] - mid, v), Vector3.Dot(poly[j] - mid, u)) > angle) { poly[j + 1] = poly[j]; j--; }
                    poly[j + 1] = p;
                }
            }
            Vector3 a = face.A, b = face.B, c = face.C;
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return fallback;
            n.Normalize();
            float along = Vector3.Dot(outward, n);
            for (int k = 0; k < poly.Count; k++)
            {
                float d = Vector3.Dot(poly[k] - a, n);
                poly[k] = Mathf.Abs(along) > 1e-3f ? poly[k] - outward * (d / along) : poly[k] - n * d;
            }
            ClipAgainst(a, b, n);
            ClipAgainst(b, c, n);
            ClipAgainst(c, a, n);
            if (poly.Count == 0) return fallback;
            Vector3 total = Vector3.zero;
            int distinct = 0;
            for (int k = 0; k < poly.Count; k++)
            {
                bool repeat = false;
                for (int j = 0; j < k && !repeat; j++) repeat = (poly[j] - poly[k]).sqrMagnitude < 1e-6f;
                if (repeat) continue;
                total += poly[k];
                manifold.Add(poly[k]);
                distinct++;
            }
            return total / distinct;
        }

        readonly List<Vector3> poly = new List<Vector3>(8), clipped = new List<Vector3>(8);

        // Sutherland-Hodgman: keep the part of poly on the triangle's side of edge e0-e1 (inside is where n x (e1 - e0) points).
        void ClipAgainst(Vector3 e0, Vector3 e1, Vector3 n)
        {
            clipped.Clear();
            Vector3 inward = Vector3.Cross(n, e1 - e0);
            int count = poly.Count;
            for (int k = 0; k < count; k++)
            {
                Vector3 cur = poly[k], prev = poly[(k + count - 1) % count];
                float dc = Vector3.Dot(cur - e0, inward), dp = Vector3.Dot(prev - e0, inward);
                if (dc >= 0f)
                {
                    if (dp < 0f) clipped.Add(Vector3.Lerp(prev, cur, dp / (dp - dc)));
                    clipped.Add(cur);
                }
                else if (dp >= 0f) clipped.Add(Vector3.Lerp(prev, cur, dp / (dp - dc)));
            }
            poly.Clear();
            poly.AddRange(clipped);
        }

        /// <summary>The other shape's face under a contact point: a mesh triangle (Triangle ≥ 0, corners A, B, C) or bounds.</summary>
        public struct Face
        {
            public int Triangle;
            public Vector3 A, B, C;
            public Bounds Bounds;
        }

        readonly List<Face> faces = new List<Face>(4);

        /// <summary>A manifold's normal for Jolt's manifold reduction: its triangle's (turned to agree with
        /// <paramref name="outward"/>) on a mesh, else <paramref name="outward"/>.</summary>
        static Vector3 FaceNormal(Face face, Vector3 outward)
        {
            if (face.Triangle < 0) return outward;
            Vector3 n = Vector3.Cross(face.B - face.A, face.C - face.A);
            if (n.sqrMagnitude < 1e-12f) return outward;
            n.Normalize();
            return Vector3.Dot(n, outward) < 0f ? -n : n;
        }

        /// <summary>
        /// The face of <paramref name="other"/> that <paramref name="point"/> lies on: on a mesh collider the triangle a short ray
        /// along <paramref name="outward"/> meets (its corners and bounds, read in place from a cached read-only view of the mesh:
        /// no copy of a city tile's vertices, and no new view per contact point), else the collider's bounds.
        /// </summary>
        Face FindFace(Collider other, Vector3 point, Vector3 outward)
        {
            // Triangle -1 not a mesh collider, -2 its mesh is not readable here, -3 the ray missed it, -4 an unusual vertex layout
            var result = new Face { Triangle = -1 };
            if (other == null) return result;
            result.Bounds = other.bounds;
            if (!(other is MeshCollider mc)) return result;
            Mesh mesh = mc.sharedMesh;
            MeshView view = mesh != null ? ViewOf(mesh) : null;
            if (view == null) { result.Triangle = -2; return result; }
            result.Triangle = -3;
            if (!other.Raycast(new Ray(point - outward * 0.1f, outward), out RaycastHit hit, 0.3f) || hit.triangleIndex < 0) return result;
            result.Triangle = -4;
            int t = view.IndexStart + hit.triangleIndex * 3;
            if (!view.Usable || t + 2 >= view.IndexCount) return result;
            Transform tr = other.transform;
            for (int k = 0; k < 3; k++)
            {
                int v = view.BaseVertex + (view.Wide ? view.Indices32[t + k] : view.Indices16[t + k]);
                int at = v * view.Stride4 + view.Offset4;
                if (at + 2 >= view.Floats.Length) { result.Triangle = -4; return result; }
                Vector3 p = tr.TransformPoint(new Vector3(view.Floats[at], view.Floats[at + 1], view.Floats[at + 2]));
                if (k == 0) { result.A = p; result.Bounds = new Bounds(p, Vector3.zero); }
                else { if (k == 1) result.B = p; else result.C = p; result.Bounds.Encapsulate(p); }
            }
            result.Triangle = hit.triangleIndex;
            return result;
        }

        /// <summary>A read-only view of a collider mesh's positions and indices, kept while the mesh is in use.</summary>
        sealed class MeshView
        {
            public Mesh Mesh;
            public Mesh.MeshDataArray Array;
            public bool Usable, Wide;
            public global::Unity.Collections.NativeArray<float> Floats;
            public global::Unity.Collections.NativeArray<int> Indices32;
            public global::Unity.Collections.NativeArray<ushort> Indices16;
            public int Stride4, Offset4, IndexStart, IndexCount, BaseVertex;
            public long Used;
        }

        /// <summary>Meshes viewed at once; the least recently used view goes past this.</summary>
        public const int MeshViewCap = 8;
        readonly Dictionary<int, MeshView> views = new Dictionary<int, MeshView>();
        long viewClock;

        /// <summary>The cached view of <paramref name="mesh"/>, or null when it cannot be read here (not readable, several submeshes).</summary>
        MeshView ViewOf(Mesh mesh)
        {
            int id = mesh.GetInstanceID();
            if (views.TryGetValue(id, out MeshView view) && view.Mesh == mesh)
            {
                view.Used = ++viewClock;
                return view;
            }
            if (view != null) Release(id);
            if (!mesh.isReadable || mesh.subMeshCount != 1) return null;
            if (views.Count >= MeshViewCap)
            {
                int oldest = 0;
                long least = long.MaxValue;
                foreach (var pair in views)
                    if (pair.Value.Mesh == null || pair.Value.Used < least) { least = pair.Value.Mesh == null ? long.MinValue : pair.Value.Used; oldest = pair.Key; }
                Release(oldest);
            }
            view = new MeshView { Mesh = mesh, Array = Mesh.AcquireReadOnlyMeshData(mesh), Used = ++viewClock };
            Mesh.MeshData data = view.Array[0];
            if (data.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Position) &&
                data.GetVertexAttributeFormat(UnityEngine.Rendering.VertexAttribute.Position) == UnityEngine.Rendering.VertexAttributeFormat.Float32)
            {
                int stream = data.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.Position);
                int offset = data.GetVertexAttributeOffset(UnityEngine.Rendering.VertexAttribute.Position);
                int stride = data.GetVertexBufferStride(stream);
                if (stride % 4 == 0 && offset % 4 == 0)
                {
                    var sub = data.GetSubMesh(0);
                    view.Floats = data.GetVertexData<float>(stream);
                    view.Stride4 = stride / 4;
                    view.Offset4 = offset / 4;
                    view.Wide = data.indexFormat == UnityEngine.Rendering.IndexFormat.UInt32;
                    if (view.Wide) { view.Indices32 = data.GetIndexData<int>(); view.IndexCount = view.Indices32.Length; }
                    else { view.Indices16 = data.GetIndexData<ushort>(); view.IndexCount = view.Indices16.Length; }
                    view.IndexStart = sub.indexStart;
                    view.BaseVertex = sub.baseVertex;
                    view.Usable = true;
                }
            }
            views[id] = view;
            return view;
        }

        void Release(int id)
        {
            if (!views.TryGetValue(id, out MeshView view)) return;
            views.Remove(id);
            view.Array.Dispose();
        }

        /// <summary>Drops the cached mesh views (a host that streams the city out can call it; the rig does on destroy).</summary>
        public void ReleaseMeshViews()
        {
            foreach (MeshView view in views.Values) view.Array.Dispose();
            views.Clear();
        }

        void OnDestroy()
        {
            ReleaseMeshViews();
            Physics?.Unregister(Body);
        }
    }
}
