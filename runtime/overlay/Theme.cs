// Sizes, fonts and colours. One scale factor for the screen's DPI, and the
// palettes the panel, the menu and the dialogs draw with.
//
// The dark and light palettes are the Claude look of Mini Hub: black or cream
// ground, ink outlines, a hard offset shadow, square corners and one orange
// accent. A bot's accent colour replaces the orange only if the person picked
// another one.

using System;
using System.Drawing;

namespace MiniBot
{
    public class Palette
    {
        // The names the panel has always drawn with, each mapped onto a token of the look (see PaletteFor).
        public Color Bg, Fg, Muted, Subtle, Field, UserMessage, Border, Accent, Shimmer, AccentText;
        public Color Success, Warning, Danger, Permission;
        // The look's own names, for the menu, the preview and what comes after them.
        public Color Card, CardBar, Soft, Ink2, Ink3, Shadow, OnAccent, Dots, Ok;
        public bool IsDark;
    }

    public static class Ui
    {
        public static float Scale = 1f;
        static string monoFace, sansFace;

        // From F:\mini-hub\design\tokens.json; keep in step by hand. Pixels at 100%, through Ui.Px.
        public const int Outline = 2, ShadowCard = 4, ShadowButton = 3;

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);
        }

        public static int Px(int value) { return (int)Math.Round(value * Scale); }

        /// <summary>The other way round: screen pixels back to the 100% pixels the configuration stores.</summary>
        public static int Unpx(int value) { return (int)Math.Round(value / Scale); }

        public static Font Font(float points, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", points, style, GraphicsUnit.Point);
        }

        /// <summary>The look's text face: Archivo where it is installed, else Segoe UI. Nothing is bundled or fetched.</summary>
        public static Font Sans(float points, FontStyle style = FontStyle.Regular)
        {
            if (sansFace == null) sansFace = FirstInstalled(new[] { "Archivo" }, "Segoe UI");
            return new Font(sansFace, points, style, GraphicsUnit.Point);
        }

        /// <summary>The terminal font: JetBrains Mono where it is installed, else Cascadia Mono, else Consolas.</summary>
        public static Font Mono(float points, FontStyle style = FontStyle.Regular)
        {
            if (monoFace == null) monoFace = FirstInstalled(new[] { "JetBrains Mono", "Cascadia Mono" }, "Consolas");
            return new Font(monoFace, points, style, GraphicsUnit.Point);
        }

        /// <summary>The first of `wanted` that the PC has, looked up once per face; `otherwise` when it has none.</summary>
        static string FirstInstalled(string[] wanted, string otherwise)
        {
            foreach (var name in wanted)
                foreach (var family in FontFamily.Families)
                    if (family.Name == name) return name;
            return otherwise;
        }

        public static Color Hex(string hex)
        {
            return ColorTranslator.FromHtml(hex);
        }

        public static Color Rgb(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        /// <summary>A colour written "#3fa7d6": a bot made from a description can have any colour, not only the named ones.</summary>
        static bool TryHex(string name, out Color colour)
        {
            colour = Color.Empty;
            if (name == null || name.Length != 7 || name[0] != '#') return false;
            try { colour = ColorTranslator.FromHtml(name); return true; }
            catch (Exception) { return false; }
        }

        static float Luma(Color c) { return (0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B) / 255f; }

        /// <summary>The body colour of the character. 'claude' is Claude Code's clawd_body.</summary>
        public static Color Skin(string name)
        {
            Color own;
            if (TryHex(name, out own)) return own;
            switch (name)
            {
                case "sunrise": return Hex("#F4A259");
                case "ocean": return Hex("#5AA9E6");
                case "forest": return Hex("#62B77F");
                case "berry": return Hex("#B76BC9");
                case "slate": return Hex("#8E9AAF");
                default: return Rgb(215, 119, 87);
            }
        }

        public static Color AccentColor(string name)
        {
            Color own;
            if (TryHex(name, out own)) return own;
            switch (name)
            {
                case "blue": return Hex("#4C8DFF");
                case "green": return Hex("#2FBF71");
                case "pink": return Hex("#EF5DA8");
                case "orange": return Hex("#F58F29");
                case "purple": return Hex("#8E5CF0");
                default: return Rgb(215, 119, 87);
            }
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Color Darken(Color c, float amount) { return Mix(c, Color.Black, amount); }
        public static Color Lighten(Color c, float amount) { return Mix(c, Color.White, amount); }

        /// <summary>
        /// The dark or the light column of the look. The panel's old names map onto the tokens (Bg = ground, Fg = ink,
        /// Muted = ink-2, Subtle = ink-3, Field = soft, UserMessage = card-bar, Border = ink), so it takes the new colours
        /// without a change of layout.
        /// </summary>
        public static Palette PaletteFor(string theme, string accent)
        {
            bool light = theme == "light";
            // From F:\mini-hub\design\tokens.json; keep in step by hand.
            var p = light
                ? new Palette
                {
                    IsDark = false,
                    Bg = Hex("#F6F3EC"), Dots = Hex("#D9D4CA"), Card = Hex("#FFFFFF"), CardBar = Hex("#E9E5DC"), Soft = Hex("#E9E5DC"),
                    Fg = Hex("#111111"), Ink2 = Hex("#4A4640"), Ink3 = Hex("#625C53"), Shadow = Hex("#111111"),
                    Accent = Hex("#D9693F"), OnAccent = Hex("#000000"),
                    Ok = Hex("#1F7A35"), Danger = Hex("#C42B24"), Warning = Hex("#9A6700"),
                    Permission = Rgb(87, 105, 247)   // the tokens have none: Claude Code's own, as before
                }
                : new Palette
                {
                    IsDark = true,
                    Bg = Hex("#000000"), Dots = Hex("#1C1C1C"), Card = Hex("#0A0A0A"), CardBar = Hex("#161616"), Soft = Hex("#242220"),
                    Fg = Hex("#F2EEE6"), Ink2 = Hex("#B8B2A7"), Ink3 = Hex("#8A847A"), Shadow = Hex("#3A3631"),
                    Accent = Hex("#D97757"), OnAccent = Hex("#000000"),
                    Ok = Hex("#3FB950"), Danger = Hex("#F85149"), Warning = Hex("#E3B341"),
                    Permission = Rgb(177, 185, 249)
                };
            p.Muted = p.Ink2;
            p.Subtle = p.Ink3;
            p.Field = p.Soft;
            p.UserMessage = p.CardBar;
            p.Border = p.Fg;
            p.Success = p.Ok;
            p.AccentText = p.OnAccent;
            if (!(accent == "claude" || accent == null || accent == ""))
            {
                // A colour of the person's own choosing still has to show against the panel, and carry text.
                var a = AccentColor(accent);
                if (!light && Luma(a) < 0.2f) a = Lighten(a, 0.4f);
                else if (light && Luma(a) > 0.85f) a = Darken(a, 0.35f);
                p.Accent = a;
                p.AccentText = Luma(a) > 0.66f ? Rgb(24, 24, 24) : Color.White;
            }
            p.Shimmer = Lighten(p.Accent, 0.3f);
            return p;
        }
    }
}
