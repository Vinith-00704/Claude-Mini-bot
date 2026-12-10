// Customize, in the Claude look: dress the crab up, and set up the bot and its panel.
//
// Six tabs. Dress up puts things on Clawd: choosing a tile wears it at once, on the preview here and on the bot on
// the screen, one change at a time through the runtime ("None" takes the slot off again). Moves lists what the bot does
// by itself, grouped by when, each with its switch (at once, too), a play button that shows it on the small stage at
// the top, and delete for the person's own; then Play around, How often and React to my PC. Bot and Panel are a draft
// that only Save applies and Cancel throws away, as before. Voice (VoicePage.cs) and Helpers (HelpersPage.cs) change things
// at once, like Moves: the Gemini key and voice ID, and the calendar, heads-up, briefing and focus.
//
// The window fits the screen it opens on: when the pages are taller than there is room for, they scroll, and the foot
// with its buttons stays on the screen.
//
// Every change goes through the runtime (and so through the same profile rules as /mini-bot). Switching bots only
// changes what the overlay draws; the Claude Code session is not involved.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MiniBot
{
    public class CustomizeWindow : Form
    {
        /// <summary>
        /// What askClaude is given to ask for a new add-on or a new move (the teaching window opens for it); any other text
        /// is a request for Claude, sent as a typed prompt is. A request that cannot go (no Claude session picks prompts
        /// up) throws InvalidOperationException with the reason, which the window shows.
        /// </summary>
        public const string AskForAddon = "add-on";
        public const string AskForMove = "move";

        static readonly string[] TabKeys = { "dress", "moves", "bot", "panel", "voice", "helpers", "music" };
        static readonly string[] TabNames = { "Dress up", "Moves", "Bot", "Panel", "Voice", "Helpers", "Music" };
        static readonly string[] SlotKeys = { "head", "eyes", "neck", "feet", "hand" };
        static readonly string[] SlotNames = { "Head", "Eyes", "Neck", "Feet", "Hand" };
        static readonly string[] KeyNames = { "toggle", "talk", "look", "summarize", "terminal" };
        static readonly string[] KeyLabels = { "Hide or show the bot", "Talk", "Show Claude your window", "Summarize the page in front", "Claude Code's own window" };
        const string DressHint = "Changes show at once. None takes a thing off.";
        const string MovesHint = "Changes take effect at once.";

        readonly Api api;
        readonly Action<Dictionary<string, object>> stateChanged;
        readonly Action<string> askClaude;
        /// <summary>The PC's real number for a trigger now, or null (set by the bot; a reading never leaves the overlay).</summary>
        public Func<string, int?> ReadingFor;
        readonly Dictionary<string, string> baseline = new Dictionary<string, string>();
        readonly Dictionary<string, string> draft = new Dictionary<string, string>();
        readonly List<BotItem> botItems = new List<BotItem>();
        readonly Timer animation = new Timer();
        Dictionary<string, object> state = new Dictionary<string, object>();
        Palette pal = Ui.PaletteFor("dark", "claude");
        string editingId = "";
        string accent = "claude";
        string tab = "dress";
        bool loading, customPosition, isCrab = true, wardrobeSeen;
        string dressKey = "";

        // On top: the bot picker, New and Delete; then the tabs.
        readonly LookButton bots = new LookButton("") { Picker = true };
        readonly LookButton btnNew = new LookButton("New");
        readonly LookButton btnDelete = new LookButton("Delete");
        readonly TabButton[] tabs = new TabButton[7];

        // Dress up.
        readonly Panel dressPage = new Panel();
        readonly CardPanel previewCard = new CardPanel { Title = "Mini" };   // titled with the bot's name
        readonly CrabView crab = new CrabView();
        readonly CardPanel wardrobeCard = new CardPanel { Title = "Wardrobe" };
        readonly Panel rows = new Panel { AutoScroll = true };
        readonly Panel ownLook = new Panel();
        readonly LookButton btnSwitch = new LookButton("Switch to the crab") { Primary = true };
        readonly List<Tile> tiles = new List<Tile>();

        // Moves.
        readonly Panel movesPage = new Panel();
        readonly CardPanel stageCard = new CardPanel();
        readonly StageView stage = new StageView();
        readonly CardPanel movesCard = new CardPanel { Title = "Moves" };
        readonly Panel moveRows = new Panel { AutoScroll = true };
        readonly CardPanel playCard = new CardPanel();
        readonly Toggle playAround = new Toggle();
        readonly Toggle react = new Toggle();
        readonly Segments often = new Segments();
        readonly LookButton btnTeach = new LookButton("Teach a move…");
        readonly List<MoveRow> rowsOfMoves = new List<MoveRow>();
        string movesKey = "";
        bool loadingMoves;

        // Bot.
        readonly Panel botPage = new Panel();
        readonly CardPanel botCard = new CardPanel { Title = "Bot" };
        readonly FieldBox name = new FieldBox(false);
        readonly Segments size = new Segments();
        readonly Segments anim = new Segments();
        readonly Segments position = new Segments();
        readonly Slider opacity = new Slider();
        readonly Label opacityValue = new Label();
        readonly Segments tone = new Segments();
        readonly FieldBox notes = new FieldBox(true);
        readonly Label notesCount = new Label();
        Label positionLabel;
        readonly LookButton btnDesign = new LookButton("Design a whole new bot…");

        // Panel.
        readonly Panel panelPage = new Panel();
        readonly CardPanel chatCard = new CardPanel { Title = "Chat panel" };
        readonly CardPanel keysCard = new CardPanel { Title = "Shortcuts" };
        readonly Segments theme = new Segments();
        readonly Segments grow = new Segments();
        readonly LookButton btnResetPanel = new LookButton("Reset to default size");
        readonly Label[] keyValues = new Label[5];

        // Voice, Helpers and Music: pages of their own (VoicePage.cs, HelpersPage.cs, MusicPage.cs), built with the window.
        readonly VoicePage voicePage;
        readonly HelpersPage helpersPage;
        readonly MusicPage musicPage;

        // At the foot: a line of help or the error, and the buttons of the tab shown.
        readonly Label note = new Label();
        readonly LookButton btnDescribe = new LookButton("Describe a new one…");
        readonly LookButton btnClose = new LookButton("Close");
        readonly LookButton btnSave = new LookButton("Save") { Primary = true };
        readonly LookButton btnCancel = new LookButton("Cancel");
        string error = "";

        public CustomizeWindow(Api api, Action<Dictionary<string, object>> stateChanged, Action<string> askClaude)
        {
            this.api = api;
            this.stateChanged = stateChanged;
            this.askClaude = askClaude;
            Text = "Customize";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = Ui.Sans(9f);
            DoubleBuffered = true;

            voicePage = new VoicePage(api, stateChanged, PageSays);
            helpersPage = new HelpersPage(api, stateChanged, PageSays);
            musicPage = new MusicPage(api, stateChanged, PageSays);

            int m = Ui.Px(16), w = Ui.Px(840);
            int inner = w - 2 * m;

            // The bot picker, New and Delete.
            int bw = Ui.Px(84), gap = Ui.Px(8);
            bots.SetBounds(m, m, inner - 2 * (bw + gap), Ui.Px(37));
            bots.AccessibleName = "Choose bot";
            btnNew.SetBounds(m + inner - 2 * bw - gap, m, bw, Ui.Px(37));
            btnNew.AccessibleName = "New bot";
            btnDelete.SetBounds(m + inner - bw, m, bw, Ui.Px(37));
            btnDelete.AccessibleName = "Delete this bot";
            Controls.AddRange(new Control[] { bots, btnNew, btnDelete });

            // The tabs.
            int tabsY = m + Ui.Px(37) + Ui.Px(14);
            int[] widths = { Ui.Px(116), Ui.Px(104), Ui.Px(96), Ui.Px(96), Ui.Px(96), Ui.Px(104), Ui.Px(96) };
            int tx = m;
            for (int i = 0; i < TabKeys.Length; i++)
            {
                var t = new TabButton(TabNames[i]);
                t.SetBounds(tx, tabsY, widths[i], Ui.Px(42));
                tx += widths[i] + gap;
                string key = TabKeys[i];
                t.Click += delegate { ShowTab(key); };
                t.KeyDown += OnTabKey;
                tabs[i] = t;
                Controls.Add(t);
            }
            pageY = tabsY + Ui.Px(42) + Ui.Px(10);
            int pageH = NaturalPageHeight;
            foreach (var page in Pages)
            {
                page.SetBounds(m, pageY, inner, pageH);
                Controls.Add(page);
            }
            BuildDress(inner, pageH);
            BuildMoves(inner, pageH);
            BuildBot(inner, pageH);
            BuildPanel(inner, pageH);

            // The foot.
            note.AutoSize = false;
            note.TextAlign = ContentAlignment.MiddleLeft;
            note.Font = Ui.Sans(9f);
            note.AutoEllipsis = true;
            Controls.AddRange(new Control[] { note, btnDescribe, btnSave, btnCancel, btnClose });
            FitTo(Screen.FromPoint(Cursor.Position).WorkingArea);

            bots.Click += delegate { ShowBotMenu(); };
            btnNew.Click += delegate { OnNew(); };
            btnDelete.Click += delegate { OnDelete(); };
            btnSave.Click += delegate { OnSave(); };
            btnCancel.Click += delegate { Close(); };
            btnClose.Click += delegate { Close(); };
            btnDescribe.Click += delegate { if (askClaude != null) askClaude(AskForAddon); };
            btnDescribe.Visible = false;

            animation.Interval = 50;
            animation.Tick += delegate
            {
                if (!Visible) return;
                // The catalogue arrived after the window opened: the built-in tiles come in now.
                if (Wardrobe.Loaded && !wardrobeSeen) RefreshDress();
                if (tab == "dress") crab.Invalidate();
            };
            animation.Start();
            FormClosed += delegate { animation.Stop(); animation.Dispose(); voicePage.Stop(); };
            HandleCreated += delegate { TitleBar(); };
            ApplyPalette(pal);
            ShowTab("dress");
        }

        // ---- fitting the screen ----

        int pageY;

        /// <summary>The height the pages are laid out for; on a screen with less room they scroll.</summary>
        static int NaturalPageHeight { get { return Ui.Px(470); } }

        Panel[] Pages { get { return new Panel[] { dressPage, movesPage, botPage, panelPage, voicePage, helpersPage, musicPage }; } }

        /// <summary>
        /// Sizes the window to the room on the screen: the pages as tall as fits (they scroll when that is less than
        /// they need), the foot with its buttons under them, and the whole window inside the work area.
        /// </summary>
        void FitTo(Rectangle work)
        {
            int m = Ui.Px(16), gap = Ui.Px(8), fw = Ui.Px(104), w = Ui.Px(840);
            int inner = w - 2 * m;
            int natural = NaturalPageHeight;
            int chrome = SizeFromClientSize(new Size(100, 100)).Height - 100;
            int around = pageY + Ui.Px(12) + Ui.Px(37) + m;   // everything but the page
            int pageH = Math.Max(Math.Min(natural, Ui.Px(160)), Math.Min(natural, work.Height - chrome - around));
            bool scrolls = pageH < natural;
            int bar = scrolls ? SystemInformation.VerticalScrollBarWidth : 0;
            foreach (var page in Pages)
            {
                // Voice, Helpers and Music scroll inside themselves.
                if (page is ScrollPage) { page.SetBounds(m, pageY, inner + bar, pageH); continue; }
                page.AutoScroll = scrolls;
                page.AutoScrollMinSize = scrolls ? new Size(0, natural) : Size.Empty;
                page.SetBounds(m, pageY, inner + bar, pageH);
            }
            int right = m + inner + bar;
            int footY = pageY + pageH + Ui.Px(12);
            btnClose.SetBounds(right - fw, footY, fw, Ui.Px(37));
            btnDescribe.SetBounds(right - fw - gap - Ui.Px(200), footY, Ui.Px(200), Ui.Px(37));
            btnCancel.SetBounds(right - fw, footY, fw, Ui.Px(37));
            btnSave.SetBounds(right - 2 * fw - gap, footY, fw, Ui.Px(37));
            note.SetBounds(m, footY, inner - 2 * fw - Ui.Px(200) - 3 * gap, Ui.Px(34));
            ClientSize = new Size(w + bar, footY + Ui.Px(37) + m);
            var size = Size;
            Location = new Point(
                Math.Max(work.Left, work.Left + (work.Width - size.Width) / 2),
                Math.Max(work.Top, work.Top + (work.Height - size.Height) / 2));
        }

        // ---- building the tabs ----

        Label MakeLabel(Control parent, string text, int x, int y, int w, string role)
        {
            var l = new Label { Text = text, AutoSize = false, Tag = role, TextAlign = ContentAlignment.MiddleLeft };
            l.SetBounds(x, y, w, Ui.Px(22));
            l.Font = role == "label" ? Ui.Sans(9f, FontStyle.Bold) : Ui.Sans(9f);
            parent.Controls.Add(l);
            return l;
        }

        void BuildDress(int pageW, int pageH)
        {
            int leftW = Ui.Px(272), gap = Ui.Px(16);
            previewCard.SetBounds(0, 0, leftW, pageH);
            var pin = previewCard.Inner(Ui.Px(8));
            crab.SetBounds(pin.X, pin.Y, pin.Width, pin.Height);
            previewCard.Controls.Add(crab);

            wardrobeCard.SetBounds(leftW + gap, 0, pageW - leftW - gap, pageH);
            var win = wardrobeCard.Inner(Ui.Px(10));
            rows.SetBounds(win.X, win.Y, win.Width, win.Height);
            ownLook.SetBounds(win.X, win.Y, win.Width, win.Height);
            ownLook.Visible = false;
            var own = MakeLabel(ownLook, "This bot has its own look. Add-ons are for the crab.", 0, Ui.Px(8), win.Width, "text");
            own.Font = Ui.Sans(10.5f);
            own.Height = Ui.Px(48);
            btnSwitch.SetBounds(0, Ui.Px(64), Ui.Px(200), Ui.Px(37));
            btnSwitch.Click += delegate { SwitchToCrab(); };
            ownLook.Controls.Add(btnSwitch);
            wardrobeCard.Controls.Add(rows);
            wardrobeCard.Controls.Add(ownLook);
            dressPage.Controls.Add(previewCard);
            dressPage.Controls.Add(wardrobeCard);
        }

        void BuildMoves(int pageW, int pageH)
        {
            int gap = Ui.Px(12);
            int stageH = Ui.Px(150), playH = Ui.Px(104);
            stageCard.SetBounds(0, 0, pageW, stageH);
            var sin = stageCard.Inner(0);
            stage.SetBounds(sin.X, sin.Y, sin.Width, sin.Height);
            stageCard.Controls.Add(stage);

            movesCard.SetBounds(0, stageH + gap, pageW, pageH - stageH - playH - 2 * gap);
            var min = movesCard.Inner(Ui.Px(8));
            moveRows.SetBounds(min.X, min.Y, min.Width, min.Height);
            movesCard.Controls.Add(moveRows);

            playCard.SetBounds(0, pageH - playH, pageW, playH);
            var pin = playCard.Inner(Ui.Px(12));
            int lw = Ui.Px(130), y = pin.Y;
            MakeLabel(playCard, "Play around", pin.X, y + Ui.Px(6), lw, "label");
            playAround.SetBounds(pin.X + lw, y + Ui.Px(4), Ui.Px(52), Ui.Px(28));
            playAround.AccessibleName = "Play around";
            playAround.Changed += delegate { if (!loadingMoves) SetPlay("on", playAround.On); };
            playCard.Controls.Add(playAround);
            int rx = pin.X + lw + Ui.Px(90);
            MakeLabel(playCard, "React to my PC", rx, y + Ui.Px(6), Ui.Px(130), "label");
            react.SetBounds(rx + Ui.Px(130), y + Ui.Px(4), Ui.Px(52), Ui.Px(28));
            react.AccessibleName = "React to my PC";
            react.Changed += delegate { if (!loadingMoves) SetReact(react.On); };
            playCard.Controls.Add(react);
            // Teaching a move in words: the teaching window opens, and only sends Claude a prompt from there.
            btnTeach.SetBounds(pin.Right - Ui.Px(170), y, Ui.Px(170), Ui.Px(37));
            btnTeach.Visible = askClaude != null;
            btnTeach.Click += delegate { if (askClaude != null) askClaude(AskForMove); };
            playCard.Controls.Add(btnTeach);
            y += Ui.Px(40);
            y = SegmentRow(playCard, "How often", often, new[] { "rarely", "sometimes", "often" }, new[] { "Rarely", "Sometimes", "Often" }, pin.X, pin.X + lw, y, Ui.Px(330), 0);
            often.Changed += delegate { if (!loadingMoves) SetPlay("often", often.Selected); };

            movesPage.Controls.Add(stageCard);
            movesPage.Controls.Add(movesCard);
            movesPage.Controls.Add(playCard);
        }

        void BuildBot(int pageW, int pageH)
        {
            botCard.SetBounds(0, 0, pageW, pageH);
            botPage.Controls.Add(botCard);
            var r = botCard.Inner(Ui.Px(16));
            int lx = r.X, cx = r.X + Ui.Px(150), y = r.Y, stride = Ui.Px(48);

            MakeLabel(botCard, "Name", lx, y + Ui.Px(6), Ui.Px(140), "label");
            name.SetBounds(cx, y, Ui.Px(340), Ui.Px(34));
            name.Box.MaxLength = 40;
            name.Box.AccessibleName = "Bot name";
            name.Box.TextChanged += delegate { Edited("name", name.Box.Text); };
            botCard.Controls.Add(name);
            y += stride;

            y = SegmentRow(botCard, "Size", size, new[] { "small", "medium", "large" }, new[] { "Small", "Medium", "Large" }, lx, cx, y, Ui.Px(330), stride);
            size.Changed += delegate { Edited("size", size.Selected); };
            y = SegmentRow(botCard, "Animation", anim, new[] { "none", "subtle", "lively" }, new[] { "Off", "Subtle", "Lively" }, lx, cx, y, Ui.Px(330), stride);
            anim.Changed += delegate { Edited("idle", anim.Selected); };
            positionLabel = MakeLabel(botCard, "Position", lx, y + Ui.Px(6), Ui.Px(140), "label");
            position.Keys = new[] { "top-left", "top-right", "bottom-left", "bottom-right" };
            position.Labels = new[] { "↖", "↗", "↙", "↘" };
            position.Spoken = new[] { "Top left", "Top right", "Bottom left", "Bottom right" };
            position.AccessibleName = "Position";
            position.Font = Ui.Sans(13f, FontStyle.Bold);   // the arrows read as arrows only when larger than words
            position.SetBounds(cx, y, Ui.Px(240), Ui.Px(34));
            position.Changed += delegate { Edited("anchor", position.Selected); customPosition = false; UpdatePositionLabel(); };
            botCard.Controls.Add(position);
            y += stride;

            MakeLabel(botCard, "Opacity", lx, y + Ui.Px(6), Ui.Px(140), "label");
            opacity.Minimum = 20;
            opacity.Maximum = 100;
            opacity.AccessibleName = "Opacity";
            opacity.SetBounds(cx, y, Ui.Px(330), Ui.Px(34));
            opacity.Changed += delegate { Edited("opacity", opacity.Value.ToString()); };
            opacityValue.SetBounds(cx + Ui.Px(340), y + Ui.Px(6), Ui.Px(60), Ui.Px(22));
            opacityValue.Tag = "muted";
            opacityValue.Font = Ui.Mono(9f);
            opacityValue.TextAlign = ContentAlignment.MiddleLeft;
            botCard.Controls.Add(opacity);
            botCard.Controls.Add(opacityValue);
            y += stride;

            y = SegmentRow(botCard, "Tone", tone, new[] { "neutral", "cheerful", "calm", "playful" }, new[] { "Neutral", "Cheerful", "Calm", "Playful" }, lx, cx, y, Ui.Px(440), stride);
            tone.Changed += delegate { Edited("tone", tone.Selected); };

            MakeLabel(botCard, "Notes", lx, y + Ui.Px(6), Ui.Px(140), "label");
            notesCount.SetBounds(lx, y + Ui.Px(30), Ui.Px(140), Ui.Px(20));
            notesCount.Tag = "faint";
            notesCount.Font = Ui.Mono(8f);
            botCard.Controls.Add(notesCount);
            notes.SetBounds(cx, y, r.Right - cx, Ui.Px(66));
            notes.Box.MaxLength = 280;
            notes.Box.AccessibleName = "Notes on how it talks";
            notes.Box.TextChanged += delegate { Edited("notes", notes.Box.Text); notesCount.Text = notes.Box.TextLength + " / 280"; };
            botCard.Controls.Add(notes);
            y += Ui.Px(70);
            MakeLabel(botCard, "How it talks: a short note that goes to Claude with what you send from the bot.", cx, y, r.Right - cx, "faint").Font = Ui.Sans(8.5f);

            btnDesign.SetBounds(r.Right - Ui.Px(230), r.Y, Ui.Px(230), Ui.Px(37));
            btnDesign.Visible = askClaude != null;
            btnDesign.Click += delegate { DesignNewBot(); };
            botCard.Controls.Add(btnDesign);
        }

        int SegmentRow(Control parent, string text, Segments strip, string[] keys, string[] labels, int lx, int cx, int y, int w, int stride)
        {
            MakeLabel(parent, text, lx, y + Ui.Px(6), Ui.Px(140), "label");
            strip.Keys = keys;
            strip.Labels = labels;
            strip.AccessibleName = text;
            strip.SetBounds(cx, y, w, Ui.Px(34));
            parent.Controls.Add(strip);
            return y + stride;
        }

        void BuildPanel(int pageW, int pageH)
        {
            int leftW = Ui.Px(420), gap = Ui.Px(16);
            chatCard.SetBounds(0, 0, leftW, pageH);
            keysCard.SetBounds(leftW + gap, 0, pageW - leftW - gap, pageH);
            panelPage.Controls.Add(chatCard);
            panelPage.Controls.Add(keysCard);

            var r = chatCard.Inner(Ui.Px(16));
            int lx = r.X, cx = r.X + Ui.Px(120), y = r.Y, stride = Ui.Px(48);
            y = SegmentRow(chatCard, "Panel theme", theme, new[] { "dark", "light" }, new[] { "Dark", "Light" }, lx, cx, y, r.Right - cx, stride);
            theme.Changed += delegate { Edited("theme", theme.Selected); };
            y = SegmentRow(chatCard, "Long replies", grow, new[] { "scroll", "grow" }, new[] { "Scroll", "Grow the panel" }, lx, cx, y, r.Right - cx, stride);
            grow.Changed += delegate { Edited("autoFit", grow.Selected == "grow" ? "1" : "0"); };
            MakeLabel(chatCard, "Size", lx, y + Ui.Px(6), Ui.Px(110), "label");
            btnResetPanel.SetBounds(cx, y, r.Right - cx, Ui.Px(37));
            btnResetPanel.AccessibleName = "Reset the chat panel to its default size";
            btnResetPanel.Click += delegate
            {
                Edited("panelReset", "1");
                btnResetPanel.Text = "Will reset when saved";
            };
            chatCard.Controls.Add(btnResetPanel);

            var k = keysCard.Inner(Ui.Px(16));
            int ky = k.Y;
            for (int i = 0; i < KeyNames.Length; i++)
            {
                MakeLabel(keysCard, KeyLabels[i], k.X, ky, k.Width - Ui.Px(120), "text");
                var v = MakeLabel(keysCard, "", k.Right - Ui.Px(120), ky, Ui.Px(120), "key");
                v.Font = Ui.Mono(9f, FontStyle.Bold);
                v.TextAlign = ContentAlignment.MiddleRight;
                keyValues[i] = v;
                ky += Ui.Px(34);
            }
            MakeLabel(keysCard, "Change them with /mini-bot set.", k.X, ky + Ui.Px(8), k.Width, "muted");
        }

        // ---- the tabs ----

        /// <summary>
        /// The mouse wheel goes to the control that has the keyboard, and on Voice, Helpers and Music that is usually a tab or a button
        /// outside the page, so the wheel does nothing. It is passed to the page that is showing.
        /// </summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollPage page = voicePage.Visible ? (ScrollPage)voicePage : helpersPage.Visible ? (ScrollPage)helpersPage : musicPage.Visible ? (ScrollPage)musicPage : null;
            if (page != null) page.WheelBy(e.Delta);
        }

        /// <summary>Shows one tab: "dress", "moves", "bot" or "panel". A tab that is not there yet shows Dress up.</summary>
        public void ShowTab(string which)
        {
            int i = Array.IndexOf(TabKeys, which);
            if (i < 0 || !tabs[i].Enabled) i = 0;
            tab = TabKeys[i];
            for (int k = 0; k < tabs.Length; k++)
            {
                tabs[k].Selected = k == i;
                if (tabs[k].Enabled) tabs[k].AccessibleDescription = k == i ? "selected" : null;
                tabs[k].Invalidate();
            }
            dressPage.Visible = tab == "dress";
            movesPage.Visible = tab == "moves";
            botPage.Visible = tab == "bot";
            panelPage.Visible = tab == "panel";
            voicePage.Visible = tab == "voice";
            helpersPage.Visible = tab == "helpers";
            musicPage.Visible = tab == "music";
            if (tab != "moves") stage.Stop();
            bool dress = tab == "dress";
            // Dress up, Moves, Voice, Helpers and Music change things at once: they have Close, not Save and Cancel.
            bool atOnce = dress || tab == "moves" || tab == "voice" || tab == "helpers" || tab == "music";
            btnClose.Visible = atOnce;
            btnDescribe.Visible = dress && isCrab && askClaude != null;
            btnSave.Visible = !atOnce;
            btnCancel.Visible = !atOnce;
            ShowNote();
            ActiveControl = tabs[i];
        }

        void StepTab(int step)
        {
            int i = Array.IndexOf(TabKeys, tab);
            for (int k = 1; k <= TabKeys.Length; k++)
            {
                int j = ((i + step * k) % TabKeys.Length + TabKeys.Length) % TabKeys.Length;
                if (tabs[j].Enabled) { ShowTab(TabKeys[j]); tabs[j].Focus(); return; }
            }
        }

        void OnTabKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Right) { StepTab(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Left) { StepTab(-1); e.Handled = true; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape:
                    Close();
                    return true;
                case Keys.Control | Keys.Tab:
                case Keys.Control | Keys.PageDown:
                    StepTab(1);
                    return true;
                case Keys.Control | Keys.Shift | Keys.Tab:
                case Keys.Control | Keys.PageUp:
                    StepTab(-1);
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- the look ----

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>The title bar in the window's colours where Windows allows it (dark mode; on Windows 11 the caption colours too).</summary>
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

        void ApplyPalette(Palette p)
        {
            pal = p;
            voicePage.UsePalette(p);
            helpersPage.UsePalette(p);
            musicPage.UsePalette(p);
            BackColor = p.Bg;
            ForeColor = p.Fg;
            Theme(this);
            TitleBar();
            Invalidate(true);
        }

        /// <summary>Every control takes the palette; a plain panel or label takes the colour of what it sits on.</summary>
        void Theme(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var look = c as LookControl;
                if (look != null) look.Colors = pal;
                var card = c as CardPanel;
                var field = c as FieldBox;
                var view = c as CrabView;
                var stageView = c as StageView;
                if (card != null) { card.Colors = pal; card.BackColor = pal.Card; }
                else if (field != null) field.Apply(pal);
                else if (view != null) { view.Colors = pal; view.BackColor = pal.Card; }
                else if (stageView != null) { stageView.Colors = pal; stageView.BackColor = pal.Bg; }
                else if (c is Panel) c.BackColor = parent.BackColor;
                var label = c as Label;
                if (label != null)
                {
                    label.BackColor = parent.BackColor;
                    string role = label.Tag as string;
                    label.ForeColor = role == "muted" ? pal.Ink2 : role == "faint" ? pal.Ink3 : role == "danger" ? pal.Danger : pal.Fg;
                }
                if (c.Controls.Count > 0) Theme(c);
                c.Invalidate();
            }
        }

        void ShowNote()
        {
            bool isError = error.Length > 0;
            note.Text = isError ? error : tab == "dress" && isCrab ? DressHint : tab == "moves" || tab == "voice" || tab == "helpers" || tab == "music" ? MovesHint : "";
            note.Tag = isError ? "danger" : "muted";
            note.ForeColor = isError ? pal.Danger : pal.Ink2;
        }

        void SetError(string text)
        {
            error = text ?? "";
            ShowNote();
        }

        /// <summary>What the Voice and Helpers pages report (a failure in plain words, or "" to clear it) goes to the foot of the window.</summary>
        void PageSays(string text) { SetError(text); }

        /// <summary>Every look at the state, for the Voice and Helpers pages (the bot sends it on each, while the window is open).</summary>
        public void StateSays(Dictionary<string, object> st)
        {
            voicePage.StateSays(st);
            helpersPage.StateSays(st);
            musicPage.StateSays(st);
        }

        /// <summary>Asks for the microphone on the bot's own card (set by the bot; Learn my voice needs it). The owner's click on the card is the only yes.</summary>
        public Action AskMicrophone
        {
            get { return voicePage.AskMicrophone; }
            set { voicePage.AskMicrophone = value; }
        }

        /// <summary>The bot's microphone card (asked for by Learn my voice) was answered "Not now".</summary>
        public void MicrophoneDeclined()
        {
            voicePage.MicrophoneDeclined();
        }

        /// <summary>Talk live is about to take the microphone: a recording on the Voice page ends first, and nothing it heard is kept.</summary>
        public void EndRecordingForTalkLive()
        {
            voicePage.EndForTalkLive();
        }

        /// <summary>Whether Talk live has the microphone (set by the bot); the Voice page does not record while it does.</summary>
        public Func<bool> TalkLiveBusy
        {
            get { return voicePage.TalkLiveBusy; }
            set { voicePage.TalkLiveBusy = value; }
        }

        /// <summary>Told true while the Voice page may be using the microphone, then false (so the name listener keeps off it).</summary>
        public Action<bool> LearningVoice
        {
            get { return voicePage.LearningVoice; }
            set { voicePage.LearningVoice = value; }
        }

        // ---- the draft (Bot and Panel) ----

        static Dictionary<string, string> Flatten(Dictionary<string, object> profile)
        {
            var a = Json.Obj(profile, "appearance");
            var n = Json.Obj(profile, "animation");
            var pos = Json.Obj(profile, "position");
            var panel = Json.Obj(profile, "panel");
            var talk = Json.Obj(profile, "personality");
            return new Dictionary<string, string>
            {
                { "name", Json.Str(profile, "name", "Mini") },
                { "size", Json.Str(a, "size", "medium") },
                { "theme", Json.Str(a, "theme", "dark") },
                { "opacity", Json.Int(a, "opacity", 100).ToString() },
                { "idle", Json.Str(n, "idle", "subtle") },
                { "anchor", Json.Str(pos, "anchor", "bottom-right") },
                { "autoFit", Json.Bool(panel, "autoFit") ? "1" : "0" },
                { "panelReset", "0" },
                { "tone", Json.Str(talk, "tone", "neutral") },
                { "notes", Json.Str(talk, "notes", "") }
            };
        }

        List<Dictionary<string, object>> Profiles()
        {
            return Json.Arr(Json.Obj(state, "config"), "profiles").OfType<Dictionary<string, object>>().ToList();
        }

        Dictionary<string, object> ProfileById(string id)
        {
            return Profiles().FirstOrDefault(p => Json.Str(p, "id") == id);
        }

        /// <summary>The bot in use: Dress up dresses this one (wearing is always for the bot on the screen).</summary>
        Dictionary<string, object> ActiveProfile()
        {
            var all = Profiles();
            string id = Json.Str(Json.Obj(state, "config"), "activeProfileId");
            return all.FirstOrDefault(p => Json.Str(p, "id") == id) ?? all.FirstOrDefault();
        }

        bool IsDirty()
        {
            return draft.Any(kv => baseline.ContainsKey(kv.Key) && baseline[kv.Key] != kv.Value);
        }

        void Edited(string key, string value)
        {
            if (loading) return;
            draft[key] = value;
            SetError("");
            if (key == "opacity") opacityValue.Text = value + "%";
            if (key == "theme") ApplyPalette(Ui.PaletteFor(draft["theme"], accent));
            UpdateTitle();
        }

        void UpdateTitle()
        {
            Text = "Customize " + (draft.ContainsKey("name") ? draft["name"] : "") + (IsDirty() ? " *" : "");
        }

        void UpdatePositionLabel()
        {
            positionLabel.Text = customPosition ? "Position (dragged)" : "Position";
        }

        /// <summary>Shows the runtime's current bots. Unsaved edits on Bot and Panel are kept unless `force`; Dress up always shows what is worn now.</summary>
        public void LoadState(Dictionary<string, object> st, bool force)
        {
            state = st;
            StateSays(st);
            var cfg = Json.Obj(st, "config");
            var profiles = Profiles();
            if (profiles.Count == 0) return;
            string activeId = Json.Str(cfg, "activeProfileId");
            bool stillThere = profiles.Any(p => Json.Str(p, "id") == editingId);
            ShowKeys(cfg);
            if (!force && editingId != "" && stillThere && IsDirty())
            {
                RefreshBotList(profiles, activeId);
                RefreshDress();
                return;
            }
            // With nothing unsaved, the tabs follow the bot in use.
            editingId = profiles.Any(p => Json.Str(p, "id") == activeId) ? activeId : Json.Str(profiles[0], "id");
            var current = ProfileById(editingId) ?? profiles[0];
            accent = Json.Str(Json.Obj(current, "appearance"), "accent", "claude");
            loading = true;
            baseline.Clear();
            draft.Clear();
            foreach (var kv in Flatten(current)) { baseline[kv.Key] = kv.Value; draft[kv.Key] = kv.Value; }
            name.Box.Text = draft["name"];
            size.Selected = draft["size"];
            anim.Selected = draft["idle"];
            theme.Selected = draft["theme"];
            tone.Selected = draft["tone"];
            notes.Box.Text = draft["notes"];
            notesCount.Text = notes.Box.TextLength + " / 280";
            customPosition = Json.Str(Json.Obj(current, "position"), "anchor") == "custom";
            position.Selected = customPosition ? "" : draft["anchor"];
            UpdatePositionLabel();
            grow.Selected = draft["autoFit"] == "1" ? "grow" : "scroll";
            btnResetPanel.Text = "Reset to default size";
            int op;
            opacity.Value = int.TryParse(draft["opacity"], out op) ? Math.Max(20, Math.Min(100, op)) : 100;
            loading = false;
            opacityValue.Text = draft["opacity"] + "%";
            ApplyPalette(Ui.PaletteFor(draft["theme"], accent));
            RefreshBotList(profiles, activeId);
            RefreshDress();
            SetError("");
            UpdateTitle();
        }

        void ShowKeys(Dictionary<string, object> cfg)
        {
            var keys = Json.Obj(cfg, "hotkey");
            for (int i = 0; i < KeyNames.Length; i++)
            {
                string k = Json.Str(keys, KeyNames[i], "");
                bool off = k == "" || k == "off";
                keyValues[i].Text = off ? "Off" : k;
                keyValues[i].Tag = off ? "faint" : "key";
                keyValues[i].ForeColor = off ? pal.Ink3 : pal.Fg;
                keyValues[i].AccessibleName = KeyLabels[i] + ": " + (off ? "off" : k);
            }
        }

        void RefreshBotList(List<Dictionary<string, object>> profiles, string activeId)
        {
            botItems.Clear();
            foreach (var p in profiles)
                botItems.Add(new BotItem { Id = Json.Str(p, "id"), Text = Json.Str(p, "name") + (Json.Str(p, "id") == activeId ? "  (active)" : "") });
            var editing = botItems.FirstOrDefault(i => i.Id == editingId);
            bots.Text = editing != null ? editing.Text : "";
            bots.AccessibleDescription = bots.Text;
            btnDelete.Enabled = profiles.Count > 1;
        }

        class BotItem
        {
            public string Id;
            public string Text;
        }

        // ---- Dress up ----

        /// <summary>The preview and the tiles, from the bot in use and what it wears now.</summary>
        void RefreshDress()
        {
            var active = ActiveProfile();
            if (active == null) return;
            var look = App.LookOf(active, state);
            crab.Look = look;
            crab.Invalidate();
            previewCard.Title = Json.Str(active, "name", "Mini");
            previewCard.Invalidate();
            isCrab = look.Avatar == "clawd";
            rows.Visible = isCrab;
            ownLook.Visible = !isCrab;
            btnDescribe.Visible = tab == "dress" && isCrab && askClaude != null;
            ShowNote();
            wardrobeSeen = Wardrobe.Loaded;
            RefreshMoves();
            if (!isCrab) return;

            wearing = Json.Obj(active, "wearing");
            var own = new List<Addon>();
            foreach (var raw in Json.Arr(active, "addons").OfType<Dictionary<string, object>>())
            {
                var a = Addon.From(raw);
                if (a != null) own.Add(a);
            }
            string key = Wardrobe.Loaded + "|" + string.Join(",", Wardrobe.Addons.Select(a => a.Key)) + "|" + string.Join(",", own.Select(a => a.Key));
            if (key != dressKey)
            {
                dressKey = key;
                // Built again once the click that changed them has finished: the tile it came from may be one that goes.
                Action rebuild = delegate { BuildTiles(own); MarkWorn(); };
                if (IsHandleCreated) BeginInvoke(rebuild); else rebuild();
            }
            MarkWorn();
        }

        Dictionary<string, object> wearing = new Dictionary<string, object>();

        void MarkWorn()
        {
            foreach (var t in tiles)
            {
                if (t.IsDisposed) continue;
                string worn = Json.Str(wearing, t.Slot, "");
                t.Worn = t.Item == null ? worn == "" : worn == t.Item.Id;
                t.AccessibleDescription = t.Worn ? "worn" : null;
                t.Invalidate();
            }
        }

        /// <summary>The five rows of tiles: None, the built-in items, then the person's own (each with a delete button).</summary>
        void BuildTiles(List<Addon> own)
        {
            // The tile that has the keyboard now keeps it, or the None of its row if its item is gone.
            string focusSlot = null, focusId = null;
            foreach (var t in tiles)
                if (t.Focused || (t.Remove != null && t.Remove.Focused)) { focusSlot = t.Slot; focusId = t.Item == null ? "" : t.Item.Id; }

            rows.SuspendLayout();
            rows.AutoScrollPosition = Point.Empty;
            var old = rows.Controls.Cast<Control>().ToList();
            rows.Controls.Clear();
            foreach (var c in old) c.Dispose();
            tiles.Clear();

            int labelW = Ui.Px(60), y = 0, gap = Ui.Px(4);
            int avail = rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            var probe = new Tile(null, "head");
            int tw = probe.Width, th = probe.Height;
            probe.Dispose();
            if (!Wardrobe.Loaded)
            {
                var wait = MakeLabel(rows, "The built-in add-ons are on their way.", 0, 0, avail, "muted");
                wait.AccessibleName = wait.Text;
                y += Ui.Px(28);
            }
            for (int s = 0; s < SlotKeys.Length; s++)
            {
                string slot = SlotKeys[s];
                var label = MakeLabel(rows, SlotNames[s], 0, y + Ui.Px(18), labelW, "label");
                label.TextAlign = ContentAlignment.MiddleLeft;
                var items = new List<Addon> { null };
                items.AddRange(Wardrobe.Addons.Where(a => a.Slot == slot));
                items.AddRange(own.Where(a => a.Slot == slot));
                int x = labelW;
                foreach (var item in items)
                {
                    if (x + tw > avail && x > labelW) { x = labelW; y += th + gap; }
                    var tile = new Tile(item, slot);
                    tile.Location = new Point(x, y);
                    var chosen = tile;
                    tile.Click += delegate { Wear(chosen.Slot, chosen.Item == null ? null : chosen.Item.Id); };
                    rows.Controls.Add(tile);
                    tiles.Add(tile);
                    if (item != null && own.Contains(item))
                    {
                        var remove = new TileDelete(item.Name);
                        remove.Location = new Point(x + tile.BoxRight - remove.Width + Ui.Px(4), y);
                        var gone = item;
                        remove.Click += delegate { DeleteAddon(gone); };
                        rows.Controls.Add(remove);
                        remove.BringToFront();
                        tile.Remove = remove;
                    }
                    x += tw + gap;
                }
                y += th + Ui.Px(6);
            }
            Theme(rows);
            rows.ResumeLayout();

            if (focusSlot != null)
            {
                var back = tiles.FirstOrDefault(t => t.Slot == focusSlot && (t.Item == null ? "" : t.Item.Id) == focusId)
                    ?? tiles.FirstOrDefault(t => t.Slot == focusSlot && t.Item == null);
                if (back != null) back.Focus();
            }
        }

        void Wear(string slot, string id)
        {
            var active = ActiveProfile();
            if (active == null) return;
            string worn = Json.Str(Json.Obj(active, "wearing"), slot, "");
            if ((id ?? "") == worn) return;
            // One change, at once: the bot on the screen and the preview take it from the state that comes back.
            if (Run(Op("wear", "slot", slot, "id", id))) RefreshDress();
        }

        void DeleteAddon(Addon item)
        {
            var sure = MessageBox.Show(this, "Delete the " + item.Name + "? This cannot be undone.", "Delete add-on",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (Run(Op("delete-addon", "id", item.Id))) RefreshDress();
        }

        void SwitchToCrab()
        {
            var active = ActiveProfile();
            if (active == null) return;
            // Its own pixel art is kept, as it always was: only the character it is drawn as changes.
            var patch = new Dictionary<string, object> { { "avatar", "clawd" } };
            if (!Run(Op("update", "id", Json.Str(active, "id"), "patch", patch))) return;
            RefreshDress();
            // The button is gone: the keyboard goes on to the first row of tiles.
            BeginInvoke(new Action(delegate { var first = tiles.FirstOrDefault(t => !t.IsDisposed); if (first != null) first.Focus(); }));
        }

        // ---- Moves ----

        static readonly string[] ClaudeTriggers = { "thinking", "working", "done" };

        /// <summary>When a move plays, in plain words (the preview of a taught move says it too).</summary>
        public static string WhenWords(string trigger)
        {
            switch (trigger)
            {
                case "idle": return "when resting";
                case "thinking": return "while Claude thinks";
                case "working": return "while Claude works";
                case "done": return "when Claude is done";
                case "battery-low": return "when the battery is low";
                case "charger-in": return "when the charger goes in";
                case "charger-out": return "when the charger comes out";
                case "cpu-busy": return "when the processor is busy";
                case "memory-high": return "when memory is nearly full";
                case "hot": return "when the PC is hot";
                case "disk-low": return "when the drive is nearly full";
                case "network-lost": return "when the network goes";
                case "network-back": return "when the network comes back";
                case "welcome-back": return "when you unlock the PC";
                case "late-night": return "after one at night";
                case "window-gone": return "when its window goes";
                default: return trigger;
            }
        }

        /// <summary>The built-in moves and the bot's own, each switched on or off as the bot in use says.</summary>
        List<MoveDef> MovesOf(Dictionary<string, object> active)
        {
            var off = Json.Arr(Json.Obj(active, "play"), "off").OfType<string>().ToList();
            var list = new List<MoveDef>();
            foreach (var h in Wardrobe.Habits)
                list.Add(new MoveDef { Id = h.Id, Name = h.Name, Trigger = h.Trigger, On = !off.Contains(h.Id), BuiltIn = true, Own = h.Own, Steps = h.Steps });
            foreach (var raw in Json.Arr(active, "moves").OfType<Dictionary<string, object>>())
            {
                var m = MoveDef.From(raw, false);
                if (m != null) list.Add(m);
            }
            return list;
        }

        /// <summary>The Moves tab from the bot in use: its rows (built again only when the list itself changes), and the switches below.</summary>
        void RefreshMoves()
        {
            var active = ActiveProfile();
            if (active == null) return;
            var play = Json.Obj(active, "play");
            loadingMoves = true;
            playAround.On = Json.Bool(play, "on", true);
            often.Selected = Json.Str(play, "often", "sometimes");
            react.On = Json.Bool(Json.Obj(Json.Obj(state, "config"), "status"), "react", true);
            loadingMoves = false;

            var moves = MovesOf(active);
            string key = Json.Str(active, "id") + "|" + Wardrobe.Loaded + "|" + string.Join(",", moves.Select(m => m.Id + ":" + m.Name + ":" + m.Trigger));
            if (key != movesKey)
            {
                movesKey = key;
                Action rebuild = delegate { BuildMoveRows(moves); };
                if (IsHandleCreated) BeginInvoke(rebuild); else rebuild();
                return;
            }
            foreach (var row in rowsOfMoves)
            {
                var now = moves.FirstOrDefault(m => m.Id == row.Item.Id);
                if (now != null && !row.IsDisposed) row.SetOn(now.On);
            }
        }

        /// <summary>Three groups (Resting, While Claude works, My PC), a row for each move in them.</summary>
        void BuildMoveRows(List<MoveDef> moves)
        {
            // The row (or its button) that has the keyboard keeps it, or the row above if its move is gone.
            string focusId = null;
            int focusIndex = -1;
            for (int i = 0; i < rowsOfMoves.Count; i++)
            {
                var r = rowsOfMoves[i];
                if (r.ContainsFocus || r.Focused) { focusId = r.Item.Id; focusIndex = i; }
            }

            moveRows.SuspendLayout();
            moveRows.AutoScrollPosition = Point.Empty;
            var old = moveRows.Controls.Cast<Control>().ToList();
            moveRows.Controls.Clear();
            foreach (var c in old) c.Dispose();
            rowsOfMoves.Clear();

            int width = moveRows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            int y = 0;
            if (!Wardrobe.Loaded)
            {
                var wait = MakeLabel(moveRows, "The built-in moves are on their way.", 0, 0, width, "muted");
                wait.AccessibleName = wait.Text;
                y += Ui.Px(28);
            }
            var groups = new[]
            {
                new KeyValuePair<string, Func<MoveDef, bool>>("Resting", m => m.Trigger == "idle"),
                new KeyValuePair<string, Func<MoveDef, bool>>("While Claude works", m => ClaudeTriggers.Contains(m.Trigger)),
                new KeyValuePair<string, Func<MoveDef, bool>>("My PC", m => m.Trigger != "idle" && !ClaudeTriggers.Contains(m.Trigger))
            };
            foreach (var group in groups)
            {
                var header = MakeLabel(moveRows, group.Key, 0, y, width, "label");
                header.AccessibleRole = AccessibleRole.Grouping;
                y += Ui.Px(26);
                var inGroup = moves.Where(group.Value).ToList();
                if (inGroup.Count == 0)
                {
                    string none = group.Key == "While Claude works"
                        ? "Nothing yet: Mini shows the standard pose while Claude works."
                        : "Nothing here yet.";
                    var empty = MakeLabel(moveRows, none, Ui.Px(8), y, width - Ui.Px(8), "muted");
                    empty.AccessibleName = empty.Text;
                    y += Ui.Px(30);
                }
                foreach (var move in inGroup)
                {
                    var row = new MoveRow(move, WhenWords(move.Trigger), !move.BuiltIn);
                    row.SetBounds(0, y, width, Ui.Px(40));
                    var chosen = move;
                    row.Toggled += delegate (bool on) { SwitchMove(chosen, on); };
                    row.PlayButton.Click += delegate { PlayMove(chosen); };
                    if (row.DeleteButton != null) row.DeleteButton.Click += delegate { DeleteMove(chosen); };
                    moveRows.Controls.Add(row);
                    rowsOfMoves.Add(row);
                    y += Ui.Px(44);
                }
                y += Ui.Px(6);
            }
            Theme(moveRows);
            moveRows.ResumeLayout();

            if (focusId != null)
            {
                var back = rowsOfMoves.FirstOrDefault(r => r.Item.Id == focusId)
                    ?? (rowsOfMoves.Count > 0 ? rowsOfMoves[Math.Max(0, Math.Min(focusIndex - 1, rowsOfMoves.Count - 1))] : null);
                if (back != null) back.Focus();
            }
        }

        void SwitchMove(MoveDef move, bool on)
        {
            // At once, for the bot on the screen.
            if (!Run(Op("switch-move", "id", move.Id, "on", on))) { RefreshMoves(); return; }
            RefreshMoves();
        }

        void DeleteMove(MoveDef move)
        {
            var sure = MessageBox.Show(this, "Delete " + move.Name + "?", "Delete move",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (stage.Showing != null && stage.Showing.Id == move.Id) stage.Stop();
            if (Run(Op("delete-move", "id", move.Id))) RefreshMoves();
        }

        void PlayMove(MoveDef move)
        {
            var active = ActiveProfile();
            if (active == null) return;
            // A reaction's {n} is the PC's real number for its trigger when there is one; with none, those words are left out.
            int? reading = ReadingFor != null ? ReadingFor(move.Trigger) : null;
            stage.Play(move, App.LookOf(active, state), reading);
        }

        void SetPlay(string key, object value)
        {
            var play = new Dictionary<string, object> { { key, value } };
            Run(Op("update", "patch", new Dictionary<string, object> { { "play", play } }));
            RefreshMoves();
        }

        void SetReact(bool on)
        {
            var status = new Dictionary<string, object> { { "react", on } };
            Run(Op("settings", "patch", new Dictionary<string, object> { { "status", status } }));
            RefreshMoves();
        }

        // ---- actions ----

        static Dictionary<string, object> Op(string op, params object[] pairs)
        {
            var d = new Dictionary<string, object> { { "op", op } };
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        bool Run(Dictionary<string, object> op)
        {
            try
            {
                var st = api.Apply(op);
                state = st;
                SetError("");
                stateChanged(st);
                return true;
            }
            catch (ApiException e)
            {
                SetError(e.Message);
                return false;
            }
        }

        bool ConfirmDiscard()
        {
            if (!IsDirty()) return true;
            return MessageBox.Show(this, "You have unsaved changes to " + baseline["name"] + ". Discard them?", "Unsaved changes",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void ShowBotMenu()
        {
            var items = new List<MenuSpec>();
            foreach (var item in botItems)
            {
                string id = item.Id;
                items.Add(new MenuSpec { Kind = MenuKind.Action, Text = item.Text, On = id == editingId, Run = delegate { OnBotChosen(id); } });
            }
            var popup = ThemedPopup.Open(bots.PointToScreen(new Point(0, bots.Height)), items, pal, null);
            popup.AccessibleName = "Choose bot menu";
        }

        void OnBotChosen(string chosenId)
        {
            if (chosenId == null || chosenId == editingId) return;
            if (!ConfirmDiscard()) { LoadState(state, false); return; }
            if (Run(Op("select", "id", chosenId))) LoadState(state, true);
            else LoadState(state, false);
        }

        void OnNew()
        {
            if (!ConfirmDiscard()) return;
            var proposed = NamePrompt.Ask(this, pal, "New bot", "What should the new bot be called?", "");
            if (proposed == null) return;
            if (Run(Op("create", "name", proposed))) LoadState(state, true);
        }

        void OnDelete()
        {
            var sure = MessageBox.Show(this,
                "Delete " + baseline["name"] + "? This cannot be undone. Your Claude Code session is not affected.",
                "Delete bot", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (Run(Op("delete", "id", editingId))) LoadState(state, true);
        }

        void DesignNewBot()
        {
            if (askClaude == null) return;
            var words = NamePrompt.Ask(this, pal, "Design a whole new bot", "What should the new bot be like?", "", "Design", 300);
            if (words == null) return;
            // Sent as a typed prompt is; with no Claude session to take it, nothing is sent and the reason shows here.
            // The same prompt /mini-bot design sends (designCommand in hooks/lib/assistant.ts).
            try { askClaude("Design a Mini Bot for me: " + words + "\n\n(Use the mini-bot:design-bot skill if you have it, then the design_bot tool, and show me the preview. Decide the details yourself rather than asking me first.)"); }
            catch (InvalidOperationException e) { SetError(e.Message); }
        }

        void OnSave()
        {
            if (draft["name"].Trim().Length == 0) { SetError("A bot needs a name."); return; }
            var patch = new Dictionary<string, object>();
            var appearance = new Dictionary<string, object>();
            var animationPatch = new Dictionary<string, object>();
            var personality = new Dictionary<string, object>();
            if (draft["name"] != baseline["name"]) patch["name"] = draft["name"].Trim();
            if (draft["size"] != baseline["size"]) appearance["size"] = draft["size"];
            if (draft["theme"] != baseline["theme"]) appearance["theme"] = draft["theme"];
            if (draft["opacity"] != baseline["opacity"]) appearance["opacity"] = int.Parse(draft["opacity"]);
            if (draft["idle"] != baseline["idle"]) animationPatch["idle"] = draft["idle"];
            if (draft["tone"] != baseline["tone"]) personality["tone"] = draft["tone"];
            // Notes are one paragraph: line breaks and runs of spaces become one space.
            if (draft["notes"] != baseline["notes"]) personality["notes"] = Regex.Replace(draft["notes"], @"\s+", " ").Trim();
            if (appearance.Count > 0) patch["appearance"] = appearance;
            if (animationPatch.Count > 0) patch["animation"] = animationPatch;
            if (personality.Count > 0) patch["personality"] = personality;
            if (draft["anchor"] != baseline["anchor"] && !customPosition)
                patch["position"] = new Dictionary<string, object> { { "anchor", draft["anchor"] } };
            var panelPatch = new Dictionary<string, object>();
            if (draft["autoFit"] != baseline["autoFit"]) panelPatch["autoFit"] = draft["autoFit"] == "1";
            if (draft["panelReset"] == "1") { panelPatch["width"] = 380; panelPatch["replyHeight"] = 150; }
            if (panelPatch.Count > 0) patch["panel"] = panelPatch;
            if (patch.Count == 0) { Close(); return; }
            if (Run(Op("update", "id", editingId, "patch", patch))) Close();
        }
    }

    // ---- the parts of the window, drawn in the look ----

    /// <summary>A control drawn in the look: it knows the palette, shows the focus, and Space or Enter presses it.</summary>
    public class LookControl : Control
    {
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        protected bool Hover, Pressed;

        public LookControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        /// <summary>Whether Space and Enter press it (a control with keys of its own says no).</summary>
        protected virtual bool PressesWithKeys { get { return true; } }

        protected override bool IsInputKey(Keys keyData)
        {
            if (PressesWithKeys && (keyData == Keys.Enter || keyData == Keys.Space)) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !PressesWithKeys || e.Modifiers != Keys.None) return;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { Pressed = true; if (CanFocus) Focus(); Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected Color Ground { get { return Parent != null ? Parent.BackColor : Colors.Bg; } }

        protected const TextFormatFlags OneLine = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    }

    /// <summary>A button of the look: square, an ink outline and the button shadow; pressed, it moves into its shadow. The picker kind shows a choice and a chevron.</summary>
    public class LookButton : LookControl
    {
        public bool Primary, Picker;

        public LookButton(string text)
        {
            Text = text;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = text;
            Font = Ui.Sans(9f, FontStyle.Bold);
            Size = new Size(Ui.Px(96), Ui.Px(37));
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (!Picker) AccessibleName = Text;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int line = Ui.Px(Ui.Outline), sh = Ui.Px(Ui.ShadowButton);
            var box = new Rectangle(0, 0, Width - sh, Height - sh);
            int shadow = Ui.ShadowButton;
            if (Pressed && Enabled) { box.Offset(Ui.Px(2), Ui.Px(2)); shadow = 1; }
            if (Enabled) Shapes.HardShadow(g, box, Colors, shadow);
            Color fill = !Enabled ? Colors.Card : Primary ? (Hover ? Ui.Lighten(Colors.Accent, 0.08f) : Colors.Accent) : Hover || Focused ? Colors.Soft : Colors.Card;
            Color ink = !Enabled ? Colors.Ink3 : Primary ? Colors.OnAccent : Colors.Fg;
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, box);
            Shapes.Frame(g, box, !Enabled ? Colors.Ink3 : Focused && !Primary ? Colors.Accent : Colors.Fg, line);
            // The focus on the orange button: a second outline inside, in the colour of its text.
            if (Focused && Primary) Shapes.Frame(g, Rectangle.Inflate(box, -2 * line, -2 * line), Colors.OnAccent, Math.Max(1, line / 2));
            var text = Rectangle.Inflate(box, -Ui.Px(12), 0);
            if (Picker)
            {
                int cx = box.Right - Ui.Px(16), cy = box.Y + box.Height / 2;
                var keep = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Colors.Ink2, Math.Max(1.6f, Ui.Px(2))))
                    g.DrawLines(pen, new[] { new PointF(cx - Ui.Px(4), cy - Ui.Px(2)), new PointF(cx, cy + Ui.Px(2)), new PointF(cx + Ui.Px(4), cy - Ui.Px(2)) });
                g.SmoothingMode = keep;
                text.Width -= Ui.Px(24);
                TextRenderer.DrawText(g, Text, Font, text, ink, OneLine | TextFormatFlags.Left);
            }
            else TextRenderer.DrawText(g, Text, Font, text, ink, OneLine | TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>One tab of Customize: outlined, the chosen one in the card's colour with an orange bar on top.</summary>
    public class TabButton : LookControl
    {
        public bool Selected;
        public string Note;   // a second, smaller line (a tab that is not there yet says when it comes)
        readonly Font small = Ui.Mono(7f);

        public TabButton(string text)
        {
            Text = text;
            AccessibleRole = AccessibleRole.PageTab;
            AccessibleName = text;
            Font = Ui.Sans(9.5f, FontStyle.Bold);
            Disposed += delegate { small.Dispose(); };
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int line = Ui.Px(Ui.Outline);
            var box = new Rectangle(0, 0, Width, Height);
            Color fill = Selected ? Colors.Card : Hover && Enabled ? Colors.Soft : Colors.Bg;
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, box);
            Color edge = !Enabled ? Colors.Ink3 : Focused ? Colors.Accent : Selected ? Colors.Fg : Colors.Ink2;
            Shapes.Frame(g, box, edge, line);
            if (Selected) using (var b = new SolidBrush(Colors.Accent)) g.FillRectangle(b, box.X + line, box.Y + line, box.Width - 2 * line, Ui.Px(3));
            Color ink = !Enabled ? Colors.Ink3 : Selected ? Colors.Fg : Colors.Ink2;
            if (string.IsNullOrEmpty(Note))
            {
                TextRenderer.DrawText(g, Text, Font, box, ink, OneLine | TextFormatFlags.HorizontalCenter);
                return;
            }
            int total = Font.Height + small.Height;
            int top = (Height - total) / 2;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, top, Width, Font.Height), ink, OneLine | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Note, small, new Rectangle(Ui.Px(6), top + Font.Height, Width - Ui.Px(12), small.Height), Colors.Ink3, OneLine | TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>One thing to wear (or None): its picture on a plate in the crab's colour, its name under it. Worn, it is pressed in with an orange outline.</summary>
    public class Tile : LookControl
    {
        public readonly Addon Item;   // null: None
        public readonly string Slot;
        public bool Worn;
        public TileDelete Remove;     // the delete button of one of the person's own
        readonly Font label = Ui.Sans(7.5f);
        readonly Font labelBold = Ui.Sans(7.5f, FontStyle.Bold);

        static int BoxPx() { return Ui.Px(54); }
        static int Ring() { return Ui.Px(3); }

        /// <summary>Where the box ends on the right, for the delete button beside its corner.</summary>
        public int BoxRight { get { return Ring() + BoxPx(); } }

        public Tile(Addon item, string slot)
        {
            Item = item;
            Slot = slot;
            string named = item == null ? "None" : item.Name;
            Text = named;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = named + ", " + slot;
            AccessibleDefaultActionDescription = item == null ? "Take it off" : "Wear";
            Size = new Size(BoxPx() + 2 * Ring() + Ui.Px(Ui.ShadowButton), BoxPx() + 2 * Ring() + Ui.Px(Ui.ShadowButton) + Ui.Px(14));
            Disposed += delegate { label.Dispose(); labelBold.Dispose(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int line = Ui.Px(Ui.Outline), ring = Ring();
            var box = new Rectangle(ring, ring, BoxPx(), BoxPx());
            if (Worn || Pressed) box.Offset(Ui.Px(2), Ui.Px(2));
            else Shapes.HardShadow(g, box, Colors, Ui.ShadowButton);
            Color plate = Item == null ? (Hover ? Colors.Soft : Colors.Card) : Ui.Mix(Colors.Card, Ui.Skin("claude"), Hover ? 0.6f : 0.45f);
            using (var b = new SolidBrush(plate)) g.FillRectangle(b, box);
            if (Item == null)
            {
                // None: an empty plate, crossed out.
                var keep = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Colors.Ink3, Math.Max(1.5f, Ui.Px(2))))
                    g.DrawLine(pen, box.X + Ui.Px(14), box.Bottom - Ui.Px(14), box.Right - Ui.Px(14), box.Y + Ui.Px(14));
                g.SmoothingMode = keep;
            }
            else DrawItem(g, Item, Rectangle.Inflate(box, -Ui.Px(6), -Ui.Px(6)), Ui.Px(5));
            Shapes.Frame(g, box, Worn ? Colors.Accent : Colors.Fg, Worn ? Ui.Px(3) : line);
            if (Worn)
            {
                // A small orange corner, as the menu marks the current choice.
                int dot = Ui.Px(7);
                using (var b = new SolidBrush(Colors.Accent)) g.FillRectangle(b, box.X, box.Y, dot, dot);
            }
            var under = new Rectangle(0, ring + BoxPx() + Ui.Px(Ui.ShadowButton) + Ui.Px(1), Width, Ui.Px(14));
            TextRenderer.DrawText(g, Text, Worn ? labelBold : label, under, Worn ? Colors.Fg : Colors.Ink2, OneLine | TextFormatFlags.HorizontalCenter);
            // The keyboard's place: a thin outline round the whole tile, its name included.
            if (Focused) Shapes.Frame(g, new Rectangle(0, 0, Width, Height), Colors.Fg, Math.Max(1, Ui.Px(1)));
        }

        /// <summary>An add-on's picture alone, in whole cells, centred in `area`; feet things come as a pair.</summary>
        public static void DrawItem(Graphics g, Addon a, Rectangle area, int maxCell)
        {
            int copies = a.Slot == "feet" ? 2 : 1;
            int w = a.Width * copies + (copies - 1), h = a.Height;
            if (w <= 0 || h <= 0) return;
            int c = Math.Max(1, Math.Min(Math.Min(area.Width / w, area.Height / h), maxCell));
            int x0 = area.X + (area.Width - w * c) / 2, y0 = area.Y + (area.Height - h * c) / 2;
            var keep = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            for (int copy = 0; copy < copies; copy++)
            {
                int ox = x0 + copy * (a.Width + 1) * c;
                for (int y = 0; y < a.Art.Length; y++)
                {
                    string row = a.Art[y];
                    int x = 0;
                    while (x < row.Length)
                    {
                        char key = row[x];
                        int run = 1;
                        while (x + run < row.Length && row[x + run] == key) run++;
                        Color colour;
                        if (key != '.' && a.Palette.TryGetValue(key, out colour))
                            using (var b = new SolidBrush(colour)) g.FillRectangle(b, ox + x * c, y0 + y * c, run * c, c);
                        x += run;
                    }
                }
            }
            g.SmoothingMode = keep;
            g.PixelOffsetMode = offset;
        }
    }

    /// <summary>The small delete button on the corner of one of the person's own add-ons.</summary>
    public class TileDelete : LookControl
    {
        public TileDelete(string itemName)
        {
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "Delete " + itemName;
            Size = new Size(Ui.Px(18), Ui.Px(18));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var box = new Rectangle(0, 0, Width, Height);
            using (var b = new SolidBrush(Hover || Focused ? Colors.Soft : Colors.Card)) g.FillRectangle(b, box);
            Color ink = Hover || Focused ? Colors.Danger : Colors.Fg;
            Shapes.Frame(g, box, Focused ? Colors.Accent : ink, Math.Max(1, Ui.Px(Ui.Outline) - 1));
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float pad = Width * 0.3f;
            using (var pen = new Pen(ink, Math.Max(1.5f, Ui.Px(2))))
            {
                g.DrawLine(pen, pad, pad, Width - pad, Height - pad);
                g.DrawLine(pen, pad, Height - pad, Width - pad, pad);
            }
            g.SmoothingMode = keep;
        }
    }

    /// <summary>One choice of a few, as joined square cells; the chosen one is orange. The arrow keys move the choice.</summary>
    public class Segments : LookControl
    {
        public event EventHandler Changed;
        public string[] Keys = new string[0];
        public string[] Labels = new string[0];
        public string[] Spoken;   // the words read aloud, where the label is a symbol
        string selected = "";
        int hoverIndex = -1;

        public Segments()
        {
            AccessibleRole = AccessibleRole.List;
            Font = Ui.Sans(9f, FontStyle.Bold);
        }

        protected override bool PressesWithKeys { get { return false; } }

        public string Selected
        {
            get { return selected; }
            set { if (selected != value) { selected = value ?? ""; Describe(); Invalidate(); } }
        }

        string Word(int i)
        {
            if (Spoken != null && i < Spoken.Length) return Spoken[i];
            return i < Labels.Length ? Labels[i] : Keys[i];
        }

        void Describe()
        {
            int i = Array.IndexOf(Keys, selected);
            AccessibleDescription = (i >= 0 ? Word(i) : "none chosen") + ". The arrow keys change it.";
        }

        void Choose(int i)
        {
            if (i < 0 || i >= Keys.Length || Keys[i] == selected) return;
            selected = Keys[i];
            Describe();
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        int IndexAt(Point p)
        {
            if (Keys.Length == 0) return -1;
            int i = p.X * Keys.Length / Math.Max(1, Width);
            return i < 0 || i >= Keys.Length ? -1 : i;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case System.Windows.Forms.Keys.Left:
                case System.Windows.Forms.Keys.Right:
                case System.Windows.Forms.Keys.Up:
                case System.Windows.Forms.Keys.Down:
                case System.Windows.Forms.Keys.Home:
                case System.Windows.Forms.Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int i = Array.IndexOf(Keys, selected);
            switch (e.KeyCode)
            {
                case System.Windows.Forms.Keys.Left:
                case System.Windows.Forms.Keys.Up:
                    Choose(i < 0 ? 0 : Math.Max(0, i - 1)); e.Handled = true; break;
                case System.Windows.Forms.Keys.Right:
                case System.Windows.Forms.Keys.Down:
                    Choose(i < 0 ? 0 : Math.Min(Keys.Length - 1, i + 1)); e.Handled = true; break;
                case System.Windows.Forms.Keys.Home:
                    Choose(0); e.Handled = true; break;
                case System.Windows.Forms.Keys.End:
                    Choose(Keys.Length - 1); e.Handled = true; break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i != hoverIndex) { hoverIndex = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Choose(IndexAt(e.Location));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int n = Keys.Length;
            if (n == 0) return;
            int line = Ui.Px(Ui.Outline);
            var box = new Rectangle(0, 0, Width, Height);
            using (var b = new SolidBrush(Colors.Card)) g.FillRectangle(b, box);
            for (int i = 0; i < n; i++)
            {
                int x0 = i * Width / n, x1 = (i + 1) * Width / n;
                var cell = new Rectangle(x0, 0, x1 - x0, Height);
                bool isSelected = Keys[i] == selected;
                if (isSelected) using (var b = new SolidBrush(Colors.Accent)) g.FillRectangle(b, cell);
                else if (i == hoverIndex) using (var b = new SolidBrush(Colors.Soft)) g.FillRectangle(b, cell);
                TextRenderer.DrawText(g, i < Labels.Length ? Labels[i] : Keys[i], Font, cell, isSelected ? Colors.OnAccent : Colors.Fg, OneLine | TextFormatFlags.HorizontalCenter);
                if (i > 0) using (var b = new SolidBrush(Colors.Fg)) g.FillRectangle(b, x0, 0, line, Height);
            }
            Shapes.Frame(g, box, Focused ? Colors.Accent : Colors.Fg, line);
            if (Focused) Shapes.Frame(g, Rectangle.Inflate(box, -line, -line), Colors.Accent, Math.Max(1, line / 2));
        }
    }

    /// <summary>A whole number on a track: the filled part orange, a square knob. Drag it, or Left and Right (5 at a time), Home and End.</summary>
    public class Slider : LookControl
    {
        public event EventHandler Changed;
        public int Minimum = 0, Maximum = 100;
        int value;
        bool dragging;

        public Slider()
        {
            AccessibleRole = AccessibleRole.Slider;
        }

        protected override bool PressesWithKeys { get { return false; } }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v == this.value) return;
                this.value = v;
                AccessibleDescription = v + "%";
                Invalidate();
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        Rectangle Track()
        {
            int knob = Ui.Px(16);
            return new Rectangle(knob / 2, Height / 2 - Ui.Px(5), Width - knob, Ui.Px(10));
        }

        void SetFrom(int x)
        {
            var t = Track();
            float f = Math.Max(0f, Math.Min(1f, (x - t.X) / (float)Math.Max(1, t.Width)));
            Value = Minimum + (int)Math.Round(f * (Maximum - Minimum));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: Value = value - 5; e.Handled = true; break;
                case Keys.Right: Value = value + 5; e.Handled = true; break;
                case Keys.Home: Value = Minimum; e.Handled = true; break;
                case Keys.End: Value = Maximum; e.Handled = true; break;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            SetFrom(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) SetFrom(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int line = Ui.Px(Ui.Outline);
            var t = Track();
            float f = (value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
            using (var b = new SolidBrush(Colors.Card)) g.FillRectangle(b, t);
            using (var b = new SolidBrush(Colors.Accent)) g.FillRectangle(b, t.X, t.Y, (int)(t.Width * f), t.Height);
            Shapes.Frame(g, t, Colors.Fg, line);
            int knob = Ui.Px(16);
            var k = new Rectangle(t.X + (int)(t.Width * f) - knob / 2, Height / 2 - knob / 2, knob, knob);
            Shapes.HardShadow(g, k, Colors, 2);
            using (var b = new SolidBrush(Focused ? Colors.Accent : Colors.Card)) g.FillRectangle(b, k);
            Shapes.Frame(g, k, Colors.Fg, line);
        }
    }

    /// <summary>A text box in a square field of the look: the outline turns orange while it has the keyboard.</summary>
    public class FieldBox : Panel
    {
        public readonly TextBox Box = new TextBox();
        Palette colors = Ui.PaletteFor("dark", "claude");
        readonly bool multi;

        public FieldBox(bool multiline)
        {
            multi = multiline;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Ui.Sans(10f);
            if (multiline)
            {
                Box.Multiline = true;
                Box.WordWrap = true;
                Box.AcceptsReturn = false;
                Box.ScrollBars = ScrollBars.None;
            }
            Controls.Add(Box);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Cursor = Cursors.IBeam;
            Click += delegate { Box.Focus(); };
        }

        public void Apply(Palette p)
        {
            colors = p;
            BackColor = p.Soft;
            Box.BackColor = p.Soft;
            Box.ForeColor = p.Fg;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Ui.Px(10);
            if (multi) Box.SetBounds(pad, Ui.Px(8), Math.Max(10, Width - 2 * pad), Math.Max(10, Height - Ui.Px(16)));
            else Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Math.Max(10, Width - 2 * pad), Box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(colors.Soft)) g.FillRectangle(b, ClientRectangle);
            Shapes.Frame(g, ClientRectangle, Box.Focused ? colors.Accent : colors.Fg, Ui.Px(Ui.Outline));
        }
    }

    /// <summary>A card of the look as a container: the hard shadow, the card, a title strip; what it holds sits inside.</summary>
    public class CardPanel : Panel
    {
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        public string Title;

        public CardPanel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        /// <summary>The space inside the outline and under the title, `pad` in from them.</summary>
        public Rectangle Inner(int pad)
        {
            int line = Ui.Px(Ui.Outline), sh = Ui.Px(Ui.ShadowCard);
            int top = string.IsNullOrEmpty(Title) ? line : Shapes.TitleHeight();
            return new Rectangle(line + pad, top + pad, Width - sh - 2 * (line + pad), Height - sh - top - line - 2 * pad);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Colors.Bg);
            int sh = Ui.Px(Ui.ShadowCard);
            Shapes.Card(g, new Rectangle(0, 0, Width - sh, Height - sh), Colors, Title);
        }
    }

    /// <summary>The crab, large and moving as it does on the screen, wearing what it wears; and a line saying what that is.</summary>
    public class CrabView : Control
    {
        public Palette Colors = Ui.PaletteFor("dark", "claude");
        public Look Look;
        readonly DateTime started = DateTime.UtcNow;
        readonly Font font = Ui.Sans(9f);

        public CrabView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "The bot as it looks now";
            Disposed += delegate { font.Dispose(); };
        }

        string Caption()
        {
            if (Look == null || Look.Avatar != "clawd") return "";
            if (!Look.WearsAddons) return "Wearing nothing yet.";
            return "Wearing: " + string.Join(", ", Look.Worn.Select(a => a.Name)) + ".";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Colors.Card);
            if (Look == null) return;
            string caption = Caption();
            if (AccessibleDescription != caption) AccessibleDescription = caption;
            int textH = Ui.Px(44);
            int availH = Height - textH;
            int u = Math.Max(1, Math.Min(Width / (24 + 2 * Painter.SideCells), availH / (Painter.HeadroomRows + 16)));
            int s = 24 * u;
            int artH = Painter.ArtHeight(Look, s);
            int total = Painter.HeadroomRows * u + artH;
            float x0 = (Width - s) / 2;
            float y0 = Math.Max(0, (availH - total) / 2) + Painter.HeadroomRows * u;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            double t = (DateTime.UtcNow - started).TotalSeconds;
            Painter.DrawCharacter(g, x0, y0, s, Look, "idle", false, t);
            TextRenderer.DrawText(g, caption, font, new Rectangle(Ui.Px(4), Height - textH, Width - Ui.Px(8), textH), Colors.Ink2,
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>A switch of the look: a square track, orange with the knob on the right when on. Space, Enter or a click flips it.</summary>
    public class Toggle : LookControl
    {
        public event EventHandler Changed;
        bool on;

        public Toggle()
        {
            AccessibleRole = AccessibleRole.CheckButton;
            Describe();
        }

        /// <summary>Set from outside without raising Changed.</summary>
        public bool On
        {
            get { return on; }
            set { if (on == value) return; on = value; Describe(); Invalidate(); }
        }

        void Describe() { AccessibleDescription = on ? "on" : "off"; }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            on = !on;
            Describe();
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            int sh = Ui.Px(2), h = Math.Min(Height - sh, Ui.Px(22));
            Draw(g, new Rectangle(0, (Height - sh - h) / 2, Width - sh, h), on, Focused, Enabled, Colors);
        }

        /// <summary>The switch itself, in `r` (its shadow falls outside, right and down).</summary>
        public static void Draw(Graphics g, Rectangle r, bool on, bool focused, bool enabled, Palette c)
        {
            int line = Ui.Px(Ui.Outline);
            if (enabled) Shapes.HardShadow(g, r, c, 2);
            using (var b = new SolidBrush(on && enabled ? c.Accent : c.Card)) g.FillRectangle(b, r);
            Shapes.Frame(g, r, !enabled ? c.Ink3 : focused && !on ? c.Accent : c.Fg, line);
            if (focused && on) Shapes.Frame(g, Rectangle.Inflate(r, -line, -line), c.OnAccent, Math.Max(1, line / 2));
            int k = Math.Max(2, r.Height - 4 * line);
            var knob = new Rectangle(on ? r.Right - 2 * line - k : r.X + 2 * line, r.Y + 2 * line, k, k);
            using (var b = new SolidBrush(!enabled ? c.Ink3 : on ? c.OnAccent : c.Ink2)) g.FillRectangle(b, knob);
        }
    }

    /// <summary>
    /// One move in the Moves tab: its name and when it plays, its switch, Play, and Delete for one of the person's own.
    /// The row itself has the keyboard: Space or Enter switches the move on or off; Tab goes on to its buttons.
    /// </summary>
    public class MoveRow : LookControl
    {
        public readonly MoveDef Item;
        public readonly string When;
        public readonly LookButton PlayButton;
        public readonly LookButton DeleteButton;   // null for a built-in move
        public event Action<bool> Toggled;
        bool on;
        readonly Font nameFont = Ui.Sans(9f, FontStyle.Bold);
        readonly Font whenFont = Ui.Sans(8.5f);

        public MoveRow(MoveDef move, string when, bool own)
        {
            Item = move;
            When = when;
            on = move.On;
            AccessibleRole = AccessibleRole.CheckButton;
            PlayButton = new LookButton("Play");
            PlayButton.AccessibleName = "Play " + move.Name;
            Controls.Add(PlayButton);
            if (own)
            {
                DeleteButton = new LookButton("Delete");
                DeleteButton.AccessibleName = "Delete " + move.Name;
                Controls.Add(DeleteButton);
            }
            Describe();
            Disposed += delegate { nameFont.Dispose(); whenFont.Dispose(); };
        }

        public bool On { get { return on; } }

        /// <summary>As the runtime says, without raising Toggled.</summary>
        public void SetOn(bool value)
        {
            if (on == value) return;
            on = value;
            Describe();
            Invalidate();
        }

        void Describe()
        {
            AccessibleName = Item.Name + ", " + When + ", " + (on ? "on" : "off");
            AccessibleDescription = "Space switches it " + (on ? "off" : "on") + ".";
        }

        int ButtonW { get { return Ui.Px(78); } }
        int Gap { get { return Ui.Px(8); } }

        Rectangle SwitchBox()
        {
            int w = Ui.Px(44), h = Ui.Px(22);
            int right = Width - 2 * (ButtonW + Gap) - Gap;
            return new Rectangle(right - w, (Height - h) / 2, w, h);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int bh = Math.Min(Height - Ui.Px(4), Ui.Px(34)), y = (Height - bh) / 2;
            if (DeleteButton != null) DeleteButton.SetBounds(Width - ButtonW, y, ButtonW, bh);
            PlayButton.SetBounds(Width - 2 * ButtonW - Gap, y, ButtonW, bh);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            on = !on;
            Describe();
            Invalidate();
            if (Toggled != null) Toggled(on);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            var sw = SwitchBox();
            var area = new Rectangle(0, 0, sw.Left - Gap, Height);
            if (Hover || Focused) using (var b = new SolidBrush(Colors.Soft)) g.FillRectangle(b, 0, 0, sw.Right + Gap, Height);
            int nameW = Math.Min(area.Width - Ui.Px(8), TextRenderer.MeasureText(Item.Name, nameFont).Width);
            TextRenderer.DrawText(g, Item.Name, nameFont, new Rectangle(Ui.Px(8), 0, nameW, Height), Colors.Fg, OneLine | TextFormatFlags.Left);
            int whenX = Ui.Px(8) + nameW + Ui.Px(8);
            if (whenX < area.Right)
                TextRenderer.DrawText(g, When, whenFont, new Rectangle(whenX, 0, area.Right - whenX, Height), Colors.Ink2, OneLine | TextFormatFlags.Left);
            Toggle.Draw(g, sw, on, Focused, Enabled, Colors);
            if (Focused) Shapes.Frame(g, new Rectangle(0, 0, sw.Right + Gap, Height), Colors.Fg, Math.Max(1, Ui.Px(1)));
        }
    }
}
