using System;

namespace GameSystems.Phone
{
    /// <summary>The player and the job system, as a call about a job finds them.</summary>
    public struct JobFacts
    {
        /// <summary>The job running (or failed and waiting for a retry), or null.</summary>
        public string Running;
        public bool Failed;
        /// <summary>Wanted, or a call to the police under way.</summary>
        public bool Wanted;
        /// <summary>From the player to the job's start (m), and how near counts as there.</summary>
        public double Distance, StartRadius;
        /// <summary>How fast the player goes (m/s).</summary>
        public double Speed;
        /// <summary>The job is still offered; why it cannot be done now (its car is not there), or null.</summary>
        public bool Offered;
        public string Refusal;
    }

    public enum JobAnswer { Start, Guide, Retry, Wanted, Busy, Running, Unavailable }

    /// <summary>What a list says of a job.</summary>
    public enum JobState { Open, Here, OnTheWay, Running, Failed, Unavailable }

    public enum JobStep { None, Arrived, WaitWanted, WaitStop, Dropped }

    /// <summary>
    /// Jobs taken by phone. A job far off is not started on the spot and nobody is teleported: it is kept as <see cref="Taken"/>, the
    /// host guides the player to its start, and <see cref="Step"/> says when they are there. One job is on the way at a time; another
    /// one taken replaces it, and a job started any other way ends it.
    /// </summary>
    public sealed class PhoneJobs
    {
        /// <summary>A job starts on arrival only below this speed (m/s): driving through the start does not.</summary>
        public const double StopSpeed = 4;

        /// <summary>The job the player is on the way to, or null.</summary>
        public string Taken { get; private set; }

        /// <summary>What a call about job <paramref name="id"/> leads to now.</summary>
        public static JobAnswer Ask(string id, in JobFacts f)
        {
            if (f.Running != null) return f.Running != id ? JobAnswer.Busy : f.Failed ? JobAnswer.Retry : JobAnswer.Running;
            if (!f.Offered || f.Refusal != null) return JobAnswer.Unavailable;
            if (f.Wanted) return JobAnswer.Wanted;
            return f.Distance < f.StartRadius ? JobAnswer.Start : JobAnswer.Guide;
        }

        public JobState StateOf(string id, in JobFacts f)
        {
            if (f.Running == id && id != null) return f.Failed ? JobState.Failed : JobState.Running;
            if (!f.Offered || f.Refusal != null) return JobState.Unavailable;
            if (f.Running == null && f.Distance < f.StartRadius) return JobState.Here;
            return Taken == id ? JobState.OnTheWay : JobState.Open;
        }

        /// <summary>The player is on the way to job <paramref name="id"/>.</summary>
        public void Take(string id) => Taken = id;

        /// <summary>Calls it off; returns whether a job was on the way.</summary>
        public bool Drop()
        {
            bool had = Taken != null;
            Taken = null;
            return had;
        }

        /// <summary>One frame on the way. <see cref="JobStep.Arrived"/>: the host starts the job (it stays taken until it runs);
        /// waits: at the start, but wanted or too fast; dropped: another job began, or it is no longer offered.</summary>
        public JobStep Step(in JobFacts f)
        {
            if (Taken == null) return JobStep.None;
            if (f.Running != null || !f.Offered || f.Refusal != null)
            {
                bool itself = f.Running == Taken;
                Taken = null;
                return itself ? JobStep.None : JobStep.Dropped;
            }
            if (!(f.Distance < f.StartRadius)) return JobStep.None;
            if (f.Wanted) return JobStep.WaitWanted;
            return Math.Abs(f.Speed) > StopSpeed ? JobStep.WaitStop : JobStep.Arrived;
        }
    }
}
