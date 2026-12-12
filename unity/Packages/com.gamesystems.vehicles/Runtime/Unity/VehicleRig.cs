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
    /// Contacts are reported through OnCollisionEnter/Stay as in index.js onContact.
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
        void OnCollisionExit(Collision collision) => touching.Remove(collision.collider);

        /// <summary>Colliders this body has reported a pushing contact with since they last separated.</summary>
        readonly HashSet<Collider> touching = new HashSet<Collider>();

        /// <summary>
        /// Jolt's speculative contact distance (m): its manifolds hold the points of a shape pair within this of touching. PhysX
        /// hands over every point inside the (speed-scaled, up to 0.3 m) contact offset, so far points are dropped to match.
        /// </summary>
        public const float ManifoldSlackM = 0.02f;

        /// <summary>A chassis contact point as <see cref="Contact"/> saw it (model frame), for hosts that study a crash.</summary>
        public struct ContactRecord
        {
            public long Tick;
            public int Box;
            public Vec3 Point;
            public float Separation;
            public bool Kept, Chosen;
            /// <summary>The other shape's face the point lies on (<see cref="FaceBounds"/>), model frame; Triangle -1 off a mesh.</summary>
            public Vec3 FaceMin, FaceMax;
            public int Triangle;
        }

        /// <summary>While true, the pushing contacts' points go to <see cref="ContactLog"/> (at most <see cref="ContactLogCap"/>).</summary>
        public bool RecordContacts;
        Vector3 preAngular, preCentre;
        public readonly List<ContactRecord> ContactLog = new List<ContactRecord>();
        public const int ContactLogCap = 512;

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
            Rigidbody other = collision.rigidbody;
            // physics-jolt.js: one report per touching shape pair (a manifold), at the centroid of its points (a flat nose touching
            // along a face lands mid-face, not on a corner), with the closing speed of the two bodies there; of a body pair's
            // manifolds the fastest closing one stands for the pair. Here a manifold is one chassis box's points within
            // ManifoldSlackM of its deepest. ContactPoint.normal points from the other collider towards this body; the crash
            // normal points out of the car.
            Vector3 bestPoint = default, bestOutward = default;
            float bestSpeed = float.NegativeInfinity;
            Collider bestBox = null;
            for (int i = 0; i < n; i++)
            {
                Collider box = contactBuffer[i].thisCollider;
                bool seen = false;
                for (int j = 0; j < i && !seen; j++) seen = contactBuffer[j].thisCollider == box;
                if (seen) continue;
                float boxDeepest = float.MaxValue;
                for (int j = i; j < n; j++)
                    if (contactBuffer[j].thisCollider == box) boxDeepest = Mathf.Min(boxDeepest, contactBuffer[j].separation);
                Vector3 point = Vector3.zero, normal = Vector3.zero;
                int kept = 0;
                for (int j = i; j < n; j++)
                {
                    ContactPoint c = contactBuffer[j];
                    if (c.thisCollider != box || c.separation > boxDeepest + ManifoldSlackM) continue;
                    point += c.point;
                    normal += c.normal;
                    kept++;
                }
                point /= kept;
                Vector3 outward = -normal.normalized;
                // Jolt's sub-shapes: a city collider merges many solids into one mesh, where Jolt sees each solid's face as its
                // own shape. Each kept point names the face it lies on (the bounds of its triangle); each face gives a manifold.
                faces.Clear();
                if (box is BoxCollider)
                {
                    for (int j = i; j < n; j++)
                    {
                        ContactPoint c = contactBuffer[j];
                        if (c.thisCollider != box || c.separation > boxDeepest + ManifoldSlackM) continue;
                        Bounds face = FaceBounds(collision.collider, c.point, outward, out _);
                        bool known = false;
                        foreach (Bounds f in faces) known |= (f.center - face.center).sqrMagnitude < 1e-4f && (f.size - face.size).sqrMagnitude < 1e-4f;
                        if (!known) faces.Add(face);
                    }
                }
                if (faces.Count == 0) faces.Add(default);
                foreach (Bounds face in faces)
                {
                    Vector3 at = box is BoxCollider b && face.size != Vector3.zero ? FeatureCentroid(b, outward, face, point) : point;
                    // the closing speed before the step solved it: the pair's linear relative velocity (as before) plus this
                    // body's own spin at the point (a car yawing into a wall closes faster at its leading corner)
                    float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, outward)) +
                        Vector3.Dot(Vector3.Cross(preAngular, at - preCentre), outward);
                    if (speed > bestSpeed) { bestSpeed = speed; bestPoint = at; bestOutward = outward; bestBox = box; }
                }
            }
            if (RecordContacts)
                for (int i = 0; i < n && ContactLog.Count < ContactLogCap; i++)
                {
                    ContactPoint c = contactBuffer[i];
                    float boxDeepest = float.MaxValue;
                    for (int j = 0; j < n; j++) if (contactBuffer[j].thisCollider == c.thisCollider) boxDeepest = Mathf.Min(boxDeepest, contactBuffer[j].separation);
                    Bounds face = FaceBounds(collision.collider, c.point, -c.normal, out int triangle);
                    ContactLog.Add(new ContactRecord
                    {
                        Tick = Ticks, Box = Colliders.IndexOf(c.thisCollider as BoxCollider), Point = LocalModelPoint(c.point),
                        Separation = c.separation, Kept = c.separation <= boxDeepest + ManifoldSlackM, Chosen = c.thisCollider == bestBox,
                        FaceMin = LocalModelPoint(face.min), FaceMax = LocalModelPoint(face.max), Triangle = triangle,
                    });
                }
            Crashes.Report(new CrashContact
            {
                Other = other,
                Point = JsMirror.ToJs(bestPoint),
                Normal = JsMirror.ToJs(bestOutward),
                Speed = bestSpeed,
                Impulse = collision.impulse.magnitude,
                OtherMass = other == null || other.isKinematic ? (double?)null : other.mass,
                Continuation = continuation,
            }, Tuning.MassKg);
        }

        readonly Vector3[] corners = new Vector3[8];

        /// <summary>
        /// Where Jolt puts a box's manifold: it clips the box's supporting feature (the corners within
        /// <see cref="ManifoldSlackM"/> of the furthest along <paramref name="outward"/>: a corner, an edge or a face) against the
        /// other shape's face, and reports the clipped points. PhysX instead hands over points where the other mesh's triangles
        /// cross that feature (a box edge against a wall gave points at 0.90, 1.13 and 1.46 m where Jolt's edge runs from the
        /// sill to the roof line). The feature's corners are clipped to <paramref name="face"/>, the other shape's face
        /// (<see cref="FaceBounds"/>); <paramref name="fallback"/> when nothing is left.
        /// </summary>
        Vector3 FeatureCentroid(BoxCollider box, Vector3 outward, Bounds face, Vector3 fallback)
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
            Bounds bounds = face;
            bounds.Expand(2f * ManifoldSlackM);
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int k = 0; k < 8; k++)
            {
                if (Vector3.Dot(corners[k], outward) < furthest - ManifoldSlackM) continue;
                sum += bounds.ClosestPoint(corners[k]);
                count++;
            }
            return count > 0 ? sum / count : fallback;
        }

        readonly List<Bounds> faces = new List<Bounds>(4);

        /// <summary>
        /// The world bounds of the face of <paramref name="other"/> that <paramref name="point"/> lies on: on a mesh collider the
        /// triangle a short ray along <paramref name="outward"/> meets (a box solid's face is two triangles with the face's
        /// bounds), else the collider's bounds. The triangle is read in place (no copy of a city tile's vertices mid-step).
        /// </summary>
        static Bounds FaceBounds(Collider other, Vector3 point, Vector3 outward, out int triangle)
        {
            // -1 not a mesh collider, -2 its mesh is not readable here, -3 the ray missed it, -4 an unusual vertex layout
            triangle = !(other is MeshCollider m) ? -1 : m.sharedMesh == null || !m.sharedMesh.isReadable || m.sharedMesh.subMeshCount != 1 ? -2 : -3;
            if (other == null) return default;
            if (other is MeshCollider mc && mc.sharedMesh != null && mc.sharedMesh.isReadable && mc.sharedMesh.subMeshCount == 1 &&
                other.Raycast(new Ray(point - outward * 0.1f, outward), out RaycastHit hit, 0.3f) && hit.triangleIndex >= 0)
            {
                triangle = -4;
                using (Mesh.MeshDataArray array = Mesh.AcquireReadOnlyMeshData(mc.sharedMesh))
                {
                    Mesh.MeshData data = array[0];
                    if (data.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Position) &&
                        data.GetVertexAttributeFormat(UnityEngine.Rendering.VertexAttribute.Position) ==
                            UnityEngine.Rendering.VertexAttributeFormat.Float32)
                    {
                        int stream = data.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.Position);
                        int offset = data.GetVertexAttributeOffset(UnityEngine.Rendering.VertexAttribute.Position);
                        int stride = data.GetVertexBufferStride(stream);
                        var sub = data.GetSubMesh(0);
                        int t = sub.indexStart + hit.triangleIndex * 3;
                        bool wide = data.indexFormat == UnityEngine.Rendering.IndexFormat.UInt32;
                        int count = wide ? data.GetIndexData<int>().Length : data.GetIndexData<ushort>().Length;
                        if (stride % 4 == 0 && offset % 4 == 0 && t + 2 < count)
                        {
                            var floats = data.GetVertexData<float>(stream);
                            Transform tr = other.transform;
                            Bounds face = default;
                            for (int k = 0; k < 3; k++)
                            {
                                int v = sub.baseVertex + (wide ? data.GetIndexData<int>()[t + k] : data.GetIndexData<ushort>()[t + k]);
                                int at = (v * stride + offset) / 4;
                                Vector3 p = tr.TransformPoint(new Vector3(floats[at], floats[at + 1], floats[at + 2]));
                                if (k == 0) face = new Bounds(p, Vector3.zero); else face.Encapsulate(p);
                            }
                            triangle = hit.triangleIndex;
                            return face;
                        }
                    }
                }
            }
            return other.bounds;
        }

        void OnDestroy()
        {
            Physics?.Unregister(Body);
        }
    }
}
