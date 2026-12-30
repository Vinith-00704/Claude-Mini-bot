// Draws Mini wherever SeatModel says it is, and the cushion, the parachute, the wingsuit, the jetpack and the puffs.
//
// Everything is drawn in screen coordinates (the pane moves the drawing to its own corner). Three ways to draw Mini:
//
//   at rest       straight on the cushion: Painter.DrawCharacter on whole pixels, the same picture as ever
//   in the air    the crab from its parts (Clawd.DrawInFlight), so that its arms, legs and eyes move by less than a cell;
//                 one path for each colour, so a tilted crab has clean edges and no seams
//   otherwise     leaning or stretched on the cushion, hovering, and every other look: the picture at twice its size, turned
//                 and scaled as a whole
//
// The gear is measured in cells of the crab, from the middle of its feet.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MiniBot
{
    /// <summary>Fills boxes, all that follow each other in one colour as one shape.</summary>
    class BoxLayer
    {
        readonly Graphics g;
        GraphicsPath path;
        Color ink;

        public BoxLayer(Graphics g) { this.g = g; }

        public void Box(Color c, double x, double y, double w, double h)
        {
            if (w <= 0 || h <= 0) return;
            if (path == null || c != ink) { Flush(); path = new GraphicsPath(FillMode.Winding); ink = c; }
            path.AddRectangle(new RectangleF((float)x, (float)y, (float)w, (float)h));
        }

        public void Flush()
        {
            if (path == null) return;
            using (var b = new SolidBrush(ink)) g.FillPath(b, path);
            path.Dispose();
            path = null;
        }
    }

    static class SeatArt
    {
        static readonly Color Teal = Color.FromArgb(47, 128, 126), TealLight = Color.FromArgb(84, 166, 160), TealDark = Color.FromArgb(31, 92, 94);
        static readonly Color Cream = Color.FromArgb(245, 232, 208), Gold = Color.FromArgb(226, 176, 84);
        static readonly Color Steel = Color.FromArgb(150, 156, 166), SteelDark = Color.FromArgb(94, 100, 112);
        static readonly Color Flame = Color.FromArgb(240, 120, 52), FlameCore = Color.FromArgb(255, 214, 110);

        /// <summary>The top of the crab's body over its feet, in cells.</summary>
        const double Top = -15;

        static Bitmap twice;   // the picture at twice its size, kept between frames

        static bool IsCrab(Look look) { return !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom"); }

        /// <summary>Straight and unstretched on the cushion, or hanging or peeking still.</summary>
        static bool Upright(SeatModel m)
        {
            return m.Sitting && Math.Abs(m.Lean.Value) < 0.2 && Math.Abs(m.Squash.Value) < 0.006;
        }

        /// <summary>The top left of Mini's body (Painter.WindowSize) for where its feet are.</summary>
        public static Point BodyAt(SeatModel m, Look look)
        {
            return new Point((int)Math.Round(m.Feet.X) - Painter.WindowSize(look).Width / 2, (int)Math.Round(m.Feet.Y) - Painter.FeetY(look));
        }

        /// <summary>Mini and what it flies with. `gaze` is which way its eyes look in the air, up to 1 each way.</summary>
        public static void Bot(Graphics g, SeatModel m, Look look, string phase, bool listening, double t, Vec gaze)
        {
            int s = Painter.BodyPx(look.Size);
            var body = BodyAt(m, look);
            if (Upright(m))
            {
                var kept = g.Save();
                g.TranslateTransform(body.X, body.Y);
                Painter.DrawWithMeal(g, look, s, phase, listening, t);
                g.Restore(kept);
                return;
            }

            bool parts = IsCrab(look) && !m.Sitting && m.Flight != Flight.Away && look.Meal == null;
            double cell = s / 24.0;
            var state = g.Save();
            g.TranslateTransform((float)(m.Feet.X + m.Pivot.X), (float)(m.Feet.Y + m.Pivot.Y));
            if (m.Gear == Gear.Chute || m.Canopy.Value > 0.5)
            {
                // Under the parachute it swings from the middle of the canopy.
                g.TranslateTransform(0, (float)(-46 * m.K));
                g.RotateTransform((float)m.Lean.Value);
                g.TranslateTransform(0, (float)(46 * m.K));
            }
            else g.RotateTransform((float)m.Lean.Value);
            g.TranslateTransform((float)-m.Pivot.X, (float)-m.Pivot.Y);
            double q = Math.Max(-0.34, Math.Min(0.3, m.Squash.Value));
            g.ScaleTransform((float)(1 - q * 0.75), (float)(1 + q));

            var cells = g.Save();
            g.ScaleTransform((float)cell, (float)cell);
            var l = new BoxLayer(g);
            if (m.Canopy.Value > 0.03) Canopy(g, l, m.Canopy.Value, m.Gear == Gear.Chute);
            if (m.Pack.Value > 0.05) Tanks(l, m.Pack.Value, m.Thrust, m.Time);
            if (m.Wings.Value > 0.05) Suit(l, m.Wings.Value, m.Time);
            l.Flush();
            if (parts) Clawd.DrawInFlight(g, l, look, m, gaze);
            g.Restore(cells);

            if (!parts) Picture(g, look, s, phase, listening, t);
            g.Restore(state);
            if (parts)
            {
                // What Mini is busy with stays readable, and straight, in the air.
                var kept = g.Save();
                g.TranslateTransform(body.X, body.Y);
                Painter.DrawMark(g, Painter.PadX(s), Painter.PadTop(s), s, phase, listening, Ui.AccentColor(look.Accent), t, look.Reduced);
                g.Restore(kept);
            }
        }

        /// <summary>The whole picture, drawn at twice the size and scaled down as it is turned: its feet at (0, 0).</summary>
        static void Picture(Graphics g, Look look, int s, string phase, bool listening, double t)
        {
            var size = Painter.WindowSize(look);
            int w = size.Width * 2, h = size.Height * 2;
            if (twice == null || twice.Width != w || twice.Height != h)
            {
                if (twice != null) twice.Dispose();
                twice = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            using (var big = Graphics.FromImage(twice))
            {
                big.Clear(Color.Transparent);
                big.SmoothingMode = SmoothingMode.AntiAlias;
                big.PixelOffsetMode = PixelOffsetMode.HighQuality;
                big.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                if (look.Meal != null)
                {
                    // The file that flies to its mouth is measured at the real size.
                    big.ScaleTransform(2, 2);
                    Painter.DrawWithMeal(big, look, s, phase, listening, t);
                }
                else Painter.DrawCharacter(big, 2 * Painter.PadX(s), 2 * Painter.PadTop(s), 2 * s, look, phase, listening, t);
            }
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(twice, new RectangleF(-size.Width / 2, -Painter.FeetY(look), size.Width, size.Height), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
        }

        // ---- the gear ----

        public static void Goggles(BoxLayer l)
        {
            l.Box(SteelDark, -9, Top + 3.8, 18, 1.2);
            foreach (double x in new[] { -8.0, 3.0 })
            {
                l.Box(SteelDark, x, Top + 2.2, 5, 4.4);
                l.Box(Cream, x + 0.7, Top + 2.9, 3.6, 3);
            }
        }

        static void Canopy(Graphics g, BoxLayer l, double open, bool strings)
        {
            double w = 19 * open, h = 11.5 * Math.Min(1.12, 0.35 + 0.65 * open), low = strings ? -34.5 : -28 + (1 - open) * 14, step = 0.5;
            if (strings)
                using (var pen = new Pen(Color.FromArgb(205, 200, 192), 0.32f))
                    foreach (double x in new[] { -0.96, -0.42, 0.42, 0.96 })
                        g.DrawLine(pen, (float)(x * w), (float)low, (float)(x < 0 ? -10 : 10), (float)(Top + 3));
            foreach (int tint in new[] { 0, 1 })
                for (double y = 0; y < h; y += step)
                {
                    double half = w * Math.Sqrt(Math.Max(0, 1 - Math.Pow(1 - (y + step) / h, 2)));
                    if (tint == 0) l.Box(Teal, -half, low - h + y, 2 * half, step + 0.1);
                    else for (int i = 1; i < 7; i += 2) l.Box(Cream, -half + i * 2 * half / 7, low - h + y, 2 * half / 7, step + 0.1);
                }
            for (int i = 0; i < 7; i += 2) l.Box(TealDark, -w + i * 2 * w / 7 + 0.3, low, 2 * w / 7 - 0.6, 0.8);
            for (int i = 1; i < 7; i += 2) l.Box(Gold, -w + i * 2 * w / 7 + 0.3, low, 2 * w / 7 - 0.6, 0.8);
            l.Flush();
        }

        static void Tanks(BoxLayer l, double on, double thrust, double t)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                double x = side < 0 ? -13.6 : 9.6, y = Top + 1 + (1 - on) * 6;
                if (thrust > 0.02)
                {
                    double f = thrust * (5.5 + 1.1 * Math.Sin(t * 47 + side));
                    l.Box(Flame, x + 0.5, y + 11, 3, f * 0.72);
                    l.Box(Flame, x + 1, y + 11, 2, f);
                    l.Box(FlameCore, x + 1.4, y + 11, 1.2, f * 0.62);
                }
                l.Box(Steel, x, y, 4, 10);
                l.Box(Gold, x + 0.5, y - 1, 3, 1);
                l.Box(SteelDark, side < 0 ? x : x + 3, y, 1, 10);
                l.Box(Teal, x, y + 3, 4, 1.4);
                l.Box(SteelDark, x + 0.7, y + 10, 2.6, 1.2);
            }
        }

        static void Suit(BoxLayer l, double on, double t)
        {
            foreach (int tint in new[] { 0, 1, 2, 3 })
                for (int side = -1; side <= 1; side += 2)
                    for (double i = 0; i < 13 * on; i += 0.5)
                    {
                        double f = i / 13, flap = Math.Sin(t * 13 + i * 0.5) * 0.45 * f;
                        double y = Top + 3.4 - 3.6 * f * on + flap, h = 10.4 - 6.6 * Math.Sqrt(f), x = side < 0 ? -9 - i - 0.5 : 9 + i;
                        if (tint == 0) l.Box(Teal, x, y, 0.6, h);
                        else if (tint == 1 && (int)(i / 2) % 3 == 1) l.Box(Cream, x, y, 0.6, h);
                        else if (tint == 2 && f > 0.9) l.Box(Gold, x, y, 0.6, h);
                        else if (tint == 3) l.Box(TealDark, x, y + h - 0.7, 0.6, 0.7);
                    }
            l.Box(Teal, -8, Top + 11, 16, 2);
        }

        // ---- the cushion ----

        /// <summary>The cushion; with `frontOnly` the part in front of Mini's legs, drawn over them.</summary>
        public static void Cushion(Graphics g, SeatModel m, bool frontOnly)
        {
            double k = m.K, sink = Math.Max(-9 * k, Math.Min(20 * k, m.Sink.Value)), half = 74 * k + sink * 0.45, tall = SeatModel.Tall * k, step = 2 * k, lip = 6 * k;
            var state = g.Save();
            g.TranslateTransform((float)m.Seat.X, (float)(m.Seat.Y + 18 * k));
            g.RotateTransform((float)m.Tilt.Value);
            g.TranslateTransform((float)-m.Seat.X, (float)-(m.Seat.Y + 18 * k));
            if (!frontOnly && m.Trip == Trip.None && !m.Dropping)
                using (var shade = new SolidBrush(Color.FromArgb(42, 0, 0, 0)))
                    g.FillEllipse(shade, (float)(m.Seat.X - half * 0.9), (float)(m.Seat.Y + tall - 4 * k), (float)(half * 1.8), (float)(12 * k));

            var columns = new List<double[]>();
            double mid = m.Seat.Y + 15 * k;
            for (double x = -half; x < half; x += step)
            {
                double f = (x + step / 2) / half, round = Math.Pow(Math.Max(0, 1 - Math.Pow(Math.Abs(f), 3.4)), 1 / 3.4);
                double dent = sink * Math.Exp(-Math.Pow(x / (42 * k), 2));
                double puffed = 4 * k * Math.Exp(-Math.Pow((Math.Abs(f) - 0.72) / 0.2, 2)) * (0.6 + sink / (12 * k));
                columns.Add(new[] { m.Seat.X + x, mid - 15 * k * round - puffed + dent, mid + (tall - 15 * k) * round });
            }
            var l = new BoxLayer(g);
            foreach (var c in columns) l.Box(Teal, c[0], c[1] + (frontOnly ? lip : 0), step + 0.1, c[2] - c[1] - (frontOnly ? lip : 0));
            if (!frontOnly) foreach (var c in columns) l.Box(TealLight, c[0], c[1], step + 0.1, Math.Min(lip, c[2] - c[1]));
            foreach (var c in columns) { double h = Math.Min(8 * k, (c[2] - c[1]) * 0.3); l.Box(TealDark, c[0], c[2] - h, step + 0.1, h); }
            foreach (var c in columns) l.Box(Gold, c[0], c[1] + (c[2] - c[1]) * 0.56, step + 0.1, 2.4 * k);
            for (int side = -1; side <= 1; side += 2)
            {
                // The tassels.
                double x = m.Seat.X + side * (half + k), y = mid + Math.Abs(sink) * 0.2;
                l.Box(Gold, x - 3 * k, y, 6 * k, 5 * k);
                l.Box(Gold, x - 4 * k, y + 5 * k, 2.2 * k, 7 * k);
                l.Box(Gold, x - k, y + 5 * k, 2.2 * k, 8 * k);
                l.Box(Gold, x + 2 * k, y + 5 * k, 2.2 * k, 7 * k);
            }
            l.Flush();
            g.Restore(state);
        }

        public static void Puffs(Graphics g, SeatModel m)
        {
            foreach (var p in m.Puffs)
            {
                double left = 1 - p.Age / p.Life;
                int a = (int)Math.Max(0, Math.Min(255, 210 * Math.Min(1, left * 1.6)));
                using (var b = new SolidBrush(Color.FromArgb(a, p.Ink)))
                {
                    if (p.Letter != null)
                    {
                        using (var f = new Font("Consolas", (float)(p.Size * (1.2 - 0.4 * left)), FontStyle.Bold, GraphicsUnit.Pixel))
                            g.DrawString(p.Letter, f, b, (float)p.At.X, (float)p.At.Y);
                    }
                    else
                    {
                        double z = p.Size * (0.45 + 0.55 * left);
                        g.FillRectangle(b, (float)(p.At.X - z / 2), (float)(p.At.Y - z / 2), (float)z, (float)z);
                    }
                }
            }
        }
    }
}
