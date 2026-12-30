// Draws the character. The face shows what is really happening (listening,
// thinking, working, done, a problem) and a small badge at the corner says it
// again, so the state reads at a glance even at the smallest size.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace MiniBot
{
    public class Look
    {
        public string Avatar = "clawd";
        public string Skin = "claude";
        public string Accent = "claude";
        public string Name = "Mini";
        public string Idle = "subtle";   // animation intensity: none, subtle, lively
        public string Speed = "normal";
        public bool Reduced;
        public string Size = "medium";
        public Meal Meal;        // set while it is eating something dropped on it (or waiting to)
        public Sprite Sprite;    // the bot's own pixel art, when the avatar is "custom"
        /// <summary>What Clawd wears, at most one per slot (only Clawd wears add-ons).</summary>
        public List<Addon> Worn = new List<Addon>();
        /// <summary>A pose set from outside (a move being played), or null for the standard pose of the state.</summary>
        public PoseOverride Override;
        /// <summary>It sits on its cushion or is in the air: there is no floor for its shadow.</summary>
        public bool NoShadow;

        /// <summary>True for a bot that is drawn from its own pixel art.</summary>
        public bool IsCustom { get { return Avatar == "custom" && Sprite != null; } }

        /// <summary>The add-ons drawn on this look: none unless it is Clawd.</summary>
        public bool WearsAddons { get { return Avatar == "clawd" && Worn != null && Worn.Count > 0; } }

        /// <summary>What tells this look from another, for the pictures made of it (a change of clothes is another picture).</summary>
        public string ArtKey
        {
            get
            {
                string key = Avatar + Skin + (IsCustom ? Sprite.Key : "");
                if (WearsAddons) foreach (var a in Worn) key += "|" + a.Key;
                return key;
            }
        }
    }

    /// <summary>
    /// A pose set from outside the standard ones: Clawd's parts, a lift (whole cells up, 0 to 3) and a lean (whole
    /// cells to the side, -2 to 2), which move every cell, add-ons included. `Held` names a held pose (sit, hang, peek,
    /// nap, wave) or is null; Clawd draws each from its own parts (Clawd.cs). For a bot with its own pixel art,
    /// `Picture` is one picture of a clip in its grid, and `Walking` shows its working picture as it goes.
    ///
    /// Clawd's Windows music poses use `Card` to extend both claws to the card and `Mic` to hold a microphone in the left claw.
    /// While singing, `HeadTurn` ranges from -2 (left) to 2 (right), `Chin` from -1 (down) to 1 (up), and `Mouth` is -1 for
    /// hidden or 0 to 3 for closed, small, round or wide.
    /// </summary>
    public class PoseOverride
    {
        public string Eyes = "open", Arms = "down", Feet = "both";
        public int Lift, Lean;
        public string Held;
        public string[] Picture;
        public bool Walking;
        public bool Card, Mic;
        public int HeadTurn, Chin;
        public int Mouth = -1;
    }

    public static class Painter
    {
        static readonly Color Ink = Color.FromArgb(42, 36, 56);
        static readonly Color Amber = Color.FromArgb(242, 177, 52);
        static readonly Color Green = Color.FromArgb(47, 191, 113);
        static readonly Color Red = Color.FromArgb(229, 72, 77);

        /// <summary>The character's width in pixels: always a whole number of pixel-art cells (24 across).</summary>
        public static int BodyPx(string size)
        {
            int target = size == "small" ? Ui.Px(72) : size == "large" ? Ui.Px(144) : Ui.Px(96);
            return 24 * Math.Max(2, target / 24);
        }

        /// <summary>The height the drawing needs: Clawd is wider than tall (24 by 15 cells, plus a row for its shadow).</summary>
        public static int ArtHeight(string avatar, int s)
        {
            // A "custom" bot whose art cannot be drawn is drawn as Clawd.
            return avatar == "clawd" || avatar == "custom" ? 16 * (s / 24) : s;
        }

        public static int ArtHeight(Look look, int s)
        {
            return look.IsCustom ? look.Sprite.ArtHeight(s) : ArtHeight(look.Avatar, s);
        }

        /// <summary>
        /// The room kept around Clawd in its window, the same for every look so that nothing moves when a hat goes on:
        /// above it the tallest add-on (6 rows) and the highest lift (3), either side an item at its side (2) and the
        /// widest lean (2), in whole cells of its art.
        /// </summary>
        public const int HeadroomRows = 9, SideCells = 4;

        public static int PadX(int s) { return Math.Max((int)(s * 0.14f), SideCells * (s / 24)); }
        public static int PadTop(int s) { return Math.Max((int)(s * 0.30f), HeadroomRows * (s / 24)); }
        public static int LabelHeight() { return Ui.Px(20); }

        public static Size WindowSize(Look look)
        {
            int s = BodyPx(look.Size);
            return new Size(s + 2 * PadX(s), PadTop(s) + ArtHeight(look, s) + (int)(s * 0.07f) + LabelHeight());
        }

        /// <summary>How far down the bot's window its feet stand: the line it stands on when it walks a taskbar or a window's top.</summary>
        public static int FeetY(Look look)
        {
            int s = BodyPx(look.Size);
            if (look.IsCustom) return PadTop(s) + look.Sprite.Height * look.Sprite.Unit(s);
            if (look.Avatar == "clawd" || look.Avatar == "custom") return PadTop(s) + 15 * (s / 24);
            return PadTop(s) + (int)(s * 0.97f);
        }

        /// <summary>From its feet up to what it carries overhead: on its raised claws for the crab (over its hat), just over the head for another look.</summary>
        public static double OverheadOf(Look look)
        {
            int s = BodyPx(look.Size), u = s / 24;
            if (!look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom")) return (15 - Clawd.CardClawRow(look)) * u - 2;
            return FeetY(look) - PadTop(s) + u;
        }

        public static bool IsAnimated(Look look, string phase, bool listening)
        {
            if (look.Override != null) return true;
            if (look.Reduced) return false;
            if (look.Meal != null || look.Idle != "none") return true;
            return listening || phase == "sending" || phase == "thinking" || phase == "working";
        }

        static float SpeedFactor(Look look)
        {
            return look.Speed == "slow" ? 0.6f : look.Speed == "fast" ? 1.6f : 1f;
        }

        static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Graphics Smooth(Bitmap bmp)
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return g;
        }

        /// <summary>The floating window's picture: character, effects and name.</summary>
        public static Bitmap RenderWindow(Look look, string phase, bool listening, double t, bool showName)
        {
            var size = WindowSize(look);
            int s = BodyPx(look.Size);
            var bmp = new Bitmap(size.Width, size.Height, PixelFormat32());
            using (var g = Smooth(bmp))
            {
                DrawWithMeal(g, look, s, phase, listening, t);
                if (showName) DrawName(g, look.Name, size.Width, PadTop(s) + ArtHeight(look, s) + s * 0.06f);
            }
            return bmp;
        }

        /// <summary>The character at `s` in its own window's room (WindowSize), with the file flying to its mouth while it eats.</summary>
        public static void DrawWithMeal(Graphics g, Look look, int s, string phase, bool listening, double t)
        {
            float x0 = PadX(s), y0 = PadTop(s);
            DrawCharacter(g, x0, y0, s, look, phase, listening, t);
            if (look.Meal != null && !look.Reduced) DrawFlyingFile(g, x0, y0, s, look);
        }

        static System.Drawing.Imaging.PixelFormat PixelFormat32()
        {
            return System.Drawing.Imaging.PixelFormat.Format32bppArgb;
        }

        /// <summary>A still face for small tiles and the tray icon.</summary>
        public static Bitmap RenderIcon(string avatar, string skin, int px)
        {
            return RenderIcon(new Look { Avatar = avatar, Skin = skin }, px);
        }

        /// <summary>The same for a look, which may be a bot's own pixel art.</summary>
        public static Bitmap RenderIcon(Look of, int px)
        {
            var bmp = new Bitmap(px, px, PixelFormat32());
            using (var g = Smooth(bmp))
            {
                var look = new Look { Avatar = of.Avatar, Skin = of.Skin, Sprite = of.Sprite, Worn = IconWorn(of, px), Idle = "none", Reduced = true };
                float x0, top, s;
                IconPlace(look, px, out x0, out top, out s);
                DrawCharacter(g, x0, top, s, look, "idle", false, 0);
            }
            return bmp;
        }

        /// <summary>The size of a cell of the crab in a tile of `px`: what it is drawn at with nothing on, and with anything on.</summary>
        static int IconCell(int px) { return Math.Max(1, (int)Math.Floor(px * 0.92f / 24f)); }

        /// <summary>
        /// What the crab wears in a tile of `px`. The crab keeps its size whatever it wears: an item that would not fit
        /// beside it at that size (a mug or a flag in a small tile) is left out of the tile, never the crab made smaller.
        /// </summary>
        static List<Addon> IconWorn(Look look, int px)
        {
            if (!look.WearsAddons) return look.Worn;
            int u = IconCell(px);
            var kept = new List<Addon>();
            foreach (var a in look.Worn)
            {
                var trial = new List<Addon>(kept) { a };
                var reach = Clawd.Reach(new Look { Avatar = look.Avatar, Worn = trial });
                if (reach.Width * u <= px && reach.Height * u <= px) kept.Add(a);
            }
            return kept;
        }

        /// <summary>The top of what is drawn in the tile, in pixels: near the top, or higher if a tall hat needs the room.</summary>
        static float IconReachTop(Rectangle reach, int u, int px)
        {
            return Math.Max(0f, Math.Min(px * 0.04f, px - reach.Height * u));
        }

        /// <summary>
        /// Where the character goes in a square tile of `px`: its left, its top and its width. Pixel art is centred in the
        /// tile (it need not be as tall as it is wide). Clawd sits at the top, at the same size whatever it wears; what it
        /// wears and fits is drawn too, the crab moved down under a hat and in from an item at its side.
        /// </summary>
        static void IconPlace(Look look, int px, out float x0, out float top, out float s)
        {
            s = px * 0.92f;
            x0 = px * 0.04f;
            top = look.IsCustom ? Math.Max(px * 0.04f, (px - look.Sprite.ArtHeight(s)) / 2f) : px * 0.04f;
            if (!look.WearsAddons) return;
            var reach = Clawd.Reach(look);   // in cells, the crab's own 24 x 16 included
            int u = IconCell(px);
            s = 24 * u;
            x0 = (px - reach.Width * u) / 2f - reach.X * u;
            top = IconReachTop(reach, u, px) - reach.Y * u;
        }

        /// <summary>How far down a tile of `px` the middle of the character's picture is, for lining it up with text.</summary>
        public static int IconMiddle(Look of, int px)
        {
            if (of.IsCustom) return px / 2;
            var look = new Look { Avatar = of.Avatar, Skin = of.Skin, Sprite = of.Sprite, Worn = IconWorn(of, px) };
            if (!look.WearsAddons) return (int)(px * 0.04f) + ArtHeight(look, (int)(px * 0.92f)) / 2;
            var reach = Clawd.Reach(look);
            int u = IconCell(px);
            return (int)IconReachTop(reach, u, px) + reach.Height * u / 2;
        }

        /// <summary>The dropped file on its way to the mouth: a small page that shrinks as it goes in.</summary>
        static void DrawFlyingFile(Graphics g, float x0, float y0, float s, Look look)
        {
            var pose = look.Meal.Pose();
            if (pose.Fly < 0 || pose.Fly >= 1) return;
            float p = (float)(pose.Fly * pose.Fly);   // it speeds up as it nears the mouth
            PointF mouth = look.IsCustom ? new PointF(x0 + s / 2f, y0 + look.Sprite.ArtHeight(s) * 0.55f)
                : look.Avatar == "clawd" || look.Avatar == "custom" ? Clawd.MouthAt(x0, y0, s) : new PointF(x0 + s / 2f, y0 + s * 0.68f);
            PointF from = look.Meal.From.HasValue ? look.Meal.From.Value : new PointF(mouth.X + s * 0.12f, y0 - s * 0.24f);
            float x = from.X + (mouth.X - from.X) * p;
            float y = from.Y + (mouth.Y - from.Y) * p - (float)Math.Sin(Math.PI * p) * s * 0.10f;
            float w = s * 0.20f * (1f - 0.65f * p);
            int stack = Math.Min(3, look.Meal.Count);
            for (int i = stack - 1; i >= 0; i--)
                DrawPage(g, x + i * w * 0.22f, y - i * w * 0.18f, w);
        }

        static void DrawPage(Graphics g, float cx, float cy, float w)
        {
            float h = w * 1.25f, fold = w * 0.32f;
            float left = cx - w / 2f, top = cy - h / 2f, right = left + w, bottom = top + h;
            var outline = new[]
            {
                new PointF(left, top), new PointF(right - fold, top), new PointF(right, top + fold), new PointF(right, bottom), new PointF(left, bottom)
            };
            using (var fill = new SolidBrush(Color.FromArgb(246, 246, 248))) g.FillPolygon(fill, outline);
            using (var corner = new SolidBrush(Color.FromArgb(205, 205, 212)))
                g.FillPolygon(corner, new[] { new PointF(right - fold, top), new PointF(right, top + fold), new PointF(right - fold, top + fold) });
            using (var pen = new Pen(Color.FromArgb(70, 66, 80), Math.Max(1f, w * 0.06f)) { LineJoin = LineJoin.Round })
                g.DrawPolygon(pen, outline);
            using (var line = new Pen(Color.FromArgb(150, 146, 160), Math.Max(1f, w * 0.06f)))
            {
                g.DrawLine(line, left + w * 0.18f, top + h * 0.52f, right - w * 0.18f, top + h * 0.52f);
                g.DrawLine(line, left + w * 0.18f, top + h * 0.70f, right - w * 0.34f, top + h * 0.70f);
            }
        }

        public static void DrawName(Graphics g, string name, int width, float y)
        {
            using (var font = Ui.Font(8.5f, FontStyle.Bold))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                var measured = g.MeasureString(name, font);
                float w = Math.Min(width - 4, measured.Width + Ui.Px(14));
                float h = Ui.Px(18);
                var pill = new RectangleF((width - w) / 2f, y, w, h);
                using (var path = Round(pill, h / 2f))
                using (var fill = new SolidBrush(Color.FromArgb(190, 22, 25, 34)))
                    g.FillPath(fill, path);
                using (var text = new SolidBrush(Color.White))
                    g.DrawString(name, font, text, new RectangleF(pill.X, pill.Y + Ui.Px(1), pill.Width, pill.Height), format);
            }
        }

        public static void DrawCharacter(Graphics g, float x0, float y0, float s, Look look, string phase, bool listening, double t)
        {
            if (look.IsCustom)
            {
                look.Sprite.Draw(g, x0, y0, s, look, phase, listening, t);
                DrawMark(g, x0, y0, s, phase, listening, Ui.AccentColor(look.Accent), t, look.Reduced);
                return;
            }
            if (look.Avatar == "clawd" || look.Avatar == "custom")
            {
                Clawd.Draw(g, x0, y0, s, look, phase, listening, t);
                DrawMark(g, x0, y0, s, phase, listening, Ui.AccentColor(look.Accent), t, look.Reduced);
                return;
            }
            bool animated = IsAnimated(look, phase, listening);
            float sf = SpeedFactor(look);
            bool bobs = !look.Reduced && look.Idle != "none";
            float amp = look.Idle == "lively" ? 0.035f : 0.015f;
            float bob = bobs ? (float)Math.Sin(t * 2.2 * sf) * s * amp : 0f;
            bool blink = bobs && (t * sf) % 4.2 < 0.13;
            Color skin = Ui.Skin(look.Skin);
            Color accent = Ui.AccentColor(look.Accent);

            string mood = listening ? "listening"
                : phase == "completed" ? "happy"
                : phase == "error" ? "worried"
                : phase == "thinking" || phase == "sending" ? "thinking"
                : phase == "working" ? "focused"
                : "idle";

            // A move being played: the character is moved by its lift and lean, shuts its eyes to nap, and bobs as it walks.
            var o = look.Override;
            if (o != null)
            {
                float cell = s / 24f;
                x0 += o.Lean * cell;
                bob = -o.Lift * cell - (o.Walking && (int)(t / 0.16) % 2 == 0 ? cell : 0f);
                blink = o.Held == "nap" || o.Eyes == "closed";
            }

            if (look.Meal != null && !look.Reduced)
            {
                var meal = look.Meal.Pose();
                if (meal.Squash) bob += s * 0.03f;
                if (meal.Shake != 0) x0 += meal.Shake * s * 0.03f;
                blink = meal.Eyes == "closed";
                mood = look.Meal.Stage == Meal.Refuse ? "worried" : meal.Mouth > 0 ? "eat" + meal.Mouth : meal.Arms == "up" ? "happy" : "idle";
            }

            // Shadow, drawn first and shrinking a little as the character rises.
            if (!look.NoShadow) using (var shadow = new SolidBrush(Color.FromArgb(55, 0, 0, 0)))
            {
                float sw = s * (0.56f - (bob < 0 ? -bob / s : 0) * 1.5f);
                g.FillEllipse(shadow, x0 + (s - sw) / 2f, y0 + s * 0.97f, sw, s * 0.06f);
            }

            if (listening) DrawPulse(g, x0, y0, s, accent, t, look.Reduced);

            RectangleF face;
            DrawBody(g, x0, y0, s, bob, look.Avatar, skin, accent, out face);
            DrawFace(g, face, s, look.Avatar, skin, accent, mood, blink, t);

            DrawMark(g, x0, y0, s, phase, listening, accent, t, look.Reduced);
        }

        static void DrawPulse(Graphics g, float x0, float y0, float s, Color accent, double t, bool reduced)
        {
            float grow = reduced ? 0.5f : (float)((t * 1.2) % 1.0);
            float pad = s * (0.02f + 0.1f * grow);
            using (var pen = new Pen(Color.FromArgb((int)(190 * (1 - grow)), Red), Math.Max(2f, s * 0.03f)))
                g.DrawEllipse(pen, x0 - pad, y0 + s * 0.06f - pad, s + 2 * pad, s * 0.9f + 2 * pad);
        }

        static void DrawBody(Graphics g, float x0, float y0, float s, float bob, string avatar, Color skin, Color accent, out RectangleF face)
        {
            Color rim = Ui.Darken(skin, 0.32f);
            Color top = Ui.Lighten(skin, 0.28f);
            float lw = Math.Max(1.6f, s * 0.028f);
            RectangleF body;
            GraphicsPath path;

            switch (avatar)
            {
                case "robot":
                    body = new RectangleF(x0 + s * 0.10f, y0 + s * 0.20f + bob, s * 0.80f, s * 0.72f);
                    path = Round(body, s * 0.20f);
                    DrawAntenna(g, x0, y0, s, bob, rim, accent);
                    break;
                case "cat":
                    body = new RectangleF(x0 + s * 0.07f, y0 + s * 0.17f + bob, s * 0.86f, s * 0.78f);
                    DrawEars(g, x0, y0, s, bob, skin, rim, new[] { 0.14f, 0.86f }, 0.0f, 0.40f, true);
                    path = new GraphicsPath();
                    path.AddEllipse(body);
                    break;
                case "ghost":
                    body = new RectangleF(x0 + s * 0.12f, y0 + s * 0.10f + bob, s * 0.76f, s * 0.84f);
                    path = GhostPath(body);
                    break;
                case "bunny":
                    body = new RectangleF(x0 + s * 0.08f, y0 + s * 0.32f + bob, s * 0.84f, s * 0.63f);
                    DrawBunnyEars(g, x0, y0, s, bob, skin, rim);
                    path = new GraphicsPath();
                    path.AddEllipse(body);
                    break;
                default:
                    body = new RectangleF(x0 + s * 0.07f, y0 + s * 0.14f + bob, s * 0.86f, s * 0.80f);
                    path = new GraphicsPath();
                    path.AddEllipse(body);
                    break;
            }

            using (path)
            {
                using (var fill = new LinearGradientBrush(body, top, skin, LinearGradientMode.Vertical))
                    g.FillPath(fill, path);
                using (var pen = new Pen(rim, lw) { LineJoin = LineJoin.Round })
                    g.DrawPath(pen, path);
            }
            // A soft highlight, so the body reads as round.
            using (var shine = new SolidBrush(Color.FromArgb(80, 255, 255, 255)))
                g.FillEllipse(shine, body.X + body.Width * 0.16f, body.Y + body.Height * 0.10f, body.Width * 0.22f, body.Height * 0.12f);

            face = avatar == "ghost" ? new RectangleF(body.X, body.Y, body.Width, body.Height * 0.78f) : body;
        }

        static GraphicsPath GhostPath(RectangleF b)
        {
            var p = new GraphicsPath();
            float r = b.Width / 2f;
            p.AddArc(b.X, b.Y, b.Width, b.Width, 180, 180);
            p.AddLine(b.Right, b.Y + r, b.Right, b.Bottom - b.Height * 0.08f);
            float bump = b.Width / 3f;
            for (int i = 0; i < 3; i++)
            {
                float xr = b.Right - i * bump;
                p.AddArc(xr - bump, b.Bottom - bump * 0.55f, bump, bump * 0.55f, 0, 180);
            }
            p.AddLine(b.X, b.Bottom - b.Height * 0.08f, b.X, b.Y + r);
            p.CloseFigure();
            return p;
        }

        static void DrawAntenna(Graphics g, float x0, float y0, float s, float bob, Color rim, Color accent)
        {
            float cx = x0 + s * 0.5f;
            using (var pen = new Pen(rim, Math.Max(2f, s * 0.03f)))
                g.DrawLine(pen, cx, y0 + s * 0.20f + bob, cx, y0 + s * 0.07f + bob);
            using (var glow = new SolidBrush(accent))
                g.FillEllipse(glow, cx - s * 0.05f, y0 + s * 0.02f + bob, s * 0.10f, s * 0.10f);
            using (var side = new SolidBrush(rim))
            {
                g.FillRectangle(side, x0 + s * 0.04f, y0 + s * 0.46f + bob, s * 0.07f, s * 0.20f);
                g.FillRectangle(side, x0 + s * 0.89f, y0 + s * 0.46f + bob, s * 0.07f, s * 0.20f);
            }
        }

        static void DrawEars(Graphics g, float x0, float y0, float s, float bob, Color skin, Color rim, float[] centers, float lift, float height, bool inner)
        {
            foreach (var c in centers)
            {
                float cx = x0 + s * c;
                float dir = c < 0.5f ? 1f : -1f;
                var tri = new[]
                {
                    new PointF(cx - dir * s * 0.02f, y0 + s * 0.34f + bob),
                    new PointF(cx + dir * s * 0.02f, y0 + s * 0.03f + bob),
                    new PointF(cx + dir * s * 0.26f, y0 + s * 0.22f + bob)
                };
                using (var fill = new SolidBrush(skin)) g.FillPolygon(fill, tri);
                using (var pen = new Pen(rim, Math.Max(1.6f, s * 0.028f)) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, tri);
                if (inner)
                {
                    var small = new[]
                    {
                        new PointF(cx + dir * s * 0.02f, y0 + s * 0.28f + bob),
                        new PointF(cx + dir * s * 0.04f, y0 + s * 0.10f + bob),
                        new PointF(cx + dir * s * 0.17f, y0 + s * 0.22f + bob)
                    };
                    using (var pink = new SolidBrush(Color.FromArgb(200, 255, 150, 170))) g.FillPolygon(pink, small);
                }
            }
        }

        static void DrawBunnyEars(Graphics g, float x0, float y0, float s, float bob, Color skin, Color rim)
        {
            foreach (var cx in new[] { 0.30f, 0.62f })
            {
                var r = new RectangleF(x0 + s * (cx - 0.08f), y0 + s * 0.01f + bob, s * 0.18f, s * 0.48f);
                using (var path = Round(r, s * 0.09f))
                {
                    using (var fill = new SolidBrush(skin)) g.FillPath(fill, path);
                    using (var pen = new Pen(rim, Math.Max(1.6f, s * 0.028f))) g.DrawPath(pen, path);
                }
                var inner = new RectangleF(r.X + r.Width * 0.28f, r.Y + r.Height * 0.14f, r.Width * 0.44f, r.Height * 0.62f);
                using (var path = Round(inner, s * 0.04f))
                using (var pink = new SolidBrush(Color.FromArgb(190, 255, 150, 170)))
                    g.FillPath(pink, path);
            }
        }

        static void DrawFace(Graphics g, RectangleF face, float s, string avatar, Color skin, Color accent, string mood, bool blink, double t)
        {
            float cx = face.X + face.Width / 2f;
            float eyeY = face.Y + face.Height * 0.42f;
            float mouthY = face.Y + face.Height * 0.68f;
            bool robot = avatar == "robot";
            Color eyeColor = robot ? Ui.Lighten(accent, 0.35f) : Ink;

            if (robot)
            {
                var visor = new RectangleF(face.X + face.Width * 0.14f, face.Y + face.Height * 0.22f, face.Width * 0.72f, face.Height * 0.46f);
                using (var path = Round(visor, s * 0.12f))
                using (var fill = new SolidBrush(Color.FromArgb(34, 38, 54)))
                    g.FillPath(fill, path);
                eyeY = visor.Y + visor.Height * 0.48f;
                mouthY = face.Y + face.Height * 0.80f;
            }
            else
            {
                using (var blush = new SolidBrush(Color.FromArgb(105, 255, 125, 150)))
                {
                    float bw = s * 0.11f, bh = s * 0.06f;
                    g.FillEllipse(blush, cx - s * 0.33f, mouthY - bh * 0.7f, bw, bh);
                    g.FillEllipse(blush, cx + s * 0.22f, mouthY - bh * 0.7f, bw, bh);
                }
            }

            float ex = s * 0.17f, ew = s * 0.095f, eh = s * 0.125f;
            float lookX = 0, lookY = 0;
            if (mood == "thinking") { lookX = s * 0.025f; lookY = -s * 0.03f; }
            if (mood == "focused") { eh *= 0.8f; }
            if (mood == "listening") { ew *= 1.15f; eh *= 1.2f; }

            foreach (var side in new[] { -1f, 1f })
            {
                float x = cx + side * ex + lookX, y = eyeY + lookY;
                if (mood == "happy")
                {
                    using (var pen = new Pen(eyeColor, Math.Max(2f, s * 0.035f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(pen, x - ew * 0.8f, y - eh * 0.3f, ew * 1.6f, eh * 0.9f, 200, 140);
                }
                else if (blink)
                {
                    using (var pen = new Pen(eyeColor, Math.Max(2f, s * 0.03f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, x - ew * 0.7f, y, x + ew * 0.7f, y);
                }
                else
                {
                    using (var fill = new SolidBrush(eyeColor))
                        g.FillEllipse(fill, x - ew / 2f, y - eh / 2f, ew, eh);
                    using (var spark = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
                        g.FillEllipse(spark, x - ew * 0.05f, y - eh * 0.32f, ew * 0.38f, ew * 0.38f);
                }
            }

            float mw = s * 0.16f;
            Color mouthColor = robot ? Ui.Lighten(accent, 0.35f) : Ink;
            using (var pen = new Pen(mouthColor, Math.Max(2f, s * 0.032f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                switch (mood)
                {
                    case "happy":
                        using (var fill = new SolidBrush(mouthColor))
                            g.FillPie(fill, cx - mw * 0.7f, mouthY - mw * 0.35f, mw * 1.4f, mw * 1.0f, 0, 180);
                        break;
                    case "listening":
                        g.DrawEllipse(pen, cx - mw * 0.22f, mouthY - mw * 0.1f, mw * 0.44f, mw * 0.5f);
                        break;
                    case "eat3":
                    case "eat2":
                        {
                            // A mouth open for the next bite: wide, or half.
                            bool wide = mood == "eat3";
                            var mouth = new RectangleF(cx - mw * (wide ? 0.5f : 0.38f), mouthY - mw * 0.2f, mw * (wide ? 1.0f : 0.76f), mw * (wide ? 1.05f : 0.6f));
                            using (var inside = new SolidBrush(mouthColor)) g.FillEllipse(inside, mouth);
                            if (wide)
                                using (var tongue = new SolidBrush(Color.FromArgb(235, 110, 125)))
                                    g.FillEllipse(tongue, cx - mw * 0.24f, mouthY + mw * 0.5f, mw * 0.48f, mw * 0.28f);
                        }
                        break;
                    case "eat1":
                        g.DrawLine(pen, cx - mw * 0.32f, mouthY + mw * 0.1f, cx + mw * 0.32f, mouthY + mw * 0.1f);
                        break;
                    case "thinking":
                        g.DrawLine(pen, cx - mw * 0.25f, mouthY + mw * 0.1f, cx + mw * 0.25f, mouthY + mw * 0.1f);
                        break;
                    case "focused":
                        g.DrawLine(pen, cx - mw * 0.35f, mouthY + mw * 0.1f, cx + mw * 0.35f, mouthY + mw * 0.1f);
                        break;
                    case "worried":
                        g.DrawArc(pen, cx - mw * 0.4f, mouthY + mw * 0.05f, mw * 0.8f, mw * 0.5f, 200, 140);
                        break;
                    default:
                        g.DrawArc(pen, cx - mw * 0.5f, mouthY - mw * 0.3f, mw, mw * 0.6f, 20, 140);
                        break;
                }
            }
        }

        /// <summary>
        /// The state mark above the character, in Claude Code's own vocabulary: while it
        /// works the spinner glyph cycles in the accent colour, a finished request shows a
        /// check in the success colour, a problem a mark in the error colour. Listening
        /// is the one exception: a red microphone disc, so recording is never ambiguous.
        /// </summary>
        public static void DrawMark(Graphics g, float x0, float y0, float s, string phase, bool listening, Color accent, double t, bool reduced)
        {
            float cx = x0 + s * 0.80f, cy = y0 - s * 0.14f;
            if (listening)
            {
                DrawMic(g, cx, y0 + s * 0.02f, Math.Max(Ui.Px(9), s * 0.15f));
                return;
            }
            string glyph;
            Color color;
            switch (phase)
            {
                case "sending":
                case "thinking":
                case "working":
                    glyph = reduced ? "\u273B" : ClaudeMotion.Glyph(t);
                    color = accent;
                    break;
                case "completed":
                    glyph = "\u2713";
                    color = Ui.Rgb(78, 186, 101);
                    break;
                case "error":
                    glyph = "!";
                    color = Ui.Rgb(255, 107, 128);
                    break;
                default:
                    return;
            }
            float px = Math.Max(Ui.Px(16), s * 0.30f);
            using (var font = new Font("Segoe UI Symbol", px, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                var box = new RectangleF(cx - px, cy - px, 2 * px, 2 * px);
                // A thin dark edge keeps the glyph readable on any desktop.
                using (var edge = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                    foreach (var d in new[] { new PointF(-1, 0), new PointF(1, 0), new PointF(0, -1), new PointF(0, 1) })
                        g.DrawString(glyph, font, edge, new RectangleF(box.X + d.X, box.Y + d.Y, box.Width, box.Height), format);
                using (var brush = new SolidBrush(color))
                    g.DrawString(glyph, font, brush, box, format);
            }
        }

        static void DrawMic(Graphics g, float cx, float cy, float r)
        {
            using (var ring = new SolidBrush(Color.White)) g.FillEllipse(ring, cx - r - 1.5f, cy - r - 1.5f, 2 * r + 3, 2 * r + 3);
            using (var fill = new SolidBrush(Red)) g.FillEllipse(fill, cx - r, cy - r, 2 * r, 2 * r);
            using (var pen = new Pen(Color.White, Math.Max(1.6f, r * 0.17f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var white = new SolidBrush(Color.White))
            {
                // A capsule, the cup it sits in, and the stand.
                using (var capsule = Shapes.Round(new RectangleF(cx - r * 0.2f, cy - r * 0.62f, r * 0.4f, r * 0.7f), r * 0.2f))
                    g.FillPath(white, capsule);
                g.DrawArc(pen, cx - r * 0.4f, cy - r * 0.38f, r * 0.8f, r * 0.8f, 20, 140);
                g.DrawLine(pen, cx, cy + r * 0.42f, cx, cy + r * 0.62f);
                g.DrawLine(pen, cx - r * 0.2f, cy + r * 0.62f, cx + r * 0.2f, cy + r * 0.62f);
            }
        }
    }
}
