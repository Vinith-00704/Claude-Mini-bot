// The bot's own menu, in the Claude look: one card with an ink outline and a hard
// offset shadow, square corners, the crab and its state on top, then the rows.
// The bot's right-click, the menu key in the panel and the tray icon all open it.
//
// It is built from data (a list of MenuSpec), so the menu is written once in App.
// Each row that can take the focus is a child control of its own, so screen
// readers see a menu of items with names, states and roles. It works by mouse
// (hover moves the focus, click runs, hovering a submenu row opens it) and by
// keyboard (arrows, Home, End, Enter, Space, Esc, the menu key).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniBot
{
    public enum MenuKind { Header, Action, Toggle, Submenu, Separator, QuickRow, Footer }

    /// <summary>One entry of the menu. QuickRow and Footer hold their buttons, and Submenu its rows, in Children.</summary>
    public class MenuSpec
    {
        public MenuKind Kind;
        public string Text, Hint, Chip;     // Hint: a key on the right, or (on a row that is off) why, under the text
        public bool On, Enabled = true, Danger;
        public Action Run;
        public List<MenuSpec> Children;
        public string AccessibleName;       // when the words read aloud differ from the words shown
    }

    public class ThemedPopup : Form
    {
        const int HoverMs = 300;

        /// <summary>The menu went away, whether something ran or not.</summary>
        public new event Action Closed;

        readonly Palette pal;
        readonly Look look;
        readonly ThemedPopup parent;       // the menu this one opened from, for a submenu
        readonly MenuRow ownerRow;          // ...and its row
        readonly List<MenuRow> rows = new List<MenuRow>();   // every row that can take the focus, top to bottom
        readonly List<KeyValuePair<MenuSpec, Rectangle>> bands = new List<KeyValuePair<MenuSpec, Rectangle>>();   // the header and the separators
        readonly Timer hover = new Timer();
        readonly Timer watch = new Timer();   // the menu itself: closes it if Windows never let it be the front window
        readonly Font font, bold, nameFont, mono, tag;
        Bitmap icon;
        MenuRow hoverRow;
        ThemedPopup child;
        Rectangle card;
        IntPtr front;
        IntPtr frontAtOpen;      // the front window just after the menu asked to be it
        int gutter;
        bool quiet, closing, ran, giveBack, menuKeyDown;
        bool wasFront, buttonDown;

        ThemedPopup(List<MenuSpec> items, Palette palette, Look header, ThemedPopup from, MenuRow row)
        {
            pal = palette;
            look = header;
            parent = from;
            ownerRow = row;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            BackColor = pal.Card;
            Text = "Mini Bot menu";
            AccessibleRole = AccessibleRole.MenuPopup;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            font = Ui.Sans(9.5f);
            bold = Ui.Sans(9.5f, FontStyle.Bold);
            nameFont = Ui.Sans(10.5f, FontStyle.Bold);
            mono = Ui.Mono(8f);
            tag = Ui.Mono(7.5f, FontStyle.Bold);
            hover.Interval = HoverMs;
            hover.Tick += delegate { OnHoverTimer(); };
            watch.Interval = 50;
            watch.Tick += delegate { OnWatch(); };
            Disposed += delegate
            {
                hover.Dispose();
                watch.Dispose();
                font.Dispose(); bold.Dispose(); nameFont.Dispose(); mono.Dispose(); tag.Dispose();
                if (icon != null) icon.Dispose();
            };
            Build(items ?? new List<MenuSpec>());
        }

        /// <summary>Opens the menu at a point on the screen (the pointer, or beside the bot), whole on that screen, with the focus on its first row.</summary>
        public static ThemedPopup Open(Point at, List<MenuSpec> items, Palette p, Look header)
        {
            IntPtr front = FrontToGiveBack();
            var popup = new ThemedPopup(items, p, header, null, null);
            popup.front = front;
            string name = header != null ? header.Name : "";
            foreach (var s in items) if (s.Kind == MenuKind.Header && !string.IsNullOrEmpty(s.Text)) name = s.Text;
            popup.AccessibleName = (name.Length > 0 ? name : "Mini Bot") + " menu";
            popup.PlaceAt(at);
            popup.Show();
            popup.Activate();
            Native.SetForegroundWindow(popup.Handle);
            popup.MoveToEnd(false);   // the first row: the form may already have put the focus there itself
            popup.StartWatch();
            return popup;
        }

        // ---- when Windows keeps the front from it ----

        const int VK_LBUTTON = 0x01, VK_RBUTTON = 0x02, VK_MBUTTON = 0x04;

        static bool AnyButtonDown()
        {
            return (Native.GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 || (Native.GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0
                || (Native.GetAsyncKeyState(VK_MBUTTON) & 0x8000) != 0;
        }

        /// <summary>
        /// The menu closes when it loses the focus, but Windows may refuse to make it the front window at all (opened
        /// from the tray while another program holds the front). Then it watches instead: the next click outside it, or
        /// another window coming to the front, closes it, so it never stays on top by itself.
        /// </summary>
        void StartWatch()
        {
            frontAtOpen = Win.GetForegroundWindow();
            buttonDown = AnyButtonDown();   // the press that opened it is not a click elsewhere
            watch.Start();
        }

        bool InTree(IntPtr hwnd)
        {
            for (var p = this; p != null; p = p.child)
                if (!p.IsDisposed && p.IsHandleCreated && p.Handle == hwnd) return true;
            return false;
        }

        bool TreeContains(Point screen)
        {
            for (var p = this; p != null; p = p.child)
                if (!p.IsDisposed && p.Visible && p.Bounds.Contains(screen)) return true;
            return false;
        }

        void OnWatch()
        {
            if (closing || IsDisposed) { watch.Stop(); return; }
            IntPtr fg = Win.GetForegroundWindow();
            if (InTree(fg)) { wasFront = true; return; }
            // It was the front window once: losing the focus closes it (OnDeactivate).
            if (wasFront) { watch.Stop(); return; }
            bool down = AnyButtonDown();
            bool pressed = down && !buttonDown;
            buttonDown = down;
            // The front window can read as none for a moment while it changes hands.
            if (fg != IntPtr.Zero && frontAtOpen == IntPtr.Zero) frontAtOpen = fg;
            bool otherFront = fg != IntPtr.Zero && fg != frontAtOpen;
            if (otherFront || (pressed && !TreeContains(Cursor.Position))) Close();
        }

        // Shown on top of everything, as a tool window (no taskbar button, not in Alt+Tab). Topmost is set here and not
        // with TopMost, which would make even a submenu opened by hovering take the focus.
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_TOOLWINDOW | 0x8 /* WS_EX_TOPMOST */;
                return p;
            }
        }

        protected override bool ShowWithoutActivation { get { return quiet; } }

        ThemedPopup Root { get { return parent == null ? this : parent.Root; } }

        int CardWidth { get { return card.Width; } }

        /// <summary>The header's picture of the bot: two screen pixels to a cell of its art (three and more on a larger scale), as the crab is drawn.</summary>
        static int IconPx() { return (int)Math.Ceiling(24 * Math.Max(2, Ui.Px(2)) / 0.92f) + 1; }

        /// <summary>How far down the picture the art's middle is: the crab is drawn at the top of its square, a bot's own art in the middle.</summary>
        int IconMiddle()
        {
            int px = IconPx();
            if (look == null) return px / 2;
            return Painter.IconMiddle(look, px);
        }

        // ---- building ----

        void Build(List<MenuSpec> items)
        {
            int line = Ui.Px(Ui.Outline);
            int inset = line + Ui.Px(4);
            foreach (var s in items)
                if (s.Kind == MenuKind.Action && s.On) gutter = Ui.Px(16);
            int width = Math.Min(Ui.Px(400), Math.Max(parent == null ? Ui.Px(280) : Ui.Px(210), NeededWidth(items) + 2 * inset));
            int inner = width - 2 * inset;
            int y = line;
            bool first = true;
            int group = 0;
            foreach (var s in items)
            {
                switch (s.Kind)
                {
                    case MenuKind.Header:
                        int h = Ui.Px(54);
                        bands.Add(new KeyValuePair<MenuSpec, Rectangle>(s, new Rectangle(line, y, width - 2 * line, h)));
                        y += h + line + Ui.Px(4);
                        if (look != null) icon = Painter.RenderIcon(look, IconPx());
                        break;
                    case MenuKind.Separator:
                        if (first) break;
                        bands.Add(new KeyValuePair<MenuSpec, Rectangle>(s, new Rectangle(line, y, width - 2 * line, Ui.Px(11))));
                        y += Ui.Px(11);
                        break;
                    case MenuKind.QuickRow:
                    case MenuKind.Footer:
                        var buttons = s.Children ?? new List<MenuSpec>();
                        if (buttons.Count == 0) break;
                        group++;
                        int columns = s.Kind == MenuKind.QuickRow ? Math.Min(2, buttons.Count) : buttons.Count;
                        int cellH = s.Kind == MenuKind.QuickRow ? Ui.Px(50) : Ui.Px(42);
                        int cellW = inner / columns;
                        y += Ui.Px(2);
                        for (int i = 0; i < buttons.Count; i++)
                        {
                            var b = AddRow(buttons[i], group);
                            int col = i % columns, r = i / columns;
                            b.Bounds = new Rectangle(inset + col * cellW, y + r * cellH, col == columns - 1 ? inner - col * cellW : cellW, cellH);
                        }
                        y += ((buttons.Count + columns - 1) / columns) * cellH + Ui.Px(2);
                        break;
                    default:
                        if (first) y += Ui.Px(4);
                        var row = AddRow(s, 0);
                        int rowH = !s.Enabled && !string.IsNullOrEmpty(s.Hint) ? Ui.Px(46) : Ui.Px(30);
                        row.Bounds = new Rectangle(inset, y, inner, rowH);
                        y += rowH;
                        break;
                }
                first = false;
            }
            y += Ui.Px(4) + line;
            card = new Rectangle(0, 0, width, y);
            int shadow = Ui.Px(Ui.ShadowCard);
            ClientSize = new Size(width + shadow, y + shadow);
            Region = Shapes.CardRegion(card, Ui.ShadowCard);
        }

        MenuRow AddRow(MenuSpec s, int group)
        {
            var row = new MenuRow(this, s, group);
            rows.Add(row);
            Controls.Add(row);
            return row;
        }

        const TextFormatFlags OneLine = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

        int Measure(string text, Font f) { return string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, f, Size.Empty, OneLine).Width; }

        int ChipWidth(string chip) { return string.IsNullOrEmpty(chip) ? 0 : Math.Min(Ui.Px(120), Measure(chip.ToUpperInvariant(), tag) + Ui.Px(14)); }

        int SwitchWidth() { return Measure("OFF", tag) + Ui.Px(6) + Ui.Px(30); }

        /// <summary>The card's width that shows every row whole (a long bot name is cut short with an ellipsis instead).</summary>
        int NeededWidth(List<MenuSpec> items)
        {
            int need = 0;
            foreach (var s in items)
            {
                int w = 0;
                switch (s.Kind)
                {
                    case MenuKind.Header:
                        w = Ui.Px(12) + IconPx() + Ui.Px(10) + Math.Min(Ui.Px(220), Measure(s.Text, nameFont)) + Ui.Px(12);
                        break;
                    case MenuKind.QuickRow:
                    case MenuKind.Footer:
                        if (s.Children == null || s.Children.Count == 0) break;
                        int columns = s.Kind == MenuKind.QuickRow ? Math.Min(2, s.Children.Count) : s.Children.Count;
                        int widest = 0;
                        foreach (var b in s.Children) widest = Math.Max(widest, Math.Max(Measure(b.Text, bold), Measure(b.Hint, mono)));
                        w = columns * (widest + Ui.Px(28) + Ui.Px(Ui.ShadowButton));
                        break;
                    case MenuKind.Separator:
                        break;
                    default:
                        int text = Measure(s.Text, s.Danger ? bold : font);
                        int right = s.Kind == MenuKind.Toggle ? SwitchWidth()
                            : s.Kind == MenuKind.Submenu ? ChipWidth(s.Chip) + Ui.Px(8) + Ui.Px(12)
                            : s.Enabled ? Measure(s.Hint, mono) : 0;
                        w = Ui.Px(10) + gutter + text + Ui.Px(24) + right + Ui.Px(10);
                        // A row that is off says why on a line of its own, under the text.
                        if (!s.Enabled) w = Math.Max(w, Ui.Px(10) + gutter + Measure(s.Hint, mono) + Ui.Px(16));
                        break;
                }
                need = Math.Max(need, w);
            }
            return need;
        }

        // ---- where it goes ----

        void PlaceAt(Point at)
        {
            var work = Screen.FromPoint(at).WorkingArea;
            int x = at.X, y = at.Y;
            // Down and right from the point; up and left where there is no room.
            if (x + Width > work.Right) x = at.X - Width;
            if (y + Height > work.Bottom) y = at.Y - Height;
            Location = new Point(Math.Max(work.Left, Math.Min(x, work.Right - Width)), Math.Max(work.Top, Math.Min(y, work.Bottom - Height)));
        }

        /// <summary>A submenu: beside its row, on the right where there is room, else on the left; its first row level with the row.</summary>
        void PlaceBeside(MenuRow row)
        {
            var at = row.RectangleToScreen(row.ClientRectangle);
            var work = Screen.FromRectangle(at).WorkingArea;
            int overlap = Ui.Px(Ui.Outline);
            int x = parent.Left + parent.CardWidth - overlap;
            if (x + Width > work.Right) x = parent.Left - card.Width + overlap;
            int y = at.Top - Ui.Px(Ui.Outline) - Ui.Px(4);
            Location = new Point(Math.Max(work.Left, Math.Min(x, work.Right - Width)), Math.Max(work.Top, Math.Min(y, work.Bottom - Height)));
        }

        /// <summary>
        /// The window to give the front back to when the menu is closed without running anything. The bot takes the
        /// front with the click that opens the menu, so for the bot it is the window the person was in before.
        /// </summary>
        static IntPtr FrontToGiveBack()
        {
            IntPtr front = Win.GetForegroundWindow();
            if (front == IntPtr.Zero) return IntPtr.Zero;
            uint pid;
            Native.GetWindowThreadProcessId(front, out pid);
            uint me = (uint)Process.GetCurrentProcess().Id;
            if (pid != me || !(Control.FromHandle(front) is BotWindow)) return front;
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate (IntPtr hwnd, IntPtr unused)
            {
                if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;
                if (Win.GetWindow(hwnd, Win.GW_OWNER) != IntPtr.Zero) return true;
                // Tool windows and always-on-top ones (side bars, overlays) are not where the person was typing.
                if ((Win.GetWindowLong(hwnd, Win.GWL_EXSTYLE) & (Native.WS_EX_TOOLWINDOW | 0x8 /* WS_EX_TOPMOST */)) != 0) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (Native.GetWindowTextLength(hwnd) == 0) return true;
                uint owner;
                Native.GetWindowThreadProcessId(hwnd, out owner);
                if (owner == me) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        // ---- the keyboard ----

        MenuRow FocusedRow()
        {
            foreach (var r in rows) if (r.Focused) return r;
            return null;
        }

        /// <summary>The next row that can take the focus, `step` down (or up), round from the end to the start.</summary>
        void Step(int step)
        {
            CloseChild();
            if (rows.Count == 0) return;
            int start = rows.IndexOf(FocusedRow());
            if (start < 0) start = step > 0 ? -1 : rows.Count;
            for (int k = 1; k <= rows.Count; k++)
            {
                int j = ((start + step * k) % rows.Count + rows.Count) % rows.Count;
                if (rows[j].Enabled) { rows[j].Focus(); return; }
            }
        }

        void MoveToEnd(bool last)
        {
            CloseChild();
            for (int k = 0; k < rows.Count; k++)
            {
                var r = rows[last ? rows.Count - 1 - k : k];
                if (r.Enabled) { r.Focus(); return; }
            }
        }

        /// <summary>The button beside this one in the same quick row or footer, or null.</summary>
        MenuRow Beside(MenuRow row, int step)
        {
            if (row == null || row.Group == 0) return null;
            for (int j = rows.IndexOf(row) + step; j >= 0 && j < rows.Count && rows[j].Group == row.Group; j += step)
                if (rows[j].Enabled) return rows[j];
            return null;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var row = FocusedRow();
            switch (keyData)
            {
                case Keys.Down:
                case Keys.Tab:
                    Step(1);
                    return true;
                case Keys.Up:
                case Keys.Shift | Keys.Tab:
                    Step(-1);
                    return true;
                case Keys.Home:
                    MoveToEnd(false);
                    return true;
                case Keys.End:
                    MoveToEnd(true);
                    return true;
                case Keys.Enter:
                case Keys.Space:
                    if (row != null) Choose(row);
                    return true;
                case Keys.Right:
                    var next = Beside(row, 1);
                    if (next != null) next.Focus();
                    else if (row != null && row.Spec.Kind == MenuKind.Submenu) OpenChild(row, true);
                    return true;
                case Keys.Left:
                    var before = Beside(row, -1);
                    if (before != null) before.Focus();
                    else Back();
                    return true;
                case Keys.Escape:
                    Back();
                    return true;
                case Keys.Apps:
                case Keys.Shift | Keys.F10:
                    // Closed when the key comes up, so the window that gets the front back never sees half a key press.
                    menuKeyDown = true;
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (menuKeyDown && (e.KeyCode == Keys.Apps || e.KeyCode == Keys.F10))
            {
                e.Handled = true;
                Root.CloseGivingBack();
                return;
            }
            // The menu key that opened this menu comes up here: it is the end of that press, not a new one.
            if (e.KeyCode == Keys.Apps || e.KeyCode == Keys.F10) { e.Handled = true; return; }
            base.OnKeyUp(e);
        }

        /// <summary>Left or Esc: a submenu closes, back to its row; the menu itself closes and the window that was in front gets it back.</summary>
        void Back()
        {
            if (parent == null) { CloseGivingBack(); return; }
            closing = true;
            parent.Activate();
            if (ownerRow != null && !ownerRow.IsDisposed) ownerRow.Focus();
            Close();
        }

        void CloseGivingBack()
        {
            giveBack = true;
            Close();
        }

        // ---- the mouse ----

        internal void HoverOn(MenuRow row)
        {
            if (closing || !row.Enabled) return;
            if (!row.Focused) row.Focus();
            hoverRow = row;
            hover.Stop();
            bool opens = row.Spec.Kind == MenuKind.Submenu;
            if (child != null && child.ownerRow == row) return;
            if (opens || child != null) hover.Start();
        }

        void OnHoverTimer()
        {
            hover.Stop();
            var row = hoverRow;
            if (closing || row == null || row.IsDisposed || !row.Focused) return;
            if (row.Spec.Kind == MenuKind.Submenu) OpenChild(row, false);
            else CloseChild();
        }

        // ---- running a row ----

        internal void Choose(MenuRow row)
        {
            var s = row.Spec;
            if (closing || !s.Enabled) return;
            if (s.Kind == MenuKind.Submenu) { OpenChild(row, true); return; }
            Root.Finish(s.Run);
        }

        /// <summary>
        /// The menu goes out of sight at once, the row's action runs, then the menu closes. It stays the active window
        /// while the action runs, so what the action opens (the panel, Customize, a question) can take the front from it.
        /// It is hidden where it is (an empty shape: nothing drawn, no clicks), not moved away, so a question that takes
        /// it as its owner (a name to type, "Turn off?") opens where the menu was, on the screen the person is looking at.
        /// </summary>
        void Finish(Action run)
        {
            ran = true;
            for (var p = this; p != null; p = p.child)
            {
                p.closing = true;
                p.hover.Stop();
                p.watch.Stop();
                var old = p.Region;
                p.Region = new Region(Rectangle.Empty);
                if (old != null) old.Dispose();
            }
            try { if (run != null) run(); }
            finally { if (!IsDisposed) Close(); }
        }

        void OpenChild(MenuRow row, bool focusFirst)
        {
            hover.Stop();
            if (child != null && child.ownerRow == row && !child.IsDisposed)
            {
                if (focusFirst) { child.Activate(); child.MoveToEnd(false); }
                return;
            }
            CloseChild();
            if (row.Spec.Children == null || row.Spec.Children.Count == 0) return;
            child = new ThemedPopup(row.Spec.Children, pal, null, this, row);
            child.AccessibleName = row.Spec.Text + " menu";
            child.quiet = !focusFirst;
            child.PlaceBeside(row);
            child.Show();
            if (focusFirst) { child.Activate(); child.MoveToEnd(false); }
        }

        void CloseChild()
        {
            if (child == null) return;
            var c = child;
            child = null;
            if (!c.IsDisposed) c.Close();
        }

        // ---- closing ----

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (closing || !IsHandleCreated) return;
            // Looked at once the focus has landed: moving into a submenu or back keeps the menu; anywhere else closes it.
            BeginInvoke(new Action(delegate
            {
                if (closing || IsDisposed) return;
                var active = Form.ActiveForm as ThemedPopup;
                if (active != null && active.Root == Root) return;
                Root.Close();
            }));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true;
            hover.Stop();
            watch.Stop();
            CloseChild();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (parent != null && parent.child == this) parent.child = null;
            // Closed without running anything: the window that was in front before the menu gets the front back.
            if (parent == null && giveBack && !ran && front != IntPtr.Zero) Native.SetForegroundWindow(front);
            base.OnFormClosed(e);
            if (parent == null && Closed != null) Closed();
        }

        // ---- drawing ----

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Shapes.Card(g, card, pal, null);
            int line = Ui.Px(Ui.Outline);
            foreach (var band in bands)
            {
                var r = band.Value;
                if (band.Key.Kind == MenuKind.Separator)
                {
                    int x0 = r.X + Ui.Px(14);
                    using (var b = new SolidBrush(pal.Ink3)) g.FillRectangle(b, x0, r.Y + r.Height / 2, r.Right - Ui.Px(14) - x0, Math.Max(1, Ui.Px(1)));
                    continue;
                }
                // The header: the bot as it looks, its name, and what it is doing, on the title bar's colour above an ink rule.
                using (var b = new SolidBrush(pal.CardBar)) g.FillRectangle(b, r);
                using (var b = new SolidBrush(pal.Fg)) g.FillRectangle(b, r.X, r.Bottom, r.Width, line);
                int x = r.X + Ui.Px(12);
                if (icon != null) g.DrawImageUnscaled(icon, x, r.Y + r.Height / 2 - IconMiddle());
                x += IconPx() + Ui.Px(10);
                int mid = r.Y + r.Height / 2;
                TextRenderer.DrawText(g, band.Key.Text ?? "", nameFont, new Rectangle(x, mid - nameFont.Height, r.Right - x - Ui.Px(10), nameFont.Height), pal.Fg, OneLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Bottom);
                TextRenderer.DrawText(g, band.Key.Hint ?? "", mono, new Rectangle(x, mid + Ui.Px(1), r.Right - x - Ui.Px(10), mono.Height + Ui.Px(2)), pal.Ink2, OneLine | TextFormatFlags.EndEllipsis);
            }
        }

        internal void PaintRow(MenuRow row, Graphics g)
        {
            g.Clear(pal.Card);
            if (row.Group != 0) PaintButton(row, g); else PaintLine(row, g);
            // The focus: an accent outline, the same for the mouse and the keyboard.
            if (row.Focused) Shapes.Frame(g, row.ClientRectangle, pal.Accent, Ui.Px(2));
        }

        void PaintLine(MenuRow row, Graphics g)
        {
            var s = row.Spec;
            var r = row.ClientRectangle;
            if (row.Focused) using (var b = new SolidBrush(pal.Soft)) g.FillRectangle(b, r);
            Color ink = !s.Enabled ? pal.Ink3 : s.Danger && s.Kind != MenuKind.Submenu ? pal.Danger : pal.Fg;
            bool twoLines = !s.Enabled && !string.IsNullOrEmpty(s.Hint);
            int lineH = Ui.Px(30);
            int x = Ui.Px(10);
            if (gutter > 0)
            {
                // The current one of a choice (the bot in use, the session talked to): a small accent square.
                if (s.On && s.Kind == MenuKind.Action)
                {
                    int dot = Ui.Px(7);
                    using (var b = new SolidBrush(pal.Accent)) g.FillRectangle(b, x, (lineH - dot) / 2, dot, dot);
                }
                x += gutter;
            }
            int right = r.Width - Ui.Px(10);
            switch (s.Kind)
            {
                case MenuKind.Toggle:
                    right = DrawSwitch(g, right, lineH / 2, s.On, s.Enabled);
                    break;
                case MenuKind.Submenu:
                    DrawArrow(g, right - Ui.Px(4), lineH / 2, s.Enabled ? pal.Ink2 : pal.Ink3);
                    right -= Ui.Px(12);
                    if (!string.IsNullOrEmpty(s.Chip))
                    {
                        Color c = !s.Enabled ? pal.Ink3 : s.Danger ? pal.Danger : s.On ? pal.Ok : pal.Ink2;
                        right = DrawChip(g, s.Chip, right, lineH / 2, c) - Ui.Px(8);
                    }
                    break;
                default:
                    if (s.Enabled && !string.IsNullOrEmpty(s.Hint))
                    {
                        int w = Measure(s.Hint, mono);
                        TextRenderer.DrawText(g, s.Hint, mono, new Rectangle(right - w, 0, w, lineH), pal.Ink3, OneLine | TextFormatFlags.VerticalCenter);
                        right -= w + Ui.Px(12);
                    }
                    break;
            }
            TextRenderer.DrawText(g, s.Text ?? "", s.Danger && s.Enabled ? bold : font, new Rectangle(x, 0, Math.Max(0, right - x), lineH), ink,
                OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (twoLines)
                TextRenderer.DrawText(g, s.Hint, mono, new Rectangle(x, lineH - Ui.Px(8), r.Width - x - Ui.Px(10), r.Height - lineH + Ui.Px(6)), pal.Ink3,
                    OneLine | TextFormatFlags.EndEllipsis);
        }

        /// <summary>The look's switch: a square track with an ink outline, orange when on, and the word beside it. Returns where its left edge is.</summary>
        int DrawSwitch(Graphics g, int right, int cy, bool on, bool enabled)
        {
            int line = Ui.Px(Ui.Outline);
            int tw = Ui.Px(30), th = Ui.Px(16);
            var track = new Rectangle(right - tw, cy - th / 2, tw, th);
            using (var b = new SolidBrush(on ? pal.Accent : pal.Card)) g.FillRectangle(b, track);
            Shapes.Frame(g, track, enabled ? pal.Fg : pal.Ink3, line);
            int knob = th - 4 * line;
            var k = new Rectangle(on ? track.Right - 2 * line - knob : track.X + 2 * line, track.Y + 2 * line, knob, knob);
            using (var b = new SolidBrush(on ? pal.OnAccent : pal.Ink3)) g.FillRectangle(b, k);
            string word = on ? "ON" : "OFF";
            int ww = Measure("OFF", tag);
            TextRenderer.DrawText(g, word, tag, new Rectangle(track.X - Ui.Px(6) - ww, cy - th / 2, ww, th), on ? pal.Fg : pal.Ink2,
                OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            return track.X - Ui.Px(6) - ww - Ui.Px(12);
        }

        /// <summary>A small bordered tag in capitals, ending at `right`. Returns its left edge.</summary>
        int DrawChip(Graphics g, string chip, int right, int cy, Color colour)
        {
            int w = ChipWidth(chip), h = Ui.Px(18);
            var r = new Rectangle(right - w, cy - h / 2, w, h);
            Shapes.Frame(g, r, colour, Ui.Px(Ui.Outline));
            TextRenderer.DrawText(g, chip.ToUpperInvariant(), tag, Rectangle.Inflate(r, -Ui.Px(5), 0), colour,
                OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            return r.X;
        }

        void DrawArrow(Graphics g, int cx, int cy, Color colour)
        {
            float u = Ui.Px(4);
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(colour))
                g.FillPolygon(b, new[] { new PointF(cx - u * 0.6f, cy - u), new PointF(cx + u * 0.6f, cy), new PointF(cx - u * 0.6f, cy + u) });
            g.SmoothingMode = keep;
        }

        /// <summary>A button of the quick row or the footer: outlined, with the look's button shadow; pressed, it moves into its shadow.</summary>
        void PaintButton(MenuRow row, Graphics g)
        {
            var s = row.Spec;
            int ring = Ui.Px(3), sh = Ui.Px(Ui.ShadowButton);
            var r = row.ClientRectangle;
            var btn = new Rectangle(ring, ring, r.Width - 2 * ring - sh, r.Height - 2 * ring - sh);
            int shadow = Ui.ShadowButton;
            if (row.Pressed) { btn.Offset(Ui.Px(2), Ui.Px(2)); shadow = 1; }
            Shapes.HardShadow(g, btn, pal, shadow);
            using (var b = new SolidBrush(row.Focused ? pal.Soft : pal.Card)) g.FillRectangle(b, btn);
            Color edge = !s.Enabled ? pal.Ink3 : s.Danger ? pal.Danger : pal.Fg;
            Shapes.Frame(g, btn, edge, Ui.Px(Ui.Outline));
            Color ink = !s.Enabled ? pal.Ink3 : s.Danger ? pal.Danger : pal.Fg;
            var inside = Rectangle.Inflate(btn, -Ui.Px(6), 0);
            if (string.IsNullOrEmpty(s.Hint))
            {
                TextRenderer.DrawText(g, s.Text ?? "", bold, inside, ink, OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
                return;
            }
            int total = bold.Height + mono.Height;
            int top = btn.Y + (btn.Height - total) / 2;
            TextRenderer.DrawText(g, s.Text ?? "", bold, new Rectangle(inside.X, top, inside.Width, bold.Height), ink, OneLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, s.Hint, mono, new Rectangle(inside.X, top + bold.Height, inside.Width, mono.Height), pal.Ink3, OneLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>One row or button of the menu, a control of its own so that it can hold the focus and be read out.</summary>
    public class MenuRow : Control
    {
        internal readonly ThemedPopup Popup;
        public readonly MenuSpec Spec;
        internal readonly int Group;    // the quick row or footer it is a button of; 0 for a row
        internal bool Pressed;

        internal MenuRow(ThemedPopup popup, MenuSpec spec, int group)
        {
            Popup = popup;
            Spec = spec;
            Group = group;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Enabled = spec.Enabled;
            Text = spec.Text ?? "";
            AccessibleRole = spec.Kind == MenuKind.Toggle ? AccessibleRole.CheckButton : AccessibleRole.MenuItem;
            AccessibleName = !string.IsNullOrEmpty(spec.AccessibleName) ? spec.AccessibleName
                : Text + (string.IsNullOrEmpty(spec.Chip) ? "" : ", " + spec.Chip);
            // The state in words (a custom accessible object would need an assembly the overlay does not load).
            string hint = string.IsNullOrEmpty(spec.Hint) ? null : spec.Hint;
            AccessibleDescription = spec.Kind == MenuKind.Toggle ? (spec.On ? "on" : "off")
                : spec.Kind == MenuKind.Submenu ? "has a submenu"
                : spec.On ? (hint == null ? "current" : "current, " + hint)
                : hint;
            AccessibleDefaultActionDescription = spec.Kind == MenuKind.Submenu ? "Open"
                : spec.Kind == MenuKind.Toggle ? (spec.On ? "Turn off" : "Turn on") : "Run";
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Popup.HoverOn(this); }
        protected override void OnMouseLeave(EventArgs e) { Pressed = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !Pressed) return;
            Pressed = false;
            Invalidate();
            if (ClientRectangle.Contains(e.Location)) Popup.Choose(this);
        }

        protected override void OnPaint(PaintEventArgs e) { Popup.PaintRow(this, e.Graphics); }
    }
}
