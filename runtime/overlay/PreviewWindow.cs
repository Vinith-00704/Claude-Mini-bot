// The preview of something designed from the person's words, shown with the question "Use it?": a bot, a move it is to
// learn, or an add-on for the crab.
//
// A bot is shown exactly as it would float on the screen, at its own size and with its name, and beside that every
// state it can be in (resting, listening, thinking, working, done, a problem), each one moving as it will. A move plays
// again and again on a small make-believe desktop (the same stage as in Customize), with when it plays in plain words
// under it. An add-on is shown on the crab, at its real size and in all six states.
//
// It only shows. Nothing about the person's bots changes while this is up, and it has no buttons: only their answer in
// the panel makes the design real. The names and words in it were written by Claude, so they are drawn as plain text.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MiniBot
{
    public class PreviewWindow : NoActivateForm
    {
        enum Mode { Bot, Move, Addon }

        static readonly string[] Labels = { "Resting", "Listening", "Thinking", "Working", "Done", "A problem" };
        static readonly string[] Phases = { "idle", "idle", "thinking", "working", "completed", "error" };
        const string Hint = "Nothing has changed yet. Answer in the bot's panel.";

        readonly Timer frame = new Timer();
        readonly DateTime opened = DateTime.UtcNow;
        readonly StageView stage = new StageView { Visible = false };
        Look look = new Look();
        Palette pal = Ui.PaletteFor("dark", "claude");
        string heading = "";
        Mode mode = Mode.Bot;
        MoveDef move;
        string when = "";

        /// <summary>The PC's real number for a trigger now, or null (set by the bot): a move's {n} shows it, or is left out.</summary>
        public Func<string, int?> ReadingFor;

        public PreviewWindow()
        {
            Text = "Mini Bot preview";
            AccessibleName = "Preview of the new bot";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            frame.Interval = 50;
            frame.Tick += delegate { if (Visible) Invalidate(); };
            Controls.Add(stage);
            Disposed += delegate { frame.Dispose(); };
        }

        int CellBody { get { return 24 * Math.Max(2, Ui.Px(60) / 24); } }
        int Margin_ { get { return Ui.Px(16); } }
        int TitleH { get { return Shapes.TitleHeight(); } }
        int HintH { get { return Ui.Px(24); } }
        int LabelH { get { return Ui.Px(18); } }

        Size CellSize()
        {
            int s = CellBody;
            var small = new Look { Avatar = look.Avatar, Sprite = look.Sprite };
            return new Size(s + Ui.Px(28), (int)(s * 0.36f) + Math.Max(s, Painter.ArtHeight(small, s)) + LabelH + Ui.Px(8));
        }

        /// <summary>The bot to show, and the colours of its panel. A designed bot is shown as it was designed: it wears nothing.</summary>
        public void SetBot(Look bot, Palette palette, string name)
        {
            bot.Worn = new List<Addon>();
            Present(Mode.Bot, bot, palette, name, null);
            AccessibleName = "Preview of the new bot";
            AccessibleDescription = name;
        }

        /// <summary>A move the bot is to learn: the bot as it is, and the move playing in a loop on the small desktop.</summary>
        public void SetMove(Look bot, MoveDef shown, Palette palette, string name)
        {
            Present(Mode.Move, bot, palette, name, shown);
            AccessibleName = "Preview of the new move";
            AccessibleDescription = name + ", " + when;
        }

        /// <summary>An add-on: the bot wearing it (the art it is given already has it on), at its own size and in every state.</summary>
        public void SetAddon(Look botWearingIt, Palette palette, string name)
        {
            Present(Mode.Addon, botWearingIt, palette, name, null);
            AccessibleName = "Preview of the new add-on";
            AccessibleDescription = name;
        }

        void Present(Mode kind, Look bot, Palette palette, string name, MoveDef shown)
        {
            mode = kind;
            look = bot;
            if (look.Worn == null) look.Worn = new List<Addon>();
            move = shown;
            when = shown != null ? "Plays " + CustomizeWindow.WhenWords(shown.Trigger) + "." : "";
            pal = palette;
            heading = "Preview · " + name;
            BackColor = pal.Card;
            var actual = Painter.WindowSize(look);
            var cell = CellSize();
            int m = Margin_;
            int gridW = 3 * cell.Width, gridH = 2 * cell.Height;
            int bodyH = Math.Max(actual.Height, gridH);
            // One card of the look, square, with its hard shadow outside it: the window is the card and the shadow.
            var card = new Size(m + actual.Width + m + gridW + m, TitleH + m + bodyH + HintH + m);
            var size = new Size(card.Width + Ui.Px(Ui.ShadowCard), card.Height + Ui.Px(Ui.ShadowCard));
            if (Size != size)
            {
                Size = size;
                Region = Shapes.CardRegion(new Rectangle(Point.Empty, card), Ui.ShadowCard);
            }
            if (move != null)
            {
                // The stage takes the place of the six states; the line under it says when the move plays.
                stage.Colors = pal;
                stage.BackColor = pal.Bg;
                stage.SetBounds(m + actual.Width + m, TitleH + m, gridW, gridH - LabelH - Ui.Px(8));
                stage.Visible = true;
                PlayMove();
            }
            else
            {
                stage.Stop();
                stage.Visible = false;
            }
            frame.Start();
            Invalidate();
        }

        void PlayMove()
        {
            if (move == null) return;
            // A reaction's {n} is the PC's real number for its trigger when there is one; with none, those words are left out.
            int? reading = ReadingFor != null ? ReadingFor(move.Trigger) : null;
            stage.Play(move, look, reading);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // Hidden, it costs nothing; shown again (the same question still open), the move starts over.
            if (!Visible)
            {
                frame.Stop();
                stage.Stop();
            }
            else
            {
                frame.Start();
                if (mode == Mode.Move) PlayMove();
            }
        }

        /// <summary>
        /// Beside what has to stay in view (the panel with its answer buttons, and the bot), on whichever side has
        /// room: right, left, above, below. It is always whole on the screen, and covers the bot only if there is no room at all.
        /// </summary>
        public void PlaceBeside(Rectangle keepClear, Rectangle work)
        {
            int gap = Ui.Px(10);
            int minX = work.Left + gap, maxX = work.Right - gap - Width, minY = work.Top + gap, maxY = work.Bottom - gap - Height;
            int alongY = Math.Max(minY, Math.Min(keepClear.Top, maxY)), alongX = Math.Max(minX, Math.Min(keepClear.Left, maxX));
            var spots = new[]
            {
                new Point(keepClear.Right + gap, alongY), new Point(keepClear.Left - gap - Width, alongY),
                new Point(alongX, keepClear.Top - gap - Height), new Point(alongX, keepClear.Bottom + gap),
            };
            Point chosen = new Point(Math.Max(minX, Math.Min(keepClear.Right + gap, maxX)), alongY);
            foreach (var spot in spots)
            {
                if (spot.X < minX || spot.X > maxX || spot.Y < minY || spot.Y > maxY) continue;
                chosen = spot;
                break;
            }
            if (Location != chosen) Location = chosen;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(pal.Card);
            double t = (DateTime.UtcNow - opened).TotalSeconds;
            int m = Margin_;
            int shadow = Ui.Px(Ui.ShadowCard);
            var cardRect = new Rectangle(0, 0, Width - shadow, Height - shadow);
            Shapes.Card(g, cardRect, pal, heading);

            // As it would float on the screen: its own size, its name under it.
            var actual = Painter.WindowSize(look);
            var cell = CellSize();
            int bodyTop = TitleH + m;
            int bodyH = Math.Max(actual.Height, 2 * cell.Height);
            using (var bmp = Painter.RenderWindow(look, "idle", false, t, true))
                g.DrawImageUnscaled(bmp, m, bodyTop + (bodyH - actual.Height) / 2);

            int gridX = m + actual.Width + m;
            if (mode == Mode.Move)
            {
                // The stage draws itself; under it, when the move plays.
                Shapes.Frame(g, Rectangle.Inflate(stage.Bounds, Ui.Px(Ui.Outline), Ui.Px(Ui.Outline)), pal.Fg, Ui.Px(Ui.Outline));
                using (var font = Ui.Mono(8.5f))
                    TextRenderer.DrawText(g, when, font, new Rectangle(gridX, stage.Bottom + Ui.Px(6), 3 * cell.Width, LabelH), pal.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                // Every state, each moving as it will, each in a small card of its own.
                int s = CellBody;
                int lift = Ui.Px(Ui.ShadowButton);
                using (var font = Ui.Mono(8f))
                using (var muted = new SolidBrush(pal.Muted))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    for (int i = 0; i < Labels.Length; i++)
                    {
                        int cx = gridX + (i % 3) * cell.Width, cy = bodyTop + (i / 3) * cell.Height;
                        var box = new Rectangle(cx + Ui.Px(3), cy + Ui.Px(3), cell.Width - Ui.Px(6) - lift, cell.Height - Ui.Px(6) - lift);
                        Shapes.Card(g, box, pal, null, Ui.ShadowButton);
                        var state = g.Save();
                        Painter.DrawCharacter(g, cx + (cell.Width - lift - s) / 2f, cy + s * 0.36f, s, look, Phases[i], i == 1, t);
                        g.Restore(state);
                        g.DrawString(Labels[i], font, muted, new RectangleF(cx, cy + cell.Height - LabelH - Ui.Px(6) - lift, cell.Width - lift, LabelH), format);
                    }
                }
            }

            using (var font = Ui.Mono(8.5f))
            using (var muted = new SolidBrush(pal.Muted))
                g.DrawString(Hint, font, muted, new RectangleF(m, cardRect.Bottom - m - HintH + Ui.Px(6), cardRect.Width - 2 * m, HintH));
        }
    }
}
