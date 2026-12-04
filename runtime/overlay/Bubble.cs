// The small bubble of plain text a move can show beside Mini ("Battery at 18%"): a card of the look above the bot, or
// below it when there is no room above, and never over the strip at the top of the main screen where the access badge
// and the listening mark show. It takes no clicks and never the keyboard.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MiniBot
{
    public class Bubble : NoActivateForm
    {
        string text = "";
        Palette colors = Ui.PaletteFor("dark", "claude");
        readonly Font font = Ui.Sans(9f);

        public Bubble()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            // Layered (nearly opaque) so that, with WS_EX_TRANSPARENT, the pointer goes through it to what is under it.
            Opacity = 0.97;
            DoubleBuffered = true;
            Disposed += delegate { font.Dispose(); };
            // Kept out of every screen capture (a look at the screen, a picture of a window): its words may hold a
            // reading of the PC, which never goes to Claude.
            HandleCreated += delegate { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x8 /* WS_EX_TOPMOST */ | 0x20 /* WS_EX_TRANSPARENT: clicks go through */;
                return p;
            }
        }

        /// <summary>Shows `text` beside the bot, whose art is `bot` on the screen.</summary>
        public void Say(string words, Rectangle bot, Palette p)
        {
            words = words ?? "";
            bool changed = words != text || p.Bg != colors.Bg || p.Fg != colors.Fg;
            text = words;
            colors = p;
            int pad = Ui.Px(10), sh = Ui.Px(Ui.ShadowCard);
            var measured = TextRenderer.MeasureText(text, font, new Size(Ui.Px(260), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var size = new Size(measured.Width + 2 * pad + sh, measured.Height + 2 * pad - Ui.Px(2) + sh);

            var work = Screen.FromRectangle(bot).WorkingArea;
            var primary = Screen.PrimaryScreen.WorkingArea;
            var strip = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            int gap = Ui.Px(6);
            int x = Math.Max(work.Left, Math.Min(bot.Left + (bot.Width - size.Width) / 2, work.Right - size.Width));
            var above = new Rectangle(x, bot.Top - gap - size.Height, size.Width, size.Height);
            var below = new Rectangle(x, bot.Bottom + gap, size.Width, size.Height);
            var where = above.Top >= work.Top && !above.IntersectsWith(strip) ? above : below;
            if (where.Bottom > work.Bottom) where.Y = Math.Max(work.Top, work.Bottom - size.Height);
            if (where.IntersectsWith(strip)) where.Y = strip.Bottom;

            if (Bounds != where) Bounds = where;
            if (changed) Invalidate();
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
            text = "";
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int sh = Ui.Px(Ui.ShadowCard);
            using (var clear = new SolidBrush(colors.Bg)) g.FillRectangle(clear, ClientRectangle);
            var card = new Rectangle(0, 0, Width - sh, Height - sh);
            Shapes.Card(g, card, colors, null);
            int pad = Ui.Px(10);
            TextRenderer.DrawText(g, text, font, Rectangle.Inflate(card, -pad, -pad + Ui.Px(1)), colors.Fg,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Only the card and its shadow are drawn: the corners outside them show what is behind.
            int sh = Ui.ShadowCard;
            Region = Shapes.CardRegion(new Rectangle(0, 0, Math.Max(1, Width - Ui.Px(sh)), Math.Max(1, Height - Ui.Px(sh))), sh);
            Invalidate();
        }
    }
}
