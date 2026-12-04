// The PC status panel: the strip's numbers and the rest, in the Claude look. Outlined cards with the hard shadow and
// title bars: processor, memory, graphics and graphics memory (each with a stepped line of the last 60 s), the
// temperatures (System and Graphics, never "CPU"), the system drive, the battery and the network. A reading the PC
// does not give reads "not available", never a guess.
//
// It can be moved by its title bar, stays on top, and closes with Esc or its close button, the only button in it. A
// small Mini in the title bar wears the reaction of the moment (fanning itself while it is hot). The lines' history
// lives in this window's memory only and is gone when it closes. Like the strip, it is kept out of every screen
// capture: nothing in it goes to Claude.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniBot
{
    public class StatusPanel : Form
    {
        const int History = 30;   // 60 s of readings at 2 s

        readonly Palette pal;
        readonly Font big, mid, label, small, titleFont;
        readonly Timer timer = new Timer { Interval = 80 };
        readonly DateTime opened = DateTime.UtcNow;
        readonly List<double?> cpuLine = new List<double?>(), memLine = new List<double?>(), gpuLine = new List<double?>(), vramLine = new List<double?>();
        readonly StatCard cpu, mem, gpu, vram, temp, drive, battery, network;
        readonly StatCard footer;
        readonly CloseBox close;
        Readings readings;
        DateTime lastAt = DateTime.MinValue;
        Look mini;
        PoseOverride worn;
        string miniKey = "";
        Rectangle card, bar, miniRect;
        bool dragging;
        Point dragFrom, dragStart;

        public StatusPanel(Palette p)
        {
            pal = p;
            big = Ui.Mono(13f, FontStyle.Bold);
            mid = Ui.Mono(11f, FontStyle.Bold);
            label = Ui.Sans(9f);
            small = Ui.Mono(8.5f);
            titleFont = Ui.Mono(9f, FontStyle.Bold);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            BackColor = pal.Card;
            Text = "PC status";
            AccessibleName = "PC status";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            cpu = AddCard("Processor");
            mem = AddCard("Memory");
            gpu = AddCard("Graphics");
            vram = AddCard("VRAM");
            vram.Spoken = "Graphics memory";
            temp = AddCard("Temperature");
            drive = AddCard("Drive");
            battery = AddCard("Battery");
            network = AddCard("Network");
            footer = AddCard(null);
            close = new CloseBox(this);
            Controls.Add(close);
            Arrange();

            timer.Tick += delegate { OnTimer(); };
            HandleCreated += delegate { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); };
            Shown += delegate { timer.Start(); close.Focus(); };
            Disposed += delegate
            {
                timer.Stop();
                timer.Dispose();
                big.Dispose(); mid.Dispose(); label.Dispose(); small.Dispose(); titleFont.Dispose();
            };
            Fill();
        }

        // Shown on top of everything, as a tool window (no taskbar button, not in Alt+Tab).
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return p;
            }
        }

        StatCard AddCard(string title)
        {
            var c = new StatCard(this, title);
            Controls.Add(c);
            return c;
        }

        // ---- layout: about 420 x 520 at 100% ----

        void Arrange()
        {
            int line = Ui.Px(Ui.Outline), sh = Ui.Px(Ui.ShadowCard);
            int width = Ui.Px(420), pad = Ui.Px(12), gap = Ui.Px(10);
            bar = new Rectangle(line, line, width - 2 * line, Ui.Px(38));
            int left = pad, inner = width - 2 * pad;
            int y = bar.Bottom + line + pad;
            int half = (inner - gap) / 2, third = (inner - 2 * gap) / 3;
            cpu.SetBounds(left, y, half + sh, Ui.Px(120));
            mem.SetBounds(left + half + gap, y, inner - half - gap + sh, Ui.Px(120));
            y += Ui.Px(120) + gap;
            gpu.SetBounds(left, y, half + sh, Ui.Px(108));
            vram.SetBounds(left + half + gap, y, inner - half - gap + sh, Ui.Px(108));
            y += Ui.Px(108) + gap;
            temp.SetBounds(left, y, inner + sh, Ui.Px(72));
            y += Ui.Px(72) + gap;
            drive.SetBounds(left, y, third + sh, Ui.Px(90));
            battery.SetBounds(left + third + gap, y, third + sh, Ui.Px(90));
            network.SetBounds(left + 2 * (third + gap), y, inner - 2 * (third + gap) + sh, Ui.Px(90));
            y += Ui.Px(90) + gap;
            footer.SetBounds(left, y, inner + sh, Ui.Px(28));
            y += Ui.Px(28) + pad + line;
            card = new Rectangle(0, 0, width, y);
            int box = Ui.Px(28);
            close.SetBounds(bar.Right - Ui.Px(8) - box, bar.Y + (bar.Height - box) / 2, box, box);
            int u = Math.Max(1, Ui.Px(1));
            miniRect = new Rectangle(bar.X + Ui.Px(8), bar.Y + Ui.Px(2), (24 + 2 * Painter.SideCells) * u, bar.Height - Ui.Px(4));
            ClientSize = new Size(width + sh, y + sh);
            Region = Shapes.CardRegion(card, Ui.ShadowCard);
        }

        /// <summary>Opens beside the bot's home, on the side with room, whole on its screen and off the strip at the top of the main screen.</summary>
        public void PlaceBeside(Rectangle home, Rectangle work)
        {
            int gap = Ui.Px(8);
            int x = home.Right + gap;
            if (x + Width > work.Right) x = home.Left - gap - Width;
            int y = home.Bottom - Height;
            if (y < work.Top) y = home.Top;
            x = Math.Max(work.Left, Math.Min(x, work.Right - Width));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - Height));
            var primary = Screen.PrimaryScreen.WorkingArea;
            var top = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            if (new Rectangle(x, y, Width, Height).IntersectsWith(top)) y = Math.Min(top.Bottom, work.Bottom - Height);
            Location = new Point(x, y);
        }

        // ---- readings ----

        /// <summary>A new round of readings, and the bot as it looks now. The lines take it once.</summary>
        public void Push(Readings r, Look of)
        {
            if (of != null) mini = of;
            if (r == null) return;
            readings = r;
            if (r.At != lastAt)
            {
                lastAt = r.At;
                Add(cpuLine, r.Cpu);
                Add(memLine, r.Memory);
                Add(gpuLine, r.Gpu);
                Add(vramLine, r.Vram);
            }
            Fill();
            Invalidate(miniRect);
        }

        /// <summary>The pose of the reaction playing on the bot now, or null.</summary>
        public void Wear(PoseOverride pose) { worn = pose; }

        static void Add(List<double?> line, double? v)
        {
            line.Add(v);
            while (line.Count > History) line.RemoveAt(0);
        }

        static string Whole(double v) { return ((int)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(); }

        static string Gb(double v) { return v.ToString(v >= 100 ? "0" : "0.#"); }

        Color Ink(double v, bool degrees) { return StatusStrip.InkFor(v, degrees, pal); }

        const string NotAvailable = "not available";

        void Fill()
        {
            var r = readings ?? new Readings();
            bool none = readings == null;

            // Processor and memory: a big number, the line, and a bar.
            Percent(cpu, r.Cpu, null, null, cpuLine, true);
            string memSide = r.MemUsedGb.HasValue && r.MemTotalGb.HasValue ? Gb(r.MemUsedGb.Value) + "/" + Gb(r.MemTotalGb.Value) + " GB" : null;
            string memSpoken = r.MemUsedGb.HasValue && r.MemTotalGb.HasValue ? Gb(r.MemUsedGb.Value) + " of " + Gb(r.MemTotalGb.Value) + " gigabytes" : null;
            Percent(mem, r.Memory, memSide, memSpoken, memLine, true);
            Percent(gpu, r.Gpu, null, null, gpuLine, false);
            // Graphics memory: the share and the total come from nvidia-smi; what is used from Windows. A missing part says so.
            string vSide = null, vSpoken = null;
            if (r.VramUsedGb.HasValue && r.VramTotalGb.HasValue)
            {
                vSide = Gb(r.VramUsedGb.Value) + "/" + Gb(r.VramTotalGb.Value) + " GB";
                vSpoken = Gb(r.VramUsedGb.Value) + " of " + Gb(r.VramTotalGb.Value) + " gigabytes";
            }
            else if (r.VramUsedGb.HasValue)
            {
                vSide = Gb(r.VramUsedGb.Value) + " GB used";
                vSpoken = Gb(r.VramUsedGb.Value) + " gigabytes used, total not available";
            }
            Percent(vram, r.Vram, vSide, vSpoken, vramLine, false);

            // Temperatures: System (the board's sensor) and Graphics, side by side.
            temp.Clear();
            var spoken = new List<string>();
            TempPart(temp, "System ", r.SystemC, spoken, "system");
            temp.Add(new Seg { Text = "      ", Font = label, Ink = pal.Ink2 });
            TempPart(temp, "Graphics ", r.GpuC, spoken, "graphics");
            temp.AccessibleName = "Temperature: " + string.Join(", ", spoken);

            drive.Clear();
            if (r.DriveUsed.HasValue)
            {
                drive.Add(new Seg { Text = Whole(r.DriveUsed.Value) + "%", Font = big, Ink = Ink(r.DriveUsed.Value, false) });
                drive.Add(new Seg { Text = " used", Font = label, Ink = pal.Ink2 });
                if (r.DriveFreeGb.HasValue) drive.Second = Gb(r.DriveFreeGb.Value) + " GB free";
                drive.AccessibleName = "Drive: " + Whole(r.DriveUsed.Value) + " percent used" + (r.DriveFreeGb.HasValue ? ", " + Gb(r.DriveFreeGb.Value) + " gigabytes free" : "");
            }
            else Missing(drive, "Drive");

            battery.Clear();
            if (r.Battery.HasValue)
            {
                battery.Add(new Seg { Text = r.Battery.Value + "%", Font = big, Ink = r.Battery.Value <= 10 ? pal.Danger : r.Battery.Value <= 20 ? pal.Warning : pal.Fg });
                // "charging" only while the battery takes charge; a full one on the charger is "plugged in".
                bool charging = r.BatteryCharging == true;
                string how = charging ? "charging" : r.Charging == true ? "plugged in" : r.Charging == false ? "on battery" : null;
                battery.Bolt = charging;
                battery.Second = how;
                battery.AccessibleName = "Battery: " + r.Battery.Value + " percent" + (how != null ? ", " + how : "");
            }
            else Missing(battery, "Battery");

            network.Clear();
            if (r.Online.HasValue)
            {
                network.Add(new Seg { Text = r.Online.Value ? "Connected" : "Not connected", Font = mid, Ink = r.Online.Value ? pal.Fg : pal.Warning });
                network.AccessibleName = "Network: " + (r.Online.Value ? "connected" : "not connected");
            }
            else Missing(network, "Network");

            if (none)
            {
                // Before the first round nothing is known yet: not "not available", which would say the PC cannot tell.
                foreach (var c in new[] { cpu, mem, gpu, vram, temp, drive, battery, network })
                {
                    c.Clear();
                    c.Add(new Seg { Text = "reading…", Font = label, Ink = pal.Ink3 });
                    c.AccessibleName = (c.Spoken ?? c.Title) + ": reading";
                }
            }
            FillFooter();
            foreach (Control c in Controls)
            {
                // Screen readers read the name or the control's text: both say the same.
                if (c is StatCard && c.Text != c.AccessibleName) c.Text = c.AccessibleName;
                c.Invalidate();
            }
        }

        void Percent(StatCard c, double? v, string side, string sideSpoken, List<double?> line, bool meter)
        {
            c.Clear();
            c.Line = line;
            c.Side = side;
            c.Meter = meter ? v : null;
            c.HasMeter = meter;
            string name = c.Spoken ?? c.Title;
            if (v.HasValue)
            {
                c.Add(new Seg { Text = Whole(v.Value) + "%", Font = big, Ink = Ink(v.Value, false) });
                c.AccessibleName = name + ": " + Whole(v.Value) + " percent" + (sideSpoken != null ? ", " + sideSpoken : "");
            }
            else
            {
                c.Add(new Seg { Text = NotAvailable, Font = label, Ink = pal.Ink3 });
                c.AccessibleName = name + ": " + (sideSpoken != null ? "percent not available, " + sideSpoken : "not available");
            }
        }

        void TempPart(StatCard c, string name, double? v, List<string> spoken, string word)
        {
            c.Add(new Seg { Text = name, Font = label, Ink = pal.Ink2 });
            if (v.HasValue)
            {
                c.Add(new Seg { Text = Whole(v.Value) + "°C", Font = mid, Ink = Ink(v.Value, true) });
                spoken.Add(word + " " + Whole(v.Value) + " degrees");
            }
            else
            {
                c.Add(new Seg { Text = NotAvailable, Font = label, Ink = pal.Ink3 });
                spoken.Add(word + " not available");
            }
        }

        void Missing(StatCard c, string name)
        {
            c.Add(new Seg { Text = NotAvailable, Font = label, Ink = pal.Ink3 });
            c.AccessibleName = name + ": not available";
        }

        void FillFooter()
        {
            string up = "", upSpoken = "", updated = "", updatedSpoken = "";
            if (readings != null)
            {
                var t = readings.Up;
                if (t.TotalHours < 1)
                {
                    up = "Up " + (int)t.TotalMinutes + " min";
                    upSpoken = "Up " + (int)t.TotalMinutes + " minutes";
                }
                else if (t.TotalDays < 1)
                {
                    up = "Up " + (int)t.TotalHours + " h " + t.Minutes + " min";
                    upSpoken = "Up " + (int)t.TotalHours + " hours " + t.Minutes + " minutes";
                }
                else
                {
                    up = "Up " + (int)t.TotalDays + " d " + t.Hours + " h";
                    upSpoken = "Up " + (int)t.TotalDays + " days " + t.Hours + " hours";
                }
                int ago = (int)Math.Max(0, (DateTime.UtcNow - readings.At).TotalSeconds);
                updated = ago < 3 ? "Updated just now" : "Updated " + ago + " s ago";
                updatedSpoken = ago < 3 ? "updated just now" : "updated " + ago + " seconds ago";
            }
            if (up == (footer.Side ?? "") && updated == (footer.RightText ?? "")) return;
            footer.Clear();
            footer.Side = up;
            footer.RightText = updated;
            footer.AccessibleName = up.Length > 0 ? upSpoken + ", " + updatedSpoken : "Reading";
            footer.Text = footer.AccessibleName;
            footer.Invalidate();
        }

        // ---- the small Mini, and the time ----

        void OnTimer()
        {
            if (!Visible) return;
            FillFooter();
            var pose = MiniPose();
            string key = pose == null ? "" : pose.Eyes + pose.Arms + pose.Feet + pose.Lift + pose.Lean + pose.Held + (pose.Picture != null ? pose.Picture.GetHashCode().ToString() : "");
            if (key != miniKey) { miniKey = key; Invalidate(miniRect); }
        }

        bool Hot { get { return readings != null && readings.Hotter.HasValue && readings.Hotter.Value >= 85; } }

        /// <summary>What the small Mini wears: the fan clip while it is hot, else the reaction playing on the bot, else its standard pose.</summary>
        PoseOverride MiniPose()
        {
            bool still = mini != null && mini.Reduced;
            if (Hot && !still)
            {
                Clip fan;
                if (Wardrobe.Clips.TryGetValue("fan", out fan) && fan.Steps.Count > 0)
                {
                    int total = 0;
                    foreach (var s in fan.Steps) total += Math.Max(60, s.Ms);
                    int at = (int)((DateTime.UtcNow - opened).TotalMilliseconds % total);
                    foreach (var s in fan.Steps)
                    {
                        at -= Math.Max(60, s.Ms);
                        if (at < 0) return new PoseOverride { Eyes = s.Eyes, Arms = s.Arms, Feet = s.Feet, Lift = s.Lift, Lean = s.Lean };
                    }
                }
            }
            return worn;
        }

        // ---- drawing ----

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Shapes.Card(g, card, pal, null);
            int line = Ui.Px(Ui.Outline);
            using (var b = new SolidBrush(pal.CardBar)) g.FillRectangle(b, bar);
            using (var b = new SolidBrush(pal.Fg)) g.FillRectangle(b, bar.X, bar.Bottom, bar.Width, line);
            if (mini != null)
            {
                int u = Math.Max(1, Ui.Px(1));
                var look = new Look
                {
                    Avatar = mini.Avatar, Skin = mini.Skin, Accent = mini.Accent, Sprite = mini.Sprite, Worn = mini.Worn, Name = mini.Name,
                    Idle = "none", Reduced = true, Size = "small", Override = MiniPose()
                };
                float x0 = miniRect.X + Painter.SideCells * u;
                float y0 = miniRect.Y + Math.Max(0, (miniRect.Height - 15 * u) / 2 + 3 * u);
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.None;
                Painter.DrawCharacter(g, x0, y0, 24 * u, look, "idle", false, 0);
                g.SmoothingMode = smoothing;
            }
            int textX = miniRect.Right + Ui.Px(8);
            TextRenderer.DrawText(g, "PC STATUS", titleFont, new Rectangle(textX, bar.Y, close.Left - textX - Ui.Px(8), bar.Height), pal.Fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        // ---- moving and closing ----

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !bar.Contains(e.Location)) return;
            dragging = true;
            dragFrom = Cursor.Position;
            dragStart = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            var p = Cursor.Position;
            var to = new Point(dragStart.X + p.X - dragFrom.X, dragStart.Y + p.Y - dragFrom.Y);
            // Its title bar stays on a screen, so it can always be grabbed again.
            var work = Screen.FromPoint(p).WorkingArea;
            to.X = Math.Max(work.Left - Width + Ui.Px(80), Math.Min(to.X, work.Right - Ui.Px(80)));
            to.Y = Math.Max(work.Top, Math.Min(to.Y, work.Bottom - bar.Height));
            // Never over the strip at the top of the main screen, where the access badge and the listening mark show.
            var primary = Screen.PrimaryScreen.WorkingArea;
            var top = new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32));
            if (new Rectangle(to, Size).IntersectsWith(top)) to.Y = top.Bottom;
            Location = to;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal Palette Colors { get { return pal; } }
        internal Font SmallFont { get { return small; } }
        internal Font LabelFont { get { return label; } }

        // ---- the parts ----

        internal class Seg
        {
            public string Text;
            public Font Font;
            public Color Ink;
        }

        /// <summary>One card: its title bar, a row of text (and a note on the right), a second line, a stepped line, a bar.</summary>
        internal class StatCard : Control
        {
            readonly StatusPanel owner;
            public readonly string Title;
            public string Spoken;            // the name read aloud, when it differs from the title
            public readonly List<Seg> Segs = new List<Seg>();
            public string Side, RightText, Second;
            public List<double?> Line;
            public double? Meter;
            public bool HasMeter, Bolt;

            public StatCard(StatusPanel owner, string title)
            {
                this.owner = owner;
                Title = title;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                AccessibleRole = AccessibleRole.StaticText;
                AccessibleName = title ?? "";
            }

            public void Clear()
            {
                Segs.Clear();
                Side = null;
                RightText = null;
                Second = null;
                Line = null;
                Meter = null;
                HasMeter = false;
                Bolt = false;
            }

            public void Add(Seg s) { Segs.Add(s); }

            // A mouse press on a card (or the footer) moves nothing and opens nothing.

            const TextFormatFlags OneLine = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var pal = owner.Colors;
                g.Clear(pal.Card);
                int sh = Ui.Px(Ui.ShadowCard);
                if (Title == null)
                {
                    // The footer: how long the PC has been up, and when this was read.
                    TextRenderer.DrawText(g, Side ?? "", owner.SmallFont, new Rectangle(0, 0, Width / 2, Height), pal.Ink2, OneLine | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, RightText ?? "", owner.SmallFont, new Rectangle(Width / 2, 0, Width - Width / 2 - sh, Height), pal.Ink2,
                        OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                    return;
                }
                var card = new Rectangle(0, 0, Width - sh, Height - sh);
                Shapes.Card(g, card, pal, Title);
                int pad = Ui.Px(10);
                int y = card.Y + Shapes.TitleHeight() + Ui.Px(6);
                int x = card.X + pad;
                int rowH = 0;
                foreach (var s in Segs) rowH = Math.Max(rowH, s.Font.Height);
                foreach (var s in Segs)
                {
                    int w = TextRenderer.MeasureText(s.Text, s.Font, Size.Empty, OneLine).Width;
                    TextRenderer.DrawText(g, s.Text, s.Font, new Rectangle(x, y + rowH - s.Font.Height, w + 1, s.Font.Height), s.Ink, OneLine);
                    x += w;
                }
                if (Bolt) DrawBolt(g, x + Ui.Px(6), y + rowH / 2, pal.Accent);
                if (!string.IsNullOrEmpty(Side))
                {
                    int left = x + Ui.Px(8);
                    TextRenderer.DrawText(g, Side, owner.SmallFont, new Rectangle(left, y, Math.Max(0, card.Right - pad - left), rowH), pal.Ink2,
                        OneLine | TextFormatFlags.Right | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
                }
                y += rowH + Ui.Px(4);
                if (!string.IsNullOrEmpty(Second))
                {
                    TextRenderer.DrawText(g, Second, owner.SmallFont, new Rectangle(card.X + pad, y, card.Width - 2 * pad, owner.SmallFont.Height + Ui.Px(4)), pal.Ink2,
                        OneLine | TextFormatFlags.EndEllipsis);
                    y += owner.SmallFont.Height + Ui.Px(2);
                }
                if (Line != null)
                {
                    int lineH = Ui.Px(30);
                    DrawLine(g, new Rectangle(card.X + pad, y, card.Width - 2 * pad, lineH), pal);
                    y += lineH + Ui.Px(6);
                }
                if (HasMeter)
                {
                    var m = new Rectangle(card.X + pad, y, card.Width - 2 * pad, Ui.Px(8));
                    if (Meter.HasValue)
                    {
                        int fill = (int)Math.Round(m.Width * Math.Max(0, Math.Min(100, Meter.Value)) / 100.0);
                        Color ink = Meter.Value >= 90 ? pal.Danger : Meter.Value >= 80 ? pal.Warning : pal.Accent;
                        using (var b = new SolidBrush(ink)) g.FillRectangle(b, m.X, m.Y, fill, m.Height);
                    }
                    Shapes.Frame(g, m, pal.Ink3, Math.Max(1, Ui.Px(1)));
                }
            }

            /// <summary>The last 60 s as steps: each reading a flat run, joined straight up or down; a missing one leaves a gap.</summary>
            void DrawLine(Graphics g, Rectangle r, Palette pal)
            {
                using (var b = new SolidBrush(pal.Soft)) g.FillRectangle(b, r.X, r.Bottom - Math.Max(1, Ui.Px(1)), r.Width, Math.Max(1, Ui.Px(1)));
                if (Line == null || Line.Count == 0) return;
                float step = r.Width / (float)History;
                int thick = Math.Max(1, Ui.Px(2));
                int start = History - Line.Count;   // the newest is at the right end
                int? prevY = null;
                using (var b = new SolidBrush(pal.Accent))
                {
                    for (int i = 0; i < Line.Count; i++)
                    {
                        var v = Line[i];
                        if (!v.HasValue) { prevY = null; continue; }
                        int x0 = r.X + (int)Math.Round((start + i) * step), x1 = r.X + (int)Math.Round((start + i + 1) * step);
                        int yv = r.Bottom - thick - (int)Math.Round((r.Height - thick) * Math.Max(0, Math.Min(100, v.Value)) / 100.0);
                        g.FillRectangle(b, x0, yv, Math.Max(1, x1 - x0), thick);
                        if (prevY.HasValue && prevY.Value != yv)
                            g.FillRectangle(b, x0, Math.Min(prevY.Value, yv), thick, Math.Abs(prevY.Value - yv) + thick);
                        prevY = yv;
                    }
                }
            }

            static void DrawBolt(Graphics g, int x, int cy, Color ink)
            {
                int u = Math.Max(1, Ui.Px(2));
                // A small pixel lightning bolt: the charging mark.
                string[] art = { "...##", "..##.", ".####", "..##.", ".##..", "##..." };
                using (var b = new SolidBrush(ink))
                    for (int row = 0; row < art.Length; row++)
                        for (int col = 0; col < art[row].Length; col++)
                            if (art[row][col] == '#') g.FillRectangle(b, x + col * u, cy - 3 * u + row * u, u, u);
            }
        }

        /// <summary>The close button: the only button in the panel. Enter, Space or a click closes it.</summary>
        internal class CloseBox : Control
        {
            readonly StatusPanel owner;
            bool hover;

            public CloseBox(StatusPanel owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                    | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                TabStop = true;
                Cursor = Cursors.Hand;
                AccessibleRole = AccessibleRole.PushButton;
                AccessibleName = "Close";
                AccessibleDescription = "Closes the PC status panel";
            }

            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button == MouseButtons.Left) owner.Close();
            }

            protected override bool IsInputKey(Keys keyData)
            {
                return keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; owner.Close(); }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var pal = owner.Colors;
                g.Clear(hover || Focused ? pal.Soft : pal.CardBar);
                int u = Math.Max(1, Ui.Px(2));
                int n = 5, x0 = (Width - n * u) / 2, y0 = (Height - n * u) / 2;
                // A pixel cross, five cells each way.
                using (var b = new SolidBrush(pal.Fg))
                    for (int i = 0; i < n; i++)
                    {
                        g.FillRectangle(b, x0 + i * u, y0 + i * u, u, u);
                        g.FillRectangle(b, x0 + (n - 1 - i) * u, y0 + i * u, u, u);
                    }
                if (Focused) Shapes.Frame(g, ClientRectangle, pal.Accent, Ui.Px(2));
            }
        }
    }
}
