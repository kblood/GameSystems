using System;

namespace GameSystems.Weapons
{
    /// <summary>
    /// The over-the-shoulder aim of a third-person camera, engine-free: how far the view is into the aim pose (<see cref="Weight"/>,
    /// 0 hip, 1 aimed; a smoothstep of a linear ramp, so the camera eases in and out with no step in speed at either end) and on
    /// which shoulder (<see cref="Side"/>, +1 right, -1 left, eased the same way). Aiming needs the button held and the host's
    /// permission (on foot with a weapon out; never while driving). <see cref="Cancel"/> drops the aim at once (getting into a car).
    /// The camera numbers are the browser build's (OpenCity src/game/camera.js createFollowCamera, AIM_*), see <see cref="ShoulderView"/>.
    /// </summary>
    public sealed class AimState
    {
        /// <summary>Seconds to swap shoulders.</summary>
        public const double SwapSeconds = 0.25;
        /// <summary>The aim time when a weapon gives none (the browser's pistol aimTime is 0.16 s, rifles 0.25 s).</summary>
        public const double DefaultSeconds = 0.2;

        double ramp, sideRamp = 1;

        /// <summary>The linear progress 0..1.</summary>
        public double Ramp => ramp;
        /// <summary>Eased 0..1: how far the camera is in the aim pose.</summary>
        public double Weight => Smooth(ramp);
        /// <summary>The button is held and aiming is allowed (the aim is going in or is in).</summary>
        public bool Aiming { get; private set; }
        /// <summary>Fully in: the crosshair is on target.</summary>
        public bool Full => ramp >= 1;
        public bool RightShoulder { get; private set; } = true;
        /// <summary>Shoulder side eased -1 (left) .. +1 (right).</summary>
        public double Side => 2 * Smooth(sideRamp) - 1;

        /// <summary>One frame: eases toward aimed when <paramref name="want"/> and <paramref name="allowed"/>, else back out.
        /// <paramref name="inSeconds"/> and <paramref name="outSeconds"/> are the full ramp times (0 or less: at once).</summary>
        public void Update(double dt, bool want, bool allowed, double inSeconds = DefaultSeconds, double outSeconds = DefaultSeconds)
        {
            if (dt < 0 || double.IsNaN(dt)) dt = 0;
            Aiming = want && allowed;
            if (Aiming) ramp = inSeconds > 0 ? Math.Min(1, ramp + dt / inSeconds) : 1;
            else ramp = outSeconds > 0 ? Math.Max(0, ramp - dt / outSeconds) : 0;
            double side = RightShoulder ? 1 : 0;
            sideRamp = sideRamp < side ? Math.Min(side, sideRamp + dt / SwapSeconds) : Math.Max(side, sideRamp - dt / SwapSeconds);
        }

        public void SwapShoulder() => RightShoulder = !RightShoulder;

        /// <summary>Out of the aim this instant (and back on the right shoulder when <paramref name="resetShoulder"/>).</summary>
        public void Cancel(bool resetShoulder = false)
        {
            ramp = 0;
            Aiming = false;
            if (resetShoulder) { RightShoulder = true; sideRamp = 1; }
        }

        public static double Smooth(double x)
        {
            x = x < 0 ? 0 : x > 1 ? 1 : x;
            return x * x * (3 - 2 * x);
        }
    }

    /// <summary>
    /// A third-person follow camera's framing: a boom of <see cref="Boom"/> metres from a pivot <see cref="PivotHeight"/> above the
    /// feet, <see cref="Shoulder"/> to the side and <see cref="Lift"/> higher, field of view <see cref="Fov"/> degrees. The look
    /// target is <see cref="Ahead"/> in front of the pivot, <see cref="Lean"/> to the side and 0.08 m up on the hip pose; aimed, the
    /// camera looks straight along its yaw and pitch (<see cref="LookAlong"/> 1) so the screen centre is the aim line.
    /// </summary>
    public readonly struct ShoulderView
    {
        public readonly double Boom, PivotHeight, Shoulder, Lift, Ahead, Lean, Fov, LookAlong;

        public ShoulderView(double boom, double pivotHeight, double shoulder, double lift, double ahead, double lean, double fov, double lookAlong)
        {
            Boom = boom; PivotHeight = pivotHeight; Shoulder = shoulder; Lift = lift; Ahead = ahead; Lean = lean; Fov = fov; LookAlong = lookAlong;
        }

        /// <summary>The on-foot follow camera (camera.js BOOM 4.65, pivot 1.28, shoulder 0.82, lift 0.38, ahead 0.65, lean 0.47, fov 59).</summary>
        public static readonly ShoulderView Hip = new ShoulderView(4.65, 1.28, 0.82, 0.38, 0.65, 0.47, 59, 0);
        /// <summary>Aimed (camera.js: boom 2.45, AIM_HEIGHT 1.49, AIM_SHOULDER 0.82, no lift, fov 59 - 13).</summary>
        public static readonly ShoulderView Aim = new ShoulderView(2.45, 1.49, 0.82, 0, 0.65, 0.47, 46, 1);

        public static ShoulderView Lerp(ShoulderView a, ShoulderView b, double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double L(double x, double y) => x + (y - x) * t;
            return new ShoulderView(L(a.Boom, b.Boom), L(a.PivotHeight, b.PivotHeight), L(a.Shoulder, b.Shoulder), L(a.Lift, b.Lift),
                L(a.Ahead, b.Ahead), L(a.Lean, b.Lean), L(a.Fov, b.Fov), L(a.LookAlong, b.LookAlong));
        }

        /// <summary>The field of view an optic of magnification <paramref name="zoom"/> gives (camera.js zoomedFov): distant things look zoom times larger.</summary>
        public static double ZoomedFov(double fov, double zoom)
        {
            if (!(zoom > 1)) return fov;
            double half = fov * Math.PI / 360.0;
            return 360.0 / Math.PI * Math.Atan(Math.Tan(half) / zoom);
        }
    }
}
