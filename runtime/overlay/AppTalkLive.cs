// Talk live in the bot: the switch (the menu, its key, the badge, the words "stop talking"), the owner's yes to Gemini
// asked on the bot's own card, the live ring, the tray's words, the transcripts in the reply bubble, and every reason it
// switches itself off. The talk itself is TalkLive.cs and GeminiLive.cs.
//
// It never starts by itself: only the person's toggle or key starts it, and only once the runtime says the owner allowed
// Google's Gemini (their own click on the card; nothing here answers it). Every start of the bot begins with it off.
//
// Voice ID on the old voice path ("Hey Mini", and the listening after a reply that needs no name): a request heard that way
// is checked against the owner's voice before anything goes to Claude; someone else is told "Only the owner can ask me to
// do that." and nothing is sent. Deliberate presses (the mic button, holding Space, the talk key, the look key) are the
// person at the keyboard: they count as the owner, as typing does.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace MiniBot
{
    partial class App
    {
        TalkLive talk;
        VoiceGate voiceGate;
        Hotkey talkLiveKey;
        string talkLiveKeyWanted;
        LiveRing liveRing;
        bool talkAsking, talkAskSawCard;
        DateTime talkAskedAt;
        DateTime liveClosedSince = DateTime.MinValue, staleCheckAt = DateTime.MinValue;
        // The words of the talk now, for the reply bubble: the person's, Gemini's, and what a local tool showed.
        string liveYou = "", liveGemini = "", liveShown = "";
        bool liveFresh = true;
        DateTime liveWordsAt = DateTime.MinValue;
        string previewSeen = "";
        DateTime previewAt = DateTime.MinValue;
        string liveHandoffId;               // the request handed to Claude in this talk, whose answer the Windows voice reads
        string liveSayLater;                // what a tool showed, read out once Gemini's voice has finished
        bool captureChecksVoice;            // what is being listened to now came without a press: voice ID decides

        const string OnlyOwner = "Only the owner can ask me to do that.";
        const string CouldNotTell = "I couldn't tell it was your voice. Only the owner can ask me to do that.";

        bool TalkLiveOn() { return talk != null && talk.On; }

        /// <summary>The ring, the tray's words and the listening look stay while a talk is on or still closing its sending.</summary>
        bool TalkLiveShows() { return talk != null && talk.Shows; }

        void BuildTalkLive()
        {
            voiceGate = new VoiceGate(api.Patient(12));
            talk = new TalkLive(api, api.Patient(25), voiceGate);
            talk.IdleVoiceState = delegate { return wake != null ? "standby" : "idle"; };
            talk.Opened += delegate { PostUi(OnTalkOpened); };
            talk.Heard += delegate (string text) { PostUi(delegate { OnTalkWords(text, true); }); };
            talk.Said += delegate (string text) { PostUi(delegate { OnTalkWords(text, false); }); };
            talk.TurnEnded += delegate { PostUi(delegate { liveFresh = true; }); };
            talk.Shown += delegate (string text, bool read) { PostUi(delegate { OnTalkShown(text, read); }); };
            talk.HandedOff += delegate (string id, string words) { PostUi(delegate { OnTalkHandedOff(id, words); }); };
            talk.Ended += delegate (string reason) { PostUi(delegate { OnTalkEnded(reason); }); };
            talkLiveKey = new Hotkey(0x4D48);
            talkLiveKey.Pressed += delegate { bot.BeginInvoke(new Action(ToggleTalkLive)); };
            liveRing = new LiveRing();
            // Raised on Windows' own threads: the talk ends there and then, before the screen locks or the PC sleeps.
            Microsoft.Win32.SystemEvents.SessionSwitch += OnTalkSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnTalkPower;
            AppDomain.CurrentDomain.ProcessExit += OnTalkProcessExit;
        }

        void PostUi(Action action)
        {
            try { ui.Post(delegate { try { action(); } catch (Exception e) { Log("talk live: " + e.GetType().Name); } }, null); }
            catch (Exception) { }
        }

        void OnTalkSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            var r = e.Reason;
            if (r == Microsoft.Win32.SessionSwitchReason.SessionLock || r == Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect || r == Microsoft.Win32.SessionSwitchReason.RemoteDisconnect)
                talk.End(TalkLive.EndLocked, "locked");
        }

        void OnTalkPower(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend) talk.End(TalkLive.EndSleep, "sleep");
        }

        void OnTalkProcessExit(object sender, EventArgs e)
        {
            if (talk != null) talk.Abort();
        }

        // ---- switching it on and off ----

        /// <summary>The menu's Talk live switch and its key: on, off, or (while the card waits for the owner) not asked after all.</summary>
        void ToggleTalkLive()
        {
            if (talkAsking)
            {
                talkAsking = false;
                Tell("Talk live stays off.", false);
                return;
            }
            if (TalkLiveOn()) { talk.End(TalkLive.SaidOff, "toggle"); return; }
            if (!Json.Bool(Json.Obj(st, "trust"), "gemini"))
            {
                // The card says what goes to Google. Only the owner's own click on it raises the yes; this only waits for it.
                if (!Try(delegate { st = api.Post("/v1/trust/ask", new Dictionary<string, object> { { "what", "gemini" } }); }))
                {
                    Tell(localError ?? "Talk live couldn't ask you.", true);
                    return;
                }
                talkAsking = true;
                talkAskedAt = DateTime.UtcNow;
                talkAskSawCard = Json.Str(Json.Obj(st, "card"), "kind") == "trust-gemini";
                Apply();
                return;
            }
            StartTalk();
        }

        void StartTalk()
        {
            // Talk live takes the microphone: a dictation going on ends first, quietly, with nothing kept, and so does a recording on the
            // Voice page (its capture ends now, before the talk opens: a stop said to the runtime later would end the talk too).
            EndDictationForTalk();
            if (settings != null && !settings.IsDisposed) settings.EndRecordingForTalkLive();
            conversation = false;
            liveYou = liveGemini = liveShown = "";
            liveFresh = true;
            liveHandoffId = null;
            liveSayLater = null;
            liveClosedSince = DateTime.MinValue;
            bool headphones = Json.Bool(Json.Obj(Json.Obj(st, "config"), "voice"), "headphones");
            if (!talk.Start(headphones)) return;
            UpdateWakePause();
            Tell("Starting Talk live…", false);
            Apply();
        }

        void EndDictationForTalk()
        {
            if (dict == null) return;
            silentEnd = true;
            dict.Cancel();
            dict.Dispose();
            dict = null;
            silentEnd = false;
            // Its capture ends now, before the talk opens (a stop said to the runtime later would end the talk too).
            if (!captureEnded) { EndCapture(); captureEnded = true; }
            liveCapture = false;
            reviewVoice = false;
            panel.SetListening(false);
        }

        /// <summary>The menu's row: on or off, with its key.</summary>
        MenuSpec TalkLiveItem()
        {
            bool on = TalkLiveOn() || talkAsking;
            var item = new MenuSpec { Kind = MenuKind.Toggle, Text = "Talk live", On = on, Run = delegate { ToggleTalkLive(); } };
            item.Hint = KeyHint("talkLive");
            item.AccessibleName = on ? "Talk live, on: switch it off" : "Talk live: talk with Gemini, which streams your voice to Google";
            if (!on && !Json.Bool(Json.Obj(st, "gemini"), "keyPresent"))
            {
                item.Enabled = false;
                item.Hint = "Add a Gemini key first";
            }
            return item;
        }

        // ---- the session's news, on the window thread ----

        void OnTalkOpened()
        {
            if (!TalkLiveOn()) return;
            if (Json.Bool(Json.Obj(st, "config"), "visible", true)) OpenPanelForTalk();
            closePanelAt = DateTime.MaxValue;
            Tell("Talk live is on. Say “stop talking” to end it.", false);
        }

        void OnTalkWords(string text, bool person)
        {
            if (!TalkLiveOn()) return;
            if (liveFresh) { liveYou = liveGemini = liveShown = ""; liveFresh = false; }
            if (person) liveYou += text; else liveGemini += text;
            liveWordsAt = DateTime.UtcNow;
            closePanelAt = DateTime.MaxValue;
            ShowTalkWords();
        }

        void OnTalkShown(string text, bool read)
        {
            if (!TalkLiveOn()) return;
            liveShown = liveShown.Length > 0 ? liveShown + "\n" + text : text;
            liveWordsAt = DateTime.UtcNow;
            ShowTalkWords();
            string mode = Json.Str(Json.Obj(Json.Obj(st, "config"), "live"), "speak", "spoken");
            if (read && mode != "off" && !FocusQuiet()) liveSayLater = Speaker.ForSpeech(text);
        }

        void OnTalkHandedOff(string id, string words)
        {
            if (!TalkLiveOn()) return;
            // Claude's answer to it is shown, and read by the Windows voice (OnReply), never by Gemini.
            lastPromptId = id;
            voicePromptId = id;
            lastPrompt = words;
            liveHandoffId = id;
        }

        /// <summary>A reply has come: when it answers this talk's hand-off, Gemini is told only that Claude finished or failed.</summary>
        void TalkLiveReplied(string id, bool isError)
        {
            if (id.Length == 0 || id != liveHandoffId) return;
            liveHandoffId = null;
            if (TalkLiveOn()) talk.ClaudeDone(isError);
        }

        void OnTalkEnded(string reason)
        {
            talkAsking = false;
            liveSayLater = null;
            liveHandoffId = null;
            liveClosedSince = DateTime.MinValue;
            if (liveRing != null && !liveRing.IsDisposed) liveRing.Clear();
            UpdateWakePause();
            if (bot == null || bot.IsDisposed) return;
            if (!string.IsNullOrEmpty(reason))
            {
                if (bot.Visible) Tell(reason, false);
                else tray.ShowBalloonTip(6000, "Claude Mini Bot", reason, ToolTipIcon.Info);
            }
            Apply();
        }

        // ---- the reply bubble ----

        /// <summary>The talk's words are newer than the last reply the state shows: the bubble shows them (Claude's next reply takes over).</summary>
        bool TalkWordsWin()
        {
            var preview = Json.Obj(Json.Obj(st, "activity"), "preview");
            string text = Json.Str(preview, "text");
            string key = Json.Str(preview, "id") + "|" + text.Length + "|" + Json.Bool(preview, "partial") + "|" + Json.Bool(preview, "isError");
            if (text.Length > 0 && key != previewSeen)
            {
                previewSeen = key;
                previewAt = DateTime.UtcNow;
            }
            return (liveYou.Length > 0 || liveGemini.Length > 0 || liveShown.Length > 0) && liveWordsAt > previewAt;
        }

        /// <summary>Only what Gemini's transcripts said and what a tool showed: nothing is made up.</summary>
        void ShowTalkWords()
        {
            if (!TalkWordsWin()) return;
            string reply = liveGemini.Trim();
            if (liveShown.Length > 0) reply = reply.Length > 0 ? reply + "\n\n" + liveShown : liveShown;
            panel.SetConversation(liveYou.Trim(), reply.Length > 0 ? reply : "…", false, true);
            panel.SetReplyTags("Gemini", "");
        }

        // ---- every frame ----

        /// <summary>The card's answer, the reasons it switches itself off, the Windows voice, and the ring.</summary>
        void TickTalkLive()
        {
            if (talk == null) return;
            voiceGate.SettingOn = Json.Bool(Json.Obj(Json.Obj(st, "config"), "voice"), "voiceId", true);
            bool allowed = Json.Bool(Json.Obj(st, "trust"), "gemini");
            var now = DateTime.UtcNow;
            if (talkAsking)
            {
                bool cardUp = Json.Str(Json.Obj(st, "card"), "kind") == "trust-gemini";
                if (cardUp) talkAskSawCard = true;
                if (allowed) { talkAsking = false; StartTalk(); }
                else if (talkAskSawCard && !cardUp) { talkAsking = false; Tell("Talk live stays off: talking through Google's Gemini isn't allowed.", false); }
                else if ((now - talkAskedAt).TotalSeconds > 120 || (!talkAskSawCard && (now - talkAskedAt).TotalSeconds > 5))
                {
                    talkAsking = false;
                    Tell("Talk live didn't start: there was no answer on the card.", false);
                }
                return;
            }
            bool liveInState = Json.Bool(Json.Obj(st, "voice"), "live");
            if (!talk.On)
            {
                // Cleared only once the sending has confirmed it is out (Shows), never while audio may still go.
                if (!talk.Shows && liveRing.Visible) liveRing.Clear();
                // The runtime still shows a talk this bot does not have (it was restarted): it is let go, never resumed.
                if (liveInState && now > staleCheckAt) { staleCheckAt = now.AddSeconds(5); talk.ClearStale(); }
                return;
            }
            if (!allowed) { talk.End(TalkLive.EndTrust, "trust"); return; }
            if (isLocked) { talk.End(TalkLive.EndLocked, "locked"); return; }
            // The runtime closed the talk (the microphone stopped there, Gemini's key changed, it is stopping): seen on a few looks in a row.
            if (talk.Confirmed && !liveInState)
            {
                if (liveClosedSince == DateTime.MinValue) liveClosedSince = now;
                else if ((now - liveClosedSince).TotalSeconds > 1.5) { talk.End(TalkLive.EndByCompanion, "runtime"); return; }
            }
            else liveClosedSince = DateTime.MinValue;
            talk.Tick(wasSpeaking || speaker.IsSpeaking);
            if (!talk.On) return;
            if (liveSayLater != null && !talk.OutputBusy && !speaker.IsSpeaking)
            {
                string text = liveSayLater;
                liveSayLater = null;
                SayIt(text);
            }
            // The ring stays while audio may flow, hidden or not: around the bot, or where it stands while it is hidden.
            liveRing.Place(ArtBounds(), helperPalette);
        }

        /// <summary>The runtime has not answered twice in a row: it may be gone, and nothing should stream without it.</summary>
        void TalkLiveRuntimeMissed(int misses)
        {
            if (misses >= 2 && TalkLiveOn()) talk.End(TalkLive.EndCompanionGone, "runtime-gone");
        }

        // ---- voice ID on the old voice path ----

        /// <summary>What was heard without a press (after the name, or the listening after a reply): voice ID first.</summary>
        void HandleSpokenChecked(string text, byte[] speech)
        {
            if (!voiceGate.SettingOn || AnyoneMaySay(text)) { HandleSpoken(text); return; }
            var gate = voiceGate;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string who = gate.Judge(speech, false);
                PostUi(delegate { HandleSpokenAs(text, who); });
            });
        }

        /// <summary>A request with who said it: the owner (or nobody to check against) as before; anyone else gets the refusal and nothing is sent.</summary>
        void HandleSpokenAs(string text, string who)
        {
            if (who == VoiceGate.Owner || who == VoiceGate.None || AnyoneMaySay(text)) { HandleSpoken(text); return; }
            string line = who == VoiceGate.Unsure ? CouldNotTell : OnlyOwner;
            Tell(line, false);
            string mode = Json.Str(Json.Obj(Json.Obj(st, "config"), "live"), "speak", "spoken");
            if (mode != "off" && !FocusQuiet()) SayIt(line);
            EndConversation();
        }

        /// <summary>The spoken words anyone may say: they only stop, quiet or hide things, and never reach Claude.</summary>
        static bool AnyoneMaySay(string text)
        {
            string c = SpokenCommand.Of(text);
            return c == SpokenCommand.Stop || c == SpokenCommand.Quiet || c == SpokenCommand.Hide || c == SpokenCommand.Deaf || c == SpokenCommand.Done;
        }

        /// <summary>The name listener's check: the owner's voice, or not (worker thread; nothing is kept).</summary>
        string JudgeForWake(byte[] speech)
        {
            return voiceGate.Judge(speech, false);
        }

        void CleanupTalkLive()
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnTalkSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnTalkPower;
            if (talk != null) talk.Dispose();
            if (voiceGate != null) voiceGate.Dispose();
            if (talkLiveKey != null) talkLiveKey.Dispose();
            if (liveRing != null && !liveRing.IsDisposed) liveRing.Dispose();
        }
    }

    /// <summary>
    /// The live ring: an accent ring around the bot with a small "LIVE" tag, for as long as Talk live may send audio. It is
    /// beside the access indicator, never instead of it; it takes no clicks and is kept out of every picture of the screen.
    /// </summary>
    public class LiveRing : NoActivateForm
    {
        Palette colors = Ui.PaletteFor("dark", "claude");
        readonly Font font = Ui.Mono(7.5f, FontStyle.Bold);
        Rectangle placedFor = Rectangle.Empty;
        const string Mark = "LIVE";

        public LiveRing()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            // Layered (nearly opaque) so that, with WS_EX_TRANSPARENT, the pointer goes through it to what is under it.
            Opacity = 0.97;
            DoubleBuffered = true;
            AccessibleName = "Talk live is on";
            Disposed += delegate { font.Dispose(); };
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

        /// <summary>Around `art` (the bot's drawing on the screen), in the palette's accent.</summary>
        public void Place(Rectangle art, Palette p)
        {
            bool recolour = p.Accent != colors.Accent || p.OnAccent != colors.OnAccent;
            colors = p;
            int pad = Ui.Px(7), tagH = Ui.Px(14);
            var ring = Rectangle.Inflate(art, pad, pad);
            var where = new Rectangle(ring.X, ring.Y, ring.Width, ring.Height + tagH / 2 + 1);
            if (where != Bounds || art != placedFor)
            {
                placedFor = art;
                Bounds = where;
                Shape(ring.Size, tagH);
                Invalidate();
            }
            else if (recolour) Invalidate();
            if (!Visible)
            {
                IntPtr front = Native.GetForegroundWindow();
                Show();
                if (front != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(front);
            }
        }

        void Shape(Size ring, int tagH)
        {
            int thick = Math.Max(2, Ui.Px(3));
            int tagW = TextRenderer.MeasureText(Mark, font).Width + Ui.Px(8);
            using (var path = new GraphicsPath { FillMode = FillMode.Alternate })
            {
                path.AddEllipse(0, 0, ring.Width - 1, ring.Height - 1);
                path.AddEllipse(thick, thick, ring.Width - 1 - 2 * thick, ring.Height - 1 - 2 * thick);
                var region = new Region(path);
                region.Union(new Rectangle((ring.Width - tagW) / 2, ring.Height - tagH / 2 - 1, tagW, tagH));
                var old = Region;
                Region = region;
                if (old != null) old.Dispose();
            }
        }

        public void Clear()
        {
            if (Visible) Hide();
            placedFor = Rectangle.Empty;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var fill = new SolidBrush(colors.Accent)) g.FillRectangle(fill, ClientRectangle);
            int tagH = Ui.Px(14);
            var tag = new Rectangle(0, Height - tagH - 1, Width, tagH);
            TextRenderer.DrawText(g, Mark, font, tag, colors.OnAccent, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
