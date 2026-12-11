namespace GameSystems.Traffic
{
    public enum SignalLamp { Red, Green, Left, Amber }

    /// <summary>
    /// What one signal face shows. OpenCity life-view.js drawSignals gives a pole green while the junction's green group is the pole's axis
    /// ("x" or "z") and a left arrow while the group is "axis:1" or "axis:-1" (the protected left stage), red otherwise. Its real-scale poles
    /// stand on the diagonal corners and the JS picks the axis from <c>dx</c>, which is never 0 there, so every browser pole shows the x group.
    /// A face here names the axis it serves, so a corner pole carries two faces, one toward each crossing street. The browser has no amber;
    /// <c>amber</c> shows it while the controller is in its clearance interval, so the light a car runs on the clear is yellow, not green.
    /// </summary>
    public static class SignalFaces
    {
        public static SignalLamp For(SignalState phase, string axis, bool amber = true)
        {
            string green = phase.Green;
            if (green == null) return SignalLamp.Red;
            SignalLamp lamp;
            if (green == axis) lamp = SignalLamp.Green;
            else if (green.Length > axis.Length + 1 && green[axis.Length] == ':' && green.StartsWith(axis, System.StringComparison.Ordinal)) lamp = SignalLamp.Left;
            else return SignalLamp.Red;
            if (amber && phase.Interval == "clear") return SignalLamp.Amber;
            return lamp;
        }
    }
}
