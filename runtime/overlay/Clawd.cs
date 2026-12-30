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
// The Windows music feature (AppHelpers.cs) adds two poses to the crab:
//
//   card     both claws extend up to CardClawRow so the card rests on them; the right-hand add-on is hidden while they are occupied
//   singing  the left claw holds a mic beside the mouth. The face turns and the chin rises or dips as the mouth changes shapes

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
            public bool Card;        // both claws reach up to hold the card
            public bool Mic;         // the left claw holds a mic
            public bool HasMouth;
            public int HeadTurn, Chin, Mouth; // music card: the face moves independently of the body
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
                // The Windows music poses can hold the card or sing into a mic.
                p.Card = o.Card;
                p.Mic = o.Mic;
                p.HasMouth = o.Mouth >= 0;
                p.Mouth = o.Mouth;
                p.HeadTurn = Math.Max(-2, Math.Min(2, o.HeadTurn));
                p.Chin = Math.Max(-1, Math.Min(1, o.Chin));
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

        /// <summary>
        /// What tells the picture at `t` from another of the same look: while it stays the same nothing needs drawing again.
        /// Null when it changes all the time (eating, or the moving mark of what Claude is doing).
        /// </summary>
        public static string PoseKey(Look look, string phase, bool listening, double t)
        {
            if (look.Meal != null || !listening && !look.Reduced && (phase == "sending" || phase == "thinking" || phase == "working")) return null;
            var p = PoseFor(look, phase, listening, t);
            return p.Eyes + "|" + p.Arms + "|" + p.Feet + "|" + p.Hop + p.Lift + "," + p.Lean + p.Squash + p.CutRow + p.Card + p.Mic + p.HasMouth
                + p.HeadTurn + "," + p.Chin + "," + p.Mouth;
        }

        /// <summary>
        /// The crab in the air or carrying its cushion, in cells from the middle of its feet: the same parts as standing still, but
        /// its arms, legs and eyes may be anywhere between two cells. `l` draws one colour as one shape, so nothing gapes when it leans.
        /// </summary>
        internal static void DrawInFlight(Graphics g, BoxLayer l, Look look, SeatModel m, Vec gaze)
        {
            const double top = -15;
            Color body = Ui.Skin(look.Skin);
            double t = m.Time;
            bool toting = m.Trip != Trip.None, kick = m.Flight == Flight.Held || m.Flight == Flight.Fall;
            bool stepLeft = (int)(t / 0.16) % 2 == 0;
            for (int i = 0; i < 4; i++)
            {
                double up = m.Striding ? ((i < 2) == stepLeft ? 1.2 : 0) : kick ? 0.8 * Math.Sin(t * 17 + i * 1.9) : 0;
                l.Box(body, Legs[i] - 12, top + 11.5, 2, 3.5 - up);
            }
            double leftArm = top + 6 - 4.6 * m.ArmL.Value, rightArm = top + 6 - 4.6 * m.ArmR.Value;
            if (toting && m.Trip == Trip.Go)
            {
                // Both claws up under the cushion.
                double claws = top + CardClawRow(look);
                l.Box(body, -12, claws, 3, 2.2);
                l.Box(body, 9, claws, 3, 2.2);
                l.Box(body, -11, claws + 2, 2.2, top + 5 - claws - 2);
                l.Box(body, 8.8, claws + 2, 2.2, top + 5 - claws - 2);
                leftArm = rightArm = top + 2;
            }
            l.Box(body, -12, leftArm, 3.4, 3);
            l.Box(body, 8.6, rightArm, 3.4, 3);
            l.Box(body, -9, top, 18, 12);

            bool goggles = m.Gear == Gear.Wing;
            if (goggles) SeatArt.Goggles(l);
            bool happy = m.Gear == Gear.Chute && m.Flight == Flight.Fly || m.Gear == Gear.Hop || m.Trip == Trip.Put;
            bool wide = !toting && (m.Flight == Flight.Fall || m.Flight == Flight.Open || m.Flight == Flight.Held && m.Go.Len > 260 * m.K);
            double lx = gaze.X * 0.9, ly = gaze.Y * 0.7;
            if (toting) { lx = Math.Max(-0.9, Math.Min(0.9, m.Lean.Value * 0.3)); ly = m.Trip == Trip.Lift ? -0.8 : 0; }
            foreach (double x in new[] { -6.0, 5.0 })
            {
                if (goggles) l.Box(EyeColor, x + lx * 0.6, top + 3.6, 1, 1.8);
                else if (happy)
                {
                    l.Box(EyeColor, x - 1.2, top + 4, 1.35, 1.5);
                    l.Box(EyeColor, x - 0.1, top + 3.1, 1.2, 1.4);
                    l.Box(EyeColor, x + 0.85, top + 4, 1.35, 1.5);
                }
                else if (wide) l.Box(EyeColor, x - 0.4 + lx, top + 2.4 + ly, 1.8, 4);
                else l.Box(EyeColor, x + lx, top + 3 + ly, 1, 3);
            }
            if (wide) l.Box(EyeColor, -1, top + 7.6, 2, 1.6);

            if (look.WearsAddons)
                foreach (var slot in WearOrder)
                {
                    Addon a = null;
                    foreach (var w in look.Worn) if (w.Slot == slot) { a = w; break; }
                    if (a == null) continue;
                    if (slot == "feet") { foreach (var x in Legs) ArtInFlight(l, a, x - 12 + a.AtX, -3 + a.AtY); }
                    // The goggles take the place of glasses, and full claws of what the right one holds.
                    else if (slot == "eyes" && goggles || slot == "hand" && toting) continue;
                    else if (slot == "hand") ArtInFlight(l, a, 9 + a.AtX, rightArm + a.AtY);
                    else ArtInFlight(l, a, a.AtX - 12, top + a.AtY);
                }
            l.Flush();
        }

        static void ArtInFlight(BoxLayer l, Addon a, double col, double row)
        {
            // One colour at a time, each box a little larger than its cell, so that no line shows between two.
            foreach (var colour in a.Palette)
                for (int y = 0; y < a.Art.Length; y++)
                {
                    string line = a.Art[y];
                    for (int x = 0; x < line.Length;)
                    {
                        int run = 1;
                        while (x + run < line.Length && line[x + run] == line[x]) run++;
                        if (line[x] == colour.Key && line[x] != '.') l.Box(colour.Value, col + x, row + y, run + 0.06, 1.06);
                        x += run;
                    }
                }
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

                if ((eating || !pose.NoShadow) && !look.NoShadow) g.FillRectangle(shade, ox + 4 * u, oy + 15 * u, 16 * u, u);

                // At the widest turn, a stepped corner and a narrow shaded side give the face depth.
                int turn = pose.HeadTurn;
                bool fullTurn = Math.Abs(turn) == 2;
                if (fullTurn)
                {
                    cells(fill, turn > 0 ? 4 : 3, dy, 17, 3);
                    cells(fill, 3, 3 + dy, 18, 9 - dy);
                    using (var side = new SolidBrush(Ui.Darken(body, 0.15f)))
                    {
                        cells(side, turn > 0 ? 4 : 19, 1 + dy, 1, 2);
                        cells(side, turn > 0 ? 3 : 20, 3 + dy, 1, 3);
                    }
                }
                else cells(fill, 3, dy, 18, 12 - dy);

                // The eye toward the turn foreshortens; the eyes and mouth rise and dip together.
                int faceRow = dy - pose.Chin;
                int shift = pose.Eyes == "left" ? -1 : pose.Eyes == "right" ? 1 : 0;
                int leftEye = 6 + turn + (turn != 0 ? 1 : 0);
                int rightEye = 17 + turn - (turn != 0 ? 1 : 0);
                bool leftFar = turn == -2;
                bool rightFar = turn == 2;
                switch (pose.Eyes)
                {
                    case "closed":
                        cells(ink, leftEye - (leftFar ? 0 : 1), 4 + faceRow, leftFar ? 2 : 3, 1);
                        cells(ink, rightEye - 1, 4 + faceRow, rightFar ? 2 : 3, 1);
                        break;
                    case "wink":
                        cells(ink, leftEye, 3 + faceRow, 1, 3);
                        cells(ink, rightEye - 1, 4 + faceRow, 3, 1);
                        break;
                    case "happy":
                        // Smiling eyes: a small roof each.
                        foreach (int eye in new[] { leftEye, rightEye })
                        {
                            cells(ink, eye - 1, 4 + faceRow, 1, 1);
                            cells(ink, eye, 3 + faceRow, 1, 1);
                            cells(ink, eye + 1, 4 + faceRow, 1, 1);
                        }
                        break;
                    default:
                        cells(ink, leftEye + shift, (leftFar ? 4 : 3) + faceRow, 1, leftFar ? 2 : 3);
                        cells(ink, rightEye + shift, (rightFar ? 4 : 3) + faceRow, 1, rightFar ? 2 : 3);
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

                if (pose.HasMouth)
                {
                    int mouthCol = 11 + turn, mouthRow = 8 + faceRow;
                    switch (pose.Mouth)
                    {
                        case 0: cells(ink, mouthCol, mouthRow, 2, 1); break;
                        case 1: cells(ink, mouthCol + 1, mouthRow, 1, 2); break;
                        case 2: cells(ink, mouthCol, mouthRow, 2, 2); break;
                        case 3:
                            cells(ink, mouthCol, mouthRow, 3, 2);
                            cells(ink, mouthCol + 1, mouthRow + 2, 2, 1);
                            break;
                    }
                }

                // Both claws hold the card at the same height. During the song only the mic claw is raised.
                int leftArm = pose.Card || pose.Arms == "up" ? 2 : pose.Mic ? 5 : 6;
                int rightArm = pose.Card || pose.Arms == "up" || pose.Arms == "one-up" ? 2 : 6;
                cells(fill, 0, leftArm + dy, 3, 3);
                cells(fill, 21, rightArm + dy, 3, 3);
                if (pose.Card)
                {
                    int top = CardClawRow(look) + pose.Lift;
                    cells(fill, 0, top, 3, 2);
                    cells(fill, 21, top, 3, 2);
                    cells(fill, 1, top + 2, 2, -top);
                    cells(fill, 21, top + 2, 2, -top);
                }

                // The mic in the left claw: a light 2 x 2 head by the mouth, a dark 1 x 3 handle under it, and the forearm and claw
                // that hold it (a shade of the body, so they show over it).
                if (pose.Mic)
                {
                    using (var arm = new SolidBrush(Ui.Darken(body, 0.24f)))
                    using (var stick = new SolidBrush(MicStick))
                    using (var mesh = new SolidBrush(MicMesh))
                    using (var shine = new SolidBrush(MicShine))
                    {
                        int micCol = 8 + turn;
                        int micRow = 6 + faceRow;
                        cells(arm, 3, 7 + dy - Math.Max(0, pose.Chin), micCol - 2, 2);
                        cells(stick, micCol, micRow + 2, 1, 3);
                        cells(shine, micCol, micRow, 2, 2);
                        cells(mesh, micCol + 1, micRow + 1, 1, 1);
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
                            case "head":
                            case "eyes":
                                Art(g, a, ox, oy - lift, u, a.AtX + turn, faceRow + a.AtY);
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
