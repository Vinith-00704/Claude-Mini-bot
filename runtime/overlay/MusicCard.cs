// The music card: what plays on this PC as a small card the bot holds up above its head. The album's picture on the left (a note when
// the player gave none), the title in bold on one line, the artist under it, and previous, play or pause, and next buttons while Mini
// may control the music. Song titles and pictures are other people's: they are shown here, on the owner's own screen, and go nowhere.
//
// The card is its own small window, so it can hold real text, a real picture and real buttons. It never takes the keyboard or the
// front, and it is kept out of every screen capture, so a title or a picture can never be in a picture Claude is given. It sits
// centred above the crab (the lower edge a few pixels over the crab's top, or its hat), moved sideways only to stay on screen; where
// there is no room above, it sits beside the crab and `Raised` is false (the crab then holds nothing up). It never covers the crab.
//
// It comes up from behind the crab and goes back behind it: `Motion` sets how far down it is (0 in its place, 1 wholly behind), the
// window moves down by that much of its height, and the part of it at or below the crab's top (the line given to `Show`) is cut away,
// so it only ever shows above the crab and slides in and out of that line. Beside the crab, or with reduced motion, it fades instead.
//
// What the card is about, and when it shows, is decided by the bot (AppHelpers.cs): this window only draws one row of `music.now`.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniBot
{
    public class MusicCard : NoActivateForm
    {
        /// <summary>A button was pressed: "previous", "playpause" (play or pause, by what is showing) or "next".</summary>
        public event Action<string> Pressed;

        /// <summary>The card is above the crab (the crab holds it up); false when it sits beside the crab.</summary>
        public bool Raised { get; private set; }

        // At 100%: the card, its picture, the room around things.
        const int CardW = 320, CardH = 96, Pad = 10, ArtSide = 76, TextGap = 12, ButtonW = 36, ButtonH = 28, Gap = 6;

        readonly Font titleFont = Ui.Sans(10f, FontStyle.Bold);
        readonly Font artistFont = Ui.Sans(9f);
        readonly GlyphButton prev, toggle, next;
        Region shape;                  // the card's own outline; the window's region is this, cut at the crab's top while it slides
        double slide, fade = 1;        // how far behind the crab it is (0 to 1), and how see-through it is (beside the crab and reduced motion)
        bool slides;                   // the slide counts (a card above the crab, motion not reduced)
        int clipLine = int.MaxValue;   // screen y from which the card is not drawn
        int clipped = -1;              // the visible height last given to the window's region
        int? clawTop;                  // screen y of the top of the claw that holds the card up: the card rests on it (null: above the crab with a gap)
        Palette pal = Ui.PaletteFor("dark", "claude");
        string title = "", artist = "";
        bool playing, control;
        Image art;
        string drawn;

        public MusicCard()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            DoubleBuffered = true;
            Text = "Now playing";
            AccessibleName = "Now playing";
            prev = new GlyphButton(this, "previous") { AccessibleName = "Previous song" };
            toggle = new GlyphButton(this, "playpause") { AccessibleName = "Pause" };
            next = new GlyphButton(this, "next") { AccessibleName = "Next song" };
            Controls.AddRange(new Control[] { prev, toggle, next });
            Disposed += delegate { titleFont.Dispose(); artistFont.Dispose(); if (shape != null) shape.Dispose(); };
            // Kept out of every picture the bot or Claude takes of the screen, as the bubble and the PC status strip are.
            HandleCreated += delegate { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x8 /* WS_EX_TOPMOST */;
                return p;
            }
        }

        // ---- which song ----

        /// <summary>The words as one line: a note, the title (the player's name when it gave none) and the artist.</summary>
        public static string LineFor(string title, string artist, string app)
        {
            title = title ?? "";
            artist = artist ?? "";
            string main = title.Length > 0 ? title : (app ?? "");
            if (main.Length == 0) main = "Something";
            return "♪ " + main + (title.Length > 0 && artist.Length > 0 ? " – " + artist : "");
        }

        /// <summary>
        /// The PC's player a line or the card is about, from the state's `music.now`: the one Windows calls current if it plays, else any
        /// that plays; with `includePaused`, else the current one that is paused, else the first that is not stopped. Null when there
        /// is none. The phone's rows are never taken (a row with no `device`, from an older runtime, is the PC's).
        /// </summary>
        public static Dictionary<string, object> Pick(object[] now, bool includePaused)
        {
            return PickFor(now, includePaused, "pc");
        }

        /// <summary>The same for one device's rows: "pc" or "phone".</summary>
        public static Dictionary<string, object> PickFor(object[] now, bool includePaused, string device)
        {
            Dictionary<string, object> anyPlaying = null, current = null, other = null;
            if (now != null)
            {
                foreach (var item in now)
                {
                    var row = item as Dictionary<string, object>;
                    if (row == null) continue;
                    string from = Json.Str(row, "device");
                    if ((from == null || from.Length == 0 ? "pc" : from) != device) continue;
                    string status = Json.Str(row, "status");
                    if (status == "playing")
                    {
                        if (Json.Bool(row, "current")) return row;
                        if (anyPlaying == null) anyPlaying = row;
                    }
                    else if (status == "paused")
                    {
                        if (Json.Bool(row, "current") && current == null) current = row;
                        if (other == null) other = row;
                    }
                }
            }
            if (anyPlaying != null) return anyPlaying;
            if (!includePaused) return null;
            return current ?? other;
        }

        /// <summary>What a screen reader reads.</summary>
        public string Spoken { get { return AccessibleName; } }

        /// <summary>The button the card draws for `action`, for a check without a screen.</summary>
        public Control ButtonFor(string action)
        {
            return action == "previous" ? prev : action == "next" ? next : toggle;
        }

        /// <summary>How big the card is on this screen (see `Places`).</summary>
        public static Size SizeOnScreen()
        {
            int sh = Ui.Px(Ui.ShadowButton);
            return new Size(Ui.Px(CardW) + sh, Ui.Px(CardH) + sh);
        }

        /// <summary>Where the picture, the title, the artist and the buttons are, in the card's own pixels (for a check without a screen).</summary>
        public Rectangle[] Places()
        {
            var a = ArtRect();
            var t = TitleRect();
            var s = ArtistRect();
            return new[] { a, t, s, prev.Bounds, toggle.Bounds, next.Bounds };
        }

        /// <summary>
        /// How the card moves on its next `Show`: `slideAmount` 0 in its place to 1 wholly behind the crab, used when `slideIt` (the card
        /// is above the crab and motion is not reduced); otherwise it stays in place and only `fadeAmount` (0 to 1) is used.
        /// </summary>
        public void Motion(double slideAmount, bool slideIt, double fadeAmount)
        {
            slide = Math.Max(0.0, Math.Min(1.0, slideAmount));
            slides = slideIt;
            fade = Math.Max(0.0, Math.Min(1.0, fadeAmount));
        }

        /// <summary>
        /// Where the claw that holds the card is, for the next `Show`: the card's lower edge rests on `top` (a screen y) with no gap, and
        /// it slides in and out of that line. Null (the default) puts the card above the crab with a small gap. It is the crab's to
        /// say; the card still never goes over `bot`.
        /// </summary>
        public void Claw(int? top) { clawTop = top; }

        /// <summary>The part of the card that shows now (its bounds less what is behind the crab).</summary>
        public Rectangle ShownBounds
        {
            get { return Rectangle.Intersect(Bounds, new Rectangle(Left, Top, Width, VisibleHeight())); }
        }

        int VisibleHeight() { return clipLine == int.MaxValue ? Height : Math.Max(0, Math.Min(Height, clipLine - Top)); }

        Rectangle ArtRect() { return new Rectangle(Ui.Px(Pad), Ui.Px(Pad), Ui.Px(ArtSide), Ui.Px(ArtSide)); }

        int TextX() { return Ui.Px(Pad + ArtSide + TextGap); }

        int TextW() { return Ui.Px(CardW) - TextX() - Ui.Px(Pad); }

        int TextTop() { return control ? Ui.Px(Pad + 2) : Ui.Px(Pad + 14); }

        Rectangle TitleRect() { return new Rectangle(TextX(), TextTop(), TextW(), Ui.Px(22)); }

        Rectangle ArtistRect() { return new Rectangle(TextX(), TextTop() + Ui.Px(22), TextW(), Ui.Px(18)); }

        // ---- showing and placing ----

        /// <summary>
        /// Shows `row` (one row of `music.now`) with its picture `art` (null: a note), above the crab `bot` (the crab as drawn, its hat
        /// and hop included) or, when there is no room above it, beside it, inside the work area `work`. The buttons are there only when
        /// `controls`. The card does not own `art`: the caller disposes it, after the card has been given another or has been hidden.
        /// </summary>
        public bool Show(Dictionary<string, object> row, Image art, bool controls, Rectangle bot, Rectangle work, Palette p)
        {
            string newTitle = Json.Str(row, "title"), newArtist = Json.Str(row, "artist"), app = Json.Str(row, "app");
            bool nowPlaying = Json.Str(row, "status") == "playing";
            var can = Json.Obj(row, "can");
            title = newTitle.Length > 0 ? newTitle : (app.Length > 0 ? app : "Something");
            artist = newTitle.Length > 0 ? (newArtist.Length > 0 ? newArtist : app) : "";
            playing = nowPlaying;
            control = controls;
            pal = p;
            this.art = art;

            string spoken = (playing ? "Now playing: " : "Paused: ") + LineFor(newTitle, newArtist, app).Substring(2);
            if (AccessibleName != spoken) AccessibleName = spoken;
            toggle.AccessibleName = playing ? "Pause" : "Play";
            prev.Enabled = controls && Json.Bool(can, "previous");
            next.Enabled = controls && Json.Bool(can, "next");
            toggle.Enabled = controls && Json.Bool(can, playing ? "pause" : "play");
            prev.Visible = toggle.Visible = next.Visible = controls;
            int total = 3 * Ui.Px(ButtonW);
            int bx = TextX() + (TextW() - total) / 2, by = Ui.Px(CardH - Pad - ButtonH);
            prev.SetBounds(bx, by, Ui.Px(ButtonW), Ui.Px(ButtonH));
            toggle.SetBounds(bx + Ui.Px(ButtonW), by, Ui.Px(ButtonW), Ui.Px(ButtonH));
            next.SetBounds(bx + 2 * Ui.Px(ButtonW), by, Ui.Px(ButtonW), Ui.Px(ButtonH));

            var size = SizeOnScreen();
            Rectangle where;
            bool raised;
            if (!Where(bot, work, size, TopStrip(), clawTop, out where, out raised))
            {
                Hide();
                return false;
            }
            Raised = raised;
            // Coming up or going: lower by its own height (and the gap), behind the line at the crab's top.
            var placed = where;
            bool sliding = raised && slides;
            if (sliding && slide > 0) placed.Y += (int)Math.Round(slide * (where.Height + Ui.Px(Gap)));
            clipLine = sliding ? (raised && clawTop.HasValue ? clawTop.Value : bot.Top) : int.MaxValue;
            // The part that shows after the move: when it gets smaller (going down behind the crab) the window is cut first and moved
            // after, so that it never shows more than it should for any part of a frame; when it grows, moved first.
            int visibleAfter = clipLine == int.MaxValue ? placed.Height : Math.Max(0, Math.Min(placed.Height, clipLine - placed.Y));
            if (visibleAfter < clipped) ApplyClip(visibleAfter);
            if (Bounds != placed) Bounds = placed;
            ApplyClip(VisibleHeight());
            Fade(sliding ? 1.0 : fade);

            string key = title + "|" + artist + "|" + playing + "|" + controls + "|" + prev.Enabled + toggle.Enabled + next.Enabled + "|"
                + p.Card.ToArgb() + p.Fg.ToArgb() + p.Accent.ToArgb() + "|" + (art == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(art));
            if (key != drawn)
            {
                drawn = key;
                Invalidate(true);
            }
            if (!Visible)
            {
                IntPtr front = Native.GetForegroundWindow();
                base.Show();
                if (front != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(front);
            }
            return true;
        }

        /// <summary>Cuts the window at the clip line: only the card's outline above it is drawn (and clicked).</summary>
        void ApplyClip(int visible)
        {
            if (shape == null) return;
            if (visible == clipped) return;
            clipped = visible;
            var next = shape.Clone();
            if (visible <= 0) next.MakeEmpty();
            else if (visible < Height) next.Intersect(new Rectangle(0, 0, Width, visible));
            var old = Region;
            Region = next;
            if (old != null) old.Dispose();
        }

        /// <summary>The strip at the top of the main screen where the access badge, the listening mark and the live ring show.</summary>
        public static Rectangle TopStrip()
        {
            var primary = Screen.PrimaryScreen.WorkingArea;
            return new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
        }

        /// <summary>
        /// Where the card of `size` goes for the crab `bot`: above it and centred, sideways only as far as the screen needs; else beside it
        /// (right, then left), level with it; else nowhere. The card never overlaps the crab.
        /// </summary>
        public static bool Where(Rectangle bot, Rectangle work, Size size, Rectangle strip, out Rectangle where, out bool raised)
        {
            return Where(bot, work, size, strip, null, out where, out raised);
        }

        /// <summary>The same, with the card's lower edge on `rest` (a screen y, at or above the crab's top) instead of a gap over the crab.</summary>
        public static bool Where(Rectangle bot, Rectangle work, Size size, Rectangle strip, int? rest, out Rectangle where, out bool raised)
        {
            int gap = Ui.Px(Gap);
            int left = Math.Max(work.Left, Math.Min(bot.Left + (bot.Width - size.Width) / 2, work.Right - size.Width));
            int bottom = rest.HasValue ? Math.Min(rest.Value, bot.Top) : bot.Top - gap;
            var above = new Rectangle(left, bottom - size.Height, size.Width, size.Height);
            // The strip at the top of the main screen is kept clear: a card that would reach into it goes beside the crab.
            if (above.Top >= work.Top && size.Width <= work.Width && !above.IntersectsWith(strip))
            {
                where = above;
                raised = true;
                return true;
            }
            int top = Math.Max(work.Top, Math.Min(bot.Top + (bot.Height - size.Height) / 2, work.Bottom - size.Height));
            var right = new Rectangle(bot.Right + gap, top, size.Width, size.Height);
            var leftSide = new Rectangle(bot.Left - gap - size.Width, top, size.Width, size.Height);
            // Beside the crab too, never in the strip: moved down to its lower edge.
            if (right.IntersectsWith(strip)) right.Y = strip.Bottom;
            if (leftSide.IntersectsWith(strip)) leftSide.Y = strip.Bottom;
            raised = false;
            if (work.Contains(right)) { where = right; return true; }
            if (work.Contains(leftSide)) { where = leftSide; return true; }
            where = Rectangle.Empty;
            return false;
        }

        /// <summary>Takes the card away (the picture it was given is no longer drawn).</summary>
        public new void Hide()
        {
            art = null;
            drawn = null;
            if (Visible) base.Hide();
        }

        /// <summary>How see-through the card is, 0 to 1 (it fades in as it comes up and out as it goes).</summary>
        public void Fade(double amount)
        {
            double v = Math.Max(0.0, Math.Min(1.0, amount));
            if (Math.Abs(Opacity - v) > 0.01) Opacity = v;
        }

        void Press(string action)
        {
            var handler = Pressed;
            if (handler != null) handler(action);
        }

        // ---- drawing ----

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int sh = Ui.Px(Ui.ShadowButton);
            using (var clear = new SolidBrush(pal.Bg)) g.FillRectangle(clear, ClientRectangle);
            var card = new Rectangle(0, 0, Width - sh, Height - sh);
            Shapes.Card(g, card, pal, null, Ui.ShadowButton);

            var picture = ArtRect();
            DrawArt(g, picture);

            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, title, titleFont, TitleRect(), pal.Fg, flags);
            if (artist.Length > 0) TextRenderer.DrawText(g, artist, artistFont, ArtistRect(), pal.Ink2, flags);
        }

        void DrawArt(Graphics g, Rectangle r)
        {
            int line = Ui.Px(Ui.Outline);
            using (var fill = new SolidBrush(pal.Soft)) g.FillRectangle(fill, r);
            if (art != null)
            {
                try
                {
                    // The whole picture, kept in proportion, in the middle of the square.
                    float scale = Math.Min((float)r.Width / art.Width, (float)r.Height / art.Height);
                    int w = Math.Max(1, (int)Math.Round(art.Width * scale)), h = Math.Max(1, (int)Math.Round(art.Height * scale));
                    var keep = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(art, new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
                    g.InterpolationMode = keep;
                }
                catch (Exception)
                {
                    DrawNote(g, r);
                }
            }
            else DrawNote(g, r);
            Shapes.Frame(g, r, pal.Fg, line);
        }

        /// <summary>The placeholder: a musical note as a shape (no font needed), in the ink of the look.</summary>
        void DrawNote(Graphics g, Rectangle r)
        {
            float u = r.Width / 8f;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(pal.Ink3))
            {
                var head = new RectangleF(cx - 2.2f * u, cy + 0.9f * u, 2.6f * u, 1.9f * u);
                g.FillEllipse(b, head);
                float stemW = Math.Max(2f, 0.55f * u);
                float stemX = head.Right - stemW;
                g.FillRectangle(b, stemX, cy - 2.6f * u, stemW, 3.7f * u);
                g.FillPolygon(b, new[]
                {
                    new PointF(stemX + stemW, cy - 2.6f * u), new PointF(stemX + stemW + 2.2f * u, cy - 0.9f * u),
                    new PointF(stemX + stemW + 1.9f * u, cy + 0.2f * u), new PointF(stemX + stemW, cy - 1.3f * u)
                });
            }
            g.SmoothingMode = keep;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Only the card and its shadow are drawn: the corners outside them show what is behind.
            int sh = Ui.ShadowButton;
            var old = shape;
            shape = Shapes.CardRegion(new Rectangle(0, 0, Math.Max(1, Width - Ui.Px(sh)), Math.Max(1, Height - Ui.Px(sh))), sh);
            if (old != null) old.Dispose();
            clipped = -1;
            ApplyClip(VisibleHeight());
            Invalidate();
        }

        /// <summary>One of the three buttons, drawn as a shape (no font needed): bars and triangles in the ink of the look.</summary>
        class GlyphButton : Control
        {
            readonly MusicCard owner;
            readonly string action;
            bool hover;

            public GlyphButton(MusicCard owner, string action)
            {
                this.owner = owner;
                this.action = action;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                Cursor = Cursors.Hand;
                AccessibleRole = AccessibleRole.PushButton;
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button == MouseButtons.Left && Enabled) owner.Press(action);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var p = owner.pal;
                using (var b = new SolidBrush(hover && Enabled ? p.Soft : p.Card)) g.FillRectangle(b, ClientRectangle);
                Color ink = Enabled ? p.Fg : p.Ink3;
                int u = Math.Max(2, Math.Min(Width, Height) / 4);   // the glyph's unit
                int cx = Width / 2, cy = Height / 2;
                var keep = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(ink))
                {
                    if (action == "playpause")
                    {
                        if (owner.playing)
                        {
                            int bar = Math.Max(2, u * 2 / 3), gap = Math.Max(2, u / 2);
                            g.FillRectangle(b, cx - gap / 2 - bar, cy - u, bar, 2 * u);
                            g.FillRectangle(b, cx + gap - gap / 2, cy - u, bar, 2 * u);
                        }
                        else g.FillPolygon(b, new[] { new Point(cx - u + u / 4, cy - u), new Point(cx - u + u / 4, cy + u), new Point(cx + u + u / 4, cy) });
                    }
                    else if (action == "previous")
                    {
                        int bar = Math.Max(2, u / 2);
                        g.FillRectangle(b, cx - u - bar / 2, cy - u, bar, 2 * u);
                        g.FillPolygon(b, new[] { new Point(cx + u, cy - u), new Point(cx + u, cy + u), new Point(cx - u + bar / 2, cy) });
                    }
                    else
                    {
                        int bar = Math.Max(2, u / 2);
                        g.FillRectangle(b, cx + u - bar / 2, cy - u, bar, 2 * u);
                        g.FillPolygon(b, new[] { new Point(cx - u, cy - u), new Point(cx - u, cy + u), new Point(cx + u - bar / 2, cy) });
                    }
                }
                g.SmoothingMode = keep;
            }
        }
    }
}
