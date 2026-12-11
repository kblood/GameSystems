using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// <see cref="IVehiclePhysics"/> over Unity's PhysX scene, in the JS frame (see <see cref="JsMirror"/>). Handles are small
    /// integers given out by <see cref="Register"/>; 0 is the static world. A <see cref="RayFilter"/> mask is a Unity layer mask
    /// (-1: every layer) and <see cref="RayFilter.Ignore"/> skips one registered body's colliders. Forces go to
    /// <see cref="Rigidbody.AddForce(Vector3, ForceMode)"/> and act during the next simulation step, as in the JS adapters.
    /// </summary>
    public sealed class PhysxVehiclePhysics : IVehiclePhysics
    {
        readonly List<Rigidbody> bodies = new List<Rigidbody> { null };
        readonly Dictionary<Rigidbody, int> handles = new Dictionary<Rigidbody, int>();
        readonly RaycastHit[] buffer = new RaycastHit[16];

        /// <summary>Raycasts made since the last <see cref="ResetCounters"/> (a cost counter for smokes).</summary>
        public int Rays { get; private set; }

        public void ResetCounters() => Rays = 0;

        public int Register(Rigidbody body)
        {
            if (body == null) return 0;
            if (handles.TryGetValue(body, out int known)) return known;
            bodies.Add(body);
            handles[body] = bodies.Count - 1;
            return bodies.Count - 1;
        }

        public void Unregister(Rigidbody body)
        {
            if (body == null || !handles.TryGetValue(body, out int handle)) return;
            handles.Remove(body);
            bodies[handle] = null;
        }

        public Rigidbody Body(int handle) => handle > 0 && handle < bodies.Count ? bodies[handle] : null;

        public int HandleOf(Rigidbody body) => body != null && handles.TryGetValue(body, out int h) ? h : 0;

        public bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit)
        {
            Rays++;
            hit = default;
            Vector3 a = JsMirror.ToUnity(from), b = JsMirror.ToUnity(to);
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length <= 1e-9f) return false;
            Vector3 dir = d / length;
            int mask = filter == null ? -1 : filter.Mask;
            Rigidbody ignore = filter == null ? null : Body(filter.Ignore);
            int n = Physics.RaycastNonAlloc(a, dir, buffer, length, mask, QueryTriggerInteraction.Ignore);
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (ignore != null && buffer[i].rigidbody == ignore) continue;
                if (buffer[i].distance < bestDistance) { bestDistance = buffer[i].distance; best = i; }
            }
            if (best < 0) return false;
            RaycastHit h = buffer[best];
            Rigidbody body = h.rigidbody;
            hit.Point = JsMirror.ToJs(h.point);
            hit.Normal = JsMirror.ToJs(h.normal);
            hit.Handle = body == null || body.isKinematic && !handles.ContainsKey(body) ? 0 : Register(body);
            hit.DistanceM = h.distance;
            hit.Fraction = h.distance / length;
            return true;
        }

        public Vec3 LinearVelocity(int handle)
        {
            Rigidbody body = Body(handle);
            return body == null ? Vec3.Zero : JsMirror.ToJs(body.linearVelocity);
        }

        public void ApplyForce(int handle, Vec3 force)
        {
            Rigidbody body = Body(handle);
            if (body != null) body.AddForce(JsMirror.ToUnity(force), ForceMode.Force);
        }

        public void ApplyForce(int handle, Vec3 force, Vec3 point)
        {
            Rigidbody body = Body(handle);
            if (body != null) body.AddForceAtPosition(JsMirror.ToUnity(force), JsMirror.ToUnity(point), ForceMode.Force);
        }
    }
}
