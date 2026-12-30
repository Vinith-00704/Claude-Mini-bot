// Mini's seat: joins the model of the cushion and of Mini in the air (Seat.cs) with the windows, the mouse, the saved place
// and the move player.
//
//   homeLocation   the top left of Mini's body when it sits: where the cushion is, or is on its way to
//   chosenHome     the same for the place the person chose (the only one that is saved)
//   homeIsGuest    Mini took the cushion somewhere itself: homeLocation is not chosenHome
//
// While anything moves, FrameClock runs StepSeat once per screen refresh. At rest the app's 40 ms tick does, and draws only
// what changed.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MiniBot
{
    partial class App
    {
        enum Hand { Free, OnMini, Mini, OnCushion, Cushion }   // On...: pressed, not moved yet

        SeatModel seat;
        CushionWindow cushion;
        FrameClock frames;
        Point chosenHome;
        bool homeIsGuest;
        Hand holding;
        Vec handAt, seatFrom;                      // where the button went down, and where the cushion was then
        readonly List<KeyValuePair<double, Vec>> trail = new List<KeyValuePair<double, Vec>>();
        double steppedAt;
        Vec gaze;
        Point pointerWas;
        double pointerMovedAt = -100;

        void BuildSeat()
        {
            cushion = new CushionWindow();
            bot.Owner = cushion;   // Mini always lies over its cushion
            seat = new SeatModel(SeatK(), SystemInformation.VirtualScreen, new Vec());
            frames = new FrameClock(ui, StepSeat);
        }

        void WireSeat()
        {
            bot.Pressed += delegate (Point p)
            {
                // The front of the cushion, under Mini's feet, is drawn in Mini's window.
                bool onCushion = seat.Sitting && seat.Below.Target == 0 && p.Y > seat.Feet.Y + 1;
                Press(onCushion ? Hand.OnCushion : Hand.OnMini, p);
                if (seat.Airborne) TakeMini();   // caught in the air
            };
            cushion.Pressed += delegate (Point p) { Press(Hand.OnCushion, p); };
            cushion.MenuRequested += ShowMenu;
        }

        void CleanupSeat()
        {
            if (frames != null) frames.Dispose();
            if (cushion != null && !cushion.IsDisposed) cushion.Dispose();
        }

        // ---- where things are ----

        double SeatK() { return Painter.BodyPx(look.Size) / 96.0; }

        /// <summary>Mini and its cushion together, down to the ground the cushion stands on: what a move measures its places with.</summary>
        Size FootSize()
        {
            return new Size((int)Math.Ceiling(164 * SeatK() / 2) * 2, Painter.FeetY(look) + (int)Math.Round((SeatModel.Tall - SeatModel.Pressed - SeatModel.Tucked) * SeatK()));
        }

        Point FootOf(Point home) { return new Point(home.X - (FootSize().Width - Painter.WindowSize(look).Width) / 2, home.Y); }
        Point HomeOfFoot(Point foot) { return new Point(foot.X + (FootSize().Width - Painter.WindowSize(look).Width) / 2, foot.Y); }

        /// <summary>The middle of the cushion's top for Mini's body at `home`.</summary>
        Vec SeatOf(Point home)
        {
            return new Vec(home.X + Painter.WindowSize(look).Width / 2, home.Y + Painter.FeetY(look) - (SeatModel.Pressed + SeatModel.Tucked) * SeatK());
        }

        Point HomeOf(Vec at)
        {
            return new Point((int)Math.Round(at.X) - Painter.WindowSize(look).Width / 2,
                (int)Math.Round(at.Y + (SeatModel.Pressed + SeatModel.Tucked) * SeatK()) - Painter.FeetY(look));
        }

        Rectangle AreaOf(Point home)
        {
            var foot = FootSize();
            return new Rectangle(FootOf(home), new Size(foot.Width, foot.Height + CushionWindow.Under(SeatK())));
        }

        /// <summary>Mini at home with its cushion and name, wherever it is flying now: the panel, the badges and Claude Code's window go beside this.</summary>
        Rectangle HomeBounds() { return AreaOf(homeLocation); }

        /// <summary>The nearest place to `home` where Mini, the cushion and the name are all on the screen.</summary>
        Point KeepIn(Point home, Rectangle work)
        {
            var area = AreaOf(home);
            int x = Math.Max(work.Left, Math.Min(area.X, work.Right - area.Width));
            int y = Math.Max(work.Top, Math.Min(area.Y, work.Bottom - area.Height));
            return HomeOfFoot(new Point(x, y));
        }

        /// <summary>Puts the cushion where the settings say, with Mini on it, at once.</summary>
        void PlaceBot()
        {
            var pos = Json.Obj(ActiveProfile(), "position");
            string anchor = Json.Str(pos, "anchor", "bottom-right");
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            Point home;
            if (anchor == "custom")
            {
                home = new Point(Json.Int(pos, "x"), Json.Int(pos, "y"));
                work = Screen.FromPoint(home).WorkingArea;
            }
            else
            {
                int margin = Ui.Px(24);
                var size = AreaOf(Point.Empty).Size;
                home = HomeOfFoot(new Point(
                    anchor.EndsWith("left") ? work.Left + margin : work.Right - size.Width - margin,
                    anchor.StartsWith("top") ? work.Top + margin : work.Bottom - size.Height - margin));
            }
            homeLocation = chosenHome = KeepIn(home, work);
            homeIsGuest = false;
            holding = Hand.Free;
            bot.IsDragging = false;
            if (seat.K != SeatK()) seat.Resize(SeatK());
            seat.Bounds = SystemInformation.VirtualScreen;
            seat.Place(SeatOf(homeLocation));
            if (player != null) { player.GoHomeNow(); player.SeatMoved(); }
            DrawSeat(true);
        }

        /// <summary>Mini takes the cushion back to the place the person chose.</summary>
        void GoToChosen()
        {
            if (!homeIsGuest) return;
            homeLocation = chosenHome;
            homeIsGuest = false;
            seat.Take(SeatOf(homeLocation));
            player.SeatMoved();
            frames.Run();
        }

        // ---- the hand ----

        void Press(Hand on, Point p)
        {
            if (holding != Hand.Free) return;
            holding = on;
            handAt = new Vec(p.X, p.Y);
            seatFrom = seat.Seat;
            trail.Clear();
            seat.Asleep = false;
            frames.Run();
        }

        /// <summary>Mini comes off its cushion and hangs in the hand. Whatever it was doing stops.</summary>
        void TakeMini()
        {
            walked = false;
            holding = Hand.Mini;
            bot.IsDragging = true;
            player.GoHomeNow();
            seat.Grab(handAt);
        }

        /// <summary>Follows the pointer while the button is down, and lets go when it is up (also when no word of it came).</summary>
        void FollowHand(double now)
        {
            if (holding == Hand.Free) return;
            var c = Cursor.Position;
            var p = new Vec(c.X, c.Y);
            // The button itself, not what this thread was last told: a release on the lock screen or a prompt of Windows is never told.
            int button = SystemInformation.MouseButtonsSwapped ? 2 : 1;
            if (isLocked || Native.GetAsyncKeyState(button) >= 0) { LetGo(now); return; }
            bool moved = Math.Abs(p.X - handAt.X) + Math.Abs(p.Y - handAt.Y) > Ui.Px(5);
            if (holding == Hand.OnMini && moved) TakeMini();
            else if (holding == Hand.OnCushion && moved)
            {
                holding = Hand.Cushion;
                player.GoHomeNow();
                player.SeatMoved();
                seatFrom = seat.Seat;
                seat.HoldSeat();
            }
            if (holding == Hand.Mini)
            {
                trail.Add(new KeyValuePair<double, Vec>(now, p));
                seat.Carry(p, HandSpeed(now));
            }
            else if (holding == Hand.Cushion)
            {
                double k = seat.K;
                var all = seat.Bounds;
                var to = seatFrom + (p - handAt);
                seat.Seat = seat.SeatGoal = new Vec(Math.Max(all.Left + 82 * k, Math.Min(all.Right - 82 * k, to.X)), Math.Max(all.Top + 90 * k, Math.Min(all.Bottom - 36 * k, to.Y)));
            }
        }

        void LetGo(double now)
        {
            var was = holding;
            holding = Hand.Free;
            bot.IsDragging = false;
            switch (was)
            {
                case Hand.Mini:
                    seat.Release(HandSpeed(now));
                    break;
                case Hand.Cushion:
                    seat.SeatHeld = false;
                    // Where the cushion is put is home from now on, where it can be seen and taken again.
                    var home = HomeOf(seat.Seat);
                    homeLocation = chosenHome = KeepIn(home, Screen.FromRectangle(AreaOf(home)).WorkingArea);
                    homeIsGuest = false;
                    seat.SeatGoal = SeatOf(homeLocation);
                    positionKey = "";
                    Try(delegate { st = api.Apply(Op("move", "x", homeLocation.X, "y", homeLocation.Y)); positionKey = PositionKey(); });
                    break;
                case Hand.OnMini:
                    // On an errand of its own, a click only calls it back: nothing opens.
                    if (player.OnErrand) { player.GoHomeNow(); break; }
                    if (seat.Trip != Trip.None) seat.Hurry();
                    seat.Bounce();
                    TogglePanel();
                    break;
            }
        }

        /// <summary>How fast the pointer went over the last tenth of a second.</summary>
        Vec HandSpeed(double now)
        {
            trail.RemoveAll(delegate (KeyValuePair<double, Vec> t) { return now - t.Key > 0.1; });
            if (trail.Count < 2) return new Vec();
            double span = Math.Max(0.016, trail[trail.Count - 1].Key - trail[0].Key);
            return (trail[trail.Count - 1].Value - trail[0].Value) * (1 / span);
        }

        // ---- each frame ----

        void StepSeat()
        {
            if (seat == null || bot == null || bot.IsDisposed || cushion.IsDisposed) return;
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.05, now - steppedAt);
            // Asleep, only the letters of its sleep move: ten a second are enough.
            if (dt <= 0 || seat.Asleep && holding == Hand.Free && !seat.Moving && now - steppedAt < 0.1) return;
            if (seat.Asleep && !seat.Moving) dt = Math.Min(0.15, now - steppedAt);
            steppedAt = now;
            if (!bot.Visible)
            {
                // Hidden: whatever was in the air is over.
                holding = Hand.Free;
                bot.IsDragging = false;
                if (seat.Moving) seat.Place(SeatOf(homeLocation));
                frames.Stop();
                return;
            }
            try
            {
                seat.Still = look.Reduced || animationsOff;
                seat.Overhead = Painter.OverheadOf(look);
                FollowHand(now);
                seat.Run(dt);
                var c = Cursor.Position;
                if (c != pointerWas) { pointerWas = c; pointerMovedAt = now; }
                var want = new Vec(c.X, c.Y) - (seat.At - new Vec(0, 40 * seat.K));
                double far = Math.Max(1, want.Len);
                gaze = gaze + (want * (Math.Min(1, far / (200 * seat.K)) / far) - gaze) * (1 - Math.Exp(-12 * dt));
                DrawSeat(false);
                if (frames.Running)
                {
                    // What goes with Mini moves with it, not at the next tick.
                    if (CardUp()) PlaceMusicCard(NowUtc());
                    if (player.Saying != null && bubble.Visible) bubble.Say(player.Saying, ArtBounds(), CurrentPalette());
                }
            }
            catch (Exception e) { Log(e.ToString()); }
            if (holding != Hand.Free || seat.Moving) frames.Run();
            else frames.Stop();
        }

        void DrawSeat(bool force)
        {
            if (!bot.Visible && !force) return;
            // On a window's top the name would cover its title, and on the taskbar the taskbar.
            cushion.Draw(seat, look, homeIsGuest || seat.Trip != Trip.None ? null : look.Name, bot.Opacity100, force);
            bot.Draw(seat, clock.Elapsed.TotalSeconds, gaze, force);
        }

        /// <summary>Mini is held, thrown, on a trip or an errand, or falling: no card and no song until it sits again.</summary>
        bool InTheAir() { return seat.Flight != Flight.Sit || seat.Trip != Trip.None || seat.Dropping; }

        // ---- on the cushion ----

        bool IsCrab() { return !look.IsCustom && (look.Avatar == "clawd" || look.Avatar == "custom"); }

        /// <summary>Hanging from the window's edge under the cushion, or looking out from behind it; else sitting on it.</summary>
        void PerchFor(PoseOverride pose)
        {
            string held = pose != null && IsCrab() && !player.OnErrand ? pose.Held : null;
            double cell = 4 * seat.K;
            seat.Perch(held == "hang" ? SeatModel.Tall * seat.K + Clawd.HangDrop * cell : held == "peek" ? Clawd.PeekDrop * cell : 0);
        }

        /// <summary>Nobody at the keyboard for a minute, and nothing going on: it dozes off, and stretches when someone is back.</summary>
        void NoticeRest(PlayContext c, DateTime now)
        {
            bool away = Native.SecondsSinceInput() > 60;
            bool free = c.Wanted == Tier.Idle && c.PlayOn && !c.Reduced && !c.Hold && !c.PanelOpen && !c.Locked && !c.FullScreen
                && !player.Playing && holding == Hand.Free && seat.Sitting && !seat.Dropping;
            if (seat.Asleep && !away && free)
            {
                seat.Squash.Speed += 2.6;
                seat.SinceLanding = 0.1;
            }
            seat.Asleep = away && free;
        }

        /// <summary>What it does on the cushion when no move and no song says otherwise: dozing, glad to be back, or following the pointer with its eyes.</summary>
        PoseOverride SeatPose(PlayContext c)
        {
            if (seat.Asleep) return new PoseOverride { Held = "nap", Eyes = "closed" };
            if (!IsCrab() || c.Reduced || c.Wanted != Tier.Idle || bot.Listening || bot.Meal != null || bot.Phase != "idle" || !seat.Sitting) return null;
            if (seat.Dropping) return new PoseOverride { Arms = "up" };
            if (seat.SinceLanding < 1.5) return new PoseOverride { Arms = seat.SinceLanding < 0.9 ? "up" : "down", Eyes = seat.SinceLanding < 0.1 ? "closed" : "happy" };
            if (look.Idle == "none" || clock.Elapsed.TotalSeconds - pointerMovedAt > 2) return null;
            var p = pointerWas;
            double x = p.X - seat.Feet.X, y = p.Y - seat.Feet.Y;
            if (Math.Abs(x) > 420 * seat.K || Math.Abs(y) > 420 * seat.K) return null;
            bool blink = clock.Elapsed.TotalSeconds % 3.4 < 0.15;
            return new PoseOverride { Eyes = blink ? "closed" : x < -40 * seat.K ? "left" : x > 40 * seat.K ? "right" : "open" };
        }

        // ---- what the move player asks for ----

        /// <summary>Points are the top left of the cushion and Mini together (FootSize).</summary>
        class SeatMover : IMover
        {
            readonly App app;
            public SeatMover(App app) { this.app = app; }

            public bool Busy { get { return app.seat.Busy; } }
            public bool Guest { get { return app.homeIsGuest; } }

            void Moves(Point foot)
            {
                app.homeLocation = app.HomeOfFoot(foot);
                app.homeIsGuest = true;
            }

            public void Take(Point foot)
            {
                Moves(foot);
                app.seat.Take(app.SeatOf(app.homeLocation));
                app.frames.Run();
            }

            public void Drop(Point foot)
            {
                Moves(foot);
                app.seat.Drop(app.SeatOf(app.homeLocation));
                app.frames.Run();
            }

            public void Ride(Point foot)
            {
                Moves(foot);
                app.seat.SeatGoal = app.SeatOf(app.homeLocation);
                app.frames.Run();
            }

            public void Errand(Point foot)
            {
                app.seat.Errand(new Vec(foot.X + app.FootSize().Width / 2, foot.Y + Painter.FeetY(app.look)));
                app.frames.Run();
            }

            public void Return() { app.seat.Return(); app.frames.Run(); }
            public void Hurry() { app.seat.Hurry(); }
            public void GoToChosen() { app.GoToChosen(); }
        }
    }
}
