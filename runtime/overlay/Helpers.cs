// The small pieces the helpers need in the bot: the focus badge beside Mini, how long focus has left, the words of a
// meeting's heads-up and of the morning briefing, and the check a meeting's Join link must pass before the browser
// opens it. Nothing here talks to the runtime, logs anything or sends anything anywhere.
//
// The briefing's battery and free disk come from this process's own readings (Sensors) when the card is drawn. They
// are only shown and, if the person wants briefings said aloud, spoken; they are never sent to the runtime.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MiniBot
{
    static class Helpers
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        const int MaxJoin = 500;

        /// <summary>A time the runtime gives (milliseconds since 1970), as local time.</summary>
        public static DateTime LocalTime(long ms) { return Epoch.AddMilliseconds(ms).ToLocalTime(); }

        public static long NowMs() { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds; }

        /// <summary>How long focus has left ("12m", "1h 5m"), or "" when it runs until it is stopped.</summary>
        public static string FocusLeft(Dictionary<string, object> focus)
        {
            long until = Json.Long(focus, "until", 0);
            if (until <= 0) return "";
            int minutes = (int)Math.Max(1, Math.Ceiling((until - NowMs()) / 60000.0));
            if (minutes < 60) return minutes + "m";
            int h = minutes / 60, m = minutes % 60;
            return m == 0 ? h + "h" : h + "h " + m + "m";
        }

        /// <summary>The badge's words: "focus 12m", or "focus" when it runs until it is stopped.</summary>
        public static string FocusBadgeText(Dictionary<string, object> focus)
        {
            string left = FocusLeft(focus);
            return left.Length > 0 ? "focus " + left : "focus";
        }

        /// <summary>A card that only tells the person something (a meeting's heads-up, the morning briefing), drawn from its own preview.</summary>
        public static bool IsInfoCard(Dictionary<string, object> card)
        {
            string kind = Json.Str(card, "kind");
            return (kind == "heads-up" || kind == "briefing") && Json.Obj(card, "preview").Count > 0;
        }

        /// <summary>
        /// The words of a card in the panel. A briefing gets a line with the battery and the system drive's free space from
        /// `r` (this process's own readings; either is left out when it cannot be read). Every other card is its own text.
        /// </summary>
        public static string CardText(Dictionary<string, object> card, Readings r)
        {
            string text = Json.Str(card, "text");
            if (Json.Str(card, "kind") != "briefing" || r == null) return text;
            var parts = new List<string>();
            if (r.Battery.HasValue) parts.Add("Battery " + r.Battery.Value + "%" + (r.BatteryCharging == true ? ", charging" : ""));
            if (r.DriveFreeGb.HasValue) parts.Add(Gb(r.DriveFreeGb.Value) + " free on the system drive");
            return parts.Count == 0 ? text : text + "\n" + string.Join(". ", parts) + ".";
        }

        static string Gb(double gb)
        {
            if (gb >= 1024) return (gb / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " TB";
            return (gb < 10 ? gb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : Math.Round(gb).ToString("0", System.Globalization.CultureInfo.InvariantCulture)) + " GB";
        }

        /// <summary>
        /// Whether `raw` is a link the bot may open for a meeting, checked again here whatever the runtime said: https, no
        /// name or password, no other port, on meet.google.com, teams.microsoft.com, teams.live.com, or zoom.us / zoom.com
        /// and their subdomains. `link` is the address to open, as .NET writes it out.
        /// </summary>
        public static bool IsJoinLink(string raw, out string link)
        {
            link = null;
            if (string.IsNullOrEmpty(raw) || raw.Length > MaxJoin) return false;
            foreach (char c in raw)
                if (c <= ' ' || c >= 127 || c == '"' || c == '<' || c == '>' || c == '\\' || c == '^' || c == '`' || c == '{' || c == '}' || c == '|') return false;
            Uri uri;
            if (!Uri.TryCreate(raw, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return false;
            string host = uri.Host.ToLowerInvariant();
            bool known = host == "meet.google.com" || host == "teams.microsoft.com" || host == "teams.live.com" || host == "zoom.us" || host == "zoom.com"
                || host.EndsWith(".zoom.us", StringComparison.Ordinal) || host.EndsWith(".zoom.com", StringComparison.Ordinal);
            if (!known) return false;
            link = uri.AbsoluteUri;
            return true;
        }

        /// <summary>Opens a checked join link in the default browser, and nothing else. False (and why) when it was not opened.</summary>
        public static bool OpenJoinLink(string raw, out string why)
        {
            why = null;
            string link;
            if (!IsJoinLink(raw, out link))
            {
                why = "That isn't a Meet, Zoom or Teams link, so I didn't open it.";
                return false;
            }
            try
            {
                using (Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })) { }
                return true;
            }
            catch (Exception)
            {
                why = "I couldn't open the meeting link in your browser.";
                return false;
            }
        }
    }

    /// <summary>
    /// The small "focus 12m" badge beside the bot while focus is on. It sits under the bot, else above it, else to one
    /// side: never over the bot itself (its listening mark), the strip at the top of the main screen (the access badge
    /// and the listening mark), the edges of a screen (computer control's frame) or anything else it is told to keep
    /// clear of. Where none of those leaves room it is not shown. It takes no clicks and never the keyboard.
    /// </summary>
    public class FocusBadge : NoActivateForm
    {
        string text = "";
        Palette colors = Ui.PaletteFor("dark", "claude");
        readonly Font font = Ui.Mono(8.5f, FontStyle.Bold);

        public FocusBadge()
        {
            // Kept on top through its style, not TopMost, which would take the front from the window in use.
            TopMost = false;
            // Layered (nearly opaque) so that, with WS_EX_TRANSPARENT, the pointer goes through it to what is under it.
            Opacity = 0.97;
            DoubleBuffered = true;
            AccessibleName = "Focus";
            Disposed += delegate { font.Dispose(); };
            // Kept out of every picture the bot or Claude takes of the screen, as the bubble and the strip are.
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

        /// <summary>Shows `words` beside the bot's window `bot`, clear of `avoid` (and of the bot, the top strip and the screen's edges).</summary>
        public void Place(string words, Rectangle bot, Rectangle[] avoid, Palette p)
        {
            words = words ?? "";
            bool changed = words != text || p.Card != colors.Card || p.Fg != colors.Fg || p.Accent != colors.Accent;
            text = words;
            colors = p;
            int sh = Ui.Px(Ui.ShadowButton), gap = Ui.Px(4);
            int w = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Ui.Px(26) + sh;
            int h = Ui.Px(20) + sh;

            var screen = Screen.FromRectangle(bot);
            // Inside the work area and well inside the screen's edges, where computer control draws its frame.
            var safe = Rectangle.Intersect(screen.WorkingArea, Rectangle.Inflate(screen.Bounds, -Ui.Px(10), -Ui.Px(10)));
            var primary = Screen.PrimaryScreen.WorkingArea;
            var keep = new List<Rectangle>(avoid ?? new Rectangle[0]);
            keep.Add(bot);
            keep.Add(new Rectangle(primary.Left, primary.Top, primary.Width, Ui.Px(32)));

            int cx = Math.Max(safe.Left, Math.Min(bot.Left + (bot.Width - w) / 2, safe.Right - w));
            int cy = Math.Max(safe.Top, Math.Min(bot.Top + (bot.Height - h) / 2, safe.Bottom - h));
            var tries = new[]
            {
                new Rectangle(cx, bot.Bottom + gap, w, h),
                new Rectangle(cx, bot.Top - gap - h, w, h),
                new Rectangle(bot.Left - gap - w, cy, w, h),
                new Rectangle(bot.Right + gap, cy, w, h)
            };
            Rectangle where = Rectangle.Empty;
            foreach (var t in tries)
            {
                if (!safe.Contains(t)) continue;
                bool clear = true;
                foreach (var k in keep) if (!k.IsEmpty && k.IntersectsWith(t)) { clear = false; break; }
                if (clear) { where = t; break; }
            }
            if (where.IsEmpty) { Clear(); return; }

            if (Bounds != where) Bounds = where;
            if (changed) Invalidate();
            if (!Visible)
            {
                IntPtr front = Native.GetForegroundWindow();
                Show();
                if (front != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(front);
            }
        }

        public void Clear()
        {
            if (Visible) Hide();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int sh = Ui.Px(Ui.ShadowButton);
            using (var clear = new SolidBrush(colors.Bg)) g.FillRectangle(clear, ClientRectangle);
            var card = new Rectangle(0, 0, Width - sh, Height - sh);
            Shapes.Card(g, card, colors, null, Ui.ShadowButton);
            // A small accent square, as the menu marks what is on.
            int dot = Ui.Px(6);
            using (var b = new SolidBrush(colors.Accent)) g.FillRectangle(b, card.X + Ui.Px(8), card.Y + (card.Height - dot) / 2, dot, dot);
            var words = new Rectangle(card.X + Ui.Px(18), card.Y, card.Width - Ui.Px(22), card.Height);
            TextRenderer.DrawText(g, text, font, words, colors.Fg, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Only the card and its shadow are drawn: the corners outside them show what is behind.
            int sh = Ui.ShadowButton;
            Region = Shapes.CardRegion(new Rectangle(0, 0, Math.Max(1, Width - Ui.Px(sh)), Math.Max(1, Height - Ui.Px(sh))), sh);
            Invalidate();
        }
    }
}
