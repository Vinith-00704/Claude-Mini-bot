// The small strip of numbers beside Mini's home: `CPU 23%  ·  RAM 61%  ·  77°C`. The temperature is the hotter of
// System and Graphics; a reading the PC does not give is left out, never estimated. A number turns to the warn colour
// at 80% (80 °C) and the danger colour at 90% (85 °C). A click opens the status panel.
//
// It sits on the side of home with room (right, else left), at the bot's height, and never on the strip at the top of
// the main screen where the access badge and the listening mark show. It never takes the focus, and it is kept out of
// every screen capture: its numbers never go to Claude.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MiniBot
{
    public class StatusStrip : NoActivateForm
    {
        /// <summary>The strip was clicked: open the panel.</summary>
        public event Action Clicked;

        class Part
        {
            public string Label, Number;
            public Color Ink;
        }

        readonly Font label = Ui.Sans(8.5f), number = Ui.Mono(9f, FontStyle.Bold);
        readonly List<Part> parts = new List<Part>();
        Palette pal = Ui.PaletteFor("dark", "claude");
        string drawn;
        const string Dot = "  ·  ";
        const TextFormatFlags OneLine = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;

        readonly Face face;

        public StatusStrip()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            Cursor = Cursors.Hand;
            // The window's title stays plain: the numbers are only in what it draws and in the name read aloud.
            Text = "PC status";
            face = new Face(this) { Dock = DockStyle.Fill };
            Controls.Add(face);
            Disposed += delegate { label.Dispose(); number.Dispose(); };
            HandleCreated += delegate { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); };
        }

        /// <summary>What a screen reader reads: "PC status: processor 23 percent, memory 61 percent, 77 degrees".</summary>
        public string Spoken { get { return face.AccessibleName; } }

        /// <summary>The strip's whole face: it draws the numbers, takes the click, and carries the name read aloud.</summary>
        class Face : Control
        {
            readonly StatusStrip owner;

            public Face(StatusStrip owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                Cursor = Cursors.Hand;
                AccessibleRole = AccessibleRole.PushButton;
                AccessibleName = "PC status";
                AccessibleDescription = "Opens the PC status panel";
                AccessibleDefaultActionDescription = "Open";
            }

            protected override void OnPaint(PaintEventArgs e) { owner.PaintFace(e.Graphics); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button != MouseButtons.Left) return;
                var c = owner.Clicked;
                if (c != null) c();
            }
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

        /// <summary>The warn and danger colours for a percentage, or for degrees when `degrees`.</summary>
        public static Color InkFor(double value, bool degrees, Palette p)
        {
            // By the number shown: "90%" is never in the warn colour.
            value = Math.Round(value, MidpointRounding.AwayFromZero);
            if (value >= (degrees ? 85 : 90)) return p.Danger;
            if (value >= 80) return p.Warning;
            return p.Fg;
        }

        static string Whole(double v) { return ((int)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(); }

        /// <summary>
        /// Shows the readings beside the bot. `bot` is the bot's window at home, its top and height those of the
        /// character; `work` the work area of its screen.
        /// </summary>
        public void Show(Readings r, Rectangle bot, Rectangle work, Palette p)
        {
            pal = p;
            parts.Clear();
            var spoken = new List<string>();
            if (r != null)
            {
                if (r.Cpu.HasValue)
                {
                    parts.Add(new Part { Label = "CPU ", Number = Whole(r.Cpu.Value) + "%", Ink = InkFor(r.Cpu.Value, false, p) });
                    spoken.Add("processor " + Whole(r.Cpu.Value) + " percent");
                }
                if (r.Memory.HasValue)
                {
                    parts.Add(new Part { Label = "RAM ", Number = Whole(r.Memory.Value) + "%", Ink = InkFor(r.Memory.Value, false, p) });
                    spoken.Add("memory " + Whole(r.Memory.Value) + " percent");
                }
                var hot = r.Hotter;
                if (hot.HasValue)
                {
                    parts.Add(new Part { Label = "", Number = Whole(hot.Value) + "°C", Ink = InkFor(hot.Value, true, p) });
                    spoken.Add(Whole(hot.Value) + " degrees");
                }
            }
            string name = spoken.Count > 0 ? "PC status: " + string.Join(", ", spoken) : "PC status";
            // Both: screen readers read one or the other. The window itself keeps its plain title.
            if (face.AccessibleName != name) { face.AccessibleName = name; face.Text = name; }

            int pad = Ui.Px(10), sh = Ui.Px(Ui.ShadowCard), h = Ui.Px(26);
            int w = 2 * pad + TextWidth();
            var size = new Size(w + sh, h + sh);

            // Beside home on the side with room, level with the character.
            int gap = Ui.Px(2);
            int x = bot.Right + gap;
            if (x + size.Width > work.Right && bot.Left - gap - size.Width >= work.Left) x = bot.Left - gap - size.Width;
            x = Math.Max(work.Left, Math.Min(x, work.Right - size.Width));
            int y = bot.Top + (bot.Height - h) / 2;
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - size.Height));
            var where = new Rectangle(x, y, size.Width, size.Height);
            var primary = Screen.PrimaryScreen.WorkingArea;
            var top = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            if (where.IntersectsWith(top)) where.Y = top.Bottom;

            if (Bounds != where) Bounds = where;
            string key = p.Bg.ToArgb() + "|" + p.Fg.ToArgb();
            foreach (var part in parts) key += "|" + part.Label + part.Number + part.Ink.ToArgb();
            if (key != drawn) { drawn = key; face.Invalidate(); }
            if (!Visible)
            {
                IntPtr front = Native.GetForegroundWindow();
                base.Show();
                if (front != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(front);
            }
        }

        int Measure(string text, Font f) { return string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, f, Size.Empty, OneLine).Width; }

        int TextWidth()
        {
            if (parts.Count == 0) return Measure("PC status", label);
            int w = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) w += Measure(Dot, label);
                w += Measure(parts[i].Label, label) + Measure(parts[i].Number, number);
            }
            return w;
        }

        void PaintFace(Graphics g)
        {
            int sh = Ui.Px(Ui.ShadowCard);
            using (var clear = new SolidBrush(pal.Bg)) g.FillRectangle(clear, ClientRectangle);
            var card = new Rectangle(0, 0, Width - sh, Height - sh);
            Shapes.Card(g, card, pal, null);
            int x = Ui.Px(10);
            var line = new Rectangle(0, card.Y, 0, card.Height);
            if (parts.Count == 0)
            {
                TextRenderer.DrawText(g, "PC status", label, new Rectangle(x, card.Y, card.Width - x, card.Height), pal.Ink3, OneLine);
                return;
            }
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) x = Draw(g, Dot, label, pal.Ink3, x, line);
                x = Draw(g, parts[i].Label, label, pal.Ink2, x, line);
                x = Draw(g, parts[i].Number, number, parts[i].Ink, x, line);
            }
        }

        int Draw(Graphics g, string text, Font f, Color ink, int x, Rectangle line)
        {
            int w = Measure(text, f);
            if (w == 0) return x;
            TextRenderer.DrawText(g, text, f, new Rectangle(x, line.Y, w + 1, line.Height), ink, OneLine);
            return x + w;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Only the card and its shadow are drawn: the corners outside them show what is behind.
            int sh = Ui.ShadowCard;
            var old = Region;
            Region = Shapes.CardRegion(new Rectangle(0, 0, Math.Max(1, Width - Ui.Px(sh)), Math.Max(1, Height - Ui.Px(sh))), sh);
            if (old != null) old.Dispose();
            if (face != null) face.Invalidate();
        }
    }
}
