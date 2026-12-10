using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameSystems.Cover
{
    /// <summary>
    /// A top-down SVG of sources, rails and slots (COVER_PLAN §3.1 debug_svg). Sources grey (concealment dashed), rails by
    /// class (low green, high blue, conceal orange dashed), rail normals as ticks, end kinds as markers (convex circle,
    /// concave bar, open triangle), slots as dots with a tick per protected level-mask sector. The SVG's y axis is world z.
    /// </summary>
    public static class CoverDebugSvg
    {
        public static string Render(IEnumerable<CoverSource> sources, IEnumerable<Rail> rails, IEnumerable<Slot> slots,
            double minX, double minZ, double maxX, double maxZ, double pxPerM = 20, string title = null)
        {
            var ci = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("0.##", ci);
            double w = (maxX - minX) * pxPerM, h = (maxZ - minZ) * pxPerM;
            double X(double x) => (x - minX) * pxPerM;
            double Y(double z) => (z - minZ) * pxPerM;
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w)}\" height=\"{F(h)}\" viewBox=\"0 0 {F(w)} {F(h)}\">\n");
            sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>\n");
            if (title != null) sb.Append($"<text x=\"6\" y=\"16\" font-family=\"monospace\" font-size=\"13\" fill=\"#222\">{title}</text>\n");
            foreach (var s in sources)
            {
                var b = s.Box;
                var pts = new StringBuilder();
                foreach (var (a, c) in new[] { (1, 1), (1, -1), (-1, -1), (-1, 1) })
                {
                    double x = b.Cx + b.Ux * b.Hu * a + b.Vx * b.Hv * c, z = b.Cz + b.Uz * b.Hu * a + b.Vz * b.Hv * c;
                    pts.Append(F(X(x))).Append(',').Append(F(Y(z))).Append(' ');
                }
                string fill = s.Use == CoverUse.None ? "none" : s.Kind == SourceKind.Vehicle ? "#c9c2e6" : s.Use == CoverUse.Conceal ? "#f3e2c6" : "#cfcfcf";
                string dash = s.Use == CoverUse.Conceal ? " stroke-dasharray=\"4 3\"" : "";
                sb.Append($"<polygon points=\"{pts}\" fill=\"{fill}\" stroke=\"#777\" stroke-width=\"1\"{dash}><title>{s.Id} y {F(s.Y0)}..{F(s.Y1)}</title></polygon>\n");
            }
            foreach (var r in rails)
            {
                string col = r.Cls == RailClass.Low ? "#1a9a3a" : r.Cls == RailClass.High ? "#1f5fd1" : "#e08a00";
                string dash = r.Cls == RailClass.Conceal ? " stroke-dasharray=\"6 4\"" : "";
                sb.Append($"<line x1=\"{F(X(r.Ax))}\" y1=\"{F(Y(r.Az))}\" x2=\"{F(X(r.Bx))}\" y2=\"{F(Y(r.Bz))}\" stroke=\"{col}\" stroke-width=\"3\"{dash}><title>{r.Id} {r.Cls} lip {F(r.Lip)} {r.EndA}/{r.EndB}{(r.Vaultable ? " vault" : "")}</title></line>\n");
                double mx = (r.Ax + r.Bx) / 2, mz = (r.Az + r.Bz) / 2;
                sb.Append($"<line x1=\"{F(X(mx))}\" y1=\"{F(Y(mz))}\" x2=\"{F(X(mx + r.Nx * 0.4))}\" y2=\"{F(Y(mz + r.Nz * 0.4))}\" stroke=\"{col}\" stroke-width=\"1.5\"/>\n");
                if (r.Vaultable) sb.Append($"<circle cx=\"{F(X(mx))}\" cy=\"{F(Y(mz))}\" r=\"5\" fill=\"none\" stroke=\"#7a1fa0\" stroke-width=\"1.5\"/>\n");
                End(sb, r.EndA, X(r.Ax), Y(r.Az), col, F);
                End(sb, r.EndB, X(r.Bx), Y(r.Bz), col, F);
            }
            foreach (var s in slots)
            {
                double cx = X(s.X), cy = Y(s.Z);
                for (int sec = 0; sec < CoverMath.SectorCount; sec++)
                {
                    if ((s.ProtectLevel & (1 << sec)) == 0) continue;
                    double dx = CoverMath.Dirs48[3 * sec, 0], dz = CoverMath.Dirs48[3 * sec, 1];
                    sb.Append($"<line x1=\"{F(cx)}\" y1=\"{F(cy)}\" x2=\"{F(cx + dx * 9)}\" y2=\"{F(cy + dz * 9)}\" stroke=\"#c0392b\" stroke-width=\"1\"/>\n");
                }
                string fill = s.Flags.Corner ? "#000" : s.Dynamic ? "#6a3fd0" : "#c0392b";
                sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"3\" fill=\"{fill}\"><title>{s.Id} {s.Cls} lip {F(s.Lip)} {s.HidePosture} keep {s.KeepRank.ToString("0.###", ci)}</title></circle>\n");
            }
            sb.Append("</svg>\n");
            return sb.ToString();
        }

        static void End(StringBuilder sb, EndKind k, double x, double y, string col, System.Func<double, string> F)
        {
            switch (k)
            {
                case EndKind.Convex: sb.Append($"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"4\" fill=\"{col}\"/>\n"); break;
                case EndKind.Concave: sb.Append($"<rect x=\"{F(x - 4)}\" y=\"{F(y - 4)}\" width=\"8\" height=\"8\" fill=\"#000\"/>\n"); break;
                default: sb.Append($"<polygon points=\"{F(x)},{F(y - 5)} {F(x - 4)},{F(y + 4)} {F(x + 4)},{F(y + 4)}\" fill=\"{col}\"/>\n"); break;
            }
        }
    }
}
