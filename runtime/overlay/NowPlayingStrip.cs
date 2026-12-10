// The small "now playing" line beside the bot: `♪ Title – Artist`, cut to one line, with previous, play or pause, and next buttons
// while Mini may control the music. It is shown only while Show what's playing is on and something plays on this PC: its buttons
// control the PC, so a player on the phone (a row with `device` "phone" in `music.now`) is never picked for it; the phone's rows are
// for the Music page's line and the hub's tile.
//
// It sits under the bot, else above it, else to one side: never over the bot itself (its listening mark), the strip at the top of
// the main screen (the access badge and the listening mark), the edges of a screen (computer control's frame) or anything else it
// is told to keep clear of. It never takes the keyboard or the front. It is kept out of every screen capture, so a song title can
// never be in a picture Claude is given: titles are only ever on the owner's own screen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>What the line says and which buttons it has.</summary>
    public class NowPlayingLine
    {
        public string Title = "", Artist = "", App = "";
        public bool Playing;
        /// <summary>The buttons show only while Let Mini control music is on.</summary>
        public bool Control;
        public bool CanPrevious, CanToggle, CanNext;
    }

    public class NowPlayingStrip : NoActivateForm
    {
        /// <summary>A button was pressed: "previous", "toggle" (play or pause, by what is showing) or "next".</summary>
        public event Action<string> Pressed;

        const int MaxTextPx = 300;   // at 100%: a longer line is cut with an ellipsis

        readonly Font font = Ui.Sans(9f);
        readonly GlyphButton prev, toggle, next;
        Palette pal = Ui.PaletteFor("dark", "claude");
        string line = "";
        bool playing, control;
        string drawn;

        public NowPlayingStrip()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            DoubleBuffered = true;
            Text = "Now playing";
            AccessibleName = "Now playing";
            prev = new GlyphButton(this, "previous") { AccessibleName = "Previous song" };
            toggle = new GlyphButton(this, "toggle") { AccessibleName = "Pause" };
            next = new GlyphButton(this, "next") { AccessibleName = "Next song" };
            Controls.AddRange(new Control[] { prev, toggle, next });
            Disposed += delegate { font.Dispose(); };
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

        /// <summary>The words as drawn: a note, the title (the player's name when it gave none) and the artist.</summary>
        public static string LineFor(NowPlayingLine now)
        {
            string title = now.Title ?? "", artist = now.Artist ?? "";
            string main = title.Length > 0 ? title : (now.App ?? "");
            if (main.Length == 0) main = "Something";
            return "♪ " + main + (title.Length > 0 && artist.Length > 0 ? " – " + artist : "");
        }

        /// <summary>
        /// The PC's player the line is about, from the state's `music.now`: the one Windows calls current if it plays, else any that plays;
        /// with `includePaused`, else the current one that is paused, else the first that is not stopped. Null when there is none.
        /// The phone's rows are never taken (a row with no `device`, from an older runtime, is the PC's).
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

        /// <summary>The button the strip would draw for `action`, for a check without a screen.</summary>
        public Control ButtonFor(string action)
        {
            return action == "previous" ? prev : action == "next" ? next : toggle;
        }

        /// <summary>
        /// Shows `now` beside the bot's window `bot`, clear of `avoid` (and of the bot, the top strip and the screen's edges).
        /// Where nothing leaves room it is not shown.
        /// </summary>
        public void Place(NowPlayingLine now, Rectangle bot, Rectangle[] avoid, Palette p)
        {
            string words = LineFor(now);
            playing = now.Playing;
            control = now.Control;
            pal = p;
            int sh = Ui.Px(Ui.ShadowButton), gap = Ui.Px(4), pad = Ui.Px(10), bw = Ui.Px(26);
            int textW = Math.Min(Ui.Px(MaxTextPx), TextRenderer.MeasureText(words, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Ui.Px(2));
            int h = Ui.Px(26) + sh;
            int w = pad + textW + (control ? Ui.Px(6) + 3 * bw : 0) + pad - (control ? Ui.Px(4) : 0) + sh;

            string name = now.Playing ? "Now playing: " : "Paused: ";
            string spoken = name + words.Substring(2);
            if (AccessibleName != spoken) AccessibleName = spoken;
            toggle.AccessibleName = playing ? "Pause" : "Play";
            prev.Enabled = control && now.CanPrevious;
            next.Enabled = control && now.CanNext;
            toggle.Enabled = control && now.CanToggle;
            prev.Visible = toggle.Visible = next.Visible = control;
            int by = Ui.Px(2), bh = Ui.Px(26) - Ui.Px(4);
            int bx = pad + textW + Ui.Px(6);
            prev.SetBounds(bx, by, bw, bh);
            toggle.SetBounds(bx + bw, by, bw, bh);
            next.SetBounds(bx + 2 * bw, by, bw, bh);

            var screen = Screen.FromRectangle(bot);
            // Inside the work area and well inside the screen's edges, where computer control draws its frame.
            var safe = Rectangle.Intersect(screen.WorkingArea, Rectangle.Inflate(screen.Bounds, -Ui.Px(10), -Ui.Px(10)));
            var primary = Screen.PrimaryScreen.WorkingArea;
            var keep = new List<Rectangle>(avoid ?? new Rectangle[0]);
            keep.Add(bot);
            keep.Add(new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32)));

            int cx = Math.Max(safe.Left, Math.Min(bot.Left + (bot.Width - w) / 2, safe.Right - w));
            int cy = Math.Max(safe.Top, Math.Min(bot.Top + (bot.Height - h) / 2, safe.Bottom - h));
            var tries = new[]
            {
                new Rectangle(cx, bot.Bottom + gap, w, h),
                new Rectangle(cx, bot.Top - gap - h, w, h),
                new Rectangle(bot.Left - gap - w, cy, w, h),
                new Rectangle(bot.Right + gap, cy, w, h)
            };
            Rectangle where = Rectangle.Empty;
            foreach (var t in tries)
            {
                if (!safe.Contains(t)) continue;
                bool clear = true;
                foreach (var k in keep) if (!k.IsEmpty && k.IntersectsWith(t)) { clear = false; break; }
                if (clear) { where = t; break; }
            }
            if (where.IsEmpty) { Clear(); return; }

            if (Bounds != where) Bounds = where;
            string key = words + "|" + playing + "|" + control + "|" + prev.Enabled + toggle.Enabled + next.Enabled + "|" + p.Card.ToArgb() + p.Fg.ToArgb() + p.Accent.ToArgb() + "|" + textW;
            if (key != drawn)
            {
                drawn = key;
                line = words;
                Invalidate(true);
            }
            if (!Visible)
            {
                IntPtr front = Native.GetForegroundWindow();
                Show();
                if (front != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(front);
            }
        }

        public void Clear()
        {
            if (Visible) Hide();
        }

        void Press(string action)
        {
            var handler = Pressed;
            if (handler != null) handler(action);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int sh = Ui.Px(Ui.ShadowButton);
            using (var clear = new SolidBrush(pal.Bg)) g.FillRectangle(clear, ClientRectangle);
            var card = new Rectangle(0, 0, Width - sh, Height - sh);
            Shapes.Card(g, card, pal, null, Ui.ShadowButton);
            int pad = Ui.Px(10);
            int right = control ? prev.Left : card.Right - pad;
            var words = new Rectangle(pad, card.Y, Math.Max(1, right - pad), card.Height);
            TextRenderer.DrawText(g, line, font, words, playing ? pal.Fg : pal.Ink2,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Only the card and its shadow are drawn: the corners outside them show what is behind.
            int sh = Ui.ShadowButton;
            var old = Region;
            Region = Shapes.CardRegion(new Rectangle(0, 0, Math.Max(1, Width - Ui.Px(sh)), Math.Max(1, Height - Ui.Px(sh))), sh);
            if (old != null) old.Dispose();
            Invalidate();
        }

        /// <summary>One of the three buttons, drawn as a shape (no font needed): bars and triangles in the ink of the look.</summary>
        class GlyphButton : Control
        {
            readonly NowPlayingStrip owner;
            readonly string action;
            bool hover;

            public GlyphButton(NowPlayingStrip owner, string action)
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
                    if (action == "toggle")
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
