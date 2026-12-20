using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>0.9.0: <see cref="IndicatorState"/>, a driven car's indicator stalk, its self-cancelling and the hazard switch.</summary>
    public class IndicatorStateTests
    {
        const double Dt = 1 / 60.0;

        /// <summary>Drive <paramref name="seconds"/> s turning left at <paramref name="rate"/> rad/s (- right); true when the stalk cancelled.</summary>
        static bool Drive(IndicatorState state, double seconds, double rate)
        {
            bool cancelled = false;
            for (double t = 0; t < seconds - 1e-9; t += Dt) cancelled |= state.Tick(Dt, rate * Dt);
            return cancelled;
        }

        [Test]
        public void TheStalkTogglesAndSwitchesSides()
        {
            var state = new IndicatorState();
            Assert.That(state.Active, Is.False);
            Assert.That(state.LeftLit || state.RightLit, Is.False);
            state.Toggle(IndicatorSide.Left);
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Left));
            Assert.That(state.LeftLit, Is.True, "lit the moment it is set");
            Assert.That(state.RightLit, Is.False);
            state.Toggle(IndicatorSide.Right);
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Right));
            Assert.That(state.RightLit && !state.LeftLit, Is.True);
            state.Toggle(IndicatorSide.Right);
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.None), "the same side again sets it back");
            Assert.That(state.Active, Is.False);
        }

        [Test]
        public void ItBlinksAtNinetyAMinute()
        {
            var state = new IndicatorState();
            state.Toggle(IndicatorSide.Left);
            int changes = 0;
            bool was = state.LeftLit;
            for (int i = 0; i < 600; i++)
            {
                state.Tick(Dt, 0);
                if (state.LeftLit != was) { changes++; was = state.LeftLit; }
            }
            // 10 s at 0.667 s a blink: 15 blinks, two changes each
            Assert.That(changes, Is.InRange(28, 31));
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Left), "driving straight never cancels it");
        }

        [Test]
        public void ItCancelsItselfAfterTheTurnButNotOnALaneChangeWobble()
        {
            var state = new IndicatorState();
            state.Toggle(IndicatorSide.Left);
            Assert.That(Drive(state, 0.5, 0.3), Is.False, "0.15 rad: a lane change");
            Assert.That(Drive(state, 1, 0), Is.False, "it had not turned far enough to cancel");
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Left));
            Assert.That(Drive(state, 2, 0.6), Is.False, "still turning, the stalk holds");
            Assert.That(state.Turned, Is.GreaterThan(IndicatorState.CancelAngle));
            Assert.That(Drive(state, 0.2, 0.02), Is.True, "the wheel comes back: cancelled");
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.None));
            Assert.That(state.Active, Is.False);
        }

        [Test]
        public void TurningTheOtherWayDoesNotCancelIt()
        {
            var state = new IndicatorState();
            state.Toggle(IndicatorSide.Right);
            Assert.That(Drive(state, 3, 0.6), Is.False, "a left turn with the right indicator on");
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Right));
            Assert.That(state.Turned, Is.Zero);
            Assert.That(Drive(state, 2, -0.6), Is.False);
            Assert.That(Drive(state, 0.2, 0), Is.True, "the right turn done");
        }

        [Test]
        public void HazardsBlinkBothSidesAndKeepTheStalk()
        {
            var state = new IndicatorState();
            state.Toggle(IndicatorSide.Left);
            state.ToggleHazards();
            Assert.That(state.Hazards, Is.True);
            Assert.That(state.LeftLit && state.RightLit, Is.True);
            Drive(state, IndicatorState.Period * 0.6, 0);
            Assert.That(state.LeftLit || state.RightLit, Is.False, "both go dark together");
            state.ToggleHazards();
            Assert.That(state.Side, Is.EqualTo(IndicatorSide.Left), "the stalk kept its place");
            state.Cancel();
            Assert.That(state.Active, Is.False);
            state.ToggleHazards();
            Drive(state, 3, 0.8);
            Assert.That(state.Hazards, Is.True, "a turn never switches the hazards off");
            state.Clear();
            Assert.That(state.Active || state.Hazards, Is.False);
            Assert.That(state.Tick(0, 1), Is.False);
            Assert.That(state.Tick(double.NaN, 1), Is.False);
        }
    }
}
