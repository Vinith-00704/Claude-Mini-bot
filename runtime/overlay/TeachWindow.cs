// Teaching Mini in words: one small window in the Claude look.
//
//   Move:    When [it's resting ▾] Mini should [______________]
//   Add-on:  For the [head ▾] make [______________]
//
// three example sentences that fill the box, Send and Cancel. Send only hands a prompt to the bot's usual way of sending
// what the person types (the `send` it is given: App.AskClaude, which sends the text alone through App.SendRequest by
// the typed prompts' route, without the panel's attachments). It opens no channel of its own to
// Claude and starts no session; when no Claude session takes prompts, nothing is sent and the window says why. What
// Claude makes comes back as a preview beside the bot, and nothing changes until the person presses Use it there.
//
// By keyboard: Tab goes round the controls, the arrow keys change the choice in the list (Enter or Space opens it),
// Enter in the box sends, Esc cancels. Every control has a name in plain words.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MiniBot
{
    public enum TeachKind { Move, Addon }

    public class TeachWindow : Form
    {
        // When a move plays, in the person's own words; the same order as the triggers in shared/config.mjs.
        static readonly string[] TriggerWords =
        {
            "it's resting", "Claude is thinking", "Claude is working", "Claude is done", "the battery is low",
            "the charger goes in", "the charger comes out", "the processor is busy", "memory is nearly full", "the PC is hot",
            "the drive is nearly full", "the network drops", "the network is back", "I come back to the PC",
            "it's late at night", "the window it sits on goes"
        };
        static readonly string[] SlotWords = { "head", "eyes", "neck", "feet", "hand" };
        static readonly string[] MoveExamples = { "moonwalk along the taskbar", "do a little dance and wave", "stretch and yawn" };
        static readonly string[] AddonExamples = { "a red pirate hat", "round blue glasses", "a tiny umbrella" };
        const string HowItGoes = "Claude makes it and shows you a preview beside the bot. Nothing changes until you press Use it there.";
        const int MaxWords = 200;

        readonly TeachKind kind;
        readonly Action<string> send;
        readonly Palette pal;
        readonly string[] choices;
        readonly ChoiceButton picker = new ChoiceButton();
        readonly FieldBox words = new FieldBox(false);
        readonly Label lead = new Label();
        readonly Label middle = new Label();
        readonly Label examplesLabel = new Label();
        readonly List<LookButton> examples = new List<LookButton>();
        readonly Label note = new Label();
        readonly LookButton btnSend = new LookButton("Send") { Primary = true };
        readonly LookButton btnCancel = new LookButton("Cancel");
        int choice;
        // The fonts this window made, and those its parts made for themselves: freed with it.
        readonly Font plain = Ui.Sans(9f);
        readonly Font strong = Ui.Sans(10f, FontStyle.Bold);
        readonly List<Font> owned = new List<Font>();

        /// <summary>A small window that asks for a move or an add-on in words; `send` is how a typed prompt is sent (it throws InvalidOperationException with the reason when it cannot go).</summary>
        public TeachWindow(Palette p, TeachKind kind, Action<string> send)
        {
            this.kind = kind;
            this.send = send;
            pal = p;
            bool isMove = kind == TeachKind.Move;
            choices = isMove ? TriggerWords : SlotWords;
            Text = isMove ? "Teach Mini a move" : "Make an add-on for the crab";
            AccessibleName = Text;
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

            Style(lead, isMove ? "When" : "For the", true);
            Style(middle, isMove ? "Mini should" : "make", true);
            Style(examplesLabel, "For example", false);
            examplesLabel.ForeColor = pal.Ink2;

            picker.Colors = pal;
            picker.Choices = choices;
            picker.Chosen += delegate (int i) { Choose(i); };
            picker.Click += delegate { OpenList(); };
            words.Apply(pal);
            words.Box.MaxLength = MaxWords;
            words.Box.AccessibleName = isMove ? "Mini should" : "Make";
            words.Box.AccessibleDescription = isMove ? "What Mini should do, in your own words." : "What the crab should wear or hold, in your own words.";
            words.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None) { e.SuppressKeyPress = true; e.Handled = true; OnSend(); }
            };
            foreach (var example in isMove ? MoveExamples : AddonExamples)
            {
                string sentence = example;
                var b = new LookButton(sentence) { Colors = pal };
                owned.Add(b.Font);   // the button's own, replaced by the window's
                b.Font = plain;
                b.AccessibleName = "Example: " + sentence;
                b.AccessibleDescription = "Puts these words in the box.";
                b.Click += delegate { UseExample(sentence); };
                examples.Add(b);
            }
            note.Font = plain;
            note.AutoSize = false;
            note.UseMnemonic = false;
            note.TextAlign = ContentAlignment.TopLeft;
            note.BackColor = pal.Bg;
            btnSend.Colors = pal;
            btnSend.AccessibleName = "Send to Claude";
            btnSend.Click += delegate { OnSend(); };
            btnCancel.Colors = pal;
            btnCancel.Click += delegate { Close(); };

            // The order Tab goes in: the list, the box, the examples, Send, Cancel.
            int tab = 0;
            foreach (Control c in new Control[] { lead, picker, middle, words, examplesLabel })
            {
                c.TabIndex = tab++;
                Controls.Add(c);
            }
            foreach (var b in examples) { b.TabIndex = tab++; Controls.Add(b); }
            foreach (Control c in new Control[] { note, btnSend, btnCancel })
            {
                c.TabIndex = tab++;
                Controls.Add(c);
            }

            Choose(0);
            SetNote(HowItGoes, false);
            FitTo(Screen.FromPoint(Cursor.Position).WorkingArea, Cursor.Position);
            HandleCreated += delegate { TitleBar(); };
            Shown += delegate { words.Box.Focus(); };
            owned.AddRange(new[] { picker.Font, btnSend.Font, btnCancel.Font, words.Box.Font });
            Disposed += delegate
            {
                plain.Dispose();
                strong.Dispose();
                foreach (var font in owned) font.Dispose();
            };
        }

        void Style(Label l, string text, bool bold)
        {
            l.Text = text;
            l.AutoSize = false;
            l.UseMnemonic = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Font = bold ? strong : plain;
            l.BackColor = pal.Bg;
            l.ForeColor = pal.Fg;
        }

        static int TextWidth(string text, Font font) { return TextRenderer.MeasureText(text, font).Width; }

        /// <summary>
        /// Lays the window out for the room on the screen under the pointer: the question on one line where it fits, else
        /// on two; the examples wrapping as they need; the whole window inside the work area, centred on the pointer.
        /// </summary>
        void FitTo(Rectangle work, Point pointer)
        {
            int m = Ui.Px(16), gap = Ui.Px(8), h = Ui.Px(37);
            int chrome = SizeFromClientSize(new Size(100, 100)).Width - 100;
            int width = Math.Max(Ui.Px(320), Math.Min(Ui.Px(760), work.Width - Ui.Px(24) - chrome));
            int inner = width - 2 * m;

            int leadW = TextWidth(lead.Text, lead.Font) + Ui.Px(4);
            int middleW = TextWidth(middle.Text, middle.Font) + Ui.Px(4);
            int longest = 0;
            using (var bold = Ui.Sans(9f, FontStyle.Bold))
                foreach (var c in choices) longest = Math.Max(longest, TextWidth(c, bold));
            int pickerW = longest + Ui.Px(56);
            int minField = Ui.Px(220);

            int y = m;
            if (leadW + gap + pickerW + gap + middleW + gap + minField <= inner)
            {
                // One line: When [list] Mini should [box].
                int x = m;
                lead.SetBounds(x, y, leadW, h); x += leadW + gap;
                picker.SetBounds(x, y, pickerW, h); x += pickerW + gap;
                middle.SetBounds(x, y, middleW, h); x += middleW + gap;
                words.SetBounds(x, y, m + inner - x, h - Ui.Px(3));
                y += h + Ui.Px(14);
            }
            else
            {
                // Two lines, for a narrow screen.
                int labelW = Math.Max(leadW, middleW);
                lead.SetBounds(m, y, labelW, h);
                picker.SetBounds(m + labelW + gap, y, Math.Min(pickerW, inner - labelW - gap), h);
                y += h + gap;
                middle.SetBounds(m, y, labelW, h);
                words.SetBounds(m + labelW + gap, y, inner - labelW - gap, h - Ui.Px(3));
                y += h + Ui.Px(14);
            }

            int exampleH = Ui.Px(32);
            int labelExW = TextWidth(examplesLabel.Text, examplesLabel.Font) + Ui.Px(6);
            examplesLabel.SetBounds(m, y, labelExW, exampleH);
            int ex = m + labelExW + gap;
            foreach (var b in examples)
            {
                int bw = Math.Min(inner, TextWidth(b.Text, b.Font) + Ui.Px(30));
                if (ex + bw > m + inner && ex > m + labelExW + gap)
                {
                    ex = m + labelExW + gap;
                    y += exampleH + gap;
                }
                b.SetBounds(ex, y, Math.Min(bw, m + inner - ex), exampleH);
                ex += bw + gap;
            }
            y += exampleH + Ui.Px(14);


            note.SetBounds(m, y, inner, Ui.Px(48));
            y += Ui.Px(48) + gap;

            int bw2 = Ui.Px(104);
            btnCancel.SetBounds(m + inner - bw2, y, bw2, h);
            btnSend.SetBounds(m + inner - 2 * bw2 - gap, y, bw2, h);
            y += h + m;

            ClientSize = new Size(width, y);
            var size = Size;
            int left = Math.Max(work.Left, Math.Min(pointer.X - size.Width / 2, work.Right - size.Width));
            int top = Math.Max(work.Top, Math.Min(pointer.Y - size.Height / 2, work.Bottom - size.Height));
            // Never over the strip at the top of the main screen, where the access badge and the listening mark show.
            var primary = Screen.PrimaryScreen.WorkingArea;
            var strip = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            if (new Rectangle(left, top, size.Width, size.Height).IntersectsWith(strip)) top = Math.Min(strip.Bottom, work.Bottom - size.Height);
            Location = new Point(left, top);
        }

        void Choose(int i)
        {
            if (i < 0 || i >= choices.Length) return;
            choice = i;
            picker.Text = choices[i];
            picker.Index = i;
            picker.AccessibleName = (kind == TeachKind.Move ? "When: " : "For the: ") + choices[i];
            picker.AccessibleDescription = (i + 1) + " of " + choices.Length + ". Arrow keys change it; Enter shows the list.";
        }

        /// <summary>The whole list, as the bot's own menu, under the button; the choice made goes back to the button.</summary>
        void OpenList()
        {
            var items = new List<MenuSpec>();
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                items.Add(new MenuSpec
                {
                    Kind = MenuKind.Action, Text = choices[i], On = i == choice,
                    Run = delegate { Choose(index); BeginInvoke(new Action(delegate { if (!IsDisposed) picker.Focus(); })); }
                });
            }
            var popup = ThemedPopup.Open(picker.PointToScreen(new Point(0, picker.Height)), items, pal, null);
            popup.AccessibleName = kind == TeachKind.Move ? "When Mini should do it" : "Which part of the crab";
        }

        void UseExample(string sentence)
        {
            words.Box.Text = sentence;
            words.Box.Focus();
            words.Box.SelectionStart = words.Box.TextLength;
            SetNote(HowItGoes, false);
        }

        void SetNote(string text, bool isError)
        {
            note.Text = text;
            note.ForeColor = isError ? pal.Danger : pal.Ink2;
            note.AccessibleName = text;
        }

        /// <summary>The prompt, in the words the plan gives it, then the bot's usual way of sending it.</summary>
        void OnSend()
        {
            string said = Regex.Replace(words.Box.Text ?? "", @"\s+", " ").Trim();
            if (said.Length == 0)
            {
                SetNote(kind == TeachKind.Move ? "Say what Mini should do first." : "Say what to make first.", true);
                words.Box.Focus();
                return;
            }
            string prompt = kind == TeachKind.Move
                ? "Teach my Mini Bot a move: " + said + " when " + TriggerWords[choice] + "\n\n(Use the mini-bot:design-bot skill if you have it, then the design_move tool, and show me the preview. Decide the details yourself rather than asking me first.)"
                : "Make an add-on for my Mini Bot's " + SlotWords[choice] + ": " + said + "\n\n(Use the mini-bot:design-bot skill if you have it, then the design_addon tool, and show me the preview. Decide the details yourself rather than asking me first.)";
            try
            {
                send(prompt);
            }
            catch (InvalidOperationException e)
            {
                // Nothing went: say why, and keep what was typed.
                SetNote(e.Message, true);
                btnSend.Focus();
                return;
            }
            Close();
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

        /// <summary>The list's button: shows the choice and a chevron; Up and Down change it, Enter, Space or Alt+Down open the list.</summary>
        class ChoiceButton : LookButton
        {
            public string[] Choices = new string[0];
            public int Index;
            public event Action<int> Chosen;

            public ChoiceButton() : base("")
            {
                Picker = true;
                AccessibleRole = AccessibleRole.ComboBox;
            }

            protected override bool IsInputKey(Keys keyData)
            {
                if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Home || keyData == Keys.End) return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Down && e.Alt) { e.Handled = true; OnClick(EventArgs.Empty); return; }
                int to = -1;
                if (e.Modifiers == Keys.None)
                {
                    if (e.KeyCode == Keys.Up) to = Index - 1;
                    else if (e.KeyCode == Keys.Down) to = Index + 1;
                    else if (e.KeyCode == Keys.Home) to = 0;
                    else if (e.KeyCode == Keys.End) to = Choices.Length - 1;
                }
                if (to >= 0 && to < Choices.Length)
                {
                    e.Handled = true;
                    if (Chosen != null) Chosen(to);
                    return;
                }
                if (to != -1) { e.Handled = true; return; }
                base.OnKeyDown(e);
            }
        }
    }
}
