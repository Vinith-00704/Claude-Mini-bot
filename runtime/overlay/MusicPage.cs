// The Music page of Customize: Show what's playing, Let Mini control music, and Spotify.
//
// Both switches are the owner's own: nothing is on until they switch it on, and the first time either is switched on the bot asks
// on its own card ("trust-music") whether Mini may see and control what plays on this PC. That yes covers both switches; this page
// only waits for it (nothing here answers the card), and switches the setting on, as the owner, once the runtime says it was given.
// Everything else goes through the same apply route as the rest of Customize (Hold the card too: it only changes how the card is shown,
// so it is not the owner's gate). Song titles are text other people wrote: they are shown here and on the card the bot holds up on this
// PC's screen, cut to one line, and go nowhere else.
//
// The Spotify card holds the Client ID (an ordinary setting, not a secret). Connect asks the runtime to open Spotify's own sign-in
// page in the browser and waits (off the window thread, up to two minutes) for the answer; the page only ever hears one sentence
// back. Disconnect removes the kept sign-in.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace MiniBot
{
    public class MusicPage : ScrollPage
    {
        const string ShowHelp = "Mini reads what is playing on this PC and the bot holds it up on a small card above its head: the picture, the title and the artist. All of it stays on this PC.";
        const string HoldHelp = "The card appears for about three seconds. Mini then sings along while the music plays.";
        const string ControlHelp = "Lets the buttons on the card, and Mini when you ask, pause, play and skip songs on this PC.";
        const string AskHint = "The first time you switch one of these on, Mini asks for your yes on a card by the bot. One yes covers both.";
        // The address is the one the runtime's loopback server answers on (SPOTIFY_REDIRECT_URI in spotify.mjs): it must be copied exactly.
        const string SpotifyHelp = "One-time setup: make a free app at developer.spotify.com/dashboard and add this Redirect URI to it: http://127.0.0.1:8898/callback (type it exactly; if another program holds port 8898, close it first or Spotify will refuse the sign-in). Paste the app's Client ID here (letters and digits, not a secret), then press Connect. Playing songs needs Spotify Premium.";
        const string SpotifyOff = "Spotify is not connected.";
        const string SpotifyOn = "Spotify is connected.";
        const string SpotifyWaiting = "Waiting for you on Spotify's page in your browser. This stops after two minutes.";
        const string NeedId = "Paste your Spotify Client ID first.";
        const string BadId = "The Spotify client id is letters and digits only, 100 at most.";
        const string FailedText = "Mini can't read the media list right now.";
        const int IdMax = 100;

        // What is playing and may be done to it.
        readonly CardPanel showCard, controlCard, spotifyCard;
        readonly Label showLabel, showHelp, nowLine, showMessage, holdLabel, holdHelp;
        readonly Toggle showSwitch;
        readonly Segments hold = new Segments();
        readonly Label controlLabel, controlHelp, controlMessage;
        readonly Toggle controlSwitch;

        // Spotify.
        readonly Label idLabel, idHint, spotifyStatus;
        readonly FieldBox idBox = new FieldBox(false);
        readonly LookButton btnConnect = new LookButton("Connect Spotify"), btnDisconnect = new LookButton("Disconnect");

        // The grant being waited for: "show" or "control" (the switch that asked), "" when none.
        string asking = "";
        bool sawCard;
        DateTime askedAt;
        string messageFor = "", message = "";
        bool messageIsError;

        // Spotify's sign-in under way (the browser page is open), and the last sentence about it.
        bool connecting;
        string spotifyText = "";
        bool spotifyIsError;
        Api slow;

        public MusicPage(Api api, Action<Dictionary<string, object>> stateChanged, Action<string> say) : base(api, stateChanged, say)
        {
            AccessibleName = "Music";

            showCard = MakeCard("What's playing");
            showLabel = MakeText(showCard, "label", true);
            showLabel.Text = "Show what's playing";
            showSwitch = MakeToggle(showCard, "Show what's playing");
            showHelp = MakeText(showCard, "muted", false);
            showHelp.Text = ShowHelp;
            nowLine = MakeText(showCard, "text", false);
            nowLine.AutoEllipsis = true;
            showMessage = MakeText(showCard, "muted", false);
            showSwitch.Changed += delegate { OnSwitch("show", showSwitch.On); };
            // The card timing is the same for both choices. The second also presents a paused track.
            holdLabel = MakeText(showCard, "label", true);
            holdLabel.Text = "Show the track card";
            hold.Keys = new[] { "change", "always" };
            hold.Labels = new[] { "On start or track change", "Also on pause" };
            hold.AccessibleName = "Show the track card";
            showCard.Controls.Add(hold);
            holdHelp = MakeText(showCard, "muted", false);
            holdHelp.Text = HoldHelp;
            hold.Changed += delegate { MusicSetting(new Dictionary<string, object> { { "cardHold", hold.Selected } }, false); };

            controlCard = MakeCard("Control");
            controlLabel = MakeText(controlCard, "label", true);
            controlLabel.Text = "Let Mini control music";
            controlSwitch = MakeToggle(controlCard, "Let Mini control music");
            controlHelp = MakeText(controlCard, "muted", false);
            controlHelp.Text = ControlHelp;
            controlMessage = MakeText(controlCard, "muted", false);
            controlSwitch.Changed += delegate { OnSwitch("control", controlSwitch.On); };

            spotifyCard = MakeCard("Spotify");
            idLabel = MakeText(spotifyCard, "label", true);
            idLabel.Text = "Client ID";
            spotifyCard.Controls.Add(idBox);
            idHint = MakeText(spotifyCard, "muted", false);
            idHint.Text = SpotifyHelp;
            spotifyCard.Controls.AddRange(new Control[] { btnConnect, btnDisconnect });
            spotifyStatus = MakeText(spotifyCard, "muted", false);
            spotifyStatus.Text = SpotifyOff;
            idBox.Box.MaxLength = IdMax;
            idBox.Box.AccessibleName = "Spotify client id";
            idBox.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                CommitId();
            };
            idBox.Box.Leave += delegate { CommitId(); };
            btnConnect.Primary = true;
            btnConnect.AccessibleName = "Connect Spotify";
            btnDisconnect.AccessibleName = "Disconnect Spotify";
            btnConnect.Click += delegate { OnConnect(); };
            btnDisconnect.Click += delegate { OnDisconnect(); };
        }

        // ---- what the state says ----

        Dictionary<string, object> Settings()
        {
            return Json.Obj(Json.Obj(state, "config"), "music");
        }

        bool Allowed()
        {
            return Json.Bool(Json.Obj(state, "trust"), "music");
        }

        /// <summary>One player as a line: "Now playing: ♪ Title – Artist" or "Paused: ...", the title as the player gave it.</summary>
        static string PlayerText(Dictionary<string, object> shown)
        {
            bool playing = Json.Str(shown, "status") == "playing";
            return (playing ? "Now playing: " : "Paused: ") + MusicCard.LineFor(Json.Str(shown, "title"), Json.Str(shown, "artist"), Json.Str(shown, "app"));
        }

        /// <summary>
        /// The line for what plays now, cut to one line when it is drawn: the PC's player, and the phone's too when it is read (each
        /// marked "PC" or "Phone"), also when only one of them plays.
        /// </summary>
        static string NowText(Dictionary<string, object> music)
        {
            var pc = MusicCard.PickFor(Json.Arr(music, "now"), true, "pc");
            var phone = MusicCard.PickFor(Json.Arr(music, "now"), true, "phone");
            if (pc == null && phone == null) return "Nothing is playing.";
            if (phone == null) return "PC: " + PlayerText(pc);
            if (pc == null) return "Phone: " + PlayerText(phone);
            return "PC: " + PlayerText(pc) + "   Phone: " + PlayerText(phone);
        }

        // ---- the switches ----

        void OnSwitch(string key, bool on)
        {
            if (asking == key) asking = "";
            message = "";
            messageFor = key;
            if (!on)
            {
                MusicSetting(new Dictionary<string, object> { { key, false } }, false);
                return;
            }
            if (Allowed())
            {
                MusicSetting(new Dictionary<string, object> { { key, true } }, true);
                return;
            }
            // Not allowed yet: the bot asks on its own card, and only the owner's click on it allows it. This only waits for that.
            if (!Call(delegate { Took(api.Post("/v1/trust/ask", new Dictionary<string, object> { { "what", "music" } })); }))
            {
                Present();
                return;
            }
            asking = key;
            askedAt = DateTime.UtcNow;
            sawCard = Json.Str(Json.Obj(state, "card"), "kind") == "trust-music";
            message = "Waiting for your answer on the card by the bot.";
            messageIsError = false;
            Present();
        }

        /// <summary>Changes the music settings; the ones that raise a switch go the way only the bot can (`asOwner`).</summary>
        bool MusicSetting(Dictionary<string, object> patch, bool asOwner)
        {
            var op = new Dictionary<string, object>
            {
                { "op", "settings" },
                { "patch", new Dictionary<string, object> { { "music", patch } } }
            };
            bool ok = Call(delegate { Took(asOwner ? api.Overlay("/v1/config/apply", op) : api.Apply(op)); });
            if (Visible) Present();
            return ok;
        }

        protected override void Watch()
        {
            if (asking.Length == 0) return;
            string key = asking;
            bool cardUp = Json.Str(Json.Obj(state, "card"), "kind") == "trust-music";
            if (cardUp) sawCard = true;
            double seconds = (DateTime.UtcNow - askedAt).TotalSeconds;
            if (Allowed())
            {
                asking = "";
                message = "";
                Later(delegate { MusicSetting(new Dictionary<string, object> { { key, true } }, true); });
            }
            else if (sawCard && !cardUp)
            {
                asking = "";
                message = (key == "show" ? "Show what's playing" : "Letting Mini control music") + " stays off: you did not allow it.";
                messageIsError = false;
            }
            else if (seconds > 120 || (!sawCard && seconds > 5))
            {
                asking = "";
                message = "It didn't turn on: there was no answer on the card.";
                messageIsError = true;
            }
        }

        // ---- the Spotify client id ----

        static bool IsId(string text)
        {
            if (text.Length > IdMax) return false;
            foreach (char c in text)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            return true;
        }

        void CommitId()
        {
            if (!Ready) return;
            string current = Json.Str(Settings(), "spotifyClientId");
            string text = idBox.Box.Text.Trim();
            if (text == current) return;
            if (!IsId(text))
            {
                Tell(BadId);
                idBox.Box.Text = current;
                return;
            }
            MusicSetting(new Dictionary<string, object> { { "spotifyClientId", text } }, false);
        }

        // ---- Spotify's sign-in ----

        void OnConnect()
        {
            if (connecting || !Ready) return;
            CommitId();
            if (Json.Str(Settings(), "spotifyClientId").Length == 0)
            {
                spotifyText = NeedId;
                spotifyIsError = true;
                Present();
                return;
            }
            connecting = true;
            spotifyText = "";
            spotifyIsError = false;
            Present();
            // The runtime answers when the browser page has been used (or two minutes have gone), so this waits off the window thread.
            if (slow == null) slow = api.Patient(150);
            var worker = slow;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> reply = null;
                string failed = null;
                try { reply = worker.Overlay("/v1/music/spotify/connect", null); }
                catch (ApiException e) { failed = e.Message; }
                Later(delegate { Connected(reply, failed); });
            });
        }

        void Connected(Dictionary<string, object> reply, string failed)
        {
            connecting = false;
            if (failed != null)
            {
                spotifyText = failed;
                spotifyIsError = true;
            }
            else
            {
                spotifyText = Json.Str(reply, "text");
                spotifyIsError = !Json.Bool(reply, "connected");
                var fresh = Json.Obj(reply, "state");
                if (fresh.Count > 0) Took(fresh);
            }
            Present();
        }

        void OnDisconnect()
        {
            if (connecting || !Ready) return;
            var reply = (Dictionary<string, object>)null;
            if (Call(delegate { reply = Patient.Overlay("/v1/music/spotify/disconnect", null); }))
            {
                var fresh = Json.Obj(reply, "state");
                if (fresh.Count > 0) Took(fresh);
                spotifyText = "Spotify is disconnected.";
                spotifyIsError = false;
            }
            Present();
        }

        // ---- showing the state ----

        protected override void Lay()
        {
            bool ready = Ready;
            var music = Json.Obj(state, "music");
            bool showOn = Json.Bool(music, "show"), controlOn = Json.Bool(music, "control");
            top.Text = ready ? "" : "Loading…";
            Role(top, "muted");
            foreach (var c in new CardPanel[] { showCard, controlCard, spotifyCard }) c.Enabled = ready;

            showSwitch.On = showOn;
            controlSwitch.On = controlOn;
            hold.Selected = Json.Str(Settings(), "cardHold", "change");
            hold.Enabled = ready;

            // What plays now (only while it is shown at all), and why not when it cannot be.
            if (!ready || !showOn) nowLine.Text = "";
            else if (Json.Bool(music, "failed")) nowLine.Text = FailedText;
            else nowLine.Text = NowText(music);
            Role(nowLine, Json.Bool(music, "failed") ? "danger" : "text");

            bool askHint = !Allowed() && asking.Length == 0 && !showOn && !controlOn;
            showMessage.Text = messageFor == "show" && message.Length > 0 ? message : (askHint ? AskHint : "");
            Role(showMessage, messageFor == "show" && messageIsError ? "danger" : "muted");
            controlMessage.Text = messageFor == "control" ? message : "";
            Role(controlMessage, messageFor == "control" && messageIsError ? "danger" : "muted");

            ShowTextIn(idBox, Json.Str(Settings(), "spotifyClientId"));
            bool spotifyOn = Json.Bool(music, "spotify");
            btnConnect.Text = connecting ? "Waiting…" : (spotifyOn ? "Connect again" : "Connect Spotify");
            btnConnect.Enabled = ready && !connecting;
            btnDisconnect.Enabled = ready && spotifyOn && !connecting;
            spotifyStatus.Text = connecting ? SpotifyWaiting : (spotifyText.Length > 0 ? spotifyText : (spotifyOn ? SpotifyOn : SpotifyOff));
            Role(spotifyStatus, !connecting && spotifyIsError && spotifyText.Length > 0 ? "danger" : "muted");
            Arrange();
        }

        /// <summary>A box shows the setting, unless it is being typed in.</summary>
        static void ShowTextIn(FieldBox box, string text)
        {
            if (!box.Box.Focused && box.Box.Text != text) box.Box.Text = text;
        }

        void Arrange()
        {
            int w = CardWidth, y = 0, btnH = RowH, labelW = Ui.Px(230);
            y += Fit(top, 0, y, w);
            if (top.Visible) y += Gap;

            // What's playing.
            var r = InnerOf(showCard, w);
            int sy = r.Y;
            showLabel.SetBounds(r.X, sy + Ui.Px(6), labelW, Ui.Px(22));
            showSwitch.SetBounds(r.X + labelW, sy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            sy += RowH + Gap;
            sy += Fit(showHelp, r.X, sy, r.Width);
            sy += Gap;
            holdLabel.SetBounds(r.X, sy + Ui.Px(2), r.Width, Ui.Px(22));
            sy += Ui.Px(26);
            hold.SetBounds(r.X, sy, r.Width, btnH);
            sy += btnH + Gap;
            sy += Fit(holdHelp, r.X, sy, r.Width);
            if (nowLine.Text.Length > 0)
            {
                nowLine.Visible = true;
                nowLine.SetBounds(r.X, sy + Gap, r.Width, Ui.Px(22));
                sy += Gap + Ui.Px(22);
            }
            else nowLine.Visible = false;
            int h = Fit(showMessage, r.X, sy + Gap, r.Width);
            if (h > 0) sy += Gap + h;
            showCard.SetBounds(0, y, w, CardHeight(sy));
            y += showCard.Height + Gap * 2;

            // Control.
            r = InnerOf(controlCard, w);
            int cy = r.Y;
            controlLabel.SetBounds(r.X, cy + Ui.Px(6), labelW, Ui.Px(22));
            controlSwitch.SetBounds(r.X + labelW, cy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            cy += RowH + Gap;
            cy += Fit(controlHelp, r.X, cy, r.Width);
            h = Fit(controlMessage, r.X, cy + Gap, r.Width);
            if (h > 0) cy += Gap + h;
            controlCard.SetBounds(0, y, w, CardHeight(cy));
            y += controlCard.Height + Gap * 2;

            // Spotify.
            r = InnerOf(spotifyCard, w);
            int py = r.Y;
            idLabel.SetBounds(r.X, py + Ui.Px(6), Ui.Px(110), Ui.Px(22));
            idBox.SetBounds(r.X + Ui.Px(110), py, r.Width - Ui.Px(110), btnH);
            py += btnH + Gap;
            py += Fit(idHint, r.X, py, r.Width) + Gap;
            btnConnect.SetBounds(r.X, py, Ui.Px(170), btnH);
            btnDisconnect.SetBounds(r.X + Ui.Px(170) + Gap, py, Ui.Px(130), btnH);
            py += btnH;
            h = Fit(spotifyStatus, r.X, py + Gap, r.Width);
            if (h > 0) py += Gap + h;
            spotifyCard.SetBounds(0, y, w, CardHeight(py));
            y += spotifyCard.Height + Gap;

            body.AutoScrollMinSize = new Size(0, y);
        }
    }
}
