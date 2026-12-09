// The Voice page of Customize: the Gemini key (kept from the .env file, never typed or shown here), Quick chat by Gemini,
// headphones, the Talk live shortcut, voice ID with its teaching, and what goes where. It also holds ScrollPage, the base of
// this page and of the Helpers page: a scrolling stack of cards in the look of the rest of Customize.
//
// Every change goes through the runtime, as everything in Customize does. Nothing here keeps a secret: the page never reads
// the key (it only knows from the state that one is stored), never shows it and never sends it; the key reaches the runtime
// through the .env file. What it does keep, for as long as one sentence takes, is a few seconds of the owner's own voice, in
// memory, until the local voice-ID engine has made its vector; the audio is then wiped, and only the five vectors of a
// finished teaching are posted, on the overlay-key route, which is the only way a voiceprint can be set.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>
    /// A page of Customize that is a scrolling stack of cards. It has the state (always the runtime's own, from the last look),
    /// the calls that change things with their plain failures, and the small helpers the cards are laid out with. A page that
    /// is not shown only keeps the state; it is drawn from it the moment it is shown.
    /// </summary>
    public abstract class ScrollPage : Panel
    {
        protected readonly Api api;
        readonly Action<Dictionary<string, object>> stateChanged;
        readonly Action<string> say;
        protected readonly Panel body = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
        protected readonly Label top;
        Api patient;
        protected Dictionary<string, object> state = new Dictionary<string, object>();
        public Palette Colors = Ui.PaletteFor("dark", "claude");

        protected ScrollPage(Api api, Action<Dictionary<string, object>> stateChanged, Action<string> say)
        {
            this.api = api;
            this.stateChanged = stateChanged;
            this.say = say;
            Controls.Add(body);
            top = MakeText(body, "muted", false);
            body.SizeChanged += delegate { if (Visible) Present(); };
        }

        /// <summary>
        /// The runtime's interface with a longer wait: what it does with a secret or a voiceprint goes through Windows' encryption, which
        /// can take a second or two (the plain one gives up after three).
        /// </summary>
        protected Api Patient { get { if (patient == null) patient = api.Patient(20); return patient; } }

        /// <summary>
        /// Scrolls the page by a turn of the mouse wheel (`delta` is the wheel's, 120 for one notch, positive up). The window asks for
        /// this because the wheel goes to the control that has the keyboard, which is not inside the page unless the person has
        /// clicked something in it.
        /// </summary>
        public void WheelBy(int delta)
        {
            if (!body.VerticalScroll.Visible) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            int step = delta * lines * Ui.Px(18) / 120;
            int y = Math.Max(0, -body.AutoScrollPosition.Y - step);
            body.AutoScrollPosition = new Point(0, y);
        }

        /// <summary>
        /// Sets every control from the state, and lays the cards out (Lay). The cards are placed from the top of the page, so the page
        /// is put back to the top while they are, and then to where the person had scrolled it: without this every look at the state
        /// (several a minute) threw a scrolled page back to the top.
        /// </summary>
        protected void Present()
        {
            int keep = Math.Max(0, -body.AutoScrollPosition.Y);
            if (keep > 0) body.AutoScrollPosition = Point.Empty;
            Lay();
            if (keep > 0) body.AutoScrollPosition = new Point(0, keep);
        }

        /// <summary>Sets every control from the state and places the cards from the top of the page.</summary>
        protected abstract void Lay();

        /// <summary>Called on every look at the state, shown or not (for what has to be watched whatever tab is open).</summary>
        protected virtual void Watch() { }

        protected virtual void Opened() { }

        protected virtual void Closed() { }

        /// <summary>The runtime's state, as the bot last read it.</summary>
        public void StateSays(Dictionary<string, object> st)
        {
            state = st ?? new Dictionary<string, object>();
            Watch();
            if (Visible) Present();
        }

        public void UsePalette(Palette p)
        {
            Colors = p;
            if (Visible) Present();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { Opened(); Present(); }
            else Closed();
        }

        // ---- the cards ----

        protected bool Ready { get { return state.Count > 0; } }

        /// <summary>The width of a card: the page, less the room a scroll bar takes.</summary>
        protected int CardWidth { get { return Math.Max(Ui.Px(300), Width - SystemInformation.VerticalScrollBarWidth - Ui.Px(6)); } }

        protected static int Pad { get { return Ui.Px(14); } }
        protected static int RowH { get { return Ui.Px(34); } }
        protected static int Gap { get { return Ui.Px(8); } }

        protected CardPanel MakeCard(string title)
        {
            var card = new CardPanel { Title = title };
            body.Controls.Add(card);
            return card;
        }

        /// <summary>The room inside a card of this width (a card's height is not known until its rows are placed).</summary>
        protected static Rectangle InnerOf(CardPanel card, int width)
        {
            card.Width = width;
            return card.Inner(Pad);
        }

        /// <summary>The height a card needs when its last row ends at `y` (inside it).</summary>
        protected static int CardHeight(int y)
        {
            return y + Ui.Px(Ui.ShadowCard) + Ui.Px(Ui.Outline) + Pad;
        }

        protected Label MakeText(Control parent, string role, bool bold)
        {
            var l = new Label { AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.TopLeft };
            l.Font = bold ? Ui.Sans(9f, FontStyle.Bold) : Ui.Sans(9f);
            parent.Controls.Add(l);
            Role(l, role);
            return l;
        }

        /// <summary>A label's colour from its role: text, label, muted, faint or danger (the same words Customize's theme uses).</summary>
        protected void Role(Label l, string role)
        {
            l.Tag = role;
            l.ForeColor = role == "muted" ? Colors.Ink2 : role == "faint" ? Colors.Ink3 : role == "danger" ? Colors.Danger : Colors.Fg;
        }

        /// <summary>Puts a wrapped label at `x`,`y` for width `w` and returns the height it needs (0, and hidden, when it has no words).</summary>
        protected static int Fit(Label l, int x, int y, int w)
        {
            if (l.Text.Length == 0)
            {
                l.Visible = false;
                return 0;
            }
            l.Visible = true;
            int h = TextRenderer.MeasureText(l.Text, l.Font, new Size(w, 10000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Ui.Px(6);
            l.SetBounds(x, y, w, h);
            return h;
        }

        /// <summary>A toggle at a row: its label on the left, the switch after it.</summary>
        protected Toggle MakeToggle(Control parent, string name)
        {
            var t = new Toggle { AccessibleName = name };
            parent.Controls.Add(t);
            return t;
        }

        // ---- calls ----

        /// <summary>Runs a call to the runtime; its plain failure goes to the foot of the window. True when it worked.</summary>
        protected bool Call(Action call)
        {
            try
            {
                call();
                say("");
                return true;
            }
            catch (ApiException e)
            {
                say(e.Message);
                return false;
            }
        }

        /// <summary>Takes a state the runtime sent back, and tells the bot about it.</summary>
        protected void Took(Dictionary<string, object> st)
        {
            state = st;
            stateChanged(st);
        }

        /// <summary>The state again from the runtime (after a call that does not send it back).</summary>
        protected void Reload()
        {
            Call(delegate { Took(api.Get("/v1/state")); });
            if (Visible) Present();
        }

        /// <summary>Changes one or more of the voice settings; `asOwner` is the overlay-key route (switching voice ID off, Quick chat on and headphones on need it).</summary>
        protected bool Setting(Dictionary<string, object> voicePatch, bool asOwner)
        {
            var op = new Dictionary<string, object>
            {
                { "op", "settings" },
                { "patch", new Dictionary<string, object> { { "voice", voicePatch } } }
            };
            bool ok = Call(delegate { Took(asOwner ? api.Overlay("/v1/config/apply", op) : api.Apply(op)); });
            if (Visible) Present();
            return ok;
        }

        /// <summary>Runs `action` on the window's thread once what is happening now has finished (a state callback must not start new calls).</summary>
        protected void Later(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(delegate { if (!IsDisposed) action(); })); }
            catch (InvalidOperationException) { }
        }

        protected void Tell(string text)
        {
            say(text ?? "");
        }
    }

    public class VoicePage : ScrollPage
    {
        const string InstallLine = "Voice ID isn't installed yet. In Claude Code, run: /mini-bot speech install voiceid";
        const string NoVoiceLive = "Talk live has the microphone. Switch it off first.";
        const string QuickHint = "Typed messages go to Gemini first. Start one with \"Claude,\" to keep it from Google.";
        const string KeyHelp = "To add your key, open the file below, paste it after GEMINI_API_KEY= and save. Within about 15 seconds Mini stores it, encrypted for your Windows account, and clears the line.";
        const string VaultText = "A voiceprint of you, kept only on this PC, encrypted.";
        const string LimitsText = "A recording or an AI clone of your voice could fool it, and a cold or a noisy room could make it miss. That's why it only narrows what is allowed. It never skips a permission prompt.";
        const string WhereText = "Google sees what you say while Talk live is on, and, while Quick chat is on, everything you type in the bot except messages that start with \"Claude,\".\nClaude sees requests handed to it.\nNothing else leaves the PC. Your voiceprint, calendar link and key stay on this PC.";

        // Five short sentences with no names or numbers in them, each about three seconds to read.
        static readonly string[] Sentences =
        {
            "Good morning, Mini. Please remind me what is on today.",
            "I would like a cup of tea with a little honey.",
            "The weather turned cold, so I took my jacket and my keys.",
            "Please open the window and read me the last message.",
            "Thank you, that is all I needed for now."
        };

        enum Phase { Idle, Asking, Ready, Recording, Working }

        /// <summary>Asks for the microphone through the bot's own card (set by the bot); the owner's click on it grants it.</summary>
        public Action AskMicrophone;
        /// <summary>Told true while this page may be using the microphone (so the name listener keeps off it), then false.</summary>
        public Action<bool> LearningVoice;
        /// <summary>Set by the bot: whether Talk live has the microphone (on, or being started). One microphone, one owner of it.</summary>
        public Func<bool> TalkLiveBusy;

        // The Gemini key.
        readonly CardPanel keyCard;
        readonly Label keyStatus, checkResult, keyHelp, envNote;
        readonly LookButton btnCheck = new LookButton("Check"), btnRemove = new LookButton("Remove");
        readonly LookButton btnEnv = new LookButton("Open the .env file"), btnStudio = new LookButton("Get a key at Google AI Studio");

        // Talk and chat.
        readonly CardPanel chatCard;
        readonly Label quickLabel, quickNote, phonesLabel, phonesNote, keyLabel, keyValue, keyNote;
        readonly Toggle quickChat, headphones;

        // Voice ID.
        readonly CardPanel idCard;
        readonly Label idLabel, idHint, idStatus, learnTitle, learnSentence, idMessage, vault, limits;
        readonly Toggle voiceId;
        readonly LookButton btnLearn = new LookButton("Learn my voice"), btnReset = new LookButton("Reset to my first recording"), btnForget = new LookButton("Forget my voice");
        readonly LookButton btnRecord = new LookButton("Record"), btnCancel = new LookButton("Cancel");

        // What goes where.
        readonly CardPanel whereCard;
        readonly Label whereText;

        // What is shown beyond the state.
        string checkText = "", chatText = "", idText = "";
        bool checkIsError, chatIsError, idIsError, checking;
        int installed = -1;   // -1 not asked yet, 0 not installed, 1 installed
        Api slow;

        // Quick chat waits for the owner's answer on the bot's card.
        bool asking, sawCard;
        DateTime askedAt;

        // Learning the voice.
        Phase phase = Phase.Idle;
        Phase shown = Phase.Idle;   // the phase the page was last scrolled for
        int sentence;
        readonly List<double[]> vectors = new List<double[]>();
        VoiceId engine;
        Recorder recorder;
        readonly MemoryStream heard = new MemoryStream();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 50 };
        DateTime recordStarted, lastTick, lastStep = DateTime.UtcNow;
        readonly object engineLock = new object();   // the engine is never disposed while the worker is in Embed
        const double MostSeconds = 20;               // a sentence that has not ended by itself in this much clock time is dropped
        int chunks, loudChunks, quietRun;
        double floor = 1;
        readonly List<int> firstLevels = new List<int>();
        bool capturing, busyTold;

        public VoicePage(Api api, Action<Dictionary<string, object>> stateChanged, Action<string> say) : base(api, stateChanged, say)
        {
            AccessibleName = "Voice";

            keyCard = MakeCard("Gemini key");
            keyStatus = MakeText(keyCard, "label", true);
            keyCard.Controls.AddRange(new Control[] { btnCheck, btnRemove });
            checkResult = MakeText(keyCard, "muted", false);
            keyHelp = MakeText(keyCard, "muted", false);
            keyHelp.Text = KeyHelp;
            keyCard.Controls.AddRange(new Control[] { btnEnv, btnStudio });
            envNote = MakeText(keyCard, "danger", false);
            btnCheck.AccessibleName = "Check the Gemini key";
            btnRemove.AccessibleName = "Remove the Gemini key";
            btnEnv.AccessibleName = "Open the .env file in Notepad";
            btnStudio.AccessibleName = "Get a key at Google AI Studio (opens your browser)";
            btnCheck.Click += delegate { OnCheck(); };
            btnRemove.Click += delegate { OnRemove(); };
            btnEnv.Click += delegate { OnOpenEnv(); };
            btnStudio.Click += delegate { OnStudio(); };

            chatCard = MakeCard("Talk and chat");
            quickLabel = MakeText(chatCard, "label", true);
            quickLabel.Text = "Quick chat by Gemini";
            quickChat = MakeToggle(chatCard, "Quick chat by Gemini");
            quickNote = MakeText(chatCard, "muted", false);
            phonesLabel = MakeText(chatCard, "label", true);
            phonesLabel.Text = "I use headphones";
            headphones = MakeToggle(chatCard, "I use headphones");
            phonesNote = MakeText(chatCard, "muted", false);
            phonesNote.Text = "Lets you talk over Mini. Without it, the microphone is held back while Mini speaks.";
            keyLabel = MakeText(chatCard, "label", true);
            keyLabel.Text = "Talk live shortcut";
            keyValue = MakeText(chatCard, "text", true);
            keyValue.Font = Ui.Mono(9f, FontStyle.Bold);
            keyNote = MakeText(chatCard, "muted", false);
            keyNote.Text = "Change it with /mini-bot set talk-live-key.";
            quickChat.Changed += delegate { OnQuickChat(quickChat.On); };
            // Switching headphones on is the owner's own click, so it goes the way only the bot can; off asks nothing.
            headphones.Changed += delegate { Setting(new Dictionary<string, object> { { "headphones", headphones.On } }, headphones.On); };

            idCard = MakeCard("Voice ID");
            idLabel = MakeText(idCard, "label", true);
            idLabel.Text = "Voice ID";
            voiceId = MakeToggle(idCard, "Voice ID");
            idHint = MakeText(idCard, "muted", false);
            idStatus = MakeText(idCard, "text", false);
            learnTitle = MakeText(idCard, "label", true);
            learnSentence = MakeText(idCard, "text", true);
            learnSentence.Font = Ui.Sans(12f, FontStyle.Bold);
            idCard.Controls.AddRange(new Control[] { btnRecord, btnCancel });
            idMessage = MakeText(idCard, "muted", false);
            idCard.Controls.AddRange(new Control[] { btnLearn, btnReset, btnForget });
            vault = MakeText(idCard, "muted", false);
            vault.Text = VaultText;
            limits = MakeText(idCard, "muted", false);
            limits.Text = LimitsText;
            btnRecord.Primary = true;
            btnRecord.AccessibleName = "Record this sentence";
            btnCancel.AccessibleName = "Cancel learning my voice";
            btnLearn.AccessibleName = "Learn my voice";
            btnReset.AccessibleName = "Reset to my first recording";
            btnForget.AccessibleName = "Forget my voice";
            voiceId.Changed += delegate { OnVoiceId(voiceId.On); };
            btnLearn.Click += delegate { OnLearn(); };
            btnRecord.Click += delegate { if (phase == Phase.Ready) StartRecording(); else if (phase == Phase.Recording) StopRecording(); };
            btnCancel.Click += delegate { Abort("Learning your voice was cancelled.", false); };
            btnReset.Click += delegate { OnReset(); };
            btnForget.Click += delegate { OnForget(); };

            whereCard = MakeCard("What goes where");
            whereText = MakeText(whereCard, "text", false);
            whereText.Text = WhereText;

            tick.Tick += delegate { OnTick(); };
            // Lock, sleep: a sentence being recorded, or waited for, is dropped there and then (raised on Windows' own threads).
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSession;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
            Disposed += delegate
            {
                Microsoft.Win32.SystemEvents.SessionSwitch -= OnSession;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
                try { if (phase != Phase.Idle) ToIdle(); } catch (Exception) { }
                tick.Dispose();
            };
        }

        // ---- showing the state ----

        protected override void Opened()
        {
            // Whether the voice-ID engine is installed (one quick look at the runtime; nothing else is asked).
            try { installed = Json.Bool(Patient.Get("/v1/voiceid"), "installed") ? 1 : 0; }
            catch (ApiException) { installed = -1; }
        }

        protected override void Closed()
        {
            // The page is hidden (another tab, or the window closing): nothing may go on listening.
            Abort("", false);
        }

        void OnSession(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            var r = e.Reason;
            if (r == Microsoft.Win32.SessionSwitchReason.SessionLock || r == Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect || r == Microsoft.Win32.SessionSwitchReason.RemoteDisconnect)
                Later(delegate { Abort("Learning your voice stopped: the PC locked, so nothing was kept.", false); });
        }

        void OnPower(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
                Later(delegate { Abort("Learning your voice stopped: the PC went to sleep, so nothing was kept.", false); });
        }

        /// <summary>The bot's card was answered "Not now": the wait ends at once and nothing is held.</summary>
        public void MicrophoneDeclined()
        {
            if (phase == Phase.Asking) Abort("Learning your voice stays off: the microphone isn't allowed.", false);
        }

        /// <summary>The window is closing: nothing may go on listening, and nothing heard is kept.</summary>
        public void Stop()
        {
            Abort("", false);
        }

        static string StampOf(long ms)
        {
            try { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime().ToString("g"); }
            catch (Exception) { return ""; }
        }

        /// <summary>What Check found (or what the stored result says), in plain words.</summary>
        static string ModelsLine(string chat, string live)
        {
            string line = chat.Length > 0 || live.Length > 0 ? "Models found." : "";
            if (chat.Length > 0) line += " Chat: " + chat + ".";
            else line += " Your key can't chat.";
            if (live.Length > 0) line += " Live voice: " + live + ".";
            else line += " Your key can't do live voice.";
            return line.Trim();
        }

        protected override void Lay()
        {
            bool ready = Ready;
            var cfg = Json.Obj(state, "config");
            var voice = Json.Obj(cfg, "voice");
            var gem = Json.Obj(state, "gemini");
            var trust = Json.Obj(state, "trust");
            bool keyPresent = Json.Bool(gem, "keyPresent");
            top.Text = ready ? "" : "Loading…";
            Role(top, "muted");
            foreach (var c in new CardPanel[] { keyCard, chatCard, idCard, whereCard }) c.Enabled = ready;

            // The Gemini key.
            keyStatus.Text = keyPresent ? "A Gemini key is stored on this PC." : "No Gemini key stored yet.";
            Role(keyStatus, "label");
            btnCheck.Text = checking ? "Checking…" : "Check";
            btnCheck.Enabled = ready && keyPresent && !checking;
            btnRemove.Enabled = ready && keyPresent && !checking;
            if (checkText.Length > 0)
            {
                checkResult.Text = checkText;
                Role(checkResult, checkIsError ? "danger" : "muted");
            }
            else
            {
                string chat = Json.Str(gem, "chatModel"), live = Json.Str(gem, "liveModel");
                checkResult.Text = !keyPresent ? "" : Json.Long(gem, "checkedAt") > 0 ? ModelsLine(chat, live) : "Press Check to see what your key can do.";
                Role(checkResult, keyPresent && Json.Long(gem, "checkedAt") > 0 && live.Length == 0 ? "danger" : "muted");
            }

            // Talk and chat.
            bool quickOn = Json.Bool(state, "quickChatOn", Json.Bool(voice, "quickChat") && Json.Bool(trust, "gemini"));
            quickChat.On = quickOn;
            quickChat.Enabled = ready && (keyPresent || quickOn) && !asking;
            headphones.On = Json.Bool(voice, "headphones");
            string hotkey = Json.Str(Json.Obj(cfg, "hotkey"), "talkLive", "off");
            keyValue.Text = hotkey == "" || hotkey == "off" ? "Off" : hotkey;
            keyValue.AccessibleName = "Talk live shortcut: " + keyValue.Text;
            if (chatText.Length > 0)
            {
                quickNote.Text = chatText;
                Role(quickNote, chatIsError ? "danger" : "muted");
            }
            else
            {
                quickNote.Text = !keyPresent && !quickOn ? "Add a Gemini key first." : QuickHint;
                Role(quickNote, "muted");
            }

            // Voice ID.
            var print = Json.Obj(state, "voiceId");
            bool enrolled = Json.Bool(print, "enrolled");
            int samples = Json.Int(print, "samples");
            bool idOn = Json.Bool(voice, "voiceId", true);
            voiceId.On = idOn;
            idHint.Text = idOn ? "Only your voice can ask Mini to do things. Anyone else can only chat." : "Voice ID is off: every voice can ask Mini for anything.";
            Role(idHint, idOn ? "muted" : "danger");
            if (!enrolled) idStatus.Text = "No voiceprint yet. Until you teach Mini your voice, every voice works as it does today.";
            else if (samples == 0) idStatus.Text = "Your voiceprint can't be read. Learn your voice again, or forget it.";
            else
            {
                int more = Math.Max(0, samples - 5);
                string stamp = Json.Long(print, "learnedAt") > 0 ? StampOf(Json.Long(print, "learnedAt")) : "";
                idStatus.Text = "Your voiceprint: your recording" + (more > 0 ? " and " + more + " sample" + (more == 1 ? "" : "s") + " learned since" : "") + "."
                    + (stamp.Length > 0 ? " Last learned: " + stamp + "." : "");
            }
            if (installed == 0 && phase == Phase.Idle) idStatus.Text += "\n" + InstallLine;
            Role(idStatus, "text");
            bool learning = phase != Phase.Idle;
            learnTitle.Text = !learning ? "" : phase == Phase.Asking ? "Allow the microphone" : "Sentence " + (sentence + 1) + " of " + Sentences.Length;
            learnSentence.Text = phase == Phase.Ready || phase == Phase.Recording || phase == Phase.Working ? Sentences[Math.Min(sentence, Sentences.Length - 1)] : "";
            btnRecord.Text = phase == Phase.Recording ? "Stop" : "Record";
            btnRecord.Visible = phase == Phase.Ready || phase == Phase.Recording || phase == Phase.Working;
            btnRecord.Enabled = phase == Phase.Ready || phase == Phase.Recording;
            btnRecord.AccessibleName = phase == Phase.Recording ? "Stop recording this sentence" : "Record this sentence";
            btnCancel.Visible = learning;
            btnCancel.Enabled = phase != Phase.Working;
            idMessage.Text = idText;
            Role(idMessage, idIsError ? "danger" : "muted");
            btnLearn.Text = enrolled ? "Learn my voice again" : "Learn my voice";
            btnLearn.Primary = !enrolled;
            btnLearn.Enabled = ready && !learning;
            btnReset.Enabled = ready && !learning && enrolled && samples > 5;
            btnForget.Enabled = ready && !learning && enrolled;
            Arrange();
            // Teaching begins further down the page than the window shows: it comes into view when it starts.
            if (phase != shown)
            {
                shown = phase;
                if (phase != Phase.Idle) body.ScrollControlIntoView(idCard);
            }
        }

        void Arrange()
        {
            int w = CardWidth, y = 0, bw = Ui.Px(96), btnH = RowH;
            y += Fit(top, 0, y, w);
            if (top.Visible) y += Gap;

            // The key.
            var r = InnerOf(keyCard, w);
            int ky = r.Y;
            btnRemove.SetBounds(r.Right - bw, ky, bw, btnH);
            btnCheck.SetBounds(r.Right - 2 * bw - Gap, ky, bw, btnH);
            keyStatus.SetBounds(r.X, ky + Ui.Px(6), r.Width - 2 * bw - 2 * Gap, Ui.Px(22));
            ky += btnH + Gap;
            int h = Fit(checkResult, r.X, ky, r.Width);
            if (h > 0) ky += h + Gap;
            ky += Fit(keyHelp, r.X, ky, r.Width) + Gap;
            btnEnv.SetBounds(r.X, ky, Ui.Px(170), btnH);
            btnStudio.SetBounds(r.X + Ui.Px(170) + Gap, ky, Ui.Px(290), btnH);
            ky += btnH + Gap;
            h = Fit(envNote, r.X, ky, r.Width);
            if (h > 0) ky += h + Gap;
            keyCard.SetBounds(0, y, w, CardHeight(ky - Gap));
            y += keyCard.Height + Gap * 2;

            // Talk and chat.
            r = InnerOf(chatCard, w);
            int cy = r.Y, labelW = Ui.Px(220);
            quickLabel.SetBounds(r.X, cy + Ui.Px(6), labelW, Ui.Px(22));
            quickChat.SetBounds(r.X + labelW, cy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            cy += RowH;
            cy += Fit(quickNote, r.X, cy, r.Width) + Gap;
            phonesLabel.SetBounds(r.X, cy + Ui.Px(6), labelW, Ui.Px(22));
            headphones.SetBounds(r.X + labelW, cy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            cy += RowH;
            cy += Fit(phonesNote, r.X, cy, r.Width) + Gap;
            keyLabel.SetBounds(r.X, cy + Ui.Px(6), labelW, Ui.Px(22));
            keyValue.SetBounds(r.X + labelW, cy + Ui.Px(6), Ui.Px(200), Ui.Px(22));
            cy += RowH;
            cy += Fit(keyNote, r.X, cy, r.Width);
            chatCard.SetBounds(0, y, w, CardHeight(cy));
            y += chatCard.Height + Gap * 2;

            // Voice ID.
            r = InnerOf(idCard, w);
            int iy = r.Y;
            idLabel.SetBounds(r.X, iy + Ui.Px(6), labelW, Ui.Px(22));
            voiceId.SetBounds(r.X + labelW, iy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            iy += RowH;
            iy += Fit(idHint, r.X, iy, r.Width) + Gap;
            iy += Fit(idStatus, r.X, iy, r.Width) + Gap;
            if (phase != Phase.Idle)
            {
                iy += Fit(learnTitle, r.X, iy, r.Width);
                iy += Fit(learnSentence, r.X, iy, r.Width) + Gap;
                btnRecord.SetBounds(r.X, iy, Ui.Px(120), btnH);
                btnCancel.SetBounds(r.X + Ui.Px(120) + Gap, iy, Ui.Px(120), btnH);
                if (!btnRecord.Visible) btnCancel.SetBounds(r.X, iy, Ui.Px(120), btnH);
                iy += btnH + Gap;
            }
            else
            {
                learnTitle.Visible = false;
                learnSentence.Visible = false;
            }
            h = Fit(idMessage, r.X, iy, r.Width);
            if (h > 0) iy += h + Gap;
            btnLearn.SetBounds(r.X, iy, Ui.Px(170), btnH);
            btnReset.SetBounds(r.X + Ui.Px(170) + Gap, iy, Ui.Px(220), btnH);
            btnForget.SetBounds(r.X + Ui.Px(170) + Ui.Px(220) + 2 * Gap, iy, Ui.Px(150), btnH);
            iy += btnH + Gap;
            iy += Fit(vault, r.X, iy, r.Width);
            iy += Fit(limits, r.X, iy, r.Width);
            idCard.SetBounds(0, y, w, CardHeight(iy));
            y += idCard.Height + Gap * 2;

            // What goes where.
            r = InnerOf(whereCard, w);
            int wy = r.Y + Fit(whereText, r.X, r.Y, r.Width);
            whereCard.SetBounds(0, y, w, CardHeight(wy));
            y += whereCard.Height + Gap;

            body.AutoScrollMinSize = new Size(0, y);
        }

        // ---- the Gemini key ----

        void OnCheck()
        {
            if (checking) return;
            checking = true;
            checkText = "Checking what your key can do…";
            checkIsError = false;
            Present();
            if (slow == null) slow = api.Patient(45);
            var worker = slow;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> reply = null;
                string failed = null;
                try { reply = worker.Overlay("/v1/gemini/check", null); }
                catch (ApiException e) { failed = e.Message; }
                Later(delegate { Checked(reply, failed); });
            });
        }

        void Checked(Dictionary<string, object> reply, string failed)
        {
            checking = false;
            if (failed != null)
            {
                checkText = failed;
                checkIsError = true;
            }
            else
            {
                bool ok = Json.Bool(reply, "ok");
                string chat = Json.Str(reply, "chatModel"), live = Json.Str(reply, "liveModel");
                checkText = ok ? ModelsLine(chat, live) : Json.Str(reply, "message", "Your key didn't work.");
                checkIsError = !ok || live.Length == 0;
                var fresh = Json.Obj(reply, "state");
                if (fresh.Count > 0) Took(fresh);
            }
            Present();
        }

        void OnRemove()
        {
            var sure = MessageBox.Show(FindForm(), "Remove the Gemini key? Quick chat and Talk live stop working until you add one again.", "Remove the Gemini key",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (Call(delegate { Took(Patient.Overlay("/v1/gemini/key/remove", null)); }))
            {
                checkText = "";
                envNote.Text = "";
            }
            Present();
        }

        /// <summary>The folder the runtime keeps its files in (the same rule as the runtime's own).</summary>
        static string DataFolder()
        {
            string home = Environment.GetEnvironmentVariable("MINI_BOT_HOME");
            if (!string.IsNullOrEmpty(home)) return home;
            string roaming = Environment.GetEnvironmentVariable("APPDATA");
            if (!string.IsNullOrEmpty(roaming)) return Path.Combine(roaming, "ClaudeMiniBot");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude-mini-bot");
        }

        /// <summary>Opens the .env file in Notepad. It is never read here, and never made here: the runtime makes it.</summary>
        void OnOpenEnv()
        {
            string file = Path.Combine(DataFolder(), ".env");
            if (!File.Exists(file))
            {
                envNote.Text = "The .env file isn't there yet. Mini makes it when it starts, so restart Mini Bot and try again.";
                Present();
                return;
            }
            envNote.Text = "";
            try
            {
                using (Process.Start(new ProcessStartInfo("notepad.exe", "\"" + file + "\"") { UseShellExecute = false })) { }
            }
            catch (Exception)
            {
                envNote.Text = "I couldn't open Notepad.";
            }
            Present();
        }

        void OnStudio()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true })) { }
            }
            catch (Exception)
            {
                envNote.Text = "I couldn't open your browser. The page is aistudio.google.com/apikey.";
                Present();
            }
        }

        // ---- Quick chat, headphones, voice ID on and off ----

        void OnQuickChat(bool on)
        {
            chatText = "";
            if (!on)
            {
                Setting(new Dictionary<string, object> { { "quickChat", false } }, false);
                return;
            }
            var st = state;
            if (!Json.Bool(Json.Obj(st, "gemini"), "keyPresent")) { chatText = "Add a Gemini key first."; chatIsError = true; Present(); return; }
            if (Json.Bool(Json.Obj(st, "trust"), "gemini"))
            {
                Setting(new Dictionary<string, object> { { "quickChat", true } }, true);
                return;
            }
            // Google's Gemini is not allowed yet: the bot asks on its own card, and only the owner's click on it allows it.
            // This only waits for that (nothing here answers it).
            if (!Call(delegate { Took(api.Post("/v1/trust/ask", new Dictionary<string, object> { { "what", "gemini" } })); }))
            {
                Present();
                return;
            }
            asking = true;
            askedAt = DateTime.UtcNow;
            sawCard = Json.Str(Json.Obj(state, "card"), "kind") == "trust-gemini";
            chatText = "Waiting for your answer on the card by the bot.";
            chatIsError = false;
            Present();
        }

        void OnVoiceId(bool on)
        {
            if (on)
            {
                Setting(new Dictionary<string, object> { { "voiceId", true } }, false);
                return;
            }
            var sure = MessageBox.Show(FindForm(), "Turn voice ID off? Every voice could then ask Mini for anything.", "Voice ID",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) { Present(); return; }
            // Only the owner's own click in the bot may switch it off, so it goes the way only the bot can.
            Setting(new Dictionary<string, object> { { "voiceId", false } }, true);
        }

        // ---- watching the state ----

        protected override void Watch()
        {
            var cardKind = Json.Str(Json.Obj(state, "card"), "kind");
            if (asking)
            {
                bool cardUp = cardKind == "trust-gemini";
                if (cardUp) sawCard = true;
                double seconds = (DateTime.UtcNow - askedAt).TotalSeconds;
                if (Json.Bool(Json.Obj(state, "trust"), "gemini"))
                {
                    asking = false;
                    chatText = "";
                    Later(delegate { Setting(new Dictionary<string, object> { { "quickChat", true } }, true); });
                }
                else if (sawCard && !cardUp)
                {
                    asking = false;
                    chatText = "Quick chat stays off: talking through Google's Gemini isn't allowed.";
                    chatIsError = false;
                }
                else if (seconds > 120 || (!sawCard && seconds > 5))
                {
                    asking = false;
                    chatText = "Quick chat didn't turn on: there was no answer on the card.";
                    chatIsError = true;
                }
            }
            var mic = Json.Obj(Json.Obj(state, "permissions"), "microphone");
            bool granted = Json.Bool(mic, "granted"), active = Json.Bool(mic, "active");
            if (phase == Phase.Asking)
            {
                if (granted) Later(delegate { if (phase == Phase.Asking) BeginReady(); });
                else if ((DateTime.UtcNow - askedAt).TotalSeconds > 120) Later(delegate { Abort("Learning your voice didn't start: there was no answer on the card.", true); });
            }
            else if (phase == Phase.Ready || phase == Phase.Recording || phase == Phase.Working)
            {
                // Left waiting on a sentence: the hold on the name listener ends too.
                if (phase == Phase.Ready && (DateTime.UtcNow - lastStep).TotalSeconds > 180) Later(delegate { Abort("Learning your voice timed out, so nothing was kept.", false); });
                if (!granted) Later(delegate { Abort("Learning your voice stopped: the microphone isn't allowed any more.", true); });
                // The red mark's Stop (or anything else) ended the capture: what was heard is thrown away.
                else if (phase == Phase.Recording && !active && (DateTime.UtcNow - recordStarted).TotalSeconds > 1.5)
                    Later(delegate { Abort("Recording stopped, so nothing was kept.", false); });
            }
        }

        // ---- forgetting and resetting ----

        void OnReset()
        {
            if (!Call(delegate { Patient.Post("/v1/voiceid/reset", null); })) return;
            idText = "Back to your first recording.";
            idIsError = false;
            Reload();
        }

        void OnForget()
        {
            var sure = MessageBox.Show(FindForm(), "Forget your voice? Mini deletes your voiceprint, and every voice can ask it for anything until you teach it again.", "Forget my voice",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (!Call(delegate { Patient.Overlay("/v1/voiceid/forget", null); })) return;
            idText = "Your voiceprint is deleted.";
            idIsError = false;
            Reload();
        }

        // ---- learning the voice ----

        void Say(string text, bool isError)
        {
            idText = text;
            idIsError = isError;
        }

        void OnLearn()
        {
            if (phase != Phase.Idle) return;
            Say("", false);
            // Not installed: the command, and nothing else.
            try { installed = Json.Bool(Patient.Get("/v1/voiceid"), "installed") ? 1 : 0; }
            catch (ApiException e) { Tell(e.Message); Present(); return; }
            if (installed == 0) { Say(InstallLine, true); Present(); return; }
            var found = new VoiceId();
            if (!found.Available)
            {
                found.Dispose();
                Say("Voice ID is installed but did not start. In Claude Code, run: /mini-bot speech install voiceid", true);
                Present();
                return;
            }
            if (TalkHasTheMicrophone()) { found.Dispose(); Say(NoVoiceLive, true); Present(); return; }
            var mic = Json.Obj(Json.Obj(state, "permissions"), "microphone");
            if (Json.Bool(mic, "active")) { found.Dispose(); Say("The microphone is in use right now. Try again in a moment.", true); Present(); return; }
            if (Json.Bool(Json.Obj(state, "voiceId"), "enrolled"))
            {
                var sure = MessageBox.Show(FindForm(), "Learn your voice again? This replaces your voiceprint.", "Learn my voice",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (sure != DialogResult.Yes) { found.Dispose(); Present(); return; }
            }
            engine = found;
            vectors.Clear();
            sentence = 0;
            if (Json.Bool(mic, "granted")) { BeginReady(); return; }
            if (AskMicrophone == null) { ToIdle(); Say("The bot can't ask for the microphone right now.", true); Present(); return; }
            // The microphone is asked for on the bot's own card, as everywhere else; only the owner's click on it allows it.
            phase = Phase.Asking;
            askedAt = DateTime.UtcNow;
            Say("Waiting for your answer on the card by the bot.", false);
            try { AskMicrophone(); }
            catch (Exception) { ToIdle(); Say("The bot can't ask for the microphone right now.", true); }
            Present();
        }

        bool TalkHasTheMicrophone()
        {
            bool busy = false;
            if (TalkLiveBusy != null) { try { busy = TalkLiveBusy(); } catch (Exception) { } }
            return busy || Json.Bool(Json.Obj(state, "voice"), "live");
        }

        /// <summary>Talk live is about to take the microphone: whatever this page was doing with it ends now, and nothing it heard is kept.</summary>
        public void EndForTalkLive()
        {
            Abort("Learning your voice stopped because Talk live took the microphone, so nothing was kept. Switch Talk live off, then try again.", true);
        }

        void BeginReady()
        {
            phase = Phase.Ready;
            lastStep = DateTime.UtcNow;
            Busy(true);
            Say("Press Record, then read the sentence aloud. The red mark shows while the microphone is on.", false);
            Present();
        }

        void Busy(bool on)
        {
            if (busyTold == on) return;
            busyTold = on;
            if (LearningVoice != null) { try { LearningVoice(on); } catch (Exception) { } }
        }

        void StartRecording()
        {
            if (phase != Phase.Ready) return;
            var heardNow = Json.Obj(Json.Obj(state, "permissions"), "microphone");
            if (TalkHasTheMicrophone())
            {
                Say(NoVoiceLive, true);
                Present();
                return;
            }
            if (Json.Bool(heardNow, "active"))
            {
                Say("The microphone is in use right now. Try again in a moment.", true);
                Present();
                return;
            }
            // The microphone shows its red mark through the runtime, for as long as this sentence records.
            if (!Call(delegate { Took(api.Post("/v1/permissions/microphone/capture/start", null)); })) { Present(); return; }
            capturing = true;
            recorder = new Recorder { KeepAudio = false };
            recorder.Chunk = OnChunk;
            try { recorder.Start(); }
            catch (Exception e)
            {
                recorder.Dispose();
                recorder = null;
                EndCapture();
                Say(e.Message, true);
                Present();
                return;
            }
            Wipe();
            chunks = loudChunks = quietRun = 0;
            firstLevels.Clear();
            floor = 1;
            recordStarted = lastTick = lastStep = DateTime.UtcNow;
            phase = Phase.Recording;
            Say("Listening. Read the sentence now; it stops by itself when you finish.", false);
            tick.Start();
            Present();
        }

        /// <summary>Each 100 ms of what is heard: kept in memory only, and counted to tell when the sentence is over.</summary>
        void OnChunk(byte[] chunk)
        {
            heard.Write(chunk, 0, chunk.Length);
            int level = Recorder.LevelOf(chunk);
            chunks++;
            if (chunks <= 5)
            {
                // The first half second sets what a quiet room sounds like here.
                firstLevels.Add(level);
                if (chunks == 5)
                {
                    int lowest = int.MaxValue;
                    foreach (int l in firstLevels) if (l < lowest) lowest = l;
                    floor = Math.Max(1, Math.Min(12, lowest));
                }
                return;
            }
            bool loud = level >= Math.Max(6, floor * 2.2 + 2);
            if (loud) { loudChunks++; quietRun = 0; }
            else quietRun++;
        }

        void OnTick()
        {
            if (recorder == null) { tick.Stop(); return; }
            var now = DateTime.UtcNow;
            double gap = (now - lastTick).TotalSeconds;
            lastTick = now;
            if (phase != Phase.Recording) { recorder.Poll(); return; }
            // The clock, not the audio, has the last word: a device that stops delivering, or a PC that slept, ends the sentence and drops it.
            if ((now - recordStarted).TotalSeconds > MostSeconds || gap > 3)
            {
                Abort("The recording took too long, so nothing was kept. Press Record to try again.", true);
                return;
            }
            recorder.Poll();
            // Over: it has been spoken for at least 1.2 s and then 1 s was quiet; or 15 s; or 8 s with next to nothing said.
            if ((loudChunks >= 12 && quietRun >= 10) || chunks >= 150 || (chunks >= 80 && loudChunks < 3)) StopRecording();
        }

        void StopRecording()
        {
            if (phase != Phase.Recording) return;
            tick.Stop();
            if (recorder != null)
            {
                try { recorder.Poll(); } catch (Exception) { }
                recorder.Dispose();
                recorder = null;
            }
            EndCapture();
            byte[] pcm = heard.ToArray();
            Wipe();
            phase = Phase.Working;
            Say("Making your voiceprint…", false);
            Present();
            var maker = engine;
            ThreadPool.QueueUserWorkItem(delegate
            {
                double[] made = null;
                try
                {
                    // Only the stretches of speech, joined; the audio is wiped as soon as the vector is made.
                    bool stray;
                    var stretches = SpeechFinder.Split(pcm, out stray);
                    int total = 0;
                    foreach (var s in stretches) total += s.Length;
                    var speech = new byte[total];
                    int at = 0;
                    foreach (var s in stretches) { Buffer.BlockCopy(s, 0, speech, at, s.Length); at += s.Length; Array.Clear(s, 0, s.Length); }
                    lock (engineLock) { made = maker != null ? maker.Embed(speech) : null; }
                    Array.Clear(speech, 0, speech.Length);
                }
                catch (Exception)
                {
                    made = null;
                }
                Array.Clear(pcm, 0, pcm.Length);
                Later(delegate { Embedded(made); });
            });
        }

        void Embedded(double[] made)
        {
            if (phase != Phase.Working) return;
            lastStep = DateTime.UtcNow;
            if (made == null)
            {
                phase = Phase.Ready;
                Say("That was too short or too quiet. Press Record and say it again.", true);
                Present();
                return;
            }
            vectors.Add(made);
            sentence++;
            if (sentence < Sentences.Length)
            {
                phase = Phase.Ready;
                Say("Got it. Press Record for the next sentence.", false);
                Present();
                return;
            }
            // All five: the vectors go to the runtime in one call, on the route only the bot may use. No audio is left.
            var list = new List<object>();
            foreach (var v in vectors) list.Add(v);
            bool saved = Call(delegate { Patient.Overlay("/v1/voiceid/enrol", new Dictionary<string, object> { { "samples", list } }); });
            ToIdle();
            Say(saved ? "Your voice is learned. It is kept only on this PC, encrypted." : "Your voiceprint wasn't saved. Try again.", !saved);
            Reload();
        }

        void EndCapture()
        {
            if (!capturing) return;
            capturing = false;
            try { Took(api.Post("/v1/permissions/microphone/capture/stop", null)); }
            catch (ApiException) { }
        }

        /// <summary>Forgets what was heard: the memory is overwritten, not only emptied.</summary>
        void Wipe()
        {
            byte[] buffer = heard.GetBuffer();
            Array.Clear(buffer, 0, buffer.Length);
            heard.SetLength(0);
        }

        /// <summary>Back to nothing going on: the microphone closed, nothing heard or learned kept, the engine let go.</summary>
        void ToIdle()
        {
            tick.Stop();
            phase = Phase.Idle;
            try
            {
                if (recorder != null)
                {
                    try { recorder.Dispose(); } catch (Exception) { }
                    recorder = null;
                }
                EndCapture();
            }
            finally
            {
                // Whatever happened above: nothing heard is kept, the engine is let go (after any Embed in flight) and the name listener is released.
                Wipe();
                foreach (var v in vectors) Array.Clear(v, 0, v.Length);
                vectors.Clear();
                var gone = engine;
                engine = null;
                if (gone != null) { lock (engineLock) { gone.Dispose(); } }
                Busy(false);
            }
        }

        void Abort(string why, bool isError)
        {
            if (phase == Phase.Idle) return;
            ToIdle();
            Say(why, isError);
            if (Visible) Present();
        }
    }
}
