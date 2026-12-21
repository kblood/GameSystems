using System;
using System.Collections.Generic;

namespace GameSystems.Melee.Tests
{
    /// <summary>A host for tests: moves bodies as the views ask, turns them at once, keeps every event.</summary>
    sealed class Sim
    {
        public sealed class Body { public FighterId Id; public double X, Z, Yaw; public bool Walks = true; }

        public readonly MeleeArena Arena;
        public readonly List<Body> Bodies = new List<Body>();
        public readonly List<MeleeEvent> Log = new List<MeleeEvent>();
        public bool Keep = true;

        public Sim(int capacity = 16, IMeleeWorld world = null, MeleeConfig config = null, int seed = 1) => Arena = new MeleeArena(capacity, world, config, seed);

        public Body Add(FighterSetup setup, double x, double z, double yaw = 0)
        {
            var b = new Body { X = x, Z = z, Yaw = yaw, Id = Arena.Add(setup, x, 0, z, yaw) };
            Bodies.Add(b);
            return b;
        }

        public void Frame(double dt = 1.0 / 60)
        {
            for (int i = 0; i < Bodies.Count; i++) { var b = Bodies[i]; Arena.SetPose(b.Id, b.X, 0, b.Z, b.Yaw); }
            Arena.Tick(dt);
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (!Arena.View(b.Id, out var v)) continue;
                if (v.HasFace) b.Yaw = v.FaceYaw;
                if (!b.Walks) continue;
                double s = Math.Sin(b.Yaw), c = Math.Cos(b.Yaw);
                if (v.HasAnchor) { b.X = v.AnchorX; b.Z = v.AnchorZ; }
                else { b.X += (v.Forward * s + v.Side * c) * dt; b.Z += (v.Forward * c - v.Side * s) * dt; }
            }
            if (Keep) for (int i = 0; i < Arena.EventCount; i++) Log.Add(Arena.Event(i));
        }

        public void Run(double seconds, double dt = 1.0 / 60) { for (int n = (int)Math.Round(seconds / dt); n > 0; n--) Frame(dt); }

        public MeleeView View(Body b) { Arena.View(b.Id, out var v); return v; }
        public int Number(MeleeEventKind kind, Body source = null) => Log.FindAll(e => e.Kind == kind && (source == null || e.Source == source.Id)).Count;
        public MeleeEvent First(MeleeEventKind kind) => Log.Find(e => e.Kind == kind);
        public string Moves(MeleeEventKind kind, Body source) => string.Join(" ", Log.FindAll(e => e.Kind == kind && e.Source == source.Id).ConvertAll(e => e.Move.Id));
    }

    /// <summary>A wall across z = Z, and ground only where x is above GroundFrom.</summary>
    sealed class Wall : IMeleeWorld
    {
        public double Z = double.PositiveInfinity, GroundFrom = double.NegativeInfinity;
        public int Rays;

        public bool Blocked(double ax, double ay, double az, double bx, double by, double bz, out MeleeSurfaceHit hit)
        {
            Rays++;
            hit = default;
            if ((az - Z) * (bz - Z) >= 0) return false;
            double u = (Z - az) / (bz - az);
            hit.X = ax + (bx - ax) * u; hit.Y = ay + (by - ay) * u; hit.Z = Z; hit.Surface = 7;
            return true;
        }

        public bool CanStand(double x, double y, double z) => x >= GroundFrom;
    }
}
