using System;

namespace GameSystems.Melee
{
    /// <summary>
    /// The channels of a fighting pose, indexes into a float[<see cref="Count"/>]. Metres and radians in the fighter's own frame at
    /// the ground between the feet: +x right, +y up, +z forward, for a body whose hip joints stand <see cref="HipHeight"/> up; a host
    /// scales positions by its own body's hip height over that. Angles: pitch + leans forward (toes down for a foot), yaw + turns
    /// right, roll + lifts the right side. Hands are wrists, feet are ankles (<see cref="AnkleHeight"/> over the sole).
    /// </summary>
    public static class PoseChannel
    {
        public const int PelvisX = 0, PelvisY = 1, PelvisZ = 2;
        public const int HipPitch = 3, HipYaw = 4, HipRoll = 5;
        /// <summary>The spine's bend over the hips, spread over its joints.</summary>
        public const int SpinePitch = 6, SpineYaw = 7, SpineRoll = 8;
        /// <summary>Added to a head that looks where the fighter faces.</summary>
        public const int HeadPitch = 9, HeadYaw = 10;
        public const int LeftHand = 11, RightHand = 14;
        /// <summary>Which way the elbow points (a direction, not unit).</summary>
        public const int LeftElbow = 17, RightElbow = 20;
        public const int LeftFoot = 23, RightFoot = 26;
        public const int LeftFootPitch = 29, RightFootPitch = 30, LeftFootYaw = 31, RightFootYaw = 32;
        /// <summary>Finger curl, 0 open to 1 a fist.</summary>
        public const int LeftGrip = 33, RightGrip = 34;
        /// <summary>The fist's turn about the forearm: 0 thumb up (the guard), 1 palm down (a straight blow), -1 palm toward the face.</summary>
        public const int LeftTurn = 35, RightTurn = 36;
        /// <summary>The way a tool in the right hand points, handle to tip (a direction, not unit).</summary>
        public const int Tool = 37;
        /// <summary>Two hands on the tool (0..1), and where the left one holds: metres along the tool from the right hand.</summary>
        public const int TwoHands = 40, LeftAlong = 41;
        public const int Count = 42;

        public const float HipHeight = 0.93f, AnkleHeight = 0.082f;
    }

    /// <summary>What a blow lands with.</summary>
    public enum StrikeWith { None, LeftHand, RightHand, RightFoot, Tool, GunButt }

    /// <summary>
    /// A motion written as a few body keys, sampled without allocating. Between keys every channel runs on a monotone cubic
    /// (Fritsch-Carlson, as the browser's extensions/anim-graph/keyed.js): no overshoot, and a foot that two keys hold in one place
    /// stays in it.
    /// </summary>
    public sealed class MeleeClip
    {
        public readonly string Name;
        public readonly StrikeWith With;
        /// <summary>Seconds of the move it was written for.</summary>
        public readonly double Duration;
        /// <summary>The moment the blow lands (the move's Open); the limb is out by then.</summary>
        public readonly double Contact;
        /// <summary>The way the blow travels as it lands (unit, fighter's frame): a hook comes from the side.</summary>
        public readonly float AimX, AimY, AimZ;
        /// <summary>How far apart (m, centre to centre) the two stand when it looks right.</summary>
        public readonly double Standoff;
        readonly float[] times, values, slopes;
        readonly int keys;

        internal MeleeClip(string name, StrikeWith with, double contact, float[] aim, double standoff, params PoseKey[] frames)
        {
            Name = name; With = with; Contact = contact; Standoff = standoff;
            float n = aim == null ? 0 : (float)Math.Sqrt(aim[0] * aim[0] + aim[1] * aim[1] + aim[2] * aim[2]);
            if (n > 0) { AimX = aim[0] / n; AimY = aim[1] / n; AimZ = aim[2] / n; } else AimZ = 1;
            keys = frames.Length;
            const int C = PoseChannel.Count;
            times = new float[keys];
            values = new float[keys * C];
            slopes = new float[keys * C];
            for (int k = 0; k < keys; k++)
            {
                times[k] = frames[k].T;
                if (k > 0 && !(times[k] > times[k - 1])) throw new ArgumentException($"{name}: key {k} is not after key {k - 1}");
                Array.Copy(frames[k].V, 0, values, k * C, C);
            }
            Duration = times[keys - 1];
            for (int c = 0; c < C; c++)
                for (int k = 1; k < keys - 1; k++)
                {
                    float h0 = times[k] - times[k - 1], h1 = times[k + 1] - times[k];
                    float d0 = (values[k * C + c] - values[(k - 1) * C + c]) / h0, d1 = (values[(k + 1) * C + c] - values[k * C + c]) / h1;
                    if (d0 * d1 <= 0) continue;
                    float w1 = 2 * h1 + h0, w2 = h1 + 2 * h0;
                    slopes[k * C + c] = (w1 + w2) / (w1 / d0 + w2 / d1);
                }
        }

        /// <summary>The pose at <paramref name="t"/> s of the clip (clamped to it).</summary>
        public void Sample(double t, float[] pose)
        {
            const int C = PoseChannel.Count;
            if (pose == null || pose.Length < C) throw new ArgumentException("a pose holds PoseChannel.Count floats", nameof(pose));
            float x = (float)t;
            int i = 0;
            if (keys == 1 || !(x > times[0])) { Array.Copy(values, 0, pose, 0, C); return; }
            if (x >= times[keys - 1]) { Array.Copy(values, (keys - 1) * C, pose, 0, C); return; }
            while (i < keys - 2 && x > times[i + 1]) i++;
            float h = times[i + 1] - times[i], u = (x - times[i]) / h, u2 = u * u, u3 = u2 * u;
            float a = 2 * u3 - 3 * u2 + 1, b = (u3 - 2 * u2 + u) * h, c = 3 * u2 - 2 * u3, d = (u3 - u2) * h;
            int p = i * C, q = p + C;
            for (int k = 0; k < C; k++) pose[k] = a * values[p + k] + b * slopes[p + k] + c * values[q + k] + d * slopes[q + k];
        }

        /// <summary>The pose <paramref name="moveTime"/> s into <paramref name="move"/>: a move made slower or quicker by a tool
        /// (<see cref="MeleeMove.With"/>) plays the same clip slower or quicker, so the contact stays at its Open.</summary>
        public void Sample(MeleeMove move, double moveTime, float[] pose) =>
            Sample(move == null || !(move.Duration > 0) ? moveTime : moveTime * Duration / move.Duration, pose);

        public override string ToString() => Name;
    }

    /// <summary>One key: every channel at a moment, starting from a resting pose.</summary>
    internal sealed class PoseKey
    {
        internal readonly float T;
        internal readonly float[] V = new float[PoseChannel.Count];

        internal PoseKey(double t, PoseKey from) { T = (float)t; if (from != null) Array.Copy(from.V, V, V.Length); }

        PoseKey Set(int at, double x, double y, double z) { V[at] = (float)x; V[at + 1] = (float)y; V[at + 2] = (float)z; return this; }
        PoseKey Set(int at, double v) { V[at] = (float)v; return this; }
        internal PoseKey Pelvis(double x, double y, double z) => Set(PoseChannel.PelvisX, x, y, z);
        internal PoseKey Hip(double pitch, double yaw, double roll = 0) => Set(PoseChannel.HipPitch, pitch, yaw, roll);
        internal PoseKey Spine(double pitch, double yaw, double roll = 0) => Set(PoseChannel.SpinePitch, pitch, yaw, roll);
        internal PoseKey Head(double pitch, double yaw = 0) { Set(PoseChannel.HeadPitch, pitch); return Set(PoseChannel.HeadYaw, yaw); }
        internal PoseKey LH(double x, double y, double z) => Set(PoseChannel.LeftHand, x, y, z);
        internal PoseKey RH(double x, double y, double z) => Set(PoseChannel.RightHand, x, y, z);
        internal PoseKey LE(double x, double y, double z) => Set(PoseChannel.LeftElbow, x, y, z);
        internal PoseKey RE(double x, double y, double z) => Set(PoseChannel.RightElbow, x, y, z);
        internal PoseKey LF(double x, double y, double z, double pitch = 0, double yaw = 0) { Set(PoseChannel.LeftFootPitch, pitch); Set(PoseChannel.LeftFootYaw, yaw); return Set(PoseChannel.LeftFoot, x, y, z); }
        internal PoseKey RF(double x, double y, double z, double pitch = 0, double yaw = .5) { Set(PoseChannel.RightFootPitch, pitch); Set(PoseChannel.RightFootYaw, yaw); return Set(PoseChannel.RightFoot, x, y, z); }
        internal PoseKey Grip(double left, double right) { Set(PoseChannel.LeftGrip, left); return Set(PoseChannel.RightGrip, right); }
        internal PoseKey Turn(double left, double right) { Set(PoseChannel.LeftTurn, left); return Set(PoseChannel.RightTurn, right); }
        internal PoseKey Tool(double x, double y, double z) => Set(PoseChannel.Tool, x, y, z);
        internal PoseKey Two(double weight, double along) { Set(PoseChannel.TwoHands, weight); return Set(PoseChannel.LeftAlong, along); }
    }
}
