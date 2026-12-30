// The move player: what Mini does when nothing is happening, and how it gets out of the way the moment something is.
//
// Each tick the owner says what is going on (PlayContext) and the player obeys the order of who wins:
//
//   Blocked   listening, a question waiting, computer control, an error, a pointed spot: nothing plays, Mini is home
//             in the standard pose
//   Claude    thinking, working, done: Mini is home; the bot's own clip for that state plays on the spot, or the
//             standard pose
//   Reaction  something the PC reported (fed through PlayReaction)
//   Idle      a habit picked at random among those switched on, as often as "How often" says
//
// While the crab holds the music card (PlayContext.Hold) none of these starts: a walk that is on its way ends (the crab then stands
// on a surface, never in the air), the steps after it and the timers wait, and a window it stands on still carries it. A held pose of the edge (sit, hang, peek, nap)
// is not interrupted: the card waits for it (EdgePose). Something higher than a habit (above) still sends it home, as ever.
//
// Something higher starting stops what plays and the bot jumps home (no walk). Nothing runs at all with reduced
// motion, Play around off, a full-screen window in front, the session locked, a drag on the bot, or in the first 60 s;
// idle habits only pause while the prompt panel is open or the battery is low (a reaction then plays at home).
//
// On the desktop Mini has a cushion (Mover, AppSeat.cs), and home is where the cushion is:
//
//   a walk to the taskbar or a window's top is a trip: it takes the cushion, and that place is home from then on; a `home` step
//   does nothing there. A walk to the pointer or the screen's edge is an errand: the cushion stays, and `home` flies back to it.
//   What is higher in the order never sends it anywhere: a trip under way is finished quickly.
//   In every tier the cushion rides the window it stands on, falls to the taskbar when that goes, and is taken back to the place
//   the person chose when it has been in the way for 2 s (Ground).
//
// Without a Mover (the preview in Customize) it walks by itself and home stays where it is, as described above.
//
// A move cannot do anything. The player only says where the bot's own window goes (Location, or through its Mover), which pose it holds
// (Pose) and what its bubble says (Saying). It reads the windows' rectangles through its stage, and the pointer's
// place; it has no way to the keyboard, the mouse buttons, files, programs, the screen's pixels or Claude.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MiniBot
{
    public enum Tier { Blocked, Claude, Reaction, Idle, None }

    /// <summary>What is going on, as the owner of the player sees it this tick.</summary>
    public class PlayContext
    {
        public Tier Wanted = Tier.Idle;
        public string ClaudeTrigger;   // thinking, working or done, while Wanted is Claude
        public bool PanelOpen, Dragging, Reduced, PlayOn = true, Locked, FullScreen, LowBattery, IsClawd = true;
        /// <summary>The crab holds the music card: it stands where it is (a walk and the timers wait), and nothing of its own starts.</summary>
        public bool Hold;
        /// <summary>It dozes, with nobody at the PC: no habit starts.</summary>
        public bool Asleep;
        public string Often = "sometimes";
    }

    /// <summary>Moves Mini's cushion, and Mini with or without it. Points are the top left of MovePlayer.Bot at the place.</summary>
    public interface IMover
    {
        /// <summary>A trip with the cushion: that place is home from now on.</summary>
        void Take(Point to);
        /// <summary>Goes there without the cushion, until Return.</summary>
        void Errand(Point to);
        void Return();
        /// <summary>What the cushion stood on is gone: it falls there, with Mini on it.</summary>
        void Drop(Point to);
        /// <summary>The window the cushion stands on moved, so that it stands there now.</summary>
        void Ride(Point to);
        /// <summary>The trip under way is finished quickly.</summary>
        void Hurry();
        /// <summary>The cushion is taken back to the place the person chose.</summary>
        void GoToChosen();
        /// <summary>What was asked last is not finished.</summary>
        bool Busy { get; }
        /// <summary>Mini took the cushion to where it is; the person did not put it there.</summary>
        bool Guest { get; }
    }

    public class MovePlayer
    {
        /// <summary>What moves the cushion, or null where there is none.</summary>
        public IMover Mover;
        readonly IStage stage;
        readonly Random random = new Random();

        /// <summary>The bot's window measured down to its feet (its width, and its top to the line it stands on).</summary>
        public Size Bot = new Size(128, 96);
        /// <summary>Screen pixels in one cell of the bot's art: walks, falls and held poses are measured in it.</summary>
        public int Cell = 4;
        /// <summary>When the bot started: nothing plays for its first 60 s. The preview in Customize leaves it out.</summary>
        public bool WaitAtStart = true;

        /// <summary>The window Mini stood on closed, was minimized or maximized: raised once, when it has fallen to the taskbar.</summary>
        public event Action<string> WindowGone;

        // What plays.
        MoveDef move;
        Tier tier = Tier.None;
        List<Step> steps;
        int index;
        bool stepBegun;
        DateTime stepEnds;
        int? reading;        // the number that fired a reaction, or null: a say holding {n} is then left out
        bool didSomething;   // a step of the habit was really done (not skipped)
        int emptyPicks;      // idle habits in a row that did nothing
        PlayContext context = new PlayContext();

        // A clip on the spot.
        Clip clip;
        int clipStep, clipRound, clipTimes;
        bool clipLoops;
        DateTime clipNext;

        // Where it is: null is home. `on` is the window under its feet, `kind` what it stands on.
        Point? at;
        IntPtr on = IntPtr.Zero;
        string kind = "home";
        int drop;   // cells below the edge, for a held pose
        bool edgePeek;   // looking in from the screen's edge (a pose of its own, with no `Held` name)

        // Walking and falling.
        bool walking;
        Point walkFrom, walkTo;
        DateTime walkStart;
        double walkMs;
        IntPtr walkOn;
        string walkKind;
        int lastWay;
        DateTime recheckAt = DateTime.MinValue;   // when a held pose is next checked against what to keep clear
        bool falling;
        Point fallFrom;
        int fallTo;
        DateTime fallStart;

        // With a Mover.
        bool errand;                               // out without the cushion (its way there and back included)
        DateTime inWaySince = DateTime.MinValue, lookAgainAt = DateTime.MinValue;

        PoseOverride pose;
        PoseOverride shelved;   // the pose a move was in when the music card took over, put back when it lets go
        string saying;
        DateTime sayUntil;

        // When.
        DateTime born = DateTime.MinValue;
        DateTime nextIdle = DateTime.MinValue;
        string often;
        string claudeTrigger;
        MoveDef waiting;   // a reaction that could not play yet: the latest, kept 10 minutes
        int? waitingReading;
        DateTime waitingSince;
        DateTime lastNow = DateTime.UtcNow;

        // The preview in Customize: one move, played again and again.
        MoveDef preview;
        int? previewReading;
        DateTime previewAgain = DateTime.MinValue;

        public MovePlayer(IStage stage) { this.stage = stage; }

        /// <summary>Anywhere but home (on its way out or back included).</summary>
        public bool IsAway { get { return at.HasValue || walking || falling || errand; } }

        /// <summary>Out without its cushion.</summary>
        public bool OnErrand { get { return errand; } }

        /// <summary>A move is playing.</summary>
        public bool Playing { get { return move != null; } }

        /// <summary>The person put the cushion somewhere, or it was taken back to where they had: it stands on no window.</summary>
        public void SeatMoved()
        {
            on = IntPtr.Zero;
            kind = "home";
            falling = false;
            inWaySince = DateTime.MinValue;
        }

        /// <summary>The pose to draw, or null for the standard pose of the state.</summary>
        public PoseOverride Pose { get { return pose; } }

        /// <summary>It is falling (its window went): nothing is held while it does.</summary>
        public bool Falling { get { return falling; } }

        /// <summary>A pose of the edge is held (sit, hang, peek, nap, or looking in from the screen's edge): the music card waits until it ends.</summary>
        public bool EdgePose
        {
            get
            {
                if (pose == null) return false;
                return pose.Held == "sit" || pose.Held == "hang" || pose.Held == "peek" || pose.Held == "nap" || edgePeek;
            }
        }

        /// <summary>Where the bot's window should be, or null for home.</summary>
        public Point? Location
        {
            get
            {
                if (!at.HasValue) return null;
                return drop > 0 ? new Point(at.Value.X, at.Value.Y + drop * Cell) : at;
            }
        }

        /// <summary>The bubble's words, or null.</summary>
        public string Saying { get { return saying; } }

        /// <summary>A reaction is playing now.</summary>
        public bool Reacting { get { return tier == Tier.Reaction; } }

        /// <summary>
        /// Whether a reaction handed in now would start at once: nothing higher is going on (in `c`), no reaction plays,
        /// none is waiting, Mini is not falling and nothing stops moves. It changes nothing.
        /// </summary>
        public bool CanTakeReaction(PlayContext c, DateTime now)
        {
            if (c == null || preview != null || waiting != null || falling || tier == Tier.Reaction || c.Hold) return false;
            return !Quiet(c, now) && c.Wanted != Tier.Claude;
        }

        /// <summary>Plays a reaction to something on the PC as soon as Mini is free; `reading` is the number that fired it, or null for none.</summary>
        public void PlayReaction(MoveDef reaction, int? reading)
        {
            if (reaction == null) return;
            waiting = reaction;
            waitingReading = reading;
            waitingSince = lastNow;
        }

        /// <summary>Plays one move, and again after a moment, for as long as nothing else is asked (the preview in Customize).</summary>
        public void Preview(MoveDef shown) { Preview(shown, null); }

        /// <summary>The same, with the reading its `say` steps show for {n} (the PC's real one), or null to leave those out.</summary>
        public void Preview(MoveDef shown, int? value)
        {
            Stop();
            preview = shown;
            previewReading = value;
            previewAgain = DateTime.MinValue;
        }

        /// <summary>Whatever plays stops, and the bot is home in the standard pose at once (with a Mover: on its way there).</summary>
        public void GoHomeNow()
        {
            preview = null;
            Stop();
            nextIdle = DateTime.MinValue;
        }

        // ---- each tick ----

        public void Tick(DateTime now, PlayContext c, List<MoveDef> moves)
        {
            var before = lastNow;
            lastNow = now;
            context = c ?? new PlayContext();
            c = context;
            if (born == DateTime.MinValue) born = now;
            if (waiting != null && (now - waitingSince).TotalMinutes > 10) waiting = null;

            if (Mover != null && preview == null)
            {
                Ground(now, c);
                if (falling) return;
            }

            if (preview != null)
            {
                if (move == null && !walking && !falling && now >= previewAgain)
                    Begin(preview, preview.Trigger == "thinking" || preview.Trigger == "working" || preview.Trigger == "done" ? Tier.Claude : Tier.Idle, previewReading, now);
                Run(now);
                if (move == null && previewAgain <= now && !walking && !falling) previewAgain = now.AddMilliseconds(1200);
                return;
            }

            if (Quiet(c, now))
            {
                if (move != null || IsAway || pose != null || saying != null) Stop();
                claudeTrigger = null;
                // When things are free again the next idle habit waits a whole span (not the moment a card is answered).
                nextIdle = DateTime.MinValue;
                return;
            }

            if (c.Wanted == Tier.Claude)
            {
                string trigger = c.ClaudeTrigger ?? "";
                if (tier != Tier.Claude || claudeTrigger != trigger)
                {
                    Stop();
                    tier = Tier.Claude;
                    claudeTrigger = trigger;
                    var own = (moves ?? new List<MoveDef>()).FirstOrDefault(m => m.On && m.Trigger == trigger && m.Steps.Count == 1 && m.Steps[0].Do == "play");
                    if (own != null)
                    {
                        move = own;
                        steps = own.Steps;
                        index = 0;
                        StartClip(own, own.Steps[0], trigger != "done");
                    }
                }
                if (clip != null && !AdvanceClip(now)) { clip = null; pose = null; }
                return;
            }
            // Claude finished: the next idle habit waits a whole span, not the moment the turn ends.
            if (tier == Tier.Claude) { Stop(); claudeTrigger = null; nextIdle = DateTime.MinValue; }

            // The crab holds the music card: it stays where it is, and what it was doing waits.
            if (c.Hold) { Stand(now, now - before); return; }
            if (shelved != null)
            {
                if (pose == null && move != null) pose = shelved;
                shelved = null;
            }

            bool pauseIdle = c.PanelOpen || c.LowBattery || c.Asleep;
            if (waiting != null && tier != Tier.Reaction && !falling)
            {
                var next = waiting;
                waiting = null;
                Stop();
                Begin(next, Tier.Reaction, waitingReading, now);
            }
            if (tier == Tier.Idle && pauseIdle && !c.Asleep) { Stop(); nextIdle = DateTime.MinValue; }
            if (tier == Tier.Reaction && pauseIdle && IsAway && !falling) SnapHome(now);
            if (move == null && !walking && !falling)
            {
                if (pauseIdle) nextIdle = DateTime.MinValue;
                else
                {
                    if (often != c.Often) { often = c.Often; nextIdle = DateTime.MinValue; }
                    if (nextIdle == DateTime.MinValue) nextIdle = now + Span(often);
                    else if (now >= nextIdle)
                    {
                        nextIdle = DateTime.MinValue;
                        var idle = (moves ?? new List<MoveDef>()).Where(m => m.On && m.Trigger == "idle" && m.Steps.Count > 0).ToList();
                        if (idle.Count > 0) Begin(idle[random.Next(idle.Count)], Tier.Idle, null, now);
                    }
                }
            }
            Run(now);
        }

        /// <summary>
        /// One tick of holding the music card: a walk that is on its way goes on to its end (the card follows the crab every frame; the
        /// crab then stands on a surface, not in the air), the steps after it and every wait and clip stand still, a window it stands on
        /// still carries it, and no habit or reaction starts. A bubble runs out at its own time. It is not sent home. The pose a move
        /// was in (a wave, a clip's frame) is put away meanwhile, so it cannot show frozen when the card does not draw the crab's pose.
        /// </summary>
        void Stand(DateTime now, TimeSpan waited)
        {
            if (waited < TimeSpan.Zero) waited = TimeSpan.Zero;
            nextIdle = DateTime.MinValue;   // a whole span passes after the card before the next habit, as after a card is answered
            if (falling) { Fall(now); return; }
            if (saying != null && now >= sayUntil) saying = null;
            if (walking) { Walk(now); return; }
            // A walk that ended early leaves the crab "in the air": it falls to the taskbar rather than hovering with the card.
            if (kind == "air") { StartFall(now); return; }
            if (!Carry(now)) return;
            if (pose != null && !EdgePose) { shelved = pose; pose = null; }
            if (move == null) return;
            stepEnds = stepEnds + waited;
            if (clipNext != DateTime.MinValue) clipNext = clipNext + waited;
            if (recheckAt != DateTime.MinValue) recheckAt = recheckAt + waited;
            if (waiting != null) waitingSince = waitingSince + waited;
        }

        /// <summary>Nothing plays at all: something higher blocks it, the person said so, or the bot has only just started.</summary>
        bool Quiet(PlayContext c, DateTime now)
        {
            bool settling = WaitAtStart && (born == DateTime.MinValue || (now - born).TotalSeconds < 60);
            return c.Wanted == Tier.Blocked || c.Wanted == Tier.None || c.Reduced || !c.PlayOn || c.Locked || c.FullScreen
                || c.Dragging || settling;
        }

        /// <summary>How long until the next idle habit: rarely every 6-10 minutes, sometimes 2-4, often 40-90 s.</summary>
        TimeSpan Span(string how)
        {
            switch (how)
            {
                case "rarely": return TimeSpan.FromSeconds(360 + random.Next(241));
                case "often": return TimeSpan.FromSeconds(40 + random.Next(51));
                default: return TimeSpan.FromSeconds(120 + random.Next(121));
            }
        }

        /// <summary>Ends everything at once: home, the standard pose, no bubble.</summary>
        void Stop()
        {
            if (tier == Tier.Idle || tier == Tier.Reaction) nextIdle = DateTime.MinValue;
            move = null;
            steps = null;
            tier = Tier.None;
            clip = null;
            shelved = null;
            if (Mover == null)
            {
                falling = false;
                on = IntPtr.Zero;
                kind = "home";
            }
            else if (errand) Mover.Return();
            else if (walking) Mover.Hurry();   // it is home where it puts the cushion down
            errand = false;
            walking = false;
            at = null;
            drop = 0;
            pose = null;
            edgePeek = false;
            saying = null;
        }

        void Begin(MoveDef m, Tier t, int? value, DateTime now)
        {
            move = m;
            tier = t;
            steps = new List<Step>(m.Steps);
            index = 0;
            stepBegun = false;
            reading = value;
            didSomething = false;
        }

        Point Here { get { return at.HasValue ? at.Value : stage.Home; } }

        void Run(DateTime now)
        {
            if (saying != null && now >= sayUntil) saying = null;
            if (falling) { Fall(now); return; }
            if (!Carry(now)) return;
            if (move == null) return;
            // Still on its way back from something else: the next step waits until it sits.
            if (Mover != null && !walking && Mover.Busy) return;

            for (int guard = 0; guard < 32; guard++)
            {
                if (steps == null) return;
                if (index >= steps.Count)
                {
                    // The end of a habit walks home.
                    if (at.HasValue && !walking && tier != Tier.Claude)
                    {
                        steps.Add(new Step { Do = "home" });
                        continue;
                    }
                    Finish();
                    return;
                }
                var step = steps[index];
                if (!stepBegun)
                {
                    stepBegun = true;
                    if (!BeginStep(step, now)) { Next(); continue; }
                    if (step.Do != "home") didSomething = true;
                }
                if (!StepGoesOn(step, now)) { Next(); continue; }
                return;
            }
        }

        /// <summary>
        /// Standing on a window: it carries Mini when it moves, and drops it when it goes. False when it fell or was sent home
        /// (there is nothing more to do this tick).
        /// </summary>
        bool Carry(DateTime now)
        {
            if (Mover != null) return true;   // Ground has seen to it
            if (kind == "window" && on != IntPtr.Zero && at.HasValue && !walking)
            {
                if (!stage.StillThere(on)) { StartFall(now); return false; }
                var moved = stage.Follow(on, at.Value);
                if (moved.HasValue && moved.Value != at.Value)
                {
                    // Carried somewhere it must not be (the strip of the access badge, off the work area, onto another
                    // screen): it does not go there, but falls from where it was to the taskbar, or, when that is not
                    // below it, is home at once.
                    bool canFall;
                    if (!stage.StillClear(new Rectangle(moved.Value.X, moved.Value.Y + drop * Cell, Bot.Width, Bot.Height), on, true, out canFall))
                    {
                        if (canFall) StartFall(now); else Stop();
                        return false;
                    }
                    at = moved;
                }
            }
            return true;
        }

        /// <summary>
        /// What the cushion stands on, looked after in every tier: it rides a window that moves, falls when the window is gone, and
        /// is taken back to where the person had it when it has been in the way for 2 s.
        /// </summary>
        void Ground(DateTime now, PlayContext c)
        {
            if (c.Dragging) return;
            if (falling)
            {
                if (Mover.Busy) return;
                falling = false;
                pose = null;
                kind = "taskbar";
                var gone = WindowGone;
                if (gone != null) gone("window-gone");
                return;
            }
            if (kind == "window" && on != IntPtr.Zero)
            {
                if (!stage.StillThere(on))
                {
                    if (!Mover.Busy || errand) StartFall(now);
                    return;
                }
                var moved = stage.Follow(on, stage.Home);
                if (moved.HasValue && moved.Value != stage.Home) Mover.Ride(moved.Value);
            }
            if (!Mover.Guest || Mover.Busy) { inWaySince = DateTime.MinValue; return; }
            if (now < lookAgainAt) return;
            lookAgainAt = now.AddMilliseconds(400);
            if (!stage.InTheWay(new Rectangle(stage.Home, Bot), kind == "window" ? on : IntPtr.Zero)) { inWaySince = DateTime.MinValue; return; }
            if (inWaySince == DateTime.MinValue) inWaySince = now;
            else if ((now - inWaySince).TotalSeconds >= 2)
            {
                Stop();
                Mover.GoToChosen();
            }
        }

        void Next()
        {
            index++;
            stepBegun = false;
            pose = null;
            shelved = null;
            edgePeek = false;
            drop = 0;
        }

        void Finish()
        {
            // An idle habit that found nowhere to go (no window top free) did nothing: another is tried soon, twice at most.
            if (tier == Tier.Idle && preview == null)
            {
                if (!didSomething && emptyPicks < 2) { emptyPicks++; nextIdle = lastNow.AddSeconds(3); }
                else emptyPicks = 0;
            }
            move = null;
            steps = null;
            tier = Tier.None;
            clip = null;
            pose = null;
            shelved = null;
            edgePeek = false;
            drop = 0;
        }

        static int Held(Step step) { return step.Ms > 0 ? step.Ms : 3000; }

        /// <summary>Starts a step; false when it cannot be done here and is skipped.</summary>
        bool BeginStep(Step step, DateTime now)
        {
            bool atHomeOnly = tier == Tier.Reaction && (context.PanelOpen || context.LowBattery);
            switch (step.Do)
            {
                case "play":
                    return StartClip(move, step, false);
                case "walk":
                case "home":
                    {
                        if (atHomeOnly) return false;
                        string place = step.Do == "home" ? "home" : step.To ?? "";
                        if (place == "home")
                        {
                            if (Mover != null ? !errand : !IsAway) return false;
                            StartWalk(stage.Home, IntPtr.Zero, "home", now);
                            return true;
                        }
                        IntPtr target;
                        var spot = stage.Find(place, Bot, out target);
                        if (!spot.HasValue && place == "window-top")
                        {
                            // No window has a top edge free (a maximized window has none): the taskbar is used, where
                            // sit and peek still work and hang is skipped.
                            place = "taskbar";
                            spot = stage.Find(place, Bot, out target);
                        }
                        if (!spot.HasValue) return false;
                        StartWalk(spot.Value, target, place == "window-top" ? "window" : place == "screen-edge" ? "edge" : place, now);
                        return true;
                    }
                case "sit":
                case "hang":
                case "peek":
                case "nap":
                case "wave":
                    {
                        int cells = 0;
                        if (!context.IsClawd)
                        {
                            // A bot that is not Clawd: sit and wave are its resting picture, nap its blink picture.
                            if (step.Do == "hang" || step.Do == "peek") return false;
                        }
                        else if (step.Do == "sit") { if (Mover == null && kind != "window" && kind != "taskbar") return false; cells = Clawd.SitDrop; }
                        else if (step.Do == "hang") { if (kind != "window" || errand) return false; cells = Clawd.HangDrop; }
                        else if (step.Do == "peek")
                        {
                            if (Mover != null ? errand : kind == "edge")
                            {
                                // At the screen's edge the screen hides half of it already: it looks in.
                                pose = new PoseOverride { Eyes = lastWay < 0 ? "right" : "left", Arms = "one-up" };
                                edgePeek = true;
                                stepEnds = now.AddMilliseconds(Held(step));
                                return true;
                            }
                            if (Mover == null && kind != "window" && kind != "taskbar") return false;
                            cells = Clawd.PeekDrop;
                        }
                        // On its cushion it sits, and looks out from behind it: only hanging goes below the edge.
                        if (Mover != null && step.Do != "hang") cells = 0;
                        if (cells > 0)
                        {
                            var p = Here;
                            if (!stage.Clear(new Rectangle(p.X, p.Y + cells * Cell, Bot.Width, Bot.Height), on)) return false;
                        }
                        drop = cells;
                        pose = new PoseOverride { Held = step.Do };
                        stepEnds = now.AddMilliseconds(Held(step));
                        recheckAt = now.AddMilliseconds(300);   // the first look again comes after it is drawn, not in this Run
                        return true;
                    }
                case "look-at-cursor":
                    pose = new PoseOverride();
                    stepEnds = now.AddMilliseconds(Held(step));
                    return true;
                case "say":
                    {
                        string text = step.Text ?? "";
                        // A number is shown only when the PC gave one: never a made-up 0.
                        if (text.Contains("{n}"))
                        {
                            if (!reading.HasValue) return false;
                            text = text.Replace("{n}", reading.Value.ToString());
                        }
                        text = text.Trim();
                        if (text.Length == 0) return false;
                        saying = text.Length > 60 ? text.Substring(0, 60) : text;
                        sayUntil = now.AddSeconds(4);
                        didSomething = true;
                        return false;   // the next steps go on while it shows
                    }
                case "wait":
                    stepEnds = now.AddMilliseconds(Math.Max(100, step.Ms));
                    return true;
            }
            return false;
        }

        /// <summary>Moves a step on; false when it is over.</summary>
        bool StepGoesOn(Step step, DateTime now)
        {
            switch (step.Do)
            {
                case "play":
                    if (AdvanceClip(now)) return true;
                    clip = null;
                    return false;
                case "walk":
                case "home":
                    return Walk(now);
                case "look-at-cursor":
                    {
                        int middle = Here.X + Bot.Width / 2, x = stage.Pointer.X;
                        pose = new PoseOverride { Eyes = x < middle - 3 * Cell ? "left" : x > middle + 3 * Cell ? "right" : "open" };
                        return now < stepEnds;
                    }
                default:
                    if (now >= stepEnds) return false;
                    // A held pose away from home is looked at again every 300 ms: the place the person types (or a
                    // window in front) arriving under it ends it.
                    if ((at.HasValue || Mover != null && drop > 0) && pose != null && pose.Held != null && now >= recheckAt)
                    {
                        recheckAt = now.AddMilliseconds(300);
                        bool canFall;
                        // Not the work area: the pose has not moved since it began, and may rightly hang below the taskbar's
                        // edge (sit, peek) or stand half off the screen's edge.
                        var held = new Point(Here.X, Here.Y + drop * Cell);
                        if (!stage.StillClear(new Rectangle(held, Bot), on, false, out canFall)) return false;
                    }
                    return true;
            }
        }

        // ---- clips ----

        bool StartClip(MoveDef m, Step step, bool loop)
        {
            Clip c = null;
            if (step.Clip == "own") c = m != null ? m.Own : null;
            else if (step.Clip != null) Wardrobe.Clips.TryGetValue(step.Clip, out c);
            if (c == null) return false;
            bool pictures = !context.IsClawd && c.Pictures.Count > 0;
            if (!pictures && c.Steps.Count == 0) return false;   // pictures of another bot's grid: nothing to show here
            clip = c;
            clipStep = 0;
            clipRound = 0;
            clipTimes = Math.Max(1, Math.Min(10, step.Times));
            clipLoops = loop;
            clipNext = DateTime.MinValue;
            return true;
        }

        /// <summary>Shows the clip's step for now; false when it has played its times.</summary>
        bool AdvanceClip(DateTime now)
        {
            if (clip == null) return false;
            bool pictures = !context.IsClawd && clip.Pictures.Count > 0;
            int count = pictures ? clip.Pictures.Count : clip.Steps.Count;
            if (clipNext == DateTime.MinValue)
            {
                clipStep = 0;
                clipNext = now.AddMilliseconds(ShowClipStep(pictures));
                return true;
            }
            // After a long pause (the PC slept) it carries on from here rather than catching up.
            if ((now - clipNext).TotalSeconds > 2) clipNext = now;
            while (now >= clipNext)
            {
                clipStep++;
                if (clipStep >= count)
                {
                    clipStep = 0;
                    clipRound++;
                    if (!clipLoops && clipRound >= clipTimes) return false;
                }
                clipNext = clipNext.AddMilliseconds(ShowClipStep(pictures));
            }
            return true;
        }

        /// <summary>Puts the clip's current step on the bot, and says how long it stays.</summary>
        int ShowClipStep(bool pictures)
        {
            int ms;
            if (pictures)
            {
                var picture = clip.Pictures[clipStep];
                pose = new PoseOverride { Picture = picture.Key };
                ms = picture.Value;
            }
            else
            {
                var s = clip.Steps[clipStep];
                pose = new PoseOverride { Eyes = s.Eyes, Arms = s.Arms, Feet = s.Feet, Lift = s.Lift, Lean = s.Lean };
                ms = s.Ms;
            }
            return Math.Max(60, Math.Min(2000, ms));
        }

        /// <summary>The prompt panel opened (or the battery ran low) during a reaction away from home: it goes on at home.</summary>
        void SnapHome(DateTime now)
        {
            if (Mover != null)
            {
                if (errand) Mover.Return(); else if (walking) Mover.Hurry();
                errand = false;
            }
            else
            {
                on = IntPtr.Zero;
                kind = "home";
            }
            walking = false;
            at = null;
            drop = 0;
            if (pose != null && (pose.Held == "sit" || pose.Held == "hang" || pose.Held == "peek")) { pose = null; edgePeek = false; stepEnds = now; }
        }

        // ---- walking and falling ----

        void StartWalk(Point to, IntPtr target, string toKind, DateTime now)
        {
            if (Mover != null) { StartTrip(to, target, toKind, now); return; }
            walkFrom = Here;
            walkTo = to;
            walkOn = target;
            walkKind = toKind;
            walkStart = now;
            double distance = Math.Sqrt(Math.Pow(to.X - walkFrom.X, 2) + Math.Pow(to.Y - walkFrom.Y, 2));
            // About 40 cells a second, never under a third of a second, and never more than 6 s for a long way.
            walkMs = Math.Max(350, Math.Min(6000, distance * 1000.0 / Math.Max(40, 40 * Cell)));
            walking = true;
            at = walkFrom;
            on = IntPtr.Zero;
            kind = "air";
            drop = 0;
        }

        /// <summary>The same with a cushion: taken along to the taskbar and to a window, left behind for anything else and once an errand has begun.</summary>
        void StartTrip(Point to, IntPtr target, string toKind, DateTime now)
        {
            walkFrom = Here;
            walkTo = to;
            walkKind = toKind;
            walkStart = now;
            walking = true;
            if (toKind == "home") { Mover.Return(); return; }
            if (errand || toKind != "window" && toKind != "taskbar")
            {
                errand = true;
                at = to;
                Mover.Errand(to);
                return;
            }
            on = target;
            kind = toKind;
            Mover.Take(to);
        }

        bool Trip()
        {
            int way = walkTo.X > walkFrom.X ? 1 : walkTo.X < walkFrom.X ? -1 : 0;
            lastWay = way;
            if (Mover.Busy)
            {
                pose = new PoseOverride { Walking = true, Eyes = way > 0 ? "right" : way < 0 ? "left" : "open" };
                return true;
            }
            walking = false;
            pose = null;
            if (walkKind == "home") { errand = false; at = null; }
            return false;
        }

        bool Walk(DateTime now)
        {
            if (!walking) return false;
            if (Mover != null) return Trip();
            // The window it is going to moves on: the walk ends where it is now; it goes away: the walk ends here.
            if (walkOn != IntPtr.Zero)
            {
                if (!stage.StillThere(walkOn)) { walking = false; return false; }
                var moved = stage.Follow(walkOn, walkTo);
                if (moved.HasValue && moved.Value != walkTo)
                {
                    walkTo = moved.Value;
                    // The spot it was going to moved somewhere it must not be: the walk ends where it is.
                    bool canFall;
                    if (!stage.StillClear(new Rectangle(walkTo, Bot), walkOn, true, out canFall)) { walking = false; return false; }
                }
            }
            double elapsed = (now - walkStart).TotalMilliseconds;
            double f = Math.Min(1.0, elapsed / walkMs);
            double eased = f < 0.5 ? 2 * f * f : 1 - Math.Pow(-2 * f + 2, 2) / 2;
            at = new Point((int)Math.Round(walkFrom.X + (walkTo.X - walkFrom.X) * eased), (int)Math.Round(walkFrom.Y + (walkTo.Y - walkFrom.Y) * eased));
            int way = walkTo.X > walkFrom.X ? 1 : walkTo.X < walkFrom.X ? -1 : 0;
            lastWay = way;
            pose = new PoseOverride
            {
                Feet = (int)(elapsed / 160) % 2 == 0 ? "left" : "right",
                Lean = way,
                Eyes = way > 0 ? "right" : way < 0 ? "left" : "open",
                Walking = true
            };
            if (f < 1.0) return true;
            walking = false;
            pose = null;
            if (walkKind == "home") { at = null; on = IntPtr.Zero; kind = "home"; }
            else { at = walkTo; on = walkOn; kind = walkKind; }
            return false;
        }

        void StartFall(DateTime now)
        {
            if (Mover != null)
            {
                Stop();
                IntPtr nothing;
                var floor = stage.Find("floor", Bot, out nothing);
                on = IntPtr.Zero;
                kind = "taskbar";
                if (!floor.HasValue || floor.Value.Y <= stage.Home.Y) return;
                falling = true;
                pose = new PoseOverride { Arms = "up", Eyes = "closed" };
                Mover.Drop(floor.Value);
                return;
            }
            // From where it is drawn now: hanging or sitting below the edge included.
            fallFrom = Location ?? stage.Home;
            IntPtr none;
            var ground = stage.Find("taskbar", Bot, out none);
            fallTo = ground.HasValue ? ground.Value.Y : stage.Home.Y;
            fallStart = now;
            falling = true;
            walking = false;
            clip = null;
            shelved = null;
            steps = null;
            move = null;
            tier = Tier.None;
            on = IntPtr.Zero;
            kind = "air";
            drop = 0;
            pose = new PoseOverride { Arms = "up", Eyes = "closed" };
        }

        void Fall(DateTime now)
        {
            if (Mover != null) return;   // Ground sees it land
            // Straight down, quicker and quicker, from where it was to the taskbar.
            double s = (now - fallStart).TotalSeconds;
            int y = fallFrom.Y + (int)(0.5 * 420.0 * Cell * s * s);
            if (fallTo <= fallFrom.Y || y >= fallTo)
            {
                falling = false;
                at = new Point(fallFrom.X, Math.Max(fallFrom.Y, fallTo));
                kind = "taskbar";
                pose = null;
                var gone = WindowGone;
                if (gone != null) gone("window-gone");
                if (waiting != null && tier != Tier.Blocked)
                {
                    // Its reaction starts from where it landed.
                    var next = waiting;
                    waiting = null;
                    Begin(next, Tier.Reaction, waitingReading, now);
                }
                else
                {
                    Begin(new MoveDef { Id = "home", Name = "Home", Trigger = "idle", Steps = new List<Step> { new Step { Do = "home" } } }, Tier.Idle, null, now);
                    didSomething = true;   // the walk back after a fall is not a habit that found nowhere to go
                }
                return;
            }
            at = new Point(fallFrom.X, y);
        }
    }
}
