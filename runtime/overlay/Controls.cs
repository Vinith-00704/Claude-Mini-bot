// The few controls the panel and the small questions are made of, drawn by hand
// so they follow the bot's theme and accent: the look's shapes, an icon button,
// the prompt box, a text button, the voice meter, a rounded field and the name
// question. Customize draws its own parts (CustomizeWindow.cs).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniBot
{
    static class Shapes
    {
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---- the Claude look: square corners, ink outlines, a hard offset shadow ----

        /// <summary>The height of a card's title strip.</summary>
        public static int TitleHeight() { return Ui.Px(26); }

        /// <summary>
        /// A card of the look: the hard shadow offset right and down, the card fill, then the ink outline. A card with a
        /// title gets a title strip (three hollow squares and the title in mono bold capitals) above a rule.
        /// `r` is the card itself; the shadow falls outside it, `shadow` pixels (at 100%) right and down.
        /// </summary>
        public static void Card(Graphics g, Rectangle r, Palette p, string title, int shadow = Ui.ShadowCard)
        {
            // Square edges on whole pixels: no smoothing, or the outline goes soft.
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            HardShadow(g, r, p, shadow);
            using (var fill = new SolidBrush(p.Card)) g.FillRectangle(fill, r);
            int line = Ui.Px(Ui.Outline);
            if (!string.IsNullOrEmpty(title))
            {
                var strip = new Rectangle(r.X, r.Y, r.Width, TitleHeight());
                using (var bar = new SolidBrush(p.CardBar)) g.FillRectangle(bar, strip);
                using (var ink = new SolidBrush(p.Fg)) g.FillRectangle(ink, r.X, strip.Bottom - line, r.Width, line);
                // Three small hollow squares, as on every window of the look.
                int box = Ui.Px(7), gap = Ui.Px(4), x = r.X + Ui.Px(10), y = strip.Y + (strip.Height - line - box) / 2;
                for (int i = 0; i < 3; i++) Frame(g, new Rectangle(x + i * (box + gap), y, box, box), p.Ink2, Math.Max(1, Ui.Px(1)));
                int textX = x + 3 * (box + gap) + Ui.Px(4);
                using (var font = Ui.Mono(8f, FontStyle.Bold))
                    TextRenderer.DrawText(g, title.ToUpperInvariant(), font, new Rectangle(textX, strip.Y, r.Right - textX - Ui.Px(8), strip.Height - line), p.Fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            Frame(g, r, p.Fg, line);
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }

        /// <summary>The look's shadow: no blur, the Shadow colour offset right and down by `offset` pixels (at 100%).</summary>
        public static void HardShadow(Graphics g, Rectangle r, Palette p, int offset)
        {
            int d = Ui.Px(offset);
            if (d <= 0) return;
            using (var b = new SolidBrush(p.Shadow)) g.FillRectangle(b, r.X + d, r.Y + d, r.Width, r.Height);
        }

        /// <summary>A square outline `width` pixels thick, drawn inside `r`.</summary>
        public static void Frame(Graphics g, Rectangle r, Color colour, int width)
        {
            using (var b = new SolidBrush(colour))
            {
                g.FillRectangle(b, r.X, r.Y, r.Width, width);
                g.FillRectangle(b, r.X, r.Bottom - width, r.Width, width);
                g.FillRectangle(b, r.X, r.Y, width, r.Height);
                g.FillRectangle(b, r.Right - width, r.Y, width, r.Height);
            }
        }

        /// <summary>The shape of a window that is one card and its shadow: nothing outside them is drawn or catches clicks.</summary>
        public static Region CardRegion(Rectangle card, int shadow)
        {
            int d = Ui.Px(shadow);
            var region = new Region(card);
            region.Union(new Rectangle(card.X + d, card.Y + d, card.Width, card.Height));
            return region;
        }
    }

    public class IconButton : Control
    {
        string kind = "send";
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        public bool Primary;
        public bool Active;     // e.g. the microphone while listening
        bool hover, pressed;

        /// <summary>Which icon is drawn; the panel's size button swaps between "expand" and "collapse".</summary>
        public string Kind
        {
            get { return kind; }
            set
            {
                if (kind == value) return;
                kind = value;
                AccessibleName = value == "collapse" ? "Make the panel smaller" : value == "expand" ? "Make the panel larger" : AccessibleName;
                Invalidate();
            }
        }

        public IconButton(string kind)
        {
            this.kind = kind;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = kind == "mic" ? "Microphone" : kind == "send" ? "Send" : kind == "close" ? "Close" : kind == "camera" ? "Screenshot"
                : kind == "expand" ? "Make the panel larger" : kind == "collapse" ? "Make the panel smaller" : "Customize";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            Size = new Size(Ui.Px(30), Ui.Px(30));
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Colors.Bg);
            var box = new RectangleF(1, 1, Width - 3, Height - 3);
            Color fill = Color.Transparent;
            Color ink = Colors.Muted;
            if (Active) { fill = Colors.Danger; ink = Color.White; }
            else if (Primary) { fill = Colors.Accent; ink = Colors.AccentText; }
            else if (hover) { fill = Colors.Field; ink = Colors.Fg; }
            if (pressed && fill != Color.Transparent) fill = Ui.Darken(fill, 0.12f);
            if (!Enabled) { ink = Ui.Mix(ink, Colors.Bg, 0.6f); if (Primary) fill = Ui.Mix(fill, Colors.Bg, 0.6f); }
            if (fill != Color.Transparent)
                using (var b = new SolidBrush(fill)) g.FillEllipse(b, box);
            float w = Math.Max(1.7f, Width * 0.065f);
            using (var pen = new Pen(ink, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(ink))
            {
                float cx = Width / 2f, cy = Height / 2f, u = Width / 30f;
                switch (Kind)
                {
                    case "mic":
                        using (var capsule = Shapes.Round(new RectangleF(cx - 3.2f * u, cy - 8f * u, 6.4f * u, 11f * u), 3.2f * u))
                            g.DrawPath(pen, capsule);
                        g.DrawArc(pen, cx - 6.5f * u, cy - 6f * u, 13f * u, 13f * u, 15, 150);
                        g.DrawLine(pen, cx, cy + 7.5f * u, cx, cy + 10f * u);
                        break;
                    case "send":
                        g.FillPolygon(brush, new[]
                        {
                            new PointF(cx - 7f * u, cy - 7f * u), new PointF(cx + 8f * u, cy),
                            new PointF(cx - 7f * u, cy + 7f * u), new PointF(cx - 4f * u, cy)
                        });
                        break;
                    case "close":
                        g.DrawLine(pen, cx - 4.5f * u, cy - 4.5f * u, cx + 4.5f * u, cy + 4.5f * u);
                        g.DrawLine(pen, cx - 4.5f * u, cy + 4.5f * u, cx + 4.5f * u, cy - 4.5f * u);
                        break;
                    case "stop":
                        g.FillRectangle(brush, cx - 5f * u, cy - 5f * u, 10f * u, 10f * u);
                        break;
                    case "expand":
                        // Two corner arrows pointing apart.
                        g.DrawLine(pen, cx + 1.5f * u, cy - 1.5f * u, cx + 7f * u, cy - 7f * u);
                        g.DrawLines(pen, new[] { new PointF(cx + 2.5f * u, cy - 7f * u), new PointF(cx + 7f * u, cy - 7f * u), new PointF(cx + 7f * u, cy - 2.5f * u) });
                        g.DrawLine(pen, cx - 1.5f * u, cy + 1.5f * u, cx - 7f * u, cy + 7f * u);
                        g.DrawLines(pen, new[] { new PointF(cx - 2.5f * u, cy + 7f * u), new PointF(cx - 7f * u, cy + 7f * u), new PointF(cx - 7f * u, cy + 2.5f * u) });
                        break;
                    case "collapse":
                        // The same two arrows pointing together.
                        g.DrawLine(pen, cx + 7f * u, cy - 7f * u, cx + 1.5f * u, cy - 1.5f * u);
                        g.DrawLines(pen, new[] { new PointF(cx + 1.5f * u, cy - 6f * u), new PointF(cx + 1.5f * u, cy - 1.5f * u), new PointF(cx + 6f * u, cy - 1.5f * u) });
                        g.DrawLine(pen, cx - 7f * u, cy + 7f * u, cx - 1.5f * u, cy + 1.5f * u);
                        g.DrawLines(pen, new[] { new PointF(cx - 1.5f * u, cy + 6f * u), new PointF(cx - 1.5f * u, cy + 1.5f * u), new PointF(cx - 6f * u, cy + 1.5f * u) });
                        break;
                    case "camera":
                        // A snip: four corner marks around a small lens.
                        float edge = 8f * u, c = 3.5f * u;
                        g.DrawLines(pen, new[] { new PointF(cx - edge, cy - edge + c), new PointF(cx - edge, cy - edge), new PointF(cx - edge + c, cy - edge) });
                        g.DrawLines(pen, new[] { new PointF(cx + edge - c, cy - edge), new PointF(cx + edge, cy - edge), new PointF(cx + edge, cy - edge + c) });
                        g.DrawLines(pen, new[] { new PointF(cx - edge, cy + edge - c), new PointF(cx - edge, cy + edge), new PointF(cx - edge + c, cy + edge) });
                        g.DrawLines(pen, new[] { new PointF(cx + edge - c, cy + edge), new PointF(cx + edge, cy + edge), new PointF(cx + edge, cy + edge - c) });
                        g.DrawEllipse(pen, cx - 3f * u, cy - 3f * u, 6f * u, 6f * u);
                        break;
                    default: // "sliders"
                        g.DrawLine(pen, cx - 7f * u, cy - 4f * u, cx + 7f * u, cy - 4f * u);
                        g.DrawLine(pen, cx - 7f * u, cy + 4f * u, cx + 7f * u, cy + 4f * u);
                        g.FillEllipse(brush, cx + 1f * u, cy - 6.5f * u, 5f * u, 5f * u);
                        g.FillEllipse(brush, cx - 6f * u, cy + 1.5f * u, 5f * u, 5f * u);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// The prompt line. It is a multi-line box that the panel keeps one line tall until the text wraps
    /// or Shift+Enter adds a line. A multi-line box has no built-in placeholder, so it paints its own.
    /// </summary>
    public class PromptBox : TextBox
    {
        const int WM_PAINT = 0x000F;
        string hint = "";
        public Color HintColor = Color.Gray;
        /// <summary>While the slash-command list is open, Tab is a key for the box (it completes a name) and not a move to the next control.</summary>
        public bool CaptureTab;

        public PromptBox()
        {
            Multiline = true;
            WordWrap = true;
            AcceptsReturn = true;   // Enter reaches OnInputKey, which sends; Shift+Enter falls through as a new line
            ScrollBars = ScrollBars.None;
        }

        public string Hint
        {
            get { return hint; }
            set { hint = value ?? ""; Invalidate(); }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (CaptureTab && (keyData & Keys.KeyCode) == Keys.Tab && (keyData & (Keys.Control | Keys.Alt)) == 0) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();   // the hint goes away with the first character and comes back when the box is emptied
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && hint.Length > 0 && TextLength == 0)
            {
                using (var g = Graphics.FromHwnd(Handle))
                    TextRenderer.DrawText(g, hint, Font, ClientRectangle, HintColor,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
        }
    }

    public class TextButton : Control
    {
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        public bool Primary;
        bool hover, pressed;

        public TextButton(string text)
        {
            Text = text;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = Ui.Font(9f, FontStyle.Bold);
            Size = new Size(Ui.Px(96), Ui.Px(30));
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Colors.Bg);
            Color fill = Primary ? Colors.Accent : (hover ? Ui.Mix(Colors.Field, Colors.Fg, 0.08f) : Colors.Field);
            Color ink = Primary ? Colors.AccentText : Colors.Fg;
            if (Primary && hover) fill = Ui.Lighten(fill, 0.08f);
            if (pressed) fill = Ui.Darken(fill, 0.12f);
            if (!Enabled) { fill = Ui.Mix(fill, Colors.Bg, 0.55f); ink = Ui.Mix(ink, Colors.Bg, 0.5f); }
            using (var path = Shapes.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f))
            using (var b = new SolidBrush(fill))
                g.FillPath(b, path);
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var brush = new SolidBrush(ink))
                g.DrawString(Text, Font, brush, new RectangleF(0, 0, Width, Height), format);
        }
    }

    /// <summary>The small box shown while the microphone is listening: a red dot, a label and a row of bars that follow the voice.</summary>
    public class VoiceMeter : Control
    {
        const int Bars = 30;
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        readonly float[] history = new float[Bars];
        float smooth;

        public VoiceMeter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.ProgressBar;
            AccessibleName = "Microphone level";
            SetStyle(ControlStyles.Selectable, false);   // showing it must never take the keyboard focus from the prompt
            TabStop = false;
        }

        /// <summary>One new reading, 0-100, about every frame.</summary>
        public void Push(int level)
        {
            float v = Math.Min(1f, (float)Math.Sqrt(Math.Max(0, level) / 70f));
            smooth = v > smooth ? v : smooth * 0.8f + v * 0.2f;
            Array.Copy(history, 1, history, 0, Bars - 1);
            history[Bars - 1] = smooth;
            Invalidate();
        }

        public void Clear()
        {
            Array.Clear(history, 0, Bars);
            smooth = 0;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Colors.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            using (var path = Shapes.Round(box, Ui.Px(8)))
            {
                using (var fill = new SolidBrush(Colors.Field)) g.FillPath(fill, path);
                using (var pen = new Pen(Colors.Border, 1.2f)) g.DrawPath(pen, path);
            }
            int pad = Ui.Px(12), dot = Ui.Px(9);
            // The dot breathes with the voice, so it is plain that the microphone is live.
            float grow = smooth * Ui.Px(3);
            using (var red = new SolidBrush(Color.FromArgb(229, 72, 77)))
                g.FillEllipse(red, pad - grow / 2f, (Height - dot) / 2f - grow / 2f, dot + grow, dot + grow);
            int x = pad + dot + Ui.Px(8);
            using (var font = Ui.Mono(9f, FontStyle.Bold))
            using (var brush = new SolidBrush(Colors.Fg))
            {
                g.DrawString("Listening", font, brush, x, (Height - font.Height) / 2f);
                x += TextRenderer.MeasureText("Listening", font).Width - Ui.Px(2);
            }
            int left = x + Ui.Px(10), right = Width - pad;
            if (right - left < Ui.Px(24)) return;
            float step = (right - left) / (float)Bars, barW = Math.Max(2f, step * 0.58f);
            float maxH = Height - Ui.Px(14), minH = Ui.Px(3);
            using (var low = new SolidBrush(Colors.Subtle))
            using (var high = new SolidBrush(Colors.Accent))
                for (int i = 0; i < Bars; i++)
                {
                    float h = minH + history[i] * (maxH - minH);
                    var r = new RectangleF(left + i * step, (Height - h) / 2f, barW, h);
                    using (var path = Shapes.Round(r, barW / 2f)) g.FillPath(history[i] > 0.12f ? high : low, path);
                }
        }
    }

    /// <summary>A text box on a rounded background.</summary>
    public class RoundField : Panel
    {
        public readonly TextBox Box = new TextBox();
        public Palette Colors = Ui.PaletteFor("dark", "claude");

        public RoundField()
        {
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Ui.Font(10f);
            Controls.Add(Box);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Ui.Px(34);
        }

        public void Apply(Palette p)
        {
            Colors = p;
            BackColor = p.Bg;
            Box.BackColor = p.Field;
            Box.ForeColor = p.Fg;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Box.SetBounds(Ui.Px(12), (Height - Box.PreferredHeight) / 2, Math.Max(10, Width - Ui.Px(24)), Box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Shapes.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Height / 2f))
            using (var b = new SolidBrush(Colors.Field))
                e.Graphics.FillPath(b, path);
        }
    }

    /// <summary>A small modal question with one line of text to answer.</summary>
    public static class NamePrompt
    {
        public static string Ask(IWin32Window owner, Palette pal, string title, string message, string initial)
        {
            return Ask(owner, pal, title, message, initial, "Create", 40);
        }

        /// <summary>The same with its own button word and length, for a line longer than a name.</summary>
        public static string Ask(IWin32Window owner, Palette pal, string title, string message, string initial, string okText, int maxLength)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.TopMost = true;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(Ui.Px(340), Ui.Px(148));
                f.BackColor = pal.Bg;
                f.ForeColor = pal.Fg;
                f.Font = Ui.Font(9f);
                var label = new Label { Text = message, AutoSize = false, ForeColor = pal.Fg, BackColor = pal.Bg };
                label.SetBounds(Ui.Px(16), Ui.Px(14), Ui.Px(308), Ui.Px(22));
                var field = new RoundField();
                field.SetBounds(Ui.Px(16), Ui.Px(44), Ui.Px(308), Ui.Px(34));
                field.Apply(pal);
                field.Box.Text = initial;
                field.Box.MaxLength = maxLength;
                field.Box.AccessibleName = message;
                var ok = new TextButton(okText) { Primary = true, Colors = pal, BackColor = pal.Bg };
                var cancel = new TextButton("Cancel") { Colors = pal, BackColor = pal.Bg };
                ok.SetBounds(Ui.Px(16) + Ui.Px(308) - Ui.Px(200), Ui.Px(96), Ui.Px(96), Ui.Px(34));
                cancel.SetBounds(Ui.Px(16) + Ui.Px(308) - Ui.Px(96), Ui.Px(96), Ui.Px(96), Ui.Px(34));
                string result = null;
                ok.Click += delegate { result = field.Box.Text.Trim(); f.Close(); };
                cancel.Click += delegate { f.Close(); };
                field.Box.KeyDown += delegate (object s, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; result = field.Box.Text.Trim(); f.Close(); }
                    else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; f.Close(); }
                };
                f.Controls.AddRange(new Control[] { label, field, ok, cancel });
                f.Shown += delegate { field.Box.Focus(); };
                f.ShowDialog(owner);
                return string.IsNullOrEmpty(result) ? null : result;
            }
        }
    }
}
