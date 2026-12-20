using System;

namespace GameSystems.Vehicles
{
    /// <summary>The side a driver's indicator stalk is set to.</summary>
    public enum IndicatorSide { None, Left, Right }

    /// <summary>
    /// 0.9.0: a driven car's indicators and hazard lights. The stalk is set to a side (the same side again, or <see cref="Cancel"/>,
    /// sets it back) and cancels itself after the turn: once the car has turned by <see cref="CancelAngle"/> the way it shows, it
    /// cancels when the turn eases off (the wheel comes back). Hazards are a switch of their own: on, both sides blink and the stalk
    /// keeps its place for after. The lamps blink at <see cref="Period"/> (90 a minute), lit first the moment one is switched on.
    /// Turns are measured to the left: pass + for a turn to the left (the lane graph's + yaw; a host with a mirrored frame negates it).
    /// </summary>
    public sealed class IndicatorState
    {
        /// <summary>One blink: on for half, off for half (s).</summary>
        public const double Period = 0.667;
        /// <summary>How far (rad) the car turns the way it signals before the stalk is ready to cancel (about 35 degrees).</summary>
        public const double CancelAngle = 0.6;
        /// <summary>Below this turn rate (rad/s) the way it signals, a turn counts as eased off.</summary>
        public const double SettledRate = 0.12;

        public IndicatorSide Side { get; private set; }
        public bool Hazards { get; private set; }
        /// <summary>How far (rad) the car has turned the way it signals since the stalk was set.</summary>
        public double Turned { get; private set; }
        /// <summary>Time (s) into the blink.</summary>
        public double Phase { get; private set; }

        public bool Active => Hazards || Side != IndicatorSide.None;
        /// <summary>The lamps are lit at this point of the blink.</summary>
        public bool On => Active && Phase < Period * 0.5;
        public bool LeftLit => On && (Hazards || Side == IndicatorSide.Left);
        public bool RightLit => On && (Hazards || Side == IndicatorSide.Right);

        /// <summary>Set the stalk to <paramref name="side"/>; the side it is already on sets it back.</summary>
        public void Toggle(IndicatorSide side)
        {
            bool wasActive = Active;
            Side = side == Side ? IndicatorSide.None : side;
            Turned = 0;
            if (!wasActive || !Hazards) Phase = 0;
        }

        public void ToggleHazards()
        {
            Hazards = !Hazards;
            Phase = 0;
        }

        /// <summary>Set the stalk back (hazards stay as they are).</summary>
        public void Cancel()
        {
            Side = IndicatorSide.None;
            Turned = 0;
        }

        /// <summary>Everything off (the car is left, wrecked or reset).</summary>
        public void Clear()
        {
            Side = IndicatorSide.None;
            Hazards = false;
            Turned = 0;
            Phase = 0;
        }

        /// <summary>
        /// Advance by <paramref name="dt"/> s while the car turned <paramref name="leftTurn"/> rad to the left in that time
        /// (- to the right). Returns true when the stalk cancelled itself this step.
        /// </summary>
        public bool Tick(double dt, double leftTurn)
        {
            if (!(dt > 0)) return false;
            if (Active) Phase = (Phase + dt) % Period;
            if (Side == IndicatorSide.None) return false;
            double way = Side == IndicatorSide.Left ? leftTurn : -leftTurn;
            if (double.IsNaN(way)) return false;
            double before = Turned;
            Turned = Math.Max(0, before + way);
            if (before >= CancelAngle && way / dt < SettledRate)
            {
                Cancel();
                return true;
            }
            return false;
        }
    }
}
