using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Phone.Tests
{
    public class PhoneMenuTests
    {
        List<PhoneRow> jobs;
        PhoneMenu menu;

        [SetUp]
        public void SetUp()
        {
            jobs = new List<PhoneRow> { new PhoneRow("a", "A"), new PhoneRow("b", "B"), new PhoneRow("c", "C") };
            menu = new PhoneMenu(id =>
            {
                var p = new PhonePage { Title = id };
                if (id == PhoneMenu.Home)
                {
                    p.Rows.Add(new PhoneRow("jobs", "Jobs") { Page = "jobs" });
                    p.Rows.Add(new PhoneRow("save", "Save") { Why = "Not now" });
                    p.Rows.Add(new PhoneRow("quit", "Give up") { Ask = "Sure?" });
                    p.Rows.Add(new PhoneRow("map", "Map"));
                }
                else if (id == "jobs") p.Rows.AddRange(jobs);
                return p;
            });
        }

        [Test]
        public void AShutPhoneTakesNoKeys()
        {
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.None));
            Assert.That(menu.Open, Is.False);
        }

        [Test]
        public void KeysMoveRoundOpenPagesAndGoBackToTheRowTheyLeft()
        {
            menu.Show();
            Assert.That(menu.Press(PhoneKey.Up), Is.EqualTo(PhoneResult.Moved));
            Assert.That(menu.Selected.Id, Is.EqualTo("map"), "round the top");
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Chosen));
            Assert.That(menu.Chosen.Id, Is.EqualTo("map"));
            menu.Press(PhoneKey.Down);
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Opened));
            Assert.That(menu.PageId, Is.EqualTo("jobs"));
            menu.Press(PhoneKey.Down);
            Assert.That(menu.Press(PhoneKey.Back), Is.EqualTo(PhoneResult.Returned));
            Assert.That(menu.Selected.Id, Is.EqualTo("jobs"));
            Assert.That(menu.Press(PhoneKey.Back), Is.EqualTo(PhoneResult.Closed));
            Assert.That(menu.Open, Is.False);
        }

        [Test]
        public void ARowThatCannotBeUsedSaysWhyUntilTheNextKey()
        {
            menu.Show();
            menu.Select("save");
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Refused));
            Assert.That(menu.Message, Is.EqualTo("Not now"));
            Assert.That(menu.MessageBad, Is.True);
            menu.Press(PhoneKey.Down);
            Assert.That(menu.Message, Is.Empty);
        }

        [Test]
        public void AQuestionNeedsAYesAndBackDeclinesWithoutLeavingThePage()
        {
            menu.Show();
            menu.Select("quit");
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Asked));
            Assert.That(menu.Question, Is.EqualTo("Sure?"));
            Assert.That(menu.Press(PhoneKey.Down), Is.EqualTo(PhoneResult.None), "a question is answered first");
            Assert.That(menu.Press(PhoneKey.Back), Is.EqualTo(PhoneResult.Declined));
            Assert.That(menu.Open, Is.True);
            menu.Press(PhoneKey.Open);
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Chosen));
            Assert.That(menu.Chosen.Id, Is.EqualTo("quit"));
            Assert.That(menu.Question, Is.Null);
        }

        [Test]
        public void TheSelectionStaysOnItsRowWhenRowsMoveAndOnItsPlaceWhenItGoes()
        {
            menu.Show("jobs");
            menu.Select("b");
            jobs.Reverse();
            jobs.Insert(0, new PhoneRow("new", "New"));
            menu.Refresh();
            Assert.That(menu.Selected.Id, Is.EqualTo("b"));
            jobs.RemoveAll(r => r.Id == "b");
            menu.Refresh();
            Assert.That(menu.Selected.Id, Is.EqualTo("a"));
            jobs.Clear();
            menu.Refresh();
            Assert.That(menu.Selected, Is.Null);
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.None));
            Assert.That(menu.Press(PhoneKey.Back), Is.EqualTo(PhoneResult.Returned), "a page shown first has the home page behind it");
        }

        [Test]
        public void AQuestionGoesWhenItsRowGoesOrIsNoLongerUsable()
        {
            jobs[0].Ask = "Sure?";
            menu.Show("jobs");
            menu.Press(PhoneKey.Open);
            Assert.That(menu.Question, Is.Not.Null);
            jobs[0].Why = "Gone";
            Assert.That(menu.Press(PhoneKey.Open), Is.EqualTo(PhoneResult.Refused), "the yes comes too late");
            Assert.That(menu.Question, Is.Null);
            jobs[0].Why = null;
            menu.Press(PhoneKey.Open);
            jobs.RemoveAt(0);
            menu.Refresh();
            Assert.That(menu.Question, Is.Null);
        }
    }

    public class PhoneJobsTests
    {
        static JobFacts Facts(double distance = 100) => new JobFacts { Distance = distance, StartRadius = 2.5, Offered = true };

        [Test]
        public void FarOffThePlayerIsGuidedAndAtTheStartItBegins()
        {
            Assert.That(PhoneJobs.Ask("a", Facts()), Is.EqualTo(JobAnswer.Guide));
            Assert.That(PhoneJobs.Ask("a", Facts(1)), Is.EqualTo(JobAnswer.Start));
        }

        [Test]
        public void WantedOnAnotherJobOrUnavailableIsRefused()
        {
            var f = Facts(1);
            f.Wanted = true;
            Assert.That(PhoneJobs.Ask("a", f), Is.EqualTo(JobAnswer.Wanted));
            f = Facts(); f.Running = "b";
            Assert.That(PhoneJobs.Ask("a", f), Is.EqualTo(JobAnswer.Busy));
            Assert.That(PhoneJobs.Ask("b", f), Is.EqualTo(JobAnswer.Running));
            f.Failed = true;
            Assert.That(PhoneJobs.Ask("b", f), Is.EqualTo(JobAnswer.Retry));
            f = Facts(); f.Refusal = "no car";
            Assert.That(PhoneJobs.Ask("a", f), Is.EqualTo(JobAnswer.Unavailable));
            f = Facts(); f.Offered = false;
            Assert.That(PhoneJobs.Ask("a", f), Is.EqualTo(JobAnswer.Unavailable));
        }

        [Test]
        public void AJobOnTheWayStartsOnArrivalOnceSlowAndNotWanted()
        {
            var jobs = new PhoneJobs();
            Assert.That(jobs.Step(Facts(1)), Is.EqualTo(JobStep.None), "nothing taken");
            jobs.Take("a");
            Assert.That(jobs.Step(Facts()), Is.EqualTo(JobStep.None));
            var f = Facts(1); f.Speed = -12;
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.WaitStop));
            f.Speed = 0; f.Wanted = true;
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.WaitWanted));
            Assert.That(jobs.Taken, Is.EqualTo("a"));
            f.Wanted = false;
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.Arrived));
            f.Running = "a";
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.None), "it runs: no longer on the way");
            Assert.That(jobs.Taken, Is.Null);
        }

        [Test]
        public void AnotherJobStartedOrTheOfferGoneDropsIt()
        {
            var jobs = new PhoneJobs();
            jobs.Take("a");
            var f = Facts(); f.Running = "b";
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.Dropped));
            Assert.That(jobs.Taken, Is.Null);
            jobs.Take("a");
            f = Facts(); f.Offered = false;
            Assert.That(jobs.Step(f), Is.EqualTo(JobStep.Dropped));
            Assert.That(jobs.Drop(), Is.False);
        }

        [Test]
        public void ANotANumberDistanceStartsNothing()
        {
            var jobs = new PhoneJobs();
            jobs.Take("a");
            Assert.That(jobs.Step(Facts(double.NaN)), Is.EqualTo(JobStep.None));
        }

        [Test]
        public void TheListTellsEachJobsState()
        {
            var jobs = new PhoneJobs();
            Assert.That(jobs.StateOf("a", Facts()), Is.EqualTo(JobState.Open));
            Assert.That(jobs.StateOf("a", Facts(1)), Is.EqualTo(JobState.Here));
            jobs.Take("a");
            Assert.That(jobs.StateOf("a", Facts()), Is.EqualTo(JobState.OnTheWay));
            Assert.That(jobs.StateOf("b", Facts()), Is.EqualTo(JobState.Open));
            var f = Facts(); f.Running = "a";
            Assert.That(jobs.StateOf("a", f), Is.EqualTo(JobState.Running));
            f.Failed = true;
            Assert.That(jobs.StateOf("a", f), Is.EqualTo(JobState.Failed));
            f = Facts(); f.Refusal = "x";
            Assert.That(jobs.StateOf("b", f), Is.EqualTo(JobState.Unavailable));
        }
    }

    public class PhoneInboxAndRulesTests
    {
        [Test]
        public void MessagesComeNewestFirstCountUnreadAndAreCapped()
        {
            var box = new PhoneInbox(2);
            Assert.That(box.Add("Ann", ""), Is.False);
            box.Add("Ann", "one", "14:00");
            Assert.That(box.Add("Ann", "one"), Is.False, "the same words again");
            box.Add("Bo", "two");
            box.Add("Ann", "three");
            Assert.That(box.Messages.Select(m => m.Text), Is.EqualTo(new[] { "three", "two" }));
            Assert.That(box.Unread, Is.EqualTo(2));
            box.ReadAll();
            Assert.That(box.Unread, Is.EqualTo(0));
            box.Clear();
            Assert.That(box.Messages, Is.Empty);
        }

        [Test]
        public void EveryBusyStateKeepsThePhoneShutAndAGunOnlyShutsAnOpenOne()
        {
            Assert.That(PhoneRules.Blocked(new PhoneFacts(), true), Is.Null);
            foreach (var f in new[]
            {
                new PhoneFacts { Loading = true }, new PhoneFacts { Screen = true }, new PhoneFacts { Held = true }, new PhoneFacts { Down = true },
                new PhoneFacts { Arrest = true }, new PhoneFacts { Entering = true },
            })
            {
                Assert.That(PhoneRules.Blocked(f, true), Is.Not.Null);
                Assert.That(PhoneRules.Blocked(f, false), Is.Not.Null);
            }
            Assert.That(PhoneRules.Blocked(new PhoneFacts { Armed = true }, true), Is.Null);
            Assert.That(PhoneRules.Blocked(new PhoneFacts { Armed = true }, false), Is.EqualTo("armed"));
        }
    }
}
