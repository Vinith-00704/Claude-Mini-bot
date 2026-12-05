// The to-do list, in a small window of the Claude look (as Customize and Teach are):
//
//   What
//   [__________________________________________]
//   When (optional)   in 20 minutes, 17:30 ...
//   [______________________________]   [ Add ]
//   +- TO DO ----------------------------------+
//   | [ ] Call the plumber          17:30  [x] |
//   | DONE                                     |
//   | [v] Water the plants           done  [x] |
//   +------------------------------------------+
//                                     [ Close ]
//
// Enter in either box adds; the tick ticks one off; the x takes it out of the list (Undo in the bot's menu brings it
// back). The time is written as for a routine ("in 20 minutes", "17:30", "2026-12-24 09:00"). What the runtime says
// when it refuses something is shown here, under the boxes. It talks only to the runtime's to-do routes
// (GET/POST /v1/todos, /v1/todos/done, /v1/todos/remove): what is typed here goes nowhere else and is never logged.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MiniBot
{
    public class TodoWindow : Form
    {
        const int MaxText = 300;
        const string WhenWords = "in 20 minutes, 17:30 or 2026-12-24 09:00";
        const string Reading = "Reading your list...";

        readonly Api api;
        readonly Palette pal;
        readonly Label whatLabel = new Label();
        readonly Label whenLabel = new Label();
        readonly Label whenHint = new Label();
        readonly FieldBox what = new FieldBox(false);
        readonly FieldBox when = new FieldBox(false);
        readonly LookButton btnAdd = new LookButton("Add") { Primary = true };
        readonly Label note = new Label();
        readonly CardPanel card = new CardPanel { Title = "To do" };
        readonly Panel list = new Panel();
        readonly LookButton btnClose = new LookButton("Close");
        readonly ToolTip tips = new ToolTip();
        readonly Font plain = Ui.Sans(9f);
        readonly Font strong = Ui.Sans(9f, FontStyle.Bold);
        readonly Font small = Ui.Mono(8f);
        readonly Font smallBold = Ui.Mono(8f, FontStyle.Bold);
        readonly List<Font> owned = new List<Font>();
        int loadedOpen = -1;   // how many open ones the list last read had: the state saying otherwise reads it again
        bool loading;
        bool readFailed;       // the note says the list could not be read

        /// <summary>Something was added, ticked off or removed here: the bot reads the state again.</summary>
        public event Action Changed;

        public TodoWindow(Api api, Palette p)
        {
            this.api = api;
            pal = p;
            Text = "To-do";
            AccessibleName = "To-do list";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = plain;
            BackColor = pal.Bg;
            ForeColor = pal.Fg;

            Style(whatLabel, "What", strong, pal.Fg);
            Style(whenLabel, "When (optional)", strong, pal.Fg);
            Style(whenHint, WhenWords, small, pal.Ink2);
            what.Apply(pal);
            when.Apply(pal);
            what.Box.MaxLength = MaxText;
            what.Box.AccessibleName = "What to do";
            when.Box.MaxLength = 60;
            when.Box.AccessibleName = "When, optional";
            when.Box.AccessibleDescription = "For example " + WhenWords + ". Leave it empty for no time.";
            foreach (var box in new[] { what.Box, when.Box })
                box.KeyDown += delegate (object s, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None) { e.SuppressKeyPress = true; e.Handled = true; OnAdd(); }
                };
            btnAdd.Colors = pal;
            btnAdd.AccessibleName = "Add the to-do";
            btnAdd.Click += delegate { OnAdd(); };
            btnClose.Colors = pal;
            btnClose.Click += delegate { Close(); };
            note.Font = plain;
            note.AutoSize = false;
            note.UseMnemonic = false;
            note.BackColor = pal.Bg;
            card.Colors = pal;
            card.BackColor = pal.Bg;
            list.AutoScroll = true;
            list.BackColor = pal.Card;
            list.AccessibleName = "To-dos";
            list.AccessibleRole = AccessibleRole.List;
            card.Controls.Add(list);

            int tab = 0;
            foreach (Control c in new Control[] { whatLabel, what, whenLabel, whenHint, when, btnAdd, note, card, btnClose })
            {
                c.TabIndex = tab++;
                Controls.Add(c);
            }
            owned.AddRange(new[] { btnAdd.Font, btnClose.Font, what.Box.Font, when.Box.Font });

            Lay(Screen.FromPoint(Cursor.Position).WorkingArea, Cursor.Position);
            SetNote(Reading, false);
            // Kept out of every picture the bot or Claude takes of the screen (a snip, the look key, computer control): the
            // list's words go nowhere else. The bot's two capture lists name it too, for a Windows without this.
            HandleCreated += delegate { TitleBar(); Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); };
            // Shown first, then read: the window says it is reading while it does.
            Shown += delegate { what.Box.Focus(); BeginInvoke(new Action(Reload)); };
            Disposed += delegate
            {
                tips.Dispose();
                plain.Dispose();
                strong.Dispose();
                small.Dispose();
                smallBold.Dispose();
                foreach (var font in owned) font.Dispose();
            };
        }

        void Style(Label l, string text, Font font, Color ink)
        {
            l.Text = text;
            l.AutoSize = false;
            l.UseMnemonic = false;
            l.TextAlign = ContentAlignment.BottomLeft;
            l.Font = font;
            l.BackColor = pal.Bg;
            l.ForeColor = ink;
        }

        /// <summary>Lays the window out, then puts it inside the work area near the pointer, never over the strip at the top of the main screen.</summary>
        void Lay(Rectangle work, Point pointer)
        {
            int m = Ui.Px(16), gap = Ui.Px(8), h = Ui.Px(37), labelH = Ui.Px(20);
            int chrome = SizeFromClientSize(new Size(100, 100)).Height - 100;
            int width = Math.Min(Ui.Px(480), work.Width - Ui.Px(24));
            int inner = width - 2 * m;
            int y = m;
            whatLabel.SetBounds(m, y, inner, labelH);
            y += labelH + Ui.Px(4);
            what.SetBounds(m, y, inner, h - Ui.Px(3));
            y += h + gap;
            int labelW = TextRenderer.MeasureText(whenLabel.Text, whenLabel.Font).Width + Ui.Px(6);
            whenLabel.SetBounds(m, y, labelW, labelH);
            whenHint.SetBounds(m + labelW + Ui.Px(6), y, Math.Max(0, inner - labelW - Ui.Px(6)), labelH);
            y += labelH + Ui.Px(4);
            int addW = Ui.Px(96);
            when.SetBounds(m, y, inner - addW - gap, h - Ui.Px(3));
            btnAdd.SetBounds(m + inner - addW, y, addW, h);
            y += h + gap;
            note.SetBounds(m, y, inner, Ui.Px(36));
            y += Ui.Px(36) + Ui.Px(4);
            int listH = Math.Max(Ui.Px(140), Math.Min(Ui.Px(320), work.Height - chrome - y - h - 3 * m));
            card.SetBounds(m, y, inner, listH);
            var inside = card.Inner(Ui.Px(2));
            list.SetBounds(inside.X, inside.Y, inside.Width, inside.Height);
            y += listH + gap;
            btnClose.SetBounds(m + inner - addW, y, addW, h);
            y += h + m;
            ClientSize = new Size(width, y);

            var size = Size;
            int left = Math.Max(work.Left, Math.Min(pointer.X - size.Width / 2, work.Right - size.Width));
            int top = Math.Max(work.Top, Math.Min(pointer.Y - size.Height / 2, work.Bottom - size.Height));
            var primary = Screen.PrimaryScreen.WorkingArea;
            var strip = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            if (new Rectangle(left, top, size.Width, size.Height).IntersectsWith(strip)) top = Math.Min(strip.Bottom, work.Bottom - size.Height);
            Location = new Point(left, top);
        }

        void SetNote(string text, bool isError)
        {
            note.Text = text ?? "";
            note.ForeColor = isError ? pal.Danger : pal.Ink2;
            note.AccessibleName = note.Text;
        }

        /// <summary>The runtime's sentence, with a capital letter and a full stop, as the window shows it.</summary>
        static string Sentence(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return "That didn't work.";
            text = char.ToUpperInvariant(text[0]) + text.Substring(1);
            return text.EndsWith(".") || text.EndsWith("?") || text.EndsWith("!") ? text : text + ".";
        }

        /// <summary>The state says the list has `open` open ones: read it again if that is not what it last read.</summary>
        public void StateSays(int open)
        {
            if (open != loadedOpen && !loading && IsHandleCreated) Reload();
        }

        /// <summary>Reads the list and draws it again; on a failure the list stays as it was and the reason shows.</summary>
        public void Reload()
        {
            if (IsDisposed) return;
            loading = true;
            try
            {
                var reply = api.Get("/v1/todos");
                var items = Json.Arr(reply, "todos").OfType<Dictionary<string, object>>().ToList();
                loadedOpen = items.Count(t => !Json.Has(t, "doneAt"));
                Draw(items);
                // What the last read said goes; a refusal of something just typed or clicked stays.
                if (readFailed || note.Text == Reading) SetNote("", false);
                readFailed = false;
            }
            catch (ApiException e)
            {
                SetNote("I couldn't read the list. " + Sentence(e.Message), true);
                readFailed = true;
            }
            finally { loading = false; }
        }

        void Draw(List<Dictionary<string, object>> items)
        {
            int scroll = list.VerticalScroll.Value;
            list.SuspendLayout();
            var old = list.Controls.Cast<Control>().ToList();
            list.Controls.Clear();
            foreach (var c in old) c.Dispose();
            // Rows are placed from the top of the list, not from where it is scrolled to; the scroll comes back after.
            list.AutoScrollPosition = Point.Empty;

            int rowW = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            int y = Ui.Px(4);
            var open = items.Where(t => !Json.Has(t, "doneAt")).ToList();
            var done = items.Where(t => Json.Has(t, "doneAt")).ToList();
            if (open.Count == 0)
            {
                var empty = new Label
                {
                    Text = done.Count == 0 ? "Nothing on your list. Add something above." : "Nothing left to do.",
                    AutoSize = false, UseMnemonic = false, Font = plain, ForeColor = pal.Ink2, BackColor = pal.Card,
                    TextAlign = ContentAlignment.MiddleLeft
                };
                empty.SetBounds(Ui.Px(8), y, rowW - Ui.Px(16), Ui.Px(30));
                list.Controls.Add(empty);
                y += Ui.Px(34);
            }
            int tab = 0;
            foreach (var t in open) y = AddRow(t, false, y, rowW, ref tab);
            if (done.Count > 0)
            {
                var head = new Label
                {
                    Text = "DONE", AutoSize = false, UseMnemonic = false, Font = smallBold, ForeColor = pal.Ink3, BackColor = pal.Card,
                    TextAlign = ContentAlignment.BottomLeft
                };
                head.SetBounds(Ui.Px(8), y + Ui.Px(4), rowW - Ui.Px(16), Ui.Px(20));
                list.Controls.Add(head);
                y += Ui.Px(26);
                foreach (var t in done) y = AddRow(t, true, y, rowW, ref tab);
            }
            list.ResumeLayout();
            if (scroll > 0) list.AutoScrollPosition = new Point(0, scroll);
        }

        /// <summary>One to-do: the tick, its words, its time, the x. A ticked-off one is muted and its tick does nothing.</summary>
        int AddRow(Dictionary<string, object> t, bool isDone, int y, int rowW, ref int tab)
        {
            string id = Json.Str(t, "id");
            string words = Json.Str(t, "text");
            int rowH = Ui.Px(34);
            var tick = new TickBox { Colors = pal, Ticked = isDone, Enabled = !isDone };
            tick.AccessibleName = isDone ? "Done: " + words : "Tick off: " + words;
            tick.SetBounds(Ui.Px(8), y + (rowH - Ui.Px(20)) / 2, Ui.Px(20), Ui.Px(20));
            tick.TabIndex = tab++;
            if (!isDone) tick.Click += delegate { Act("/v1/todos/done", id); };

            string due = isDone ? "done" : DueWords(t);
            bool overdue = !isDone && Json.Has(t, "due") && Json.Long(t, "due") < Helpers.NowMs();
            int dueW = due.Length > 0 ? TextRenderer.MeasureText(due, small).Width + Ui.Px(8) : 0;
            var remove = new TileDelete(words) { Colors = pal };
            remove.AccessibleName = "Remove: " + words;
            remove.SetBounds(rowW - Ui.Px(8) - Ui.Px(18), y + (rowH - Ui.Px(18)) / 2, Ui.Px(18), Ui.Px(18));
            remove.TabIndex = tab++;
            remove.Click += delegate { Act("/v1/todos/remove", id); };
            tips.SetToolTip(remove, "Remove it (Undo in the bot's menu brings it back)");

            int textX = Ui.Px(8) + Ui.Px(20) + Ui.Px(10);
            int textW = Math.Max(Ui.Px(40), remove.Left - Ui.Px(8) - dueW - textX);
            var label = new Label
            {
                Text = words, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, Font = plain, BackColor = pal.Card,
                ForeColor = isDone ? pal.Ink3 : pal.Fg, TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(textX, y, textW, rowH);
            tips.SetToolTip(label, words);
            list.Controls.Add(tick);
            list.Controls.Add(label);
            if (dueW > 0)
            {
                var dueLabel = new Label
                {
                    Text = due, AutoSize = false, UseMnemonic = false, Font = small, BackColor = pal.Card,
                    ForeColor = overdue ? pal.Warning : pal.Ink3, TextAlign = ContentAlignment.MiddleRight
                };
                dueLabel.SetBounds(remove.Left - Ui.Px(8) - dueW, y, dueW, rowH);
                list.Controls.Add(dueLabel);
            }
            list.Controls.Add(remove);
            return y + rowH;
        }

        /// <summary>A to-do's time in a few words: "17:30" today, "tomorrow 09:00", "Mon 8 Dec 17:30"; past ones say so.</summary>
        static string DueWords(Dictionary<string, object> t)
        {
            if (!Json.Has(t, "due")) return "";
            long ms = Json.Long(t, "due");
            if (ms <= 0) return "";
            var at = Helpers.LocalTime(ms);
            var today = DateTime.Now.Date;
            string clock = at.ToString("HH:mm", CultureInfo.InvariantCulture);
            string words = at.Date == today ? clock
                : at.Date == today.AddDays(1) ? "tomorrow " + clock
                : at.Date == today.AddDays(-1) ? "yesterday " + clock
                : at.ToString("ddd d MMM", CultureInfo.InvariantCulture) + " " + clock;
            return ms < Helpers.NowMs() ? "overdue, " + words : words;
        }

        void OnAdd()
        {
            string words = (what.Box.Text ?? "").Trim();
            if (words.Length == 0)
            {
                SetNote("Say what the to-do is first.", true);
                what.Box.Focus();
                return;
            }
            var body = new Dictionary<string, object> { { "text", words } };
            string due = (when.Box.Text ?? "").Trim();
            if (due.Length > 0) body["due"] = due;
            try
            {
                api.Post("/v1/todos", body);
            }
            catch (ApiException e)
            {
                // Nothing was added: say why, and keep what was typed.
                SetNote(Sentence(e.Message), true);
                return;
            }
            what.Box.Text = "";
            when.Box.Text = "";
            SetNote("", false);
            what.Box.Focus();
            Reload();
            if (Changed != null) Changed();
        }

        /// <summary>Ticks one off or removes it, then reads the list again.</summary>
        void Act(string path, string id)
        {
            try
            {
                api.Post(path, new Dictionary<string, object> { { "id", id } });
                SetNote("", false);
            }
            catch (ApiException e)
            {
                SetNote(Sentence(e.Message), true);
            }
            // Read again either way: a to-do that is already gone goes from the list too.
            BeginInvoke(new Action(delegate
            {
                if (IsDisposed) return;
                Reload();
                if (Changed != null) Changed();
            }));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>The title bar in the window's colours where Windows allows it (as Customize's).</summary>
        void TitleBar()
        {
            if (!IsHandleCreated) return;
            try
            {
                int dark = pal.IsDark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int caption = ColorTranslator.ToWin32(pal.Bg), text = ColorTranslator.ToWin32(pal.Fg);
                DwmSetWindowAttribute(Handle, 35, ref caption, 4);
                DwmSetWindowAttribute(Handle, 36, ref text, 4);
            }
            catch (Exception) { }   // an older Windows: its own title bar
        }

        /// <summary>A to-do's tick: an outlined square; ticked, it is filled orange with a check. Space or Enter ticks it.</summary>
        class TickBox : LookControl
        {
            public bool Ticked;

            public TickBox()
            {
                AccessibleRole = AccessibleRole.CheckButton;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Ground);
                int line = Ui.Px(Ui.Outline);
                var box = new Rectangle(0, 0, Width, Height);
                bool lit = Ticked || (Enabled && (Hover || Focused));
                using (var b = new SolidBrush(Ticked ? (Enabled ? Colors.Accent : Colors.Ink3) : lit ? Colors.Soft : Colors.Card)) g.FillRectangle(b, box);
                Shapes.Frame(g, box, Focused ? Colors.Accent : Ticked ? (Enabled ? Colors.Fg : Colors.Ink3) : Colors.Fg, line);
                if (!Ticked) return;
                var keep = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Colors.OnAccent, Math.Max(1.6f, Ui.Px(2))))
                    g.DrawLines(pen, new[] { new PointF(Width * 0.25f, Height * 0.52f), new PointF(Width * 0.43f, Height * 0.70f), new PointF(Width * 0.76f, Height * 0.32f) });
                g.SmoothingMode = keep;
            }
        }
    }
}
