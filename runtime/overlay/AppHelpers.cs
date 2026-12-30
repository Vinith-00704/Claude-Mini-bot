// The helpers in the bot: Undo, the to-do list and focus mode in the menu, the focus badge, the tags beside a reply,
// and a meeting's heads-up and the morning briefing in the panel's card. The rest of the bot is in App.cs; this part
// of it only reads the state and asks the runtime's own routes (/v1/undo, /v1/todos, /v1/focus), and the one thing it
// does by itself is open a meeting's Join link in the browser, when the person presses Join.
//
// Focus keeps the bot quiet while nothing needs the person: no idle habits, no roaming, no reactions to the PC, and
// replies are shown but not said. The moment a card that asks the person something is up (a permission, computer
// control, turning something on, a preview, a setup question) the bot is as it always is. The runtime holds back
// reminders, due to-dos, heads-ups and the briefing itself (focus.mjs).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MiniBot
{
    partial class App
    {
        TodoWindow todoWindow;
        FocusBadge focusBadge;
        MusicCard musicCard;
        Api musicApi;                                // the interface with a longer wait: a control waits for the player to answer
        Api artApi;                                  // and one for the album picture, asked for off the window thread
        Palette helperPalette = Ui.PaletteFor("dark", "claude");
        string joinCardId, joinUrl;   // the heads-up shown now and its link, as it was shown
        string saidCardId;            // the information card last said aloud, so it is said once
        bool learningVoice;           // the Voice page may be listening (Learn my voice): the name listener keeps off the microphone
        bool micAskedForVoice;        // the microphone card up now was asked for by the Voice page: Allow grants it and starts no dictation
        DateTime markedUntil = DateTime.MinValue;   // computer control's brief ring on a spot is up until then

        bool FocusOn() { return Json.Bool(Json.Obj(st, "focus"), "on"); }

        /// <summary>Focus is on and nothing asks the person anything now.</summary>
        bool FocusQuiet()
        {
            if (!FocusOn() || cardId != null) return false;
            return Json.Str(Json.Obj(Json.Obj(st, "computer"), "question"), "id").Length == 0 && Json.Str(Json.Obj(st, "card"), "id").Length == 0;
        }

        /// <summary>
        /// Learn my voice needs the microphone: the same card as everywhere (the same grant, kept for good), with words that say what the
        /// Voice page does with it. Only the owner's click on Allow grants it; this puts the card up and nothing more.
        /// </summary>
        void AskMicrophoneForVoice()
        {
            if (!bot.Visible) SetVisible(true);
            ShowPanel();
            micAskedForVoice = true;
            panel.ShowConsent("Let " + look.Name + " listen through your microphone, so you can teach it your voice? It listens while you press Record on the Voice page, and it only listens otherwise while you use the mic button, hold Space in the prompt or press the talk key. A red indicator shows the whole time, and you can turn it off any time (right-click the bot > Permissions).");
        }

        /// <summary>On each look at the state: the tags beside the reply, and the to-do window when the list changed elsewhere.</summary>
        void ApplyHelpers(Dictionary<string, object> activity)
        {
            helperPalette = CurrentPalette();
            string by = Json.Str(Json.Obj(activity, "preview"), "by").ToLowerInvariant();
            string outcome = Json.Str(activity, "outcome");
            // While Talk live's words are shown, their own label stays (AppTalkLive.cs).
            if (!TalkWordsWin()) panel.SetReplyTags(by == "gemini" ? "Gemini" : by == "claude" ? "Claude" : "", outcome == "failed" || outcome == "waiting for you" ? outcome : "");
            if (todoWindow != null && !todoWindow.IsDisposed && todoWindow.Visible) todoWindow.StateSays(Json.Int(Json.Obj(st, "todos"), "open"));
        }

        /// <summary>
        /// Computer control or a pointed spot is showing something: its frame, a ring on a spot, its caption or a question.
        /// The focus badge is not shown then, so it can never be over them.
        /// </summary>
        bool ControlShowing()
        {
            return controlStatus != "off" || controlFrame.IsShown || markHeld || DateTime.UtcNow < markedUntil
                || pointUntil != DateTime.MinValue || walked
                || Json.Str(Json.Obj(Json.Obj(st, "computer"), "question"), "id").Length > 0;
        }

        /// <summary>Takes the focus badge away at once, before computer control shows something (and for `ms` more, for a brief ring).</summary>
        void FocusBadgeOffFor(int ms)
        {
            if (ms > 0) markedUntil = DateTime.UtcNow.AddMilliseconds(ms);
            if (focusBadge != null && !focusBadge.IsDisposed) focusBadge.Clear();
        }

        /// <summary>
        /// Every frame: the focus badge beside the bot while focus is on, clear of everything that shows access, and gone
        /// while computer control or a pointed spot shows anything.
        /// </summary>
        void PlaceFocusBadge()
        {
            bool show = FocusOn() && bot.Visible && !player.IsAway && !ControlShowing();
            if (!show)
            {
                if (focusBadge != null && !focusBadge.IsDisposed) focusBadge.Clear();
                return;
            }
            if (focusBadge == null || focusBadge.IsDisposed) focusBadge = new FocusBadge();
            var avoid = new List<Rectangle>();
            if (badge.Visible) avoid.Add(badge.Bounds);
            if (pill.Visible) avoid.Add(pill.Bounds);
            if (liveRing != null && !liveRing.IsDisposed && liveRing.Visible) avoid.Add(liveRing.Bounds);
            if (panel.Visible) avoid.Add(panel.Bounds);
            if (bubble != null && !bubble.IsDisposed && bubble.Visible) avoid.Add(bubble.Bounds);
            if (strip != null && !strip.IsDisposed && strip.Visible) avoid.Add(strip.Bounds);
            if (musicCard != null && !musicCard.IsDisposed && musicCard.Visible) avoid.Add(musicCard.ShownBounds);
            if (preview != null && !preview.IsDisposed && preview.Visible) avoid.Add(preview.Bounds);
            if (StatusPanelOpen && statusPanel.Visible) avoid.Add(statusPanel.Bounds);
            if (menu != null && !menu.IsDisposed && menu.Visible) avoid.Add(menu.Bounds);
            focusBadge.Place(Helpers.FocusBadgeText(Json.Obj(st, "focus")), HomeBounds(), avoid.ToArray(), helperPalette);
        }

        // ---- the music card (Mini Music) ----

        enum CardState { Hidden, Rising, Held, Tucking }

        // 2.8 seconds from the card first rising until the crab can take up its mic.
        const double CardRiseSeconds = 0.25, CardHoldSeconds = 2.25, CardTuckSeconds = 0.30;

        struct SingingFrame
        {
            public readonly int Turn, Chin, Mouth;
            public readonly bool EyesClosed;

            public SingingFrame(int turn, int chin, int mouth, bool eyesClosed = false)
            {
                Turn = turn;
                Chin = chin;
                Mouth = mouth;
                EyesClosed = eyesClosed;
            }
        }

        // A frame lasts 140 ms. The eyelids close on longer notes, with quieter pickups and breaths between phrases.
        const double SingingFrameSeconds = 0.14;
        static readonly SingingFrame[] SingingPhrase =
        {
            new SingingFrame( 0,  0, 1),
            new SingingFrame(-1,  0, 2),
            new SingingFrame(-2,  0, 3),
            new SingingFrame(-2,  1, 3),
            new SingingFrame(-2,  1, 3, true),
            new SingingFrame(-2,  1, 3, true),
            new SingingFrame(-2,  1, 2, true),
            new SingingFrame(-2,  0, 2),
            new SingingFrame(-1,  0, 1),
            new SingingFrame( 0, -1, 0),
            new SingingFrame( 0, -1, 0, true),
            new SingingFrame( 0,  0, 0),

            new SingingFrame( 0,  0, 1),
            new SingingFrame( 1,  0, 2),
            new SingingFrame( 1,  1, 2),
            new SingingFrame( 2,  1, 3),
            new SingingFrame( 2,  1, 3, true),
            new SingingFrame( 2,  1, 3, true),
            new SingingFrame( 2,  0, 3, true),
            new SingingFrame( 2,  0, 2, true),
            new SingingFrame( 1,  0, 1),
            new SingingFrame( 0,  0, 2),
            new SingingFrame( 0, -1, 0),
            new SingingFrame( 0, -1, 0),
            new SingingFrame( 0,  0, 0),

            new SingingFrame( 0,  0, 1),
            new SingingFrame( 0,  0, 2),
            new SingingFrame( 0,  1, 3),
            new SingingFrame( 0,  1, 3, true),
            new SingingFrame( 0,  1, 3, true),
            new SingingFrame(-1,  1, 3, true),
            new SingingFrame(-1,  0, 2, true),
            new SingingFrame(-1,  0, 2),
            new SingingFrame( 0,  0, 1),
            new SingingFrame( 0, -1, 0),
            new SingingFrame( 0,  0, 0),
        };

        CardState cardState = CardState.Hidden;
        DateTime cardSince;
        double tuckFrom;                              // current slide when a card is put away mid-rise
        bool cardOwed;                                // the latest song gets its card when there is room to show it
        string trackKey = "";
        string trackStatus = "none";
        bool trackPlayed;                             // resuming the same song does not present its card again
        DateTime singingSince;
        Dictionary<string, object> cardRow;           // the presented song, kept while it slides out
        Image cardArt;                                // the picture on the card: one only, in memory only, never saved
        string cardArtId = "", cardArtAsked = "";     // the picture's id on the card, and the last id asked for
        readonly List<Image> cardArtRetired = new List<Image>();
        /// <summary>The bot's clock for the card and the moves: null is the real one. A seam for checking the actions without a screen or a wait.</summary>
        internal Func<DateTime> Clock = null;

        DateTime NowUtc() { return Clock != null ? Clock() : DateTime.UtcNow; }

        /// <summary>The card is up, coming up or going (the crab holds it, and does nothing of its own meanwhile).</summary>
        bool CardUp() { return cardState != CardState.Hidden; }

        /// <summary>These interactions take over the crab's pose even while music is playing.</summary>
        bool MusicInterrupted()
        {
            return bot.Listening || bot.Meal != null || cardId != null || ControlShowing() || bot.Phase == "error"
                || Json.Str(Json.Obj(st, "card"), "id").Length > 0;
        }

        bool CardBusy()
        {
            string phase = bot.Phase;
            return MusicInterrupted() || InTheAir() || panel.Visible || phase == "sending" || phase == "thinking" || phase == "working";
        }

        bool MusicMotionReduced() { return look.Reduced || animationsOff; }

        bool CanSing()
        {
            return trackStatus == "playing" && !CardUp() && !MusicMotionReduced() && bot.Visible && !isLocked
                && !InTheAir() && !player.Falling && !player.EdgePose && !MusicInterrupted();
        }

        /// <summary>How many rows of the crab's art something it wears reaches above the top of its body (a hat, an item held high).</summary>
        int RowsAboveCrab()
        {
            int rows = 0;
            if (look.WearsAddons)
                foreach (var a in look.Worn)
                {
                    int top = a.Slot == "feet" ? 12 + a.AtY : a.Slot == "hand" ? 2 + a.AtY : a.AtY;
                    rows = Math.Max(rows, -top);
                }
            return rows;
        }

        int CellPx() { return Math.Max(1, Painter.BodyPx(look.Size) / 24); }

        /// <summary>
        /// The crab as drawn: its art, with its hat and one cell to hop into. The card sits over this and never on it.
        /// </summary>
        Rectangle CrabRect()
        {
            var art = ArtBounds();
            int cell = Math.Max(1, Painter.BodyPx(look.Size) / 24);
            int up = (RowsAboveCrab() + 1) * cell;
            return new Rectangle(art.Left, art.Top - up, art.Width, art.Height + up);
        }

        static string TrackKey(Dictionary<string, object> row)
        {
            if (row == null) return "";
            return Json.Str(row, "app") + "\n" + Json.Str(row, "title") + "\n" + Json.Str(row, "artist");
        }

        // Track playback even when the card cannot appear. While tucking, keep drawing the old song and queue the newest one.
        void AdvanceMusicCard(DateTime now, Dictionary<string, object> row, bool includePaused, bool canShow)
        {
            string status = row == null ? "none" : Json.Str(row, "status");
            string key = TrackKey(row);
            bool changed = key != trackKey;
            if (changed) trackPlayed = false;
            bool starts = status == "playing" && !trackPlayed;
            bool showsPause = includePaused && status == "paused" && (changed || (!CardUp() && trackStatus != "paused"));
            if ((starts || showsPause) && (!CardUp() || TrackKey(cardRow) != key)) cardOwed = true;
            if (status == "playing") trackPlayed = true;
            else if (!includePaused || status != "paused") cardOwed = false;

            if (changed || status != "playing") singingSince = DateTime.MinValue;
            trackKey = key;
            trackStatus = status;

            if (!canShow)
            {
                if (cardState == CardState.Rising && row != null && TrackKey(cardRow) == key)
                    cardOwed = status == "playing" || includePaused;
                // Thrown, or off on a trip, with the card up: it comes back when Mini sits again.
                if (InTheAir() && (cardState == CardState.Rising || cardState == CardState.Held) && row != null && TrackKey(cardRow) == key) cardOwed = true;
                if (CardUp()) HideCard();
                return;
            }

            double elapsed = (now - cardSince).TotalSeconds;
            if (cardState == CardState.Rising || cardState == CardState.Held)
            {
                if (row == null || TrackKey(cardRow) != key || (cardState == CardState.Held && elapsed >= CardHoldSeconds))
                {
                    tuckFrom = CardSlide(now);
                    cardState = CardState.Tucking;
                    cardSince = now;
                }
                else if (cardState == CardState.Rising && elapsed >= CardRiseSeconds)
                {
                    cardState = CardState.Held;
                    cardSince = now;
                }
            }
            else if (cardState == CardState.Tucking && elapsed >= CardTuckSeconds) HideCard();

            if (!CardUp() && cardOwed && row != null)
            {
                cardRow = row;
                cardState = CardState.Rising;
                cardSince = now;
                cardOwed = false;
            }
            else if (CardUp() && row != null && TrackKey(cardRow) == key) cardRow = row;
        }

        /// <summary>Present the current PC song, then free both claws for the singing pose.</summary>
        void PlaceMusicCard(DateTime now)
        {
            var music = Json.Obj(st, "music");
            bool wanted = Json.Bool(music, "show") && !Json.Bool(music, "failed");
            var row = wanted ? MusicCard.Pick(Json.Arr(music, "now"), true) : null;
            bool includePaused = Json.Str(Json.Obj(Json.Obj(st, "config"), "music"), "cardHold") == "always";
            bool canShow = wanted && bot.Visible && !isLocked && !player.EdgePose && !player.Falling && !CardBusy();
            AdvanceMusicCard(now, row, includePaused, canShow);
            if (!CardUp()) return;

            string artId = Json.Str(cardRow, "artId");
            WantCardArt(artId);
            Image shownArt = artId.Length > 0 && artId == cardArtId ? cardArt : null;
            if (musicCard == null || musicCard.IsDisposed)
            {
                musicCard = new MusicCard();
                musicCard.Pressed += OnMusicButton;
            }
            var screen = Screen.FromRectangle(ArtBounds());
            var safe = Rectangle.Intersect(screen.WorkingArea, Rectangle.Inflate(screen.Bounds, -Ui.Px(10), -Ui.Px(10)));
            bool reduced = MusicMotionReduced();
            double slide = CardSlide(now);
            double fade = reduced ? (cardState == CardState.Tucking ? 0 : 1) : 1 - slide;
            musicCard.Motion(reduced ? 0 : slide, !reduced, fade);
            bool claws = !reduced && !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom");
            musicCard.Claw(claws ? (int?)(ArtBounds().Top + Clawd.CardClawRow(look) * CellPx()) : null);
            if (!musicCard.Show(cardRow, shownArt, Json.Bool(music, "control"), CrabRect(), safe, helperPalette))
            {
                HideCard();
                return;
            }
            FlushRetiredArt();
        }

        // Fractions of the card's travel: 0 in place, 1 behind the crab.
        double CardSlide(DateTime now)
        {
            double elapsed = Math.Max(0, (now - cardSince).TotalSeconds);
            if (cardState == CardState.Rising)
            {
                double remaining = 1 - Math.Min(1, elapsed / CardRiseSeconds);
                return remaining * remaining * remaining;
            }
            if (cardState == CardState.Tucking)
            {
                double t = Math.Min(1, elapsed / CardTuckSeconds);
                return tuckFrom + (1 - tuckFrom) * t * t;
            }
            return 0;
        }

        void FlushRetiredArt()
        {
            foreach (var old in cardArtRetired) old.Dispose();
            cardArtRetired.Clear();
        }

        void HideCard()
        {
            cardState = CardState.Hidden;
            cardRow = null;
            if (musicCard != null && !musicCard.IsDisposed) musicCard.Hide();
            ForgetCardArt();
        }

        PoseOverride MusicPose(DateTime now)
        {
            bool crab = !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom");
            if (CardUp())
            {
                singingSince = DateTime.MinValue;
                if (MusicMotionReduced() || musicCard == null || musicCard.IsDisposed || !musicCard.Visible || !musicCard.Raised)
                    return null;
                return crab ? new PoseOverride { Card = true, Arms = "up" } : new PoseOverride { Lift = 1 };
            }
            if (!CanSing())
            {
                singingSince = DateTime.MinValue;
                return null;
            }

            if (singingSince == DateTime.MinValue) singingSince = now;
            double elapsed = Math.Max(0, (now - singingSince).TotalSeconds);
            var frame = SingingPhrase[(int)(elapsed / SingingFrameSeconds % SingingPhrase.Length)];
            if (!crab) return new PoseOverride { Lean = Math.Sign(frame.Turn), Lift = Math.Max(0, frame.Chin),
                Eyes = frame.EyesClosed ? "closed" : "open" };

            return new PoseOverride
            {
                Eyes = frame.EyesClosed ? "closed" : "open",
                Mic = true,
                HeadTurn = frame.Turn,
                Chin = frame.Chin,
                Mouth = frame.Mouth,
            };
        }

        /// <summary>Asks the runtime for the picture of `id` once (off the window thread); the card shows it when it is there.</summary>
        void WantCardArt(string id)
        {
            if (id == null || id.Length == 0)
            {
                if (cardArtId.Length > 0 || cardArt != null || cardArtAsked.Length > 0) ForgetCardArt();
                return;
            }
            if (id == cardArtAsked) return;
            cardArtAsked = id;
            if (artApi == null) artApi = api.Patient(5);
            var call = artApi;
            var post = ui;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Image picture = null;
                try
                {
                    var answer = call.Get("/v1/music/art?id=" + Uri.EscapeDataString(id));
                    string text = Json.Str(answer, "base64");
                    // The runtime's own cap is 40 KB of picture: anything bigger than that is not one of its pictures.
                    if (text.Length > 0 && text.Length <= 60000)
                    {
                        var bytes = Convert.FromBase64String(text);
                        using (var memory = new System.IO.MemoryStream(bytes))
                        using (var decoded = Image.FromStream(memory))
                        {
                            if (decoded.Width <= 512 && decoded.Height <= 512) picture = new Bitmap(decoded);
                        }
                    }
                }
                catch (Exception) { picture = null; }
                // The window loop may have ended meanwhile: then nothing is handed back (and the picture is let go of).
                try
                {
                    post.Post(delegate
                    {
                        // Another song since: this picture is not wanted.
                        if (cardArtAsked != id) { if (picture != null) picture.Dispose(); return; }
                        if (cardArt != null) cardArtRetired.Add(cardArt);
                        cardArt = picture;
                        cardArtId = picture == null ? "" : id;
                    }, null);
                }
                catch (Exception) { if (picture != null) picture.Dispose(); }
            });
        }

        /// <summary>No song, or Show is off: the picture is let go of.</summary>
        void ForgetCardArt()
        {
            cardArtAsked = "";
            cardArtId = "";
            if (cardArt != null) cardArtRetired.Add(cardArt);
            cardArt = null;
            // Nothing draws it any more: it can go at once unless the card is still up with it for one more frame.
            if (!CardUp() || musicCard == null || musicCard.IsDisposed || !musicCard.Visible)
            {
                foreach (var old in cardArtRetired) old.Dispose();
                cardArtRetired.Clear();
            }
        }

        /// <summary>A button on the card: sent to the runtime off the window's thread (the player can take a moment); a refusal is said in plain words.</summary>
        void OnMusicButton(string action)
        {
            var music = Json.Obj(st, "music");
            if (!Json.Bool(music, "control")) return;
            var shown = cardRow ?? MusicCard.Pick(Json.Arr(music, "now"), true);
            string send = action == "playpause" ? (shown != null && Json.Str(shown, "status") == "playing" ? "pause" : "play") : action;
            if (musicApi == null) musicApi = api.Patient(8);
            var call = musicApi;
            var post = ui;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string text = null;
                try
                {
                    // The card is about the PC's player, so its buttons control the PC (never the phone, even when only the phone plays).
                    var answer = call.Post("/v1/music/control", new Dictionary<string, object> { { "action", send }, { "device", "pc" } });
                    if (!Json.Bool(answer, "ok")) text = Json.Str(answer, "text");
                }
                catch (ApiException e) { text = e.Message; }
                if (string.IsNullOrEmpty(text)) return;
                // The window loop may have ended meanwhile: then nothing is handed back.
                try { post.Post(delegate { Tell(text, true); }, null); }
                catch (Exception) { }
            });
        }

        // ---- a meeting's heads-up and the morning briefing ----

        /// <summary>
        /// The words of a heads-up or a briefing for the panel. The briefing gets the battery and free disk from this
        /// process's own readings, read now; they are shown (and said, if asked for) and never sent anywhere.
        /// </summary>
        string InfoCardText(Dictionary<string, object> card)
        {
            string cid = Json.Str(card, "id");
            if (Json.Str(card, "kind") == "heads-up")
            {
                joinCardId = cid;
                joinUrl = Json.Str(Json.Obj(card, "preview"), "joinUrl");
            }
            Readings r = null;
            if (Json.Str(card, "kind") == "briefing")
            {
                try { r = Sensors.Quick(); }
                catch (Exception) { r = null; }
            }
            return Helpers.CardText(card, r);
        }

        /// <summary>Says a heads-up or a briefing aloud once, if it asks to be and speaking is not off, and not during focus.</summary>
        void SayInfoCard(Dictionary<string, object> card, string text)
        {
            string cid = Json.Str(card, "id");
            if (cid == saidCardId || cardId != cid) return;
            if (!Json.Bool(Json.Obj(card, "preview"), "say")) return;
            string mode = Json.Str(Json.Obj(Json.Obj(st, "config"), "live"), "speak", "spoken");
            if (mode == "off" || FocusOn()) return;
            saidCardId = cid;
            SayIt(Speaker.ForSpeech(text));
        }

        /// <summary>Join, pressed on the heads-up `id`: its own link, checked here again, opens in the default browser.</summary>
        void JoinFromCard(string id)
        {
            if (id != joinCardId || string.IsNullOrEmpty(joinUrl)) return;
            string why;
            if (!Helpers.OpenJoinLink(joinUrl, out why)) Tell(why, true);
        }

        // ---- the menu ----

        /// <summary>Undo "what it was", To-do and the Focus submenu.</summary>
        List<MenuSpec> HelperItems()
        {
            var items = new List<MenuSpec>();
            items.Add(UndoItem());
            int open = Json.Int(Json.Obj(st, "todos"), "open");
            var todo = Row(open > 0 ? "To-do (" + open + ")…" : "To-do…", delegate { OpenTodo(); });
            todo.AccessibleName = open > 0 ? "Open the to-do list, " + open + " to do" : "Open the to-do list";
            items.Add(todo);
            items.Add(FocusItems());
            return items;
        }

        /// <summary>The newest change undo can take back, read as the menu opens.</summary>
        MenuSpec UndoItem()
        {
            Dictionary<string, object> newest;
            try { newest = Json.Arr(api.Get("/v1/undo"), "items").OfType<Dictionary<string, object>>().FirstOrDefault(); }
            catch (ApiException e) { return new MenuSpec { Kind = MenuKind.Action, Text = "Undo", Enabled = false, Hint = e.Message }; }
            if (newest == null) return new MenuSpec { Kind = MenuKind.Action, Text = "Nothing to undo", Enabled = false };
            // A change undo will not take back can still be asked about: the runtime says so and lets go of it, so the
            // changes before it can be undone from here next.
            if (!Json.Bool(newest, "undoable", true))
            {
                var marker = Row("Undo: can't undo the last change", delegate { Undo(); });
                marker.AccessibleName = "Undo: can't undo the last change, a change to permissions or controls";
                return marker;
            }
            string label = Json.Str(newest, "label");
            var row = Row("Undo \"" + (label.Length > 48 ? label.Substring(0, 47) + "…" : label) + "\"", delegate { Undo(); });
            row.AccessibleName = "Undo " + label;
            return row;
        }

        MenuSpec FocusItems()
        {
            bool on = FocusOn();
            var list = new List<MenuSpec>();
            foreach (int length in new[] { 25, 50, 90 })
            {
                int minutes = length;
                var row = Row(minutes + " minutes", delegate { StartFocus(minutes); });
                row.AccessibleName = "Focus for " + minutes + " minutes";
                list.Add(row);
            }
            var always = Row("Until I stop", delegate { StartFocus(0); });
            always.AccessibleName = "Focus until I stop";
            list.Add(always);
            if (on)
            {
                list.Add(Separator());
                list.Add(Row("Stop focus", delegate { StopFocus(); }));
            }
            string left = on ? Helpers.FocusLeft(Json.Obj(st, "focus")) : "";
            var menuRow = new MenuSpec { Kind = MenuKind.Submenu, Text = "Focus", Children = list, Chip = on ? "on" : null, On = on };
            menuRow.AccessibleName = on ? "Focus, on" + (left.Length > 0 ? ", " + left + " left" : " until you stop it") : "Focus";
            return menuRow;
        }

        void Undo()
        {
            Dictionary<string, object> reply;
            try { reply = api.Post("/v1/undo", null); }
            catch (ApiException e) { Tell(e.Message, true); return; }
            // The answer is the state, with what was undone or why it was not.
            st = reply;
            Apply();
            // A refusal is said plainly, not as a fault: nothing went wrong, undo only says what it will not do.
            if (Json.Has(reply, "undone")) Tell("Undone: " + Json.Str(reply, "undone") + ".", false);
            else Tell(Json.Str(reply, "refused", "That couldn't be undone."), false);
        }

        void StartFocus(int minutes)
        {
            Try(delegate { st = api.Post("/v1/focus/start", new Dictionary<string, object> { { "minutes", minutes } }); });
            Apply();
        }

        void StopFocus()
        {
            Try(delegate { st = api.Post("/v1/focus/stop", null); });
            Apply();
        }

        /// <summary>The to-do window, opened once the menu's click has finished (as Customize is).</summary>
        void OpenTodo()
        {
            Control host = panel.IsHandleCreated ? (Control)panel : bot;
            Action show = ShowTodo;
            if (host.IsHandleCreated) host.BeginInvoke(show);
            else show();
        }

        void ShowTodo()
        {
            if (todoWindow == null || todoWindow.IsDisposed)
            {
                todoWindow = new TodoWindow(api, CurrentPalette());
                todoWindow.Changed += delegate { Refresh(); };
            }
            todoWindow.Show();
            if (!Native.IsWindowVisible(todoWindow.Handle)) Native.ShowWindow(todoWindow.Handle, 5);
            todoWindow.Activate();
        }

        /// <summary>
        /// A line about something done from the menu, in the panel's notice. A closed panel opens for it without taking
        /// the front, and closes again a little later if nothing else is going on in it.
        /// </summary>
        void Tell(string text, bool isError)
        {
            if (isError) ShowError(text); else ShowInfo(text);
            if (panel.Visible || !bot.Visible) return;
            panel.Relayout();
            panel.PlaceNear(HomeBounds(), Screen.FromRectangle(HomeBounds()).WorkingArea);
            panel.ShowWithoutTakingFront();
            liveOpenedPanel = true;
            closePanelAt = DateTime.UtcNow.AddSeconds(8);
        }

        void CleanupHelpers()
        {
            if (todoWindow != null && !todoWindow.IsDisposed) todoWindow.Dispose();
            if (focusBadge != null && !focusBadge.IsDisposed) focusBadge.Dispose();
            if (musicCard != null && !musicCard.IsDisposed) musicCard.Dispose();
            if (cardArt != null) cardArt.Dispose();
            foreach (var old in cardArtRetired) old.Dispose();
            cardArtRetired.Clear();
        }
    }
}
