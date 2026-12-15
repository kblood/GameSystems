namespace GameSystems.Traffic
{
    public enum SignalLamp { Red, Green, Left, Amber }

    /// <summary>
    /// What one signal face shows. OpenCity life-view.js drawSignals gives a pole green while the junction's green group is the pole's axis
    /// ("x" or "z"), the left colour while the group is <c>`${axis}:${dx + dz}`</c> (the protected left stage of the approach the pole
    /// serves), red otherwise. A protected-left group "axis:s" belongs to the approach whose cars travel in direction s along the axis
    /// (the lane's <c>sign</c>, TrafficGraph's connector group), so only that approach's faces show the arrow; the opposite approach on
    /// the same axis is held at red. Its real-scale poles stand on the diagonal corners and the JS picks the axis from <c>dx</c>, which is
    /// never 0 there, so every browser pole shows the x group. A face here names the axis and the approach it serves, so a corner pole
    /// carries two faces, one toward each crossing street. The browser has no amber; <c>amber</c> shows it while the controller is in its
    /// clearance interval, so the light a car runs on the clear is yellow, not green.
    /// </summary>
    public static class SignalFaces
    {
        /// <summary>
        /// The lamp of a face serving the approach on <paramref name="axis"/> whose cars travel in direction <paramref name="sign"/>
        /// (+1 or -1) along it: green on the axis's through stage, the left arrow only on that approach's own protected left, red on the
        /// other approach's left and on every stage of the crossing axis.
        /// </summary>
        public static SignalLamp For(SignalState phase, string axis, int sign, bool amber = true)
        {
            string green = phase.Green;
            if (green == null) return SignalLamp.Red;
            SignalLamp lamp;
            if (green == axis) lamp = SignalLamp.Green;
            else if (IsLeftOf(green, axis, out int leftSign) && leftSign == sign) lamp = SignalLamp.Left;
            else return SignalLamp.Red;
            if (amber && phase.Interval == "clear") return SignalLamp.Amber;
            return lamp;
        }

        /// <summary>
        /// The axis-wide lamp: the left arrow while either approach of the axis has its protected left. Kept for 0.2.0 callers; a face
        /// that serves one approach uses <see cref="For(SignalState, string, int, bool)"/>, or the held approach shows the arrow too.
        /// </summary>
        public static SignalLamp For(SignalState phase, string axis, bool amber = true)
        {
            string green = phase.Green;
            if (green == null) return SignalLamp.Red;
            SignalLamp lamp;
            if (green == axis) lamp = SignalLamp.Green;
            else if (IsLeftOf(green, axis, out _)) lamp = SignalLamp.Left;
            else return SignalLamp.Red;
            if (amber && phase.Interval == "clear") return SignalLamp.Amber;
            return lamp;
        }

        /// <summary>
        /// What a pedestrian head shows to walkers crossing along <paramref name="axis"/> ("x" or "z"): a crossing walked along x runs
        /// beside the x through green (concurrent walk), and in an exclusive interval every crossing walks.
        /// </summary>
        public static WalkLamp Walker(SignalState phase, string axis) => axis == "x" ? phase.WalkX : axis == "z" ? phase.WalkZ : WalkLamp.DontWalk;

        /// <summary>The walking axis of a step from (fromX, fromZ) by (dx, dz): its larger component.</summary>
        public static string WalkAxis(double dx, double dz) => System.Math.Abs(dx) >= System.Math.Abs(dz) ? "x" : "z";

        /// <summary>Whether <paramref name="group"/> is a protected-left group "axis:s" of <paramref name="axis"/>, and its s.</summary>
        public static bool IsLeftOf(string group, string axis, out int sign)
        {
            sign = 0;
            if (group == null || group.Length <= axis.Length + 1 || group[axis.Length] != ':' || !group.StartsWith(axis, System.StringComparison.Ordinal)) return false;
            string s = group.Substring(axis.Length + 1);
            if (s == "1") sign = 1;
            else if (s == "-1") sign = -1;
            else return false;
            return true;
        }
    }
}
