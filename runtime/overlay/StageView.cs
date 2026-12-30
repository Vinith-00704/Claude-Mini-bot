// A small make-believe desktop in Customize, where a move can be watched before it plays for real: a dark ground, one
// outlined window and a taskbar strip. The same move player runs it, over a stage whose places are on this picture;
// nothing on the real desktop is read or touched.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MiniBot
{
    public class StageView : Control
    {
        /// <summary>The places of the small desktop, in this control's pixels.</summary>
        class MockStage : IStage
        {
            public Rectangle Area, Window, Bar;
            public Point HomeAt;
            public Func<Point> Mouse, Now;
            readonly Random random = new Random();

            public Point Home { get { return HomeAt; } }
            public Point Pointer { get { return Mouse(); } }

            public Point? Find(string place, Size bot, out IntPtr standingOn)
            {
                standingOn = IntPtr.Zero;
                switch (place)
                {
                    case "home":
                        return HomeAt;
                    case "taskbar":
                        return new Point(random.Next(Math.Max(1, Area.Width - bot.Width)), Bar.Top - bot.Height);
                    case "window-top":
                        {
                            int to = Window.Right - Ui.Px(30) - bot.Width;
                            if (to < Window.Left) return null;
                            standingOn = new IntPtr(1);
                            return new Point(Window.Left + random.Next(to - Window.Left + 1), Window.Top - bot.Height);
                        }
                    case "screen-edge":
                        {
                            int y = Math.Max(Area.Top - bot.Height / 2, Math.Min(Now().Y, Bar.Top - bot.Height));
                            return new Point(random.Next(2) == 0 ? -bot.Width / 2 : Area.Width - bot.Width / 2, y);
                        }
                    case "cursor":
                        {
                            var p = Mouse();
                            if (!Area.Contains(p)) p = new Point(Area.Width / 2, Area.Height / 2);
                            int x = p.X + Ui.Px(40) + bot.Width <= Area.Width ? p.X + Ui.Px(40) : p.X - Ui.Px(40) - bot.Width;
                            return new Point(x, Math.Min(p.Y - bot.Height / 2, Bar.Top - bot.Height));
                        }
                }
                return null;
            }

            public Point? Follow(IntPtr standingOn, Point now) { return now; }
            public bool StillThere(IntPtr standingOn) { return true; }
            public bool Clear(Rectangle r, IntPtr standingOn) { return true; }
            public bool StillClear(Rectangle r, IntPtr standingOn, bool inWorkArea, out bool canFall) { canFall = true; return true; }
            public bool InTheWay(Rectangle r, IntPtr standingOn) { return false; }
        }

        public Palette Colors = Ui.PaletteFor("dark", "claude");
        readonly MockStage stage = new MockStage();
        readonly MovePlayer player;
        readonly Timer timer = new Timer { Interval = 40 };
        readonly DateTime started = DateTime.UtcNow;
        readonly Font font = Ui.Sans(8f);
        Look look;
        MoveDef showing;
        int u = 2;

        public StageView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Animation;
            AccessibleName = "Stage";
            AccessibleDescription = "Press a move's Play to watch it here.";
            stage.Mouse = delegate { return PointToClient(Cursor.Position); };
            stage.Now = delegate { return player.Location ?? stage.HomeAt; };
            player = new MovePlayer(stage) { WaitAtStart = false };
            timer.Tick += delegate
            {
                if (!Visible || showing == null) return;
                player.Tick(DateTime.UtcNow, Context(), null);
                Invalidate();
            };
            Disposed += delegate { timer.Stop(); timer.Dispose(); font.Dispose(); };
        }

        PlayContext Context()
        {
            return new PlayContext { Wanted = Tier.Idle, IsClawd = look == null || !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom") };
        }

        /// <summary>Plays a move here, once and then again, in the look of the bot on the screen. A `say` holding {n} is left out.</summary>
        public void Play(MoveDef move, Look of) { Play(move, of, null); }

        /// <summary>The same, with the PC's real reading for {n} (null leaves those words out).</summary>
        public void Play(MoveDef move, Look of, int? reading)
        {
            if (move == null) return;
            look = new Look
            {
                Avatar = of.Avatar, Skin = of.Skin, Accent = of.Accent, Sprite = of.Sprite, Worn = of.Worn, Name = of.Name,
                Idle = "subtle", Size = "small"
            };
            showing = move;
            PlaceThings();
            player.Preview(move, reading);
            AccessibleName = "Stage: " + move.Name;
            AccessibleDescription = "Playing " + move.Name + ".";
            timer.Start();
            Invalidate();
        }

        public void Stop()
        {
            showing = null;
            timer.Stop();
            player.GoHomeNow();
            AccessibleName = "Stage";
            AccessibleDescription = "Press a move's Play to watch it here.";
            Invalidate();
        }

        /// <summary>Which move it plays now, or null.</summary>
        public MoveDef Showing { get { return showing; } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PlaceThings();
        }

        void PlaceThings()
        {
            u = Math.Max(2, Ui.Px(2));
            int barH = Math.Max(Ui.Px(18), 5 * u);
            stage.Area = new Rectangle(0, 0, Width, Height);
            stage.Bar = new Rectangle(0, Height - barH, Width, barH);
            int top = Math.Max(Ui.Px(10) + 16 * u, (int)(Height * 0.42f));
            stage.Window = new Rectangle((int)(Width * 0.34f), top, (int)(Width * 0.42f), Math.Max(Ui.Px(20), stage.Bar.Top - top - Ui.Px(10)));
            // Home: the upper-left, where a bot in its corner would be.
            stage.HomeAt = new Point(Ui.Px(12), Ui.Px(8) - Painter.HeadroomRows * u);
            player.Bot = new Size((24 + 2 * Painter.SideCells) * u, (Painter.HeadroomRows + 15) * u);
            player.Cell = u;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Colors.Bg);
            // The ground: a faint grid of dots, as the look's desktop.
            using (var dot = new SolidBrush(Colors.Dots))
                for (int y = Ui.Px(8); y < stage.Bar.Top; y += Ui.Px(16))
                    for (int x = Ui.Px(8); x < Width; x += Ui.Px(16))
                        g.FillRectangle(dot, x, y, Math.Max(1, Ui.Px(2)), Math.Max(1, Ui.Px(2)));
            int line = Ui.Px(Ui.Outline);
            // One window: a title strip with its caption buttons on the right.
            var w = stage.Window;
            using (var card = new SolidBrush(Colors.Card)) g.FillRectangle(card, w);
            using (var bar = new SolidBrush(Colors.CardBar)) g.FillRectangle(bar, w.X, w.Y, w.Width, Ui.Px(14));
            int box = Ui.Px(6);
            for (int i = 0; i < 3; i++)
                Shapes.Frame(g, new Rectangle(w.Right - Ui.Px(10) - (i + 1) * (box + Ui.Px(4)), w.Y + Ui.Px(4), box, box), Colors.Ink3, Math.Max(1, Ui.Px(1)));
            Shapes.Frame(g, w, Colors.Fg, line);
            // The taskbar.
            using (var bar = new SolidBrush(Colors.CardBar)) g.FillRectangle(bar, stage.Bar);
            using (var ink = new SolidBrush(Colors.Fg)) g.FillRectangle(ink, 0, stage.Bar.Top, Width, line);

            if (look == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            look.Override = player.Pose;
            var at = player.Location ?? stage.HomeAt;
            float x0 = at.X + Painter.SideCells * u, y0 = at.Y + Painter.HeadroomRows * u;
            Painter.DrawCharacter(g, x0, y0, 24 * u, look, "idle", false, (DateTime.UtcNow - started).TotalSeconds);

            string words = player.Saying;
            if (!string.IsNullOrEmpty(words))
            {
                var size = TextRenderer.MeasureText(words, font);
                int pad = Ui.Px(6);
                var r = new Rectangle((int)x0, (int)y0 - size.Height - 2 * pad - Ui.Px(4), size.Width + 2 * pad, size.Height + 2 * pad);
                if (r.Top < 0) r.Y = (int)y0 + 16 * u + Ui.Px(4);
                r.X = Math.Max(0, Math.Min(r.X, Width - r.Width - Ui.Px(4)));
                Shapes.Card(g, r, Colors, null, 2);
                TextRenderer.DrawText(g, words, font, r, Colors.Fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }
}
