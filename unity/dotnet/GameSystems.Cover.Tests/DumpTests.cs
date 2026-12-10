using System;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    [Explicit]
    public class DumpTests
    {
        static void Dump(string name, CoverTile t)
        {
            Console.WriteLine($"== {name}: rails {t.Rails.Count} slots {t.Slots.Count}");
            foreach (var r in t.Rails) Console.WriteLine($"  R {r.Id} [{r.Ax},{r.Az}]->[{r.Bx},{r.Bz}] n({r.Nx},{r.Nz}) {r.Cls} lip {r.Lip} ends {r.EndA}/{r.EndB} vault {r.Vaultable} depth {r.DepthMm}");
            foreach (var s in t.Slots) Console.WriteLine($"  S {s.Id} ({s.X},{s.Z}) {s.Cls} lip {s.Lip} {s.HidePosture} pl {s.ProtectLevel:x4} pe {s.ProtectElevated:x4} sh {s.Shoot:x4} corner {s.Flags.Corner} pr {s.Priority}");
        }

        [Test]
        public void DumpAll()
        {
            Dump("corner", Fx.Build("t", Fx.Corner()));
            Dump("party", Fx.Build("t", Fx.PartyWall()));
            Dump("panels", Fx.Build("t", Fx.Panels()));
            var (sh, fp) = Fx.Shell();
            Dump("shell", Fx.Build("t", sh, interiors: new[] { fp }));
            Dump("shell-nofp", Fx.Build("t", sh));
            Dump("crates", Fx.Build("t", Fx.Crates()));
            Dump("inside", Fx.Build("t", Fx.InsideCorner()));
            Dump("barrier", Fx.Build("t", Fx.Barrier()));
            Dump("rot", Fx.Build("t", new[] { Fx.Rotated("r", 0, 0, 6, 1, 1.2, 0.8660254037844387, -0.5) }));
            foreach (var d in Fx.Cars())
            {
                var shp = new VehicleShape(d);
                Console.WriteLine($"car {d.Id} hw {shp.BodyHalfWidth} front {shp.BodyFront} rear {shp.BodyRear} upper {shp.UpperTop} cab {shp.CabinFront}..{shp.CabinRear}");
                var c = CarCover.Build(d.Id, shp, new CarPose(0, 0, 0, 1, 0), Fx.Cfg);
                foreach (var r in c.Rails) Console.WriteLine($"  R {r.Id} [{r.Ax},{r.Az}]->[{r.Bx},{r.Bz}] n({r.Nx},{r.Nz}) {r.Cls} lip {r.Lip} ends {r.EndA}/{r.EndB}");
                foreach (var s in c.Slots) Console.WriteLine($"  S {s.Id} ({s.X},{s.Z}) {s.Cls} lip {s.Lip} {s.HidePosture} pl {s.ProtectLevel:x4} sh {s.Shoot:x4} eb {s.Flags.EngineBlock} corner {s.Flags.Corner}");
            }
        }
    }
}
