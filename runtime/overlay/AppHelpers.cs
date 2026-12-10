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
                || pointUntil != DateTime.MinValue || walked || walkStart != DateTime.MinValue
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
            focusBadge.Place(Helpers.FocusBadgeText(Json.Obj(st, "focus")), bot.Bounds, avoid.ToArray(), helperPalette);
        }

        // ---- the music card (Mini Music) ----

        /// <summary>
        /// The card's states: away, rising into place, held up (the crab sways, and sings while the song plays), swapped for the card of
        /// a new song, and being put away.
        /// </summary>
        enum CardState { Hidden, Rising, Held, Swapping, Tucking }

        /// <summary>How long a card stays up after a song starts or changes, and after a button on it was used, in the default mode.</summary>
        const double CardHoldSeconds = 10;
        /// <summary>How long it takes to come up, and to be put away again.</summary>
        const double CardRiseSeconds = 0.4, CardTuckSeconds = 0.5;
        /// <summary>
        /// A swap in four parts, 1.2 s in all: the old card drops behind the crab, the crab reaches back for the new one, the new card is
        /// pulled up into place, and the crab hops as it lands.
        /// </summary>
        const double SwapDropSeconds = 0.4, SwapReachSeconds = 0.3, SwapPullSeconds = 0.4, SwapLandSeconds = 0.1;
        const double SwapSeconds = SwapDropSeconds + SwapReachSeconds + SwapPullSeconds + SwapLandSeconds;

        /// <summary>
        /// The sway while it holds the card, one step in a quarter of a second: a cell to the right, back, a cell to the left, back (a
        /// whole turn in 1.6 s); while it sings the sway is bigger and a little faster. The card does not sway: it is placed from the
        /// crab's window, and only the crab is drawn leaning.
        /// </summary>
        static readonly int[] SwayHold = { 0, 1, 0, -1 };
        static readonly int[] SwaySing = { 0, 1, 2, 1, 0, -1, -2, -1 };
        const double SwayHoldStep = 0.4, SwaySingStep = 0.22;
        /// <summary>The singing mouth, one beat in 0.14 s: 1 open, 0 closed, with short pauses where it stays shut.</summary>
        static readonly int[] SingBeats = { 1, 0, 1, 1, 0, 1, 0, 0, 1, 1, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0, 0, 0 };
        const double SingBeat = 0.14;

        CardState cardState = CardState.Hidden;
        DateTime cardSince = DateTime.MinValue;       // when the state began
        DateTime cardBorn = DateTime.MinValue;        // when the card began to come up (the blink keeps time from it)
        DateTime cardHoldUntil = DateTime.MinValue;   // when the card is put away ("change"); "always" keeps pushing it on
        DateTime cardRowGoneAt = DateTime.MinValue;   // "always": since when no song has been playing or paused
        bool cardOwed;                                // a song started or changed while the card could not show: it shows once when it can
        string cardKey = "";                          // the title and artist of the song seen last
        string cardPlay = "none";                     // and whether it plays, is paused, or there is none
        Dictionary<string, object> cardRow;           // the row of the song now (kept after it ends, for the card going away)
        Dictionary<string, object> cardDrawn;         // the row the card showed at the last look, and its picture
        Image cardDrawnArt;
        Image cardArt;                                // the picture on the card: one only, in memory only, never saved
        string cardArtId = "", cardArtAsked = "";     // the picture's id on the card, and the last id asked for
        readonly List<Image> cardArtRetired = new List<Image>();
        // A swap: the card that goes behind the crab (its row and a copy of its picture, while it is still seen), and when it began.
        DateTime swapSince = DateTime.MinValue;
        double swapFrom;                              // how far behind the crab the card was when the swap began (0 in its place)
        Dictionary<string, object> swapOldRow;
        Image swapOldArt;
        /// <summary>The bot's clock for the card and the moves: null is the real one. A seam for checking the actions without a screen or a wait.</summary>
        internal Func<DateTime> Clock = null;

        DateTime NowUtc() { return Clock != null ? Clock() : DateTime.UtcNow; }

        /// <summary>The card is up, coming up or going (the crab holds it, and does nothing of its own meanwhile).</summary>
        bool CardUp() { return cardState != CardState.Hidden; }

        /// <summary>
        /// What the crab is doing that the card must give way to at once: listening, a question or a card to answer, the panel open,
        /// something being eaten, Claude at work (or in trouble), or computer control showing anything.
        /// </summary>
        bool CardBusy()
        {
            if (bot.Listening || bot.Meal != null || cardId != null || panel.Visible || ControlShowing()) return true;
            if (Json.Str(Json.Obj(st, "card"), "id").Length > 0) return true;
            string phase = bot.Phase;
            return phase == "sending" || phase == "thinking" || phase == "working" || phase == "error";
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

        /// <summary>
        /// Every frame: the card the crab holds above its head, with the song of this PC on it. Whether it is up follows the setting "Hold
        /// the card": when a song starts or changes it comes up for about 10 seconds ("change", the default), or it stays while a session
        /// is there ("always"; it is put away 10 seconds after the last one ends). It needs Show what's playing and the person's yes, and
        /// is gone at once while the bot is hidden, asleep (or in another held pose of the edge, until that ends), falling, busy (see
        /// CardBusy) or showing computer control. A song that changes while it is up is swapped for (see Swapping).
        /// </summary>
        void PlaceMusicCard()
        {
            var now = NowUtc();
            var music = Json.Obj(st, "music");
            bool wanted = Json.Bool(music, "show") && !Json.Bool(music, "failed");
            string mode = Json.Str(Json.Obj(Json.Obj(st, "config"), "music"), "cardHold", "change");
            bool always = mode == "always";

            // The song: a session of this PC that has a title (what the old line took too).
            var row = wanted ? MusicCard.Pick(Json.Arr(music, "now"), true) : null;
            if (row != null && Json.Str(row, "title").Length == 0) row = null;
            string play = row == null ? "none" : Json.Str(row, "status");
            string key = row == null ? "" : Json.Str(row, "title") + "\n" + Json.Str(row, "artist");
            // A change of title or artist, or a song that starts playing (nothing was; a pause that ends is not one).
            bool trigger = row != null && ((cardKey.Length > 0 && key != cardKey) || (play == "playing" && cardPlay == "none"));
            cardKey = key;
            cardPlay = play;
            if (!wanted) cardOwed = false;
            if (row != null) cardRow = row;
            if (row != null) cardRowGoneAt = DateTime.MinValue;
            else if (cardRowGoneAt == DateTime.MinValue) cardRowGoneAt = now;

            // Prefetch the picture while there is a song (a few KB over the loopback), so it is there when the card comes up.
            if (wanted && row != null) WantCardArt(Json.Str(row, "artId"));
            else if (cardArtId.Length > 0 || cardArt != null || cardArtAsked.Length > 0) ForgetCardArt();

            // Free to show: the crab stands or walks about (it then stops where it is), but a pose of the edge it holds (sitting, hanging,
            // peeking, napping) is let end first, and a fall too.
            bool free = wanted && bot.Visible && !player.EdgePose && !player.Falling && !CardBusy();
            // Hold the card for its 10 seconds again: a new song while it is up (the swap comes with the crab's own actions).
            if (trigger && !always)
            {
                if (CardUp() && cardState != CardState.Tucking) { cardHoldUntil = now.AddSeconds(CardHoldSeconds); cardOwed = false; }
                else cardOwed = true;
            }

            // Gone at once, whatever it was doing.
            if (!free)
            {
                if (CardUp()) HideCard();
                else FlushRetiredArt();
                return;
            }

            switch (cardState)
            {
                case CardState.Hidden:
                    // "always": up for any song there. Otherwise a song that started or changed, or one missed meanwhile that still plays.
                    if (row != null && (always || (cardOwed && (trigger || play == "playing"))))
                    {
                        cardOwed = false;
                        cardState = CardState.Rising;
                        cardSince = now;
                        cardBorn = now;
                        cardHoldUntil = now.AddSeconds(CardHoldSeconds);
                    }
                    break;
                case CardState.Rising:
                    if ((now - cardSince).TotalSeconds >= CardRiseSeconds) { cardState = CardState.Held; cardSince = now; }
                    break;
                case CardState.Held:
                    if (always)
                    {
                        // Up while a song is there, and 10 seconds after the last one ended (then it goes the way it comes in "change").
                        cardHoldUntil = row != null ? now.AddSeconds(CardHoldSeconds) : cardRowGoneAt.AddSeconds(CardHoldSeconds);
                    }
                    else if (row == null) cardHoldUntil = now;
                    if (now >= cardHoldUntil) { cardState = CardState.Tucking; cardSince = now; }
                    // The song changed under the held card: the old one goes behind the crab and a new one is pulled up (never with
                    // motion reduced: the card then just shows the new song).
                    else if (trigger && row != null && !look.Reduced) StartSwap(now, 0);
                    break;
                case CardState.Swapping:
                    {
                        double s = (now - swapSince).TotalSeconds;
                        // Another song while the new card comes up: it is swapped again at once, from where it is (the first old card is
                        // long gone behind the crab by then). Sooner than that nothing needs doing: the new card is the newest song anyway.
                        if (trigger && row != null && s >= SwapDropSeconds + SwapReachSeconds)
                        {
                            StartSwap(now, CardSlide(now));
                            s = 0;
                        }
                        if (s >= SwapSeconds) { cardState = CardState.Held; cardSince = now; DropSwap(); }
                    }
                    break;
                case CardState.Tucking:
                    if ((now - cardSince).TotalSeconds >= CardTuckSeconds) { HideCard(); return; }
                    break;
            }
            if (cardState == CardState.Hidden) { FlushRetiredArt(); return; }

            // What the card shows: the song, or, while the old card of a swap is still seen going down, that one.
            var shown = row ?? cardRow;
            Image shownArt = null;
            bool oldCard = cardState == CardState.Swapping && swapOldRow != null && (now - swapSince).TotalSeconds < SwapDropSeconds;
            if (oldCard)
            {
                shown = swapOldRow;
                shownArt = swapOldArt;
            }
            else if (shown != null && cardArtId.Length > 0 && cardArtId == Json.Str(shown, "artId")) shownArt = cardArt;
            if (shown == null) { HideCard(); return; }

            if (musicCard == null || musicCard.IsDisposed)
            {
                musicCard = new MusicCard();
                musicCard.Pressed += OnMusicButton;
            }
            var screen = Screen.FromRectangle(bot.Bounds);
            var safe = Rectangle.Intersect(screen.WorkingArea, Rectangle.Inflate(screen.Bounds, -Ui.Px(10), -Ui.Px(10)));
            // Above the crab the card slides in and out from behind it; beside it, or with motion reduced, it fades.
            double t = (now - cardSince).TotalSeconds;
            double fade = 1;
            if (look.Reduced) { if (cardState == CardState.Tucking) fade = 0; }
            else if (cardState == CardState.Rising) fade = Math.Min(1, t / CardRiseSeconds);
            else if (cardState == CardState.Tucking) fade = Math.Max(0, 1 - t / CardTuckSeconds);
            musicCard.Motion(look.Reduced ? 0 : CardSlide(now), !look.Reduced, fade);
            // The crab's raised claw is what the card rests on: its lower edge on the claw's top (not for other looks, which have no claw
            // to show, nor with motion reduced, when the crab does not raise it).
            bool claw = !look.Reduced && !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom");
            musicCard.Claw(claw ? (int?)(ArtBounds().Top + Clawd.CardClawRow(look) * CellPx()) : null);
            // No room anywhere for it: the card is not up (and the crab is free to do its own things).
            if (!musicCard.Show(shown, shownArt, Json.Bool(music, "control"), CrabRect(), safe, helperPalette))
            {
                HideCard();
                return;
            }
            cardDrawn = shown;
            cardDrawnArt = shownArt;
            // A picture that was replaced is let go of only now that the card draws the new one.
            FlushRetiredArt();
        }

        /// <summary>
        /// The swap begins (or begins again): the card now on show is the old one, which goes down from `from` (how far behind the crab
        /// it is already, 0 when in place), and its picture is copied, so the new one's arriving does not change it while it drops.
        /// </summary>
        void StartSwap(DateTime now, double from)
        {
            DropSwap();
            swapOldRow = cardDrawn ?? cardRow;
            swapOldArt = null;
            // The picture the card drew last time, copied: the new song's picture arriving must not change it while it drops.
            if (cardDrawnArt != null)
            {
                try { swapOldArt = new Bitmap(cardDrawnArt); }
                catch (Exception) { swapOldArt = null; }
            }
            swapFrom = from;
            swapSince = now;
            cardState = CardState.Swapping;
            cardSince = now;
        }

        /// <summary>The old card of a swap, and its picture, let go of.</summary>
        void DropSwap()
        {
            swapOldRow = null;
            if (swapOldArt != null) { swapOldArt.Dispose(); swapOldArt = null; }
        }

        /// <summary>
        /// How far down behind the crab the card is, 0 (in its place) to 1 (wholly behind it): coming up, going back, or in the swap
        /// (down while the old card drops, out of sight while the crab reaches back, up again as the new card is pulled up).
        /// </summary>
        double CardSlide(DateTime now)
        {
            double t = (now - cardSince).TotalSeconds;
            switch (cardState)
            {
                case CardState.Rising: return 1 - EaseOut(t / CardRiseSeconds);
                case CardState.Tucking: return EaseIn(t / CardTuckSeconds);
                case CardState.Swapping:
                    {
                        double s = (now - swapSince).TotalSeconds;
                        if (s < SwapDropSeconds) return swapFrom + (1 - swapFrom) * EaseIn(s / SwapDropSeconds);
                        if (s < SwapDropSeconds + SwapReachSeconds) return 1;
                        if (s < SwapDropSeconds + SwapReachSeconds + SwapPullSeconds) return 1 - EaseOut((s - SwapDropSeconds - SwapReachSeconds) / SwapPullSeconds);
                        return 0;
                    }
            }
            return 0;
        }

        static double EaseOut(double x) { x = Math.Max(0, Math.Min(1, x)); return 1 - (1 - x) * (1 - x) * (1 - x); }

        static double EaseIn(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x; }

        void FlushRetiredArt()
        {
            foreach (var old in cardArtRetired) old.Dispose();
            cardArtRetired.Clear();
        }

        /// <summary>The card away at once; the crab goes back to its own poses.</summary>
        void HideCard()
        {
            cardState = CardState.Hidden;
            cardSince = NowUtc();
            cardDrawn = null;
            cardDrawnArt = null;
            if (musicCard != null && !musicCard.IsDisposed) musicCard.Hide();
            DropSwap();
            FlushRetiredArt();
        }

        /// <summary>
        /// The crab's pose while it holds the card: the right arm up (the crab's own "one-up"), one hop as the card lands, and then
        /// it sways, blinks, and while the song plays sings (the mic in the left hand, the mouth opening and closing); paused, it holds
        /// the card quietly. In a swap its arms come down, it leans away with its eyes on the card's side, reaches back, and pulls the
        /// new card up. A look that is not the crab only hops and leans. Null when the card is not above its head (down, beside it, put
        /// away more than half, or motion is reduced).
        /// </summary>
        PoseOverride CardPose()
        {
            if (cardState == CardState.Hidden || look.Reduced || musicCard == null || musicCard.IsDisposed || !musicCard.Visible || !musicCard.Raised) return null;
            var now = NowUtc();
            double t = (now - cardSince).TotalSeconds;
            // Put away: the arm comes down at the half of it.
            if (cardState == CardState.Tucking && t > CardTuckSeconds / 2) return null;
            bool crab = !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom");
            double s = (now - swapSince).TotalSeconds;
            bool reaching = cardState == CardState.Swapping && s < SwapDropSeconds + SwapReachSeconds;
            bool landing = cardState == CardState.Swapping && s >= SwapDropSeconds + SwapReachSeconds + SwapPullSeconds;
            var pose = new PoseOverride();
            if (!crab)
            {
                pose.Lean = reaching ? -1 : 1;
                if ((cardState == CardState.Rising && t >= CardRiseSeconds * 0.6) || landing) pose.Lift = 1;
                return pose;
            }
            pose.Card = true;
            pose.Arms = "one-up";
            switch (cardState)
            {
                case CardState.Rising:
                    if (t >= CardRiseSeconds * 0.6) pose.Lift = 1;
                    break;
                case CardState.Held:
                    pose.Eyes = (now - cardBorn).TotalSeconds % 3.4 < 0.15 ? "closed" : "open";
                    if (cardPlay == "playing")
                    {
                        pose.LeftUp = true;
                        pose.Mic = true;
                        pose.Lean = SwaySing[(int)(t / SwaySingStep) % SwaySing.Length];
                        pose.Mouth = SingBeats[(int)(t / SingBeat) % SingBeats.Length];
                    }
                    else pose.Lean = SwayHold[(int)(t / SwayHoldStep) % SwayHold.Length];
                    break;
                case CardState.Swapping:
                    if (reaching)
                    {
                        // Both arms swung back behind it, the body dipping, leaning away from the card's side (the deeper for the
                        // reach), eyes on that side.
                        pose.Arms = "down";
                        pose.Reach = true;
                        pose.Lean = s < SwapDropSeconds ? -1 : -2;
                        pose.Eyes = "right";
                    }
                    else if (landing) pose.Lift = 1;
                    break;
            }
            return pose;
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
            // A button used keeps the card up for another 10 seconds.
            if (cardState == CardState.Held || cardState == CardState.Rising || cardState == CardState.Swapping) cardHoldUntil = NowUtc().AddSeconds(CardHoldSeconds);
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
            panel.PlaceNear(bot.Bounds, Screen.FromRectangle(bot.Bounds).WorkingArea);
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
            DropSwap();
            foreach (var old in cardArtRetired) old.Dispose();
            cardArtRetired.Clear();
        }
    }
}
