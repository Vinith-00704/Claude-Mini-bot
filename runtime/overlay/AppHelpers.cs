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
        NowPlayingStrip musicStrip;
        Api musicApi;                                // the interface with a longer wait: a control waits for the player to answer
        DateTime musicPlayedAt = DateTime.MinValue;  // when something last played, so the line stays a moment after a pause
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
            if (musicStrip != null && !musicStrip.IsDisposed && musicStrip.Visible) avoid.Add(musicStrip.Bounds);
            if (preview != null && !preview.IsDisposed && preview.Visible) avoid.Add(preview.Bounds);
            if (StatusPanelOpen && statusPanel.Visible) avoid.Add(statusPanel.Bounds);
            if (menu != null && !menu.IsDisposed && menu.Visible) avoid.Add(menu.Bounds);
            focusBadge.Place(Helpers.FocusBadgeText(Json.Obj(st, "focus")), bot.Bounds, avoid.ToArray(), helperPalette);
        }

        // ---- the now-playing line (Mini Music) ----

        /// <summary>How long the line stays after the music is paused, so that it can be played again from it.</summary>
        const double MusicPausedStaySeconds = 120;

        /// <summary>
        /// Every frame: the line for what plays on this PC beside the bot, only while Show what's playing is on and something plays
        /// (or was playing a moment ago and is paused). Its buttons are there only while Let Mini control music is on. It keeps clear
        /// of everything that shows access, and is gone while computer control or a pointed spot shows anything.
        /// </summary>
        void PlaceMusicStrip()
        {
            var music = Json.Obj(st, "music");
            var shown = Json.Bool(music, "show") && !Json.Bool(music, "failed") ? NowPlayingStrip.Pick(Json.Arr(music, "now"), false) : null;
            if (shown != null) musicPlayedAt = DateTime.UtcNow;
            // Paused a moment ago: still there, so the person can play it again from the line.
            else if (Json.Bool(music, "show") && DateTime.UtcNow < musicPlayedAt.AddSeconds(MusicPausedStaySeconds))
                shown = NowPlayingStrip.Pick(Json.Arr(music, "now"), true);
            bool show = shown != null && bot.Visible && !player.IsAway && !ControlShowing();
            if (!show)
            {
                if (musicStrip != null && !musicStrip.IsDisposed) musicStrip.Clear();
                return;
            }
            if (musicStrip == null || musicStrip.IsDisposed)
            {
                musicStrip = new NowPlayingStrip();
                musicStrip.Pressed += OnMusicButton;
            }
            var avoid = new List<Rectangle>();
            if (badge.Visible) avoid.Add(badge.Bounds);
            if (pill.Visible) avoid.Add(pill.Bounds);
            if (liveRing != null && !liveRing.IsDisposed && liveRing.Visible) avoid.Add(liveRing.Bounds);
            if (panel.Visible) avoid.Add(panel.Bounds);
            if (bubble != null && !bubble.IsDisposed && bubble.Visible) avoid.Add(bubble.Bounds);
            if (strip != null && !strip.IsDisposed && strip.Visible) avoid.Add(strip.Bounds);
            if (focusBadge != null && !focusBadge.IsDisposed && focusBadge.Visible) avoid.Add(focusBadge.Bounds);
            if (preview != null && !preview.IsDisposed && preview.Visible) avoid.Add(preview.Bounds);
            if (StatusPanelOpen && statusPanel.Visible) avoid.Add(statusPanel.Bounds);
            if (menu != null && !menu.IsDisposed && menu.Visible) avoid.Add(menu.Bounds);
            var can = Json.Obj(shown, "can");
            bool playing = Json.Str(shown, "status") == "playing";
            var line = new NowPlayingLine
            {
                Title = Json.Str(shown, "title"),
                Artist = Json.Str(shown, "artist"),
                App = Json.Str(shown, "app"),
                Playing = playing,
                Control = Json.Bool(music, "control"),
                CanPrevious = Json.Bool(can, "previous"),
                CanNext = Json.Bool(can, "next"),
                CanToggle = Json.Bool(can, playing ? "pause" : "play")
            };
            musicStrip.Place(line, bot.Bounds, avoid.ToArray(), helperPalette);
        }

        /// <summary>A button on the line: sent to the runtime off the window's thread (the player can take a moment); a refusal is said in plain words.</summary>
        void OnMusicButton(string action)
        {
            var music = Json.Obj(st, "music");
            if (!Json.Bool(music, "control")) return;
            var shown = NowPlayingStrip.Pick(Json.Arr(music, "now"), true);
            string send = action == "toggle" ? (shown != null && Json.Str(shown, "status") == "playing" ? "pause" : "play") : action;
            if (musicApi == null) musicApi = api.Patient(8);
            var call = musicApi;
            var post = ui;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string text = null;
                try
                {
                    // The line is about the PC's player, so its buttons control the PC (never the phone, even when only the phone plays).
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
            if (musicStrip != null && !musicStrip.IsDisposed) musicStrip.Dispose();
        }
    }
}
