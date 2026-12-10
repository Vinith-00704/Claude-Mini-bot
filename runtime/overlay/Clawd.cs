// Clawd, Claude Code's mascot, as the flat pixel art in the reference image.
//
// The sprite is measured from that image: a grid 24 cells wide and 15 high, with a shadow row under it (16 rows).
//
//   body   cols 3-20, rows 0-11      eyes   1 wide, 3 high, at cols 6 and 17, rows 3-5 (closed: 3 wide, row 4)
//   arms   3 x 3 cells, cols 0 and 21 (row 6 down, row 2 up)
//   legs   2 wide, 3 high, from row 12, at cols 4, 7, 15 and 18
//   shadow row 15, cols 4-19, black at 60/255 (35 while it hops)
//
// Claude Code poses the mascot with a few parts (eyes: open, left, right, closed,
// wink; arms: down, up, one up (the right arm only); feet: both, left, right; and a
// hop of one cell). The same parts are used here, and the pose follows what Claude
// Code is really doing. The body is the look's skin (plain Clawd: rgb(215,119,87)),
// the eyes rgb(18,14,14).
//
// Add-ons are drawn after the crab, never in place of a cell of it, in the slot order head, eyes, neck, hand, feet
// (a later one lies over an earlier one), each placed from the part it is worn on:
//
//   head, eyes, neck   `at` from the body's top-left (0, 0); a hop lifts them and a squash lowers them; the eyes
//                      glancing left or right do not move them
//   hand               `at` from the right arm's top-left, (21, 2) up and (21, 6) down, so it moves with that arm
//   feet               `at` from each leg's top-left (4, 7, 15, 18; row 12), drawn once on every leg that is down
//
// An add-on's canvas is columns -2..25 and rows -6..14: 6 rows of room above the crab and 2 cells either side.
// The phone draws the same crab and the same add-ons from this description (ClawdArt.kt in the hub); the two agree.
//
// The poses a move holds are the same parts again, never a new shape, and the move player lowers the bot's window
// below the edge it stands on by the cells given here:
//
//   sit    legs over the edge: the window 3 rows lower, so the body rests on the edge; no shadow; a blink now and then
//   hang   arms up, gripping the edge: 13 rows lower, the top of the arms on the edge and the body below; it sways
//   peek   behind the edge: 8 rows lower, and every cell below the edge left out; arms up, eyes glancing about
//   nap    eyes closed, the body pressed down a row and up again, slowly
//   wave   arms up and one-up in turn
//
// The music card (AppHelpers.cs) gives the PC's crab a few more things to draw, which no move can ask for and the phone's crab
// does not draw (the shared parts above are unchanged). They are set only by the card, in the pose it holds:
//
//   card     the right claw holds the card up: the arm drawn long (a 2-wide forearm at cols 21-22 and a 3 x 2 claw above the 3 x 3 upper arm, its
//            top at CardClawRow, above the head), so the card rests on the claw; a worn hand add-on is not drawn until it is put away
//   left up  the left arm raised (3 x 3 at col 0, row 5)
//   mic      a small upright pixel mic: a light 2 x 2 head at cols 8-9, a dark 1 x 3 handle under it, held by a darker-orange forearm
//            (a shade of the body, cols 3-7, rows 7-8) that reaches from the raised left arm to the handle; the head sits clear of the eyes, a cell from the mouth
//   mouth    dark, 2 x 1 closed or 2 x 2 open, cols 11-12 from row 8, low and centred between the eyes (the colour of the eyes)
//   reach    both arms swung back: 2 x 2 at cols 1-2 and 21-22, rows 8-9, and the body pressed down a row (reaching behind its back)

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MiniBot
{
    public static class Clawd
    {
        struct Pose
        {
            public string Eyes, Arms, Feet;
            public bool Hop;
            public int Lift, Lean;   // from a pose set from outside: whole cells up and to the side
            public bool Squash;      // the body pressed down a row (napping)
            public bool NoShadow;    // sitting on or hanging from an edge: there is no floor under it
            public int CutRow;       // peeking: rows from this one down are behind the edge (0: none)
            public bool Card;        // music card: the right claw holds it up (long arm), and a worn hand add-on is left out
            public bool Reach;       // music card: both arms swung back, the body dipping
            public bool LeftUp;      // music card: the left arm raised for the mic
            public bool Mic;         // music card: a mic in that hand
            public bool HasMouth, MouthOpen;   // music card: the singing mouth, closed or open
        }

        /// <summary>How many rows the move player lowers the window below the edge for a held pose (see the header).</summary>
        public const int SitDrop = 3, HangDrop = 13, PeekDrop = 8;

        static readonly Color EyeColor = Color.FromArgb(18, 14, 14);
        // The mic: a dark stick and a head of grey mesh with a lighter top (the crab's flat look: no outline, no shading).
        static readonly Color MicStick = Color.FromArgb(52, 48, 58), MicMesh = Color.FromArgb(120, 122, 136), MicShine = Color.FromArgb(206, 208, 216);

        /// <summary>
        /// The row (of the 24 x 15 grid, negative: above the head) the raised claw reaches up to while it holds the music card: three
        /// rows over the head, more when something worn on the head or neck stands higher. The card rests on it.
        /// </summary>
        public static int CardClawRow(Look look)
        {
            int rows = 0;
            if (look.WearsAddons)
                foreach (var a in look.Worn)
                {
                    int top = a.Slot == "feet" ? 12 + a.AtY : a.Slot == "hand" ? 2 + a.AtY : a.AtY;
                    rows = Math.Max(rows, -top);
                }
            return -Math.Max(3, rows + 1);
        }
        static readonly string[] WearOrder = { "head", "eyes", "neck", "hand", "feet" };
        static readonly int[] Legs = { 4, 7, 15, 18 };

        static Pose PoseFor(Look look, string phase, bool listening, double t)
        {
            // A move being played sets the parts itself.
            var o = look.Override;
            if (o != null)
            {
                var p = new Pose { Eyes = o.Eyes ?? "open", Arms = o.Arms ?? "down", Feet = o.Feet ?? "both", Lift = Math.Max(0, Math.Min(3, o.Lift)), Lean = Math.Max(-2, Math.Min(2, o.Lean)) };
                bool blink = t % 3.4 < 0.15;
                switch (o.Held)
                {
                    case "sit":
                        p.NoShadow = true;
                        p.Eyes = blink ? "closed" : t % 9.0 >= 5.0 && t % 9.0 < 6.2 ? "left" : "open";
                        break;
                    case "hang":
                        p.NoShadow = true;
                        p.Arms = "up";
                        p.Lean = new[] { 0, 1, 0, -1 }[(int)(t / 0.7) % 4];
                        p.Eyes = blink ? "closed" : "open";
                        break;
                    case "peek":
                        p.NoShadow = true;
                        p.Arms = "up";
                        p.CutRow = 15 - PeekDrop;
                        p.Eyes = new[] { "left", "open", "right", "open" }[(int)(t / 0.9) % 4];
                        break;
                    case "nap":
                        p.Eyes = "closed";
                        p.Squash = (int)(t / 1.4) % 2 == 1;
                        break;
                    case "wave":
                        p.Arms = (int)(t / 0.25) % 2 == 0 ? "up" : "one-up";
                        break;
                }
                // What the music card adds, drawn only while it holds the card (none of this is in a move).
                p.Card = o.Card;
                p.Reach = o.Reach;
                if (o.Reach) p.Squash = true;
                p.LeftUp = o.LeftUp;
                p.Mic = o.Mic;
                p.HasMouth = o.Mouth >= 0;
                p.MouthOpen = o.Mouth > 0;
                return p;
            }

            var rest = new Pose { Eyes = "open", Arms = "down", Feet = "both", Hop = false };
            if (look.Reduced) return phase == "error" ? new Pose { Eyes = "closed", Arms = "down", Feet = "both" } : rest;

            double sf = look.Speed == "slow" ? 0.6 : look.Speed == "fast" ? 1.6 : 1.0;
            double time = t * sf;

            if (listening) return new Pose { Eyes = "open", Arms = "up", Feet = "both" };

            switch (phase)
            {
                case "sending":
                case "thinking":
                    // Looking around while it thinks.
                    string[] around = { "left", "open", "right", "open" };
                    return new Pose { Eyes = around[(int)(time / 0.5) % 4], Arms = "down", Feet = "both" };
                case "working":
                    // Feet alternate, and an arm goes up and down, as if typing.
                    return new Pose
                    {
                        Eyes = "open",
                        Arms = (int)(time / 0.3) % 2 == 0 ? "down" : "one-up",
                        Feet = (int)(time / 0.15) % 2 == 0 ? "left" : "right"
                    };
                case "completed":
                    return new Pose { Eyes = "open", Arms = "up", Feet = "both", Hop = (int)(time / 0.35) % 2 == 0 };
                case "error":
                    return new Pose { Eyes = "closed", Arms = "down", Feet = "both" };
            }

            if (look.Idle == "none") return rest;

            // Idle: a slow loop of blinking and glancing about; "lively" adds a wave and a hop.
            double c = time % 9.0;
            string eyes = "open";
            if (c >= 2.8 && c < 2.95) eyes = "closed";
            else if (c >= 4.6 && c < 5.4) eyes = "left";
            else if (c >= 5.4 && c < 6.2) eyes = "right";
            else if (c >= 6.9 && c < 7.05) eyes = "closed";
            var pose = new Pose { Eyes = eyes, Arms = "down", Feet = "both" };
            if (look.Idle == "lively")
            {
                if (c >= 7.4 && c < 8.2) pose.Arms = (int)(c / 0.2) % 2 == 0 ? "up" : "one-up";
                if (c >= 3.9 && c < 4.15) pose.Hop = true;
                if (c >= 8.3 && c < 8.45) pose.Eyes = "wink";
            }
            return pose;
        }

        /// <summary>Where the mouth is while it is open, for the file flying toward it.</summary>
        public static PointF MouthAt(float x0, float y0, float s)
        {
            int u = Math.Max(1, (int)Math.Floor(s / 24f));
            int ox = (int)Math.Round(x0 + (s - 24 * u) / 2f);
            int oy = (int)Math.Round(y0);
            return new PointF(ox + 12 * u, oy + 8.5f * u);
        }

        /// <summary>
        /// The cells the resting crab and what it wears cover, on its grid: at least the crab's own 24 x 16 (the shadow
        /// row included), wider for an item at its side, taller for a hat. For fitting it into a tile.
        /// </summary>
        public static Rectangle Reach(Look look)
        {
            int left = 0, top = 0, right = 24, bottom = 16;
            if (look.WearsAddons)
                foreach (var a in look.Worn)
                {
                    int x, y, x2;
                    switch (a.Slot)
                    {
                        case "hand": x = 21 + a.AtX; y = 6 + a.AtY; x2 = x + a.Width; break;
                        case "feet": x = Legs[0] + a.AtX; y = 12 + a.AtY; x2 = Legs[3] + a.AtX + a.Width; break;
                        default: x = a.AtX; y = a.AtY; x2 = x + a.Width; break;
                    }
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x2);
                    bottom = Math.Max(bottom, y + a.Height);
                }
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        /// <summary>Draws Clawd across `s` pixels (a whole number of 24 cells) with its top left at x0, y0.</summary>
        public static void Draw(Graphics g, float x0, float y0, float s, Look look, string phase, bool listening, double t)
        {
            int u = Math.Max(1, (int)Math.Floor(s / 24f));
            int ox = (int)Math.Round(x0 + (s - 24 * u) / 2f);
            int oy = (int)Math.Round(y0);
            var pose = PoseFor(look, phase, listening, t);

            // Something is being dropped on it, or was just: the meal decides the pose and adds a mouth.
            bool eating = look.Meal != null && !look.Reduced;
            var meal = new MealPose();
            if (eating)
            {
                meal = look.Meal.Pose();
                pose = new Pose { Eyes = meal.Eyes, Arms = meal.Arms, Feet = "both", Hop = meal.Hop };
                ox += meal.Shake * u;
            }
            int dy = (eating && meal.Squash) || (!eating && pose.Squash) ? 1 : 0;   // chewing or napping presses the body down one cell
            int lift = (pose.Hop ? u : 0) + pose.Lift * u;
            ox += pose.Lean * u;
            Color body = Ui.Skin(look.Skin);

            var oldSmoothing = g.SmoothingMode;
            var oldOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            // Peeking: what is below the edge it peeks over is behind it, and not drawn.
            var oldClip = !eating && pose.CutRow > 0 ? g.Clip : null;
            if (oldClip != null)
                g.SetClip(new Rectangle(ox - 40 * u, oy - 40 * u, 104 * u, (40 + pose.CutRow) * u), CombineMode.Intersect);
            using (var shade = new SolidBrush(Color.FromArgb(pose.Hop || pose.Lift > 0 ? 35 : 60, 0, 0, 0)))
            using (var fill = new SolidBrush(body))
            using (var ink = new SolidBrush(EyeColor))
            using (var tongue = new SolidBrush(Color.FromArgb(222, 108, 118)))
            {
                Action<Brush, int, int, int, int> cells = (brush, col, row, cols, rows) =>
                    g.FillRectangle(brush, ox + col * u, oy + row * u - lift, cols * u, rows * u);

                if (eating || !pose.NoShadow) g.FillRectangle(shade, ox + 4 * u, oy + 15 * u, 16 * u, u);

                // Body, then the eyes as dark cells on it.
                cells(fill, 3, dy, 18, 12 - dy);
                int shift = pose.Eyes == "left" ? -1 : pose.Eyes == "right" ? 1 : 0;
                switch (pose.Eyes)
                {
                    case "closed":
                        cells(ink, 5, 4 + dy, 3, 1);
                        cells(ink, 16, 4 + dy, 3, 1);
                        break;
                    case "wink":
                        cells(ink, 6, 3 + dy, 1, 3);
                        cells(ink, 16, 4 + dy, 3, 1);
                        break;
                    default:
                        cells(ink, 6 + shift, 3 + dy, 1, 3);
                        cells(ink, 17 + shift, 3 + dy, 1, 3);
                        break;
                }

                // The mouth, only while it is eating (or about to): wide open with a tongue, half open, or shut.
                if (eating && meal.Mouth > 0)
                {
                    int my = 7 + dy;
                    if (meal.Mouth == 3)
                    {
                        cells(ink, 9, my, 6, 3);
                        if (meal.Tongue) cells(tongue, 11, my + 2, 2, 1);
                    }
                    else if (meal.Mouth == 2) cells(ink, 10, my, 4, 2);
                    else cells(ink, 10, my + 1, 4, 1);
                }

                // The singing mouth (the music card's): under the eyes, in the middle, drawn on the body before the arms.
                if (!eating && pose.HasMouth) cells(ink, 11, 8 + dy, 2, pose.MouthOpen ? 2 : 1);

                // Arms. For the music card: both swung back while it reaches behind (shorter, in against the body, lower), the left one
                // raised for the mic, the right one long, up to the card.
                int leftArm = pose.Arms == "up" ? 2 : pose.LeftUp ? 5 : 6;
                int rightArm = pose.Arms == "up" || pose.Arms == "one-up" ? 2 : 6;
                if (!eating && pose.Reach)
                {
                    cells(fill, 1, 8 + dy, 2, 2);
                    cells(fill, 21, 8 + dy, 2, 2);
                }
                else
                {
                    cells(fill, 0, leftArm + dy, 3, 3);
                    cells(fill, 21, rightArm + dy, 3, 3);
                    if (!eating && pose.Card && rightArm == 2)
                    {
                        // The claw reaches up and the card rests on it: its top stays where it is when the body hops.
                        int top = CardClawRow(look) + pose.Lift;
                        cells(fill, 21, top, 3, 2);
                        if (top + 2 <= 1) cells(fill, 21, top + 2, 2, 1 - (top + 2) + 1);
                    }
                }

                // The mic in the left claw: a light 2 x 2 head by the mouth, a dark 1 x 3 handle under it, and the forearm and claw
                // that hold it (a shade of the body, so they show over it).
                if (!eating && pose.Mic && pose.LeftUp && !pose.Reach)
                {
                    using (var arm = new SolidBrush(Ui.Darken(body, 0.24f)))
                    using (var stick = new SolidBrush(MicStick))
                    using (var mesh = new SolidBrush(MicMesh))
                    using (var shine = new SolidBrush(MicShine))
                    {
                        cells(arm, 3, 7 + dy, 5, 2);
                        cells(stick, 8, 8 + dy, 1, 3);
                        cells(shine, 8, 6 + dy, 2, 2);
                        cells(mesh, 9, 7 + dy, 1, 1);
                    }
                }

                // Legs: all four, or one pair while it walks.
                if (pose.Feet != "right")
                {
                    cells(fill, 4, 12, 2, 3);
                    cells(fill, 7, 12, 2, 3);
                }
                if (pose.Feet != "left")
                {
                    cells(fill, 15, 12, 2, 3);
                    cells(fill, 18, 12, 2, 3);
                }

                // What it wears, on top, from the part each is worn on. Only Clawd wears add-ons.
                if (look.WearsAddons)
                {
                    foreach (var slot in WearOrder)
                    {
                        Addon a = null;
                        foreach (var w in look.Worn) if (w.Slot == slot) { a = w; break; }
                        if (a == null) continue;
                        switch (slot)
                        {
                            case "feet":
                                foreach (var x in Legs)
                                {
                                    bool down = x < 12 ? pose.Feet != "right" : pose.Feet != "left";
                                    if (down) Art(g, a, ox, oy - lift, u, x + a.AtX, 12 + a.AtY);
                                }
                                break;
                            case "hand":
                                // The right hand holds the music card: what it wears is not drawn until the card is put away.
                                if (!pose.Card) Art(g, a, ox, oy - lift, u, 21 + a.AtX, rightArm + dy + a.AtY);
                                break;
                            default:
                                Art(g, a, ox, oy - lift, u, a.AtX, dy + a.AtY);
                                break;
                        }
                    }
                }
            }
            if (oldClip != null) { g.Clip = oldClip; oldClip.Dispose(); }
            g.SmoothingMode = oldSmoothing;
            g.PixelOffsetMode = oldOffset;
        }

        /// <summary>An add-on's picture with its top-left cell at (col, row) of the grid whose (0, 0) is at (ox, oy): a run of one colour at a time.</summary>
        static void Art(Graphics g, Addon a, int ox, int oy, int u, int col, int row)
        {
            for (int y = 0; y < a.Art.Length; y++)
            {
                string line = a.Art[y];
                int x = 0;
                while (x < line.Length)
                {
                    char key = line[x];
                    int run = 1;
                    while (x + run < line.Length && line[x + run] == key) run++;
                    Color colour;
                    if (key != '.' && a.Palette.TryGetValue(key, out colour))
                        using (var b = new SolidBrush(colour))
                            g.FillRectangle(b, ox + (col + x) * u, oy + (row + y) * u, run * u, u);
                    x += run;
                }
            }
        }
    }
}
