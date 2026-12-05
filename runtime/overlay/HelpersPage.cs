// The Helpers page of Customize: the calendar link, the meeting heads-up, the morning briefing and the focus length.
//
// The calendar link opens the owner's whole calendar, so it is handled like a key: a password-style box, read once when Save is
// pressed, cleared at that moment, sent only to the runtime's overlay-only route, and never read back (the page only knows
// from the state that a link is kept). Everything else is an ordinary setting and goes through the same apply route as every
// other change in Customize, at once, with the limits of shared/config.mjs (heads-up 0 to 60 minutes, focus 1 to 240).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MiniBot
{
    public class HelpersPage : ScrollPage
    {
        const string CalendarHelp = "Paste your calendar's private iCal link (in Google Calendar: Settings, your calendar, Secret address in iCal format). It opens your whole calendar, so it is kept encrypted on this PC and is never shown again.";
        const int HeadsUpMax = 60, FocusMin = 1, FocusMax = 240;

        // The calendar.
        readonly CardPanel calCard;
        readonly Label calStatus, calHelp, calMessage;
        readonly FieldBox linkBox = new FieldBox(false);
        readonly LookButton btnSave = new LookButton("Save link"), btnRemove = new LookButton("Remove");

        // The heads-up.
        readonly CardPanel upCard;
        readonly Label upLabel, upHint, upSayLabel;
        readonly FieldBox upMinutes = new FieldBox(false);
        readonly Toggle upSay;

        // The briefing.
        readonly CardPanel briefCard;
        readonly Label daysLabel, timeLabel, timeHint, briefSayLabel, briefNote;
        readonly Segments days = new Segments();
        readonly FieldBox briefTime = new FieldBox(false);
        readonly Toggle briefSay;

        // Focus.
        readonly CardPanel focusCard;
        readonly Label focusLabel, focusHint, focusNote;
        readonly FieldBox focusMinutes = new FieldBox(false);

        string calText = "";
        bool calIsError;

        public HelpersPage(Api api, Action<Dictionary<string, object>> stateChanged, Action<string> say) : base(api, stateChanged, say)
        {
            AccessibleName = "Helpers";

            calCard = MakeCard("Calendar");
            calStatus = MakeText(calCard, "label", true);
            calHelp = MakeText(calCard, "muted", false);
            calHelp.Text = CalendarHelp;
            calCard.Controls.Add(linkBox);
            calCard.Controls.AddRange(new Control[] { btnSave, btnRemove });
            calMessage = MakeText(calCard, "muted", false);
            // Password-style: the link is never on show, and it is only read when Save is pressed.
            linkBox.Box.UseSystemPasswordChar = true;
            linkBox.Box.MaxLength = 2000;
            linkBox.Box.AccessibleName = "Calendar link (hidden)";
            linkBox.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                OnSaveLink();
            };
            btnSave.Primary = true;
            btnSave.AccessibleName = "Save the calendar link";
            btnRemove.AccessibleName = "Remove the calendar link";
            btnSave.Click += delegate { OnSaveLink(); };
            btnRemove.Click += delegate { OnRemoveLink(); };

            upCard = MakeCard("Meeting heads-up");
            upLabel = MakeText(upCard, "label", true);
            upLabel.Text = "Minutes before a meeting";
            upCard.Controls.Add(upMinutes);
            upHint = MakeText(upCard, "muted", false);
            upHint.Text = "0 turns it off. Up to " + HeadsUpMax + ".";
            upSayLabel = MakeText(upCard, "label", true);
            upSayLabel.Text = "Say it aloud";
            upSay = MakeToggle(upCard, "Say the heads-up aloud");
            upMinutes.Box.MaxLength = 3;
            upMinutes.Box.AccessibleName = "Heads-up minutes before a meeting";
            Commits(upMinutes, "headsUpMinutes", 0, HeadsUpMax, "The heads-up is");
            upSay.Changed += delegate { Setting(new Dictionary<string, object> { { "headsUpSay", upSay.On } }, false); };

            briefCard = MakeCard("Morning briefing");
            daysLabel = MakeText(briefCard, "label", true);
            daysLabel.Text = "Days";
            days.Keys = new[] { "off", "daily", "weekdays" };
            days.Labels = new[] { "Off", "Every day", "Weekdays" };
            days.AccessibleName = "Briefing days";
            briefCard.Controls.Add(days);
            timeLabel = MakeText(briefCard, "label", true);
            timeLabel.Text = "Time";
            briefCard.Controls.Add(briefTime);
            timeHint = MakeText(briefCard, "muted", false);
            timeHint.Text = "24-hour, like 08:00.";
            briefSayLabel = MakeText(briefCard, "label", true);
            briefSayLabel.Text = "Say it aloud";
            briefSay = MakeToggle(briefCard, "Say the briefing aloud");
            briefNote = MakeText(briefCard, "muted", false);
            briefNote.Text = "It is put together on this PC from a template, so it costs no Claude usage and nothing goes to Gemini. If the PC was off, it still runs once if it comes on within 90 minutes.";
            briefTime.Box.MaxLength = 5;
            briefTime.Box.AccessibleName = "Briefing time";
            days.Changed += delegate { Setting(new Dictionary<string, object> { { "briefing", new Dictionary<string, object> { { "days", days.Selected } } } }, false); };
            briefTime.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                CommitTime();
            };
            briefTime.Box.Leave += delegate { CommitTime(); };
            briefSay.Changed += delegate { Setting(new Dictionary<string, object> { { "briefingSay", briefSay.On } }, false); };

            focusCard = MakeCard("Focus");
            focusLabel = MakeText(focusCard, "label", true);
            focusLabel.Text = "Default focus minutes";
            focusCard.Controls.Add(focusMinutes);
            focusHint = MakeText(focusCard, "muted", false);
            focusHint.Text = FocusMin + " to " + FocusMax + ".";
            focusNote = MakeText(focusCard, "muted", false);
            focusNote.Text = "Start focus from the bot's menu. It keeps Mini quiet; anything that needs your answer still comes through.";
            focusMinutes.Box.MaxLength = 3;
            focusMinutes.Box.AccessibleName = "Default focus minutes";
            Commits(focusMinutes, "focusMinutes", FocusMin, FocusMax, "Focus is");
        }

        /// <summary>A number box that is set when Enter is pressed or the box is left, if it holds a number in range; otherwise it goes back.</summary>
        void Commits(FieldBox box, string name, int min, int max, string what)
        {
            Action commit = delegate { CommitNumber(box, name, min, max, what); };
            box.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                commit();
            };
            box.Box.Leave += delegate { commit(); };
        }

        Dictionary<string, object> VoiceSettings()
        {
            return Json.Obj(Json.Obj(state, "config"), "voice");
        }

        void CommitNumber(FieldBox box, string name, int min, int max, string what)
        {
            if (!Ready) return;
            int current = Json.Int(VoiceSettings(), name);
            string text = box.Box.Text.Trim();
            if (text == current.ToString()) return;
            int n;
            if (!int.TryParse(text, out n) || n < min || n > max)
            {
                Tell(what + " " + min + " to " + max + " minutes.");
                box.Box.Text = current.ToString();
                return;
            }
            Setting(new Dictionary<string, object> { { name, n } }, false);
        }

        void CommitTime()
        {
            if (!Ready) return;
            string current = Json.Str(Json.Obj(VoiceSettings(), "briefing"), "time", "08:00");
            string text = briefTime.Box.Text.Trim();
            if (text == current) return;
            if (!IsTimeOfDay(text))
            {
                Tell("The briefing time is a time of day like 08:00, on a 24-hour clock.");
                briefTime.Box.Text = current;
                return;
            }
            Setting(new Dictionary<string, object> { { "briefing", new Dictionary<string, object> { { "time", text } } } }, false);
        }

        /// <summary>HH:MM on a 24-hour clock, the same rule as the settings'.</summary>
        static bool IsTimeOfDay(string text)
        {
            if (text.Length != 5 || text[2] != ':') return false;
            int h, m;
            if (!int.TryParse(text.Substring(0, 2), out h) || !int.TryParse(text.Substring(3, 2), out m)) return false;
            return h >= 0 && h <= 23 && m >= 0 && m <= 59 && char.IsDigit(text[0]) && char.IsDigit(text[1]) && char.IsDigit(text[3]) && char.IsDigit(text[4]);
        }

        // ---- the calendar link ----

        /// <summary>Reads the box once, clears it at once, and sends the link on the route only the bot may use. It is not kept anywhere.</summary>
        void OnSaveLink()
        {
            string link = linkBox.Box.Text.Trim();
            linkBox.Box.Clear();
            linkBox.Box.ClearUndo();
            if (link.Length == 0)
            {
                calText = "Paste your calendar's private link first.";
                calIsError = true;
                Present();
                return;
            }
            bool ok;
            try
            {
                Patient.Overlay("/v1/calendar/link", new Dictionary<string, object> { { "url", link } });
                Tell("");
                ok = true;
            }
            catch (ApiException e)
            {
                Tell(e.Message);
                ok = false;
            }
            link = null;
            calText = ok ? "Saved. The link is kept encrypted on this PC." : "The link wasn't saved. Paste it again to try again.";
            calIsError = !ok;
            Reload();
        }

        void OnRemoveLink()
        {
            var sure = MessageBox.Show(FindForm(), "Remove the calendar link? Heads-ups and the briefing's events stop until you add one again.", "Remove the calendar link",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (sure != DialogResult.Yes) return;
            if (Call(delegate { Patient.Overlay("/v1/calendar/link/remove", null); }))
            {
                calText = "The calendar link is removed.";
                calIsError = false;
            }
            Reload();
        }

        // ---- showing the state ----

        protected override void Present()
        {
            bool ready = Ready;
            var voice = VoiceSettings();
            bool linked = Json.Bool(Json.Obj(state, "calendar"), "linked");
            top.Text = ready ? "" : "Loading…";
            Role(top, "muted");
            foreach (var c in new CardPanel[] { calCard, upCard, briefCard, focusCard }) c.Enabled = ready;

            calStatus.Text = linked ? "A calendar link is kept on this PC." : "No calendar link yet.";
            Role(calStatus, "label");
            calMessage.Text = calText;
            Role(calMessage, calIsError ? "danger" : "muted");
            btnRemove.Enabled = ready && linked;
            btnSave.Enabled = ready;

            ShowNumber(upMinutes, Json.Int(voice, "headsUpMinutes", 10));
            upSay.On = Json.Bool(voice, "headsUpSay");
            var brief = Json.Obj(voice, "briefing");
            days.Selected = Json.Str(brief, "days", "off");
            ShowText(briefTime, Json.Str(brief, "time", "08:00"));
            briefSay.On = Json.Bool(voice, "briefingSay");
            ShowNumber(focusMinutes, Json.Int(voice, "focusMinutes", 25));
            Arrange();
        }

        /// <summary>A box shows the setting, unless it is being typed in.</summary>
        static void ShowText(FieldBox box, string text)
        {
            if (!box.Box.Focused && box.Box.Text != text) box.Box.Text = text;
        }

        static void ShowNumber(FieldBox box, int value)
        {
            ShowText(box, value.ToString());
        }

        void Arrange()
        {
            int w = CardWidth, y = 0, btnH = RowH, labelW = Ui.Px(230);
            y += Fit(top, 0, y, w);
            if (top.Visible) y += Gap;

            // The calendar.
            var r = InnerOf(calCard, w);
            int cy = r.Y;
            calStatus.SetBounds(r.X, cy, r.Width, Ui.Px(22));
            cy += Ui.Px(26);
            cy += Fit(calHelp, r.X, cy, r.Width) + Gap;
            int save = Ui.Px(110), remove = Ui.Px(96);
            linkBox.SetBounds(r.X, cy, r.Width - save - remove - 2 * Gap, btnH);
            btnSave.SetBounds(r.Right - save - remove - Gap, cy, save, btnH);
            btnRemove.SetBounds(r.Right - remove, cy, remove, btnH);
            cy += btnH;
            int h = Fit(calMessage, r.X, cy + Gap, r.Width);
            if (h > 0) cy += Gap + h;
            calCard.SetBounds(0, y, w, CardHeight(cy));
            y += calCard.Height + Gap * 2;

            // The heads-up.
            r = InnerOf(upCard, w);
            int uy = r.Y;
            upLabel.SetBounds(r.X, uy + Ui.Px(6), labelW, Ui.Px(22));
            upMinutes.SetBounds(r.X + labelW, uy, Ui.Px(70), btnH);
            upHint.SetBounds(r.X + labelW + Ui.Px(70) + Gap, uy + Ui.Px(6), Math.Max(Ui.Px(60), r.Width - labelW - Ui.Px(70) - Gap), Ui.Px(22));
            uy += RowH + Gap;
            upSayLabel.SetBounds(r.X, uy + Ui.Px(6), labelW, Ui.Px(22));
            upSay.SetBounds(r.X + labelW, uy + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            uy += RowH;
            upCard.SetBounds(0, y, w, CardHeight(uy));
            y += upCard.Height + Gap * 2;

            // The briefing.
            r = InnerOf(briefCard, w);
            int by = r.Y;
            daysLabel.SetBounds(r.X, by + Ui.Px(6), labelW, Ui.Px(22));
            days.SetBounds(r.X + labelW, by, Math.Min(Ui.Px(330), r.Width - labelW), btnH);
            by += RowH + Gap;
            timeLabel.SetBounds(r.X, by + Ui.Px(6), labelW, Ui.Px(22));
            briefTime.SetBounds(r.X + labelW, by, Ui.Px(90), btnH);
            timeHint.SetBounds(r.X + labelW + Ui.Px(90) + Gap, by + Ui.Px(6), Math.Max(Ui.Px(60), r.Width - labelW - Ui.Px(90) - Gap), Ui.Px(22));
            by += RowH + Gap;
            briefSayLabel.SetBounds(r.X, by + Ui.Px(6), labelW, Ui.Px(22));
            briefSay.SetBounds(r.X + labelW, by + Ui.Px(3), Ui.Px(52), Ui.Px(28));
            by += RowH;
            by += Fit(briefNote, r.X, by, r.Width);
            briefCard.SetBounds(0, y, w, CardHeight(by));
            y += briefCard.Height + Gap * 2;

            // Focus.
            r = InnerOf(focusCard, w);
            int fy = r.Y;
            focusLabel.SetBounds(r.X, fy + Ui.Px(6), labelW, Ui.Px(22));
            focusMinutes.SetBounds(r.X + labelW, fy, Ui.Px(70), btnH);
            focusHint.SetBounds(r.X + labelW + Ui.Px(70) + Gap, fy + Ui.Px(6), Math.Max(Ui.Px(60), r.Width - labelW - Ui.Px(70) - Gap), Ui.Px(22));
            fy += RowH;
            fy += Fit(focusNote, r.X, fy, r.Width);
            focusCard.SetBounds(0, y, w, CardHeight(fy));
            y += focusCard.Height + Gap;

            body.AutoScrollMinSize = new Size(0, y);
        }
    }
}
