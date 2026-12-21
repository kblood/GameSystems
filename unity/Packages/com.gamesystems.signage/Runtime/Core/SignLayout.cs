using System;
using System.Collections.Generic;

namespace GameSystems.Signage
{
    /// <summary>One glyph quad of laid-out lettering: face-local metres (u right, v up from the face centre) and atlas UV (v up).</summary>
    public struct SignQuad
    {
        public double X0, Y0, X1, Y1;
        public double U0, V0, U1, V1;
    }

    /// <summary>How lettering is fitted to a face.</summary>
    public sealed class SignStyle
    {
        /// <summary>Cap height of one line as a fraction of the face height.</summary>
        public double CapFraction = 0.56;
        /// <summary>Side margin as a fraction of the face height (never more than a sixth of the width).</summary>
        public double PadFraction = 0.5;
        /// <summary>Below this cap height (m) a one-line fit wraps to two lines when that comes out bigger.</summary>
        public double MinCap = 0.2;
        /// <summary>Letter the text in capitals.</summary>
        public bool Upper;
        /// <summary>Extra space between glyphs, em.</summary>
        public double Tracking = 0.02;
        /// <summary>Allow two lines.</summary>
        public bool Wrap = true;
        /// <summary>Gap between two lines as a fraction of the cap height.</summary>
        public double LineGap = 0.5;
        /// <summary>Two lines take at most this fraction of the face height.</summary>
        public double BlockFraction = 0.84;

        public static readonly SignStyle Default = new SignStyle();
    }

    /// <summary>Lettering fitted to a face: its quads, the em size and cap height in metres, and its lines.</summary>
    public sealed class SignText
    {
        public readonly List<SignQuad> Quads = new List<SignQuad>();
        public readonly List<string> Lines = new List<string>();
        /// <summary>Metres to the em.</summary>
        public double Size;
        /// <summary>Cap height in metres.</summary>
        public double Cap;
        /// <summary>Width of the widest line in metres.</summary>
        public double Width;
        /// <summary>Height from the top line's cap height to the bottom line's baseline, metres.</summary>
        public double Height;
    }

    /// <summary>
    /// Fits a name to a sign face: as big as the face allows (cap height a fixed fraction of the face height, shrunk to the width
    /// between the margins), on two lines when one would come out smaller than <see cref="SignStyle.MinCap"/> and two come out
    /// bigger. Lines are centred; the block's cap height is centred on the face.
    /// </summary>
    public static class SignLayout
    {
        public static SignText Fit(SignFont font, string text, double width, double height, SignStyle style = null)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            style = style ?? SignStyle.Default;
            var result = new SignText();
            if (string.IsNullOrWhiteSpace(text) || width <= 0 || height <= 0) return result;
            text = text.Trim();
            if (style.Upper) text = text.ToUpperInvariant();
            double pad = Math.Min(style.PadFraction * height, width / 6);
            double avail = width - 2 * pad, cap = font.CapHeight;

            double oneEm = font.Width(text, style.Tracking);
            double one = Math.Min(height * style.CapFraction / cap, avail / oneEm);
            string[] lines = { text };
            double size = one;
            if (style.Wrap && one * cap < style.MinCap && text.IndexOf(' ') > 0)
            {
                string a = null, b = null;
                double best = double.MaxValue;
                for (int i = text.IndexOf(' '); i > 0; i = text.IndexOf(' ', i + 1))
                {
                    string l1 = text.Substring(0, i).TrimEnd(), l2 = text.Substring(i + 1).TrimStart();
                    if (l1.Length == 0 || l2.Length == 0) continue;
                    double w = Math.Max(font.Width(l1, style.Tracking), font.Width(l2, style.Tracking));
                    if (w < best) { best = w; a = l1; b = l2; }
                }
                if (a != null)
                {
                    double two = Math.Min(height * style.BlockFraction / ((2 + style.LineGap) * cap), avail / best);
                    if (two > one) { lines = new[] { a, b }; size = two; }
                }
            }

            result.Size = size;
            result.Cap = size * cap;
            double gap = style.LineGap * result.Cap;
            result.Height = lines.Length * result.Cap + (lines.Length - 1) * gap;
            double baseline = result.Height / 2 - result.Cap;
            foreach (var line in lines)
            {
                double lw = font.Width(line, style.Tracking) * size;
                result.Width = Math.Max(result.Width, lw);
                double pen = -lw / 2;
                for (int i = 0; i < line.Length; i++)
                {
                    var g = font.Glyph(line[i]);
                    if (g == null) continue;
                    if (g.Visible)
                        result.Quads.Add(new SignQuad
                        {
                            X0 = pen + g.Left * size, X1 = pen + g.Right * size,
                            Y0 = baseline + g.Bottom * size, Y1 = baseline + g.Top * size,
                            U0 = g.U0, V0 = g.V0, U1 = g.U1, V1 = g.V1,
                        });
                    pen += g.Advance * size;
                    if (i + 1 < line.Length) pen += (font.Kern(line[i], line[i + 1]) + style.Tracking) * size;
                }
                result.Lines.Add(line);
                baseline -= result.Cap + gap;
            }
            return result;
        }
    }
}
