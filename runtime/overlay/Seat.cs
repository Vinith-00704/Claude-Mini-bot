// The cushion Mini sits on, and how Mini moves: thrown, flying back, taking the cushion along, going on a short errand
// without it, or falling with it when the window under it goes away.
//
// Nothing here knows a window or the mouse, so it can be run without a screen. AppSeat.cs says where the cushion belongs
// (SeatGoal) and what the hand does; SeatArt.cs draws what this says. Lengths are screen pixels; K is the size (1 when one
// cell of the crab is 4 pixels).
//
//   Seat   the middle of the cushion's top, not pressed in
//   At     where Mini's feet are when it is upright (Feet adds how far the legs are tucked in, or the hang below an edge)
//
// How it gets back is decided when it is let go: a hop from close by, a parachute from above, a wingsuit when it was thrown
// hard to the side, a jetpack from below or from far to the side. It always ends on the cushion, also when that moves.

using System;
using System.Collections.Generic;
using System.Drawing;

namespace MiniBot
{
    public struct Vec
    {
        public double X, Y;
        public Vec(double x, double y) { X = x; Y = y; }
        public static Vec operator +(Vec a, Vec b) { return new Vec(a.X + b.X, a.Y + b.Y); }
        public static Vec operator -(Vec a, Vec b) { return new Vec(a.X - b.X, a.Y - b.Y); }
        public static Vec operator *(Vec a, double k) { return new Vec(a.X * k, a.Y * k); }
        public double Len { get { return Math.Sqrt(X * X + Y * Y); } }
        public Vec Turn(double degrees)
        {
            double r = degrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new Vec(X * c - Y * s, X * s + Y * c);
        }
        public static Vec Mix(Vec a, Vec b, double u) { return new Vec(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u); }
    }

    /// <summary>A damped spring: it chases Target, goes a little past it and settles.</summary>
    public class Spring
    {
        public double Value, Speed, Target;
        readonly double stiff, damp, near;

        /// <summary>`near` is how close to the target it counts as settled.</summary>
        public Spring(double value, double stiff, double damp, double near)
        {
            Value = Target = value;
            this.stiff = stiff;
            this.damp = damp;
            this.near = near;
        }

        public void Step(double dt)
        {
            Speed += ((Target - Value) * stiff - Speed * damp) * dt;
            Value += Speed * dt;
        }

        public bool Settled { get { return Math.Abs(Value - Target) < near && Math.Abs(Speed) < near * 12; } }
        public void Snap() { Value = Target; Speed = 0; }
    }

    /// <summary>A puff of dust or smoke, or a letter (the z of its sleep).</summary>
    public class Puff
    {
        public Vec At, Go;
        public double Age, Life, Size;
        public Color Ink;
        public string Letter;
    }

    /// <summary>Sit: on the cushion (hanging or peeking beside it included). Away: hovering on an errand. The rest is in the air.</summary>
    public enum Flight { Sit, Held, Fall, Open, Fly, Settle, Away }
    public enum Gear { None, Hop, Chute, Wing, Jet }
    /// <summary>A trip with the cushion: lifting it, going, putting it down.</summary>
    public enum Trip { None, Lift, Go, Put }

    public class SeatModel
    {
        /// <summary>The cushion's height, how far it is pressed in under Mini, and how far Mini's legs are tucked in (times K).</summary>
        public const double Tall = 33, Pressed = 5, Tucked = 6;
        const double LiftSeconds = 0.44, PutSeconds = 0.44, LongestFlight = 12;

        double k;
        public double K { get { return k; } }
        /// <summary>Where Mini may fly: every screen together.</summary>
        public RectangleF Bounds;
        /// <summary>Reduced motion: everything is where it belongs at once.</summary>
        public bool Still;

        // The cushion.
        public Vec Seat;
        /// <summary>Where the cushion belongs; it glides there when it is not there and nobody holds or carries it.</summary>
        public Vec SeatGoal;
        public bool SeatHeld;
        public Spring Sink, Tilt;
        Vec seatWas, seatGo;
        public bool Dropping { get; private set; }
        double dropSpeed;

        // Mini.
        public Vec At, Go, Pivot;
        public Flight Flight { get; private set; }
        public Gear Gear { get; private set; }
        public Trip Trip { get; private set; }
        public double Time, FlightTime, SinceLanding = 99, Thrust;
        public Spring Lean, Squash, Tuck, Below, ArmL, ArmR, Canopy, Wings, Pack;
        public readonly List<Puff> Puffs = new List<Puff>();
        /// <summary>From Mini's feet up to the bottom of the cushion while it carries it overhead.</summary>
        public double Overhead;
        /// <summary>It carries the cushion on foot: which pair of legs is up, by turns.</summary>
        public bool Striding { get; private set; }
        public bool Asleep;
        double lastPuff, lastZ;

        // A hop or a glide in the wingsuit.
        Vec c0, c1, c2;
        double curveStart, curveTime, hopHigh;

        // A trip or an errand.
        Vec tripFrom, liftFrom;
        double tripTime, tripRate = 1;
        bool onErrand, errandWaits, returning;
        Vec errand;

        public SeatModel(double k, RectangleF bounds, Vec seat)
        {
            Bounds = bounds;
            Resize(k);
            Place(seat);
        }

        /// <summary>Another size of Mini: the springs' limits are in its cells.</summary>
        public void Resize(double size)
        {
            k = size;
            Overhead = 72 * k;
            Sink = new Spring(Pressed * k, 190, 11, 0.15);
            Tilt = new Spring(0, 120, 10, 0.1);
            Lean = new Spring(0, 90, 7, 0.15);
            Squash = new Spring(0, 260, 13, 0.004);
            Tuck = new Spring(Tucked * k, 260, 22, 0.15);
            Below = new Spring(0, 320, 26, 0.15);
            ArmL = new Spring(0, 160, 14, 0.02);
            ArmR = new Spring(0, 160, 14, 0.02);
            Canopy = new Spring(0, 170, 13, 0.02);
            Wings = new Spring(0, 150, 14, 0.02);
            Pack = new Spring(0, 200, 18, 0.02);
        }

        /// <summary>The cushion and Mini are there at once, at rest.</summary>
        public void Place(Vec seat)
        {
            Seat = SeatGoal = seatWas = seat;
            seatGo = Go = new Vec();
            SeatHeld = Dropping = onErrand = errandWaits = returning = Striding = false;
            Trip = Trip.None;
            Gear = Gear.None;
            Flight = Flight.Sit;
            Thrust = 0;
            Below.Target = 0;
            Puffs.Clear();
            Rest();
        }

        // ---- what it is doing ----

        /// <summary>Where Mini's feet touch down: the cushion's top, pressed in.</summary>
        public Vec Home { get { return new Vec(Seat.X, Seat.Y + Sink.Value); } }
        /// <summary>Where Mini's feet are drawn.</summary>
        public Vec Feet { get { return new Vec(At.X, At.Y + Tuck.Value + Below.Value); } }
        Vec Middle { get { return new Vec(0, -30 * k); } }
        public bool Sitting { get { return Flight == Flight.Sit && Trip == Trip.None; } }
        /// <summary>Off the cushion and not on a trip or an errand: held, thrown or flying back.</summary>
        public bool Airborne { get { return Trip == Trip.None && Flight != Flight.Sit && !onErrand; } }
        /// <summary>Held, or flying back after the hand let go; the way back from an errand is not that.</summary>
        public bool Thrown { get { return Airborne && !returning; } }
        /// <summary>Something asked of it is not finished: a trip, the way to or from an errand, a fall, a throw.</summary>
        public bool Busy { get { return Trip != Trip.None || Dropping || errandWaits || Flight != Flight.Sit && Flight != Flight.Away; } }
        /// <summary>Whether the next step would change the picture (the letters of its sleep aside).</summary>
        public bool Moving
        {
            get
            {
                if (SeatHeld || Dropping || Trip != Trip.None || Flight != Flight.Sit || (Seat - SeatGoal).Len > 0.2 || SinceLanding < 0.3) return true;
                foreach (var p in Puffs) if (p.Letter == null) return true;
                return !(Sink.Settled && Tilt.Settled && Lean.Settled && Squash.Settled && Tuck.Settled && Below.Settled
                    && Canopy.Settled && Wings.Settled && Pack.Settled);
            }
        }

        void Rest()
        {
            Seat = seatWas = SeatGoal;
            seatGo = new Vec();
            Pivot = Middle;
            SetSitTargets();
            foreach (var s in new[] { Sink, Tilt, Lean, Squash, Tuck, Below, ArmL, ArmR, Canopy, Wings, Pack }) s.Snap();
            At = Home;
        }

        void SetSitTargets()
        {
            bool on = Below.Target == 0;
            Sink.Target = on ? Pressed * k : 0;
            Tuck.Target = on ? Tucked * k : 0;
            Tilt.Target = Lean.Target = Squash.Target = Canopy.Target = Wings.Target = Pack.Target = 0;
        }

        void Enter(Flight f) { Flight = f; FlightTime = 0; }
        void Wear(Gear g, Flight f) { Gear = g; Enter(f); }
        static double Clamp(double v, double a, double b) { return Math.Max(a, Math.Min(b, v)); }
        static double Near(double rate, double dt) { return 1 - Math.Exp(-rate * dt); }
        static double Smooth(double u) { u = Clamp(u, 0, 1); return u * u * (3 - 2 * u); }

        // ---- the hand ----

        /// <summary>The hand takes Mini at `pointer`: it swings from that spot.</summary>
        public void Grab(Vec pointer)
        {
            LetGoOfTrip();
            onErrand = errandWaits = returning = false;
            Gear = Gear.None;
            At = Feet;
            Tuck.Target = Below.Target = 0;
            Tuck.Snap();
            Below.Snap();
            Vec hold = (pointer - At - Pivot).Turn(-Lean.Value) + Pivot;
            Pivot = hold;
            At = pointer - hold;
            Go = new Vec();
            Sink.Speed -= 90 * k;   // the cushion puffs back up
            Enter(Flight.Held);
        }

        public void Carry(Vec pointer, Vec speed)
        {
            At = pointer - Pivot;
            At = new Vec(Clamp(At.X, Bounds.Left + 40 * k, Bounds.Right - 40 * k), Clamp(At.Y, Bounds.Top + 60 * k, Bounds.Bottom));
            Go = speed;
        }

        /// <summary>Let go: how it was thrown and from where decides how it gets back.</summary>
        public void Release(Vec speed)
        {
            if (Flight != Flight.Held) return;
            Vec mid = At + Pivot + (Middle - Pivot).Turn(Lean.Value);
            Pivot = Middle;
            At = mid - Pivot;
            if (Still) { SeatNow(); return; }
            Go = new Vec(Clamp(speed.X, -2000 * k, 2000 * k), Clamp(speed.Y, -1400 * k, 700 * k));
            // Not so hard that it leaves the top of the screen.
            double room = Math.Max(0, At.Y - Bounds.Top - 130 * k);
            Go.Y = Math.Max(Go.Y, -Math.Sqrt(2 * Gravity * room));
            Choose();
        }

        /// <summary>A click: a small bounce on the spot.</summary>
        public void Bounce()
        {
            if (Still || !Sitting || Dropping || Below.Target != 0) return;
            Squash.Speed -= 3.2;
            Sink.Speed += 120 * k;
        }

        /// <summary>The hand takes the cushion. Carried overhead, it is taken out of Mini's claws, and Mini follows it.</summary>
        public void HoldSeat()
        {
            bool carried = Trip != Trip.None;
            LetGoOfTrip();
            Dropping = false;
            SeatHeld = true;
            if (carried) Choose();
        }

        /// <summary>A trip under way goes on from where Mini is now: the place it goes to is another one.</summary>
        void FromHere()
        {
            tripFrom = new Vec(At.X, At.Y - Tall * k);
            tripTime = 0;
            Trip = Trip.Go;
            Striding = Math.Abs(SeatGoal.Y - tripFrom.Y) < 4 * k;
        }

        void LetGoOfTrip()
        {
            Trip = Trip.None;
            Striding = false;
            tripRate = 1;
        }

        double Gravity { get { return 1800 * k; } }

        void Choose()
        {
            double above = Home.Y - At.Y, aside = Math.Abs(Home.X - At.X);
            if (above > -14 * k && above < 95 * k && aside < 210 * k && Math.Abs(Go.X) < 900 * k) StartHop(Math.Max(46 * k, 70 * k - above * 0.3));
            else if (above < 60 * k) Wear(Gear.Jet, Flight.Open);
            else if (Math.Abs(Go.X) > 750 * k) StartGlide();
            else if (aside > 3.2 * above) Wear(Gear.Jet, Flight.Open);
            else Wear(Gear.Chute, Flight.Fall);
        }

        void SeatNow()
        {
            onErrand = errandWaits = returning = false;
            Gear = Gear.None;
            Flight = Flight.Sit;
            Thrust = 0;
            Rest();
        }

        // ---- what is asked of it ----

        /// <summary>A trip with the cushion to `seat`: lifted overhead, taken there, put down, and Mini hops on.</summary>
        public void Take(Vec seat)
        {
            if (Still) { Place(seat); return; }
            bool elsewhere = (seat - SeatGoal).Len > 4 * k;
            SeatGoal = seat;
            // In the air or on an errand: the cushion goes by itself, and Mini finds it there. On a trip: another place to go to.
            if (elsewhere && (Trip == Trip.Go || Trip == Trip.Put)) FromHere();
            if (Flight != Flight.Sit || SeatHeld || Dropping || Trip != Trip.None) return;
            if ((seat - Seat).Len < 30 * k) return;
            tripFrom = Seat;
            At = liftFrom = Feet;
            Tuck.Target = Below.Target = 0;
            Tuck.Snap();
            Below.Snap();
            Trip = Trip.Lift;
            tripTime = 0;
            tripRate = 1;
        }

        /// <summary>Goes to `feet` without the cushion and hovers there until Return.</summary>
        public void Errand(Vec feet)
        {
            if (Still || Flight == Flight.Held) return;
            errand = feet;
            if (Trip != Trip.None) { errandWaits = true; Hurry(); return; }
            onErrand = true;
            returning = false;
            At = Feet;
            Tuck.Target = Below.Target = 0;
            Tuck.Snap();
            Below.Snap();
            if (Flight == Flight.Away) Enter(Flight.Fly); else Wear(Gear.Jet, Flight.Open);
        }

        public void Return()
        {
            errandWaits = false;
            if (!onErrand) return;
            onErrand = false;
            if (Still) { SeatNow(); return; }
            if (Flight == Flight.Held || Flight == Flight.Sit) return;
            returning = true;
            Go = Go * 0.3;
            Choose();
        }

        /// <summary>What held the cushion is gone: it falls to `seat`, with Mini on it.</summary>
        public void Drop(Vec seat)
        {
            if (Still) { Place(seat); return; }
            SeatGoal = seat;
            if (Trip != Trip.None || SeatHeld || seat.Y <= Seat.Y + 1) return;
            Dropping = true;
            dropSpeed = 0;
            Below.Target = 0;
        }

        /// <summary>Something matters more: the trip under way is finished quickly.</summary>
        public void Hurry() { tripRate = 3; }

        /// <summary>Hanging from the edge below the cushion or peeking out from behind it: how far under the cushion's top the feet are; 0 to sit.</summary>
        public void Perch(double below)
        {
            if (Sitting || below == 0) Below.Target = below;
        }

        // ---- each step ----

        /// <summary>Moves everything on by `dt` seconds, in short steps, so that a slow frame changes nothing in how it flies.</summary>
        public void Run(double dt)
        {
            int n = Math.Max(1, (int)Math.Ceiling(dt / 0.004));
            for (int i = 0; i < n; i++) Step(dt / n);
            if (!Moving)
            {
                // At rest it sits on whole pixels, and is drawn as crisp as ever.
                Seat = seatWas = SeatGoal;
                seatGo = new Vec();
                foreach (var s in new[] { Sink, Tilt, Lean, Squash, Tuck, Below, Canopy, Wings, Pack }) s.Snap();
                At = Home;
            }
        }

        void Step(double dt)
        {
            Time += dt;
            FlightTime += dt;
            SinceLanding += dt;

            if (Dropping) StepDrop(dt);
            else if (Trip == Trip.None && !SeatHeld) Seat = Seat + (SeatGoal - Seat) * Near(22, dt);
            seatGo = (Seat - seatWas) * (1 / dt);
            seatWas = Seat;
            SetSitTargets();
            Tilt.Target = Clamp(seatGo.X * 0.006 / k, -9, 9);
            if (Flight != Flight.Sit || Trip != Trip.None) { Sink.Target = 0; Tuck.Target = 0; }

            if (Trip != Trip.None) StepTrip(dt);
            else
                switch (Flight)
                {
                    case Flight.Sit: StepSit(dt); break;
                    case Flight.Held: StepHeld(dt); break;
                    case Flight.Fall: StepFall(dt); break;
                    case Flight.Open: StepOpen(dt); break;
                    case Flight.Away: StepAway(dt); break;
                    default: StepFly(dt); break;
                }
            // A flight that cannot end (the cushion somewhere it cannot reach) ends anyway.
            if (Airborne && Flight != Flight.Held && FlightTime > LongestFlight) { At = Home; Land(0.4); }

            bool jet = Gear == Gear.Jet || Trip == Trip.Go && !Striding;
            Canopy.Target = Gear == Gear.Chute && Flight != Flight.Fall ? 1 : 0;
            Wings.Target = Gear == Gear.Wing ? 1 : 0;
            Pack.Target = jet ? 1 : 0;
            foreach (var s in new[] { Sink, Tilt, Lean, Squash, Tuck, Below, ArmL, ArmR, Canopy, Wings, Pack }) s.Step(dt);
            StepPuffs(dt);
        }

        void StepSit(double dt)
        {
            // It rides the cushion: pulled along, and thrown back a little when the cushion is jerked.
            At = At + (Home - At) * Near(26, dt);
            At.Y = Home.Y - (Dropping ? Math.Min(14 * k, dropSpeed * 0.02) : 0);
            Lean.Target = Clamp(-seatGo.X * 0.016 / k, -24, 24);
            ArmL.Target = ArmR.Target = 0;
            if (Asleep && Time - lastZ > 1.5)
            {
                lastZ = Time;
                Puffs.Add(new Puff { At = Feet + new Vec(26 * k, -64 * k), Go = new Vec(9 * k, -20 * k), Life = 2.4, Size = 12 * k, Letter = "z", Ink = Color.FromArgb(150, 160, 178) });
            }
        }

        void StepHeld(double dt)
        {
            Lean.Target = Clamp(-Go.X * 0.03 / k, -48, 48);
            double fast = Clamp(Go.Len / (900 * k), 0, 1), w = Time * (10 + 12 * fast);
            ArmL.Target = 0.75 + 0.35 * Math.Sin(w);
            ArmR.Target = 0.75 + 0.35 * Math.Sin(w + 2.1);
            Squash.Target = Clamp(Math.Abs(Go.Y) / (9000 * k), 0, 0.12) + 0.03;
            Go = Go * Math.Exp(-10 * dt);
        }

        void StepFall(double dt)
        {
            Go.Y += Gravity * dt;
            Go.X *= Math.Exp(-1.6 * dt);
            At = At + Go * dt;
            Walls();
            Lean.Target = Clamp(-Go.X * 0.02 / k, -20, 20);
            ArmL.Target = ArmR.Target = 1.1;
            Squash.Target = Clamp(Go.Y / (7000 * k), -0.06, 0.14);
            double above = Home.Y - At.Y;
            if (above < 0) { Wear(Gear.Jet, Flight.Open); return; }
            if ((Go.Y > 60 * k && FlightTime > 0.22) || above < 130 * k) { Enter(Flight.Open); Squash.Speed += 2.4; }
        }

        void StepOpen(double dt)
        {
            if (Gear == Gear.Chute)
            {
                StepChute(dt);
                if (FlightTime > 0.3 && Flight == Flight.Open) Enter(Flight.Fly);
                return;
            }
            // The jetpack coughs before it catches.
            Go = Go * Math.Exp(-8 * dt);
            if (onErrand) Go.Y -= 260 * k * dt; else Go.Y += 420 * k * dt;
            At = At + Go * dt;
            Walls();
            Thrust = 0.18 + 0.14 * Math.Sin(Time * 60);
            ArmL.Target = ArmR.Target = 0.3;
            Lean.Target = 0;
            if (FlightTime > 0.3) { Enter(Flight.Fly); Squash.Speed += 3; }
        }

        void Walls()
        {
            double l = Bounds.Left + 46 * k, r = Bounds.Right - 46 * k;
            if (onErrand) { l = Math.Min(l, errand.X); r = Math.Max(r, errand.X); }
            if (At.X < l) { At.X = l; Go.X = Math.Abs(Go.X) * 0.45; }
            if (At.X > r) { At.X = r; Go.X = -Math.Abs(Go.X) * 0.45; }
            if (At.Y > Bounds.Bottom) { At.Y = Bounds.Bottom; Go.Y = Math.Min(0, Go.Y); }
            double t = Math.Min(Bounds.Top + 64 * k, Home.Y - 40 * k);
            if (At.Y < t) { At.Y = t; Go.Y = Math.Max(0, Go.Y); }
        }

        void StepFly(double dt)
        {
            if (Gear == Gear.Chute) StepChute(dt);
            else if (Gear == Gear.Jet) StepJet(dt);
            else StepCurve(dt);
        }

        void StepChute(double dt)
        {
            double above = Home.Y - At.Y, aside = Home.X - At.X;
            // It slows as it nears the cushion, and steers to be over it exactly when it gets there.
            double fall = Math.Min(Clamp(above / 1.5, 85 * k, 300 * k), Math.Max(0, above) / Math.Max(0.05, (Math.Abs(aside) - 5 * k) / (320 * k)));
            Go.Y += (fall - Go.Y) * Near(above < 140 * k ? 11 : 5.5, dt);
            double left = Math.Max(0.22, above / Math.Max(60 * k, Go.Y));
            Go.X += Clamp(6 * aside / (left * left) - 4 * Go.X / left, -3200 * k, 3200 * k) * dt;
            At = At + Go * dt;
            Walls();
            double calm = Clamp((above - 12 * k) / (120 * k), 0, 1);
            Lean.Target = (Math.Sin(FlightTime * 2.7) * 11 + Clamp(-Go.X * 0.035 / k, -16, 16)) * calm;
            ArmL.Target = ArmR.Target = 1.2;
            Squash.Target = 0.02;
            if (At.Y >= Home.Y - 0.5)
            {
                if (Math.Abs(aside) < 10 * k) Land(0.55);
                else { At.Y = Home.Y - 0.5; Go.Y = Math.Min(0, Go.Y); }
            }
        }

        void StepJet(double dt)
        {
            bool down = Flight == Flight.Settle;
            Vec aim = onErrand ? errand : Home - new Vec(0, down ? -6 * k : 52 * k), gap = aim - At;
            double stiff = down ? 26 : 15, damp = down ? 9 : 6.6;
            Vec push = gap * stiff - Go * damp;
            push = push * Math.Min(1, 3000 * k / Math.Max(push.Len, 1));
            Go = Go + push * dt;
            double top = 60 * k + 34 * Math.Sqrt(gap.Len * k);
            if (Go.Len > top) Go = Go * (1 - Near(14, dt) * (1 - top / Go.Len));
            At = At + Go * dt;
            Walls();
            Thrust = down ? 0.35 : Clamp(0.5 - push.Y / (3000 * k) * 0.6, 0.35, 1);
            Lean.Target = Clamp(Go.X * 0.034 / k, -26, 26);
            ArmL.Target = ArmR.Target = down ? 0.7 : -0.3;
            Squash.Target = Clamp(-Go.Y / (9000 * k), -0.04, 0.1);
            JetSmoke(1 / 30.0);
            if (onErrand) { if (gap.Len < 6 * k && Go.Len < 90 * k) Enter(Flight.Away); }
            else if (down) { if (At.Y >= Home.Y - 0.5 && Math.Abs(At.X - Home.X) < 12 * k) Land(0.5); }
            else if (gap.Len < 13 * k && Go.Len < 170 * k) Enter(Flight.Settle);
        }

        /// <summary>Hovering at the end of an errand, a little up and down.</summary>
        void StepAway(double dt)
        {
            Vec aim = errand + new Vec(0, Math.Sin(FlightTime * 3.1) * 2.5 * k);
            Go = Go + ((aim - At) * 40 - Go * 11) * dt;
            At = At + Go * dt;
            Thrust = 0.3 + 0.05 * Math.Sin(Time * 9);
            Lean.Target = 0;
            Squash.Target = 0;
            ArmL.Target = ArmR.Target = 0;
            JetSmoke(1 / 9.0);
        }

        void JetSmoke(double every)
        {
            if (Time - lastPuff < every) return;
            lastPuff = Time;
            for (int side = -1; side <= 1; side += 2)
                Smoke(At + Pivot + (new Vec(side * 45 * k, -4 * k) - Pivot).Turn(Lean.Value), new Vec(side * 14 * k, 90 * k), 0.42, 9 * k);
        }

        void StartHop(double high)
        {
            c0 = At;
            hopHigh = high;
            curveStart = Time;
            curveTime = Clamp(0.36 + (Home - At).Len / (620 * k), 0.42, 0.66);
            Wear(Gear.Hop, Flight.Fly);
        }

        void StartGlide()
        {
            c0 = At;
            double far = (Home - At).Len + Math.Abs(Go.X) * 0.5;
            curveTime = Clamp(0.9 + far / (620 * k), 1.5, 3.2);
            // The curve leaves the way it was thrown and comes in low from the side.
            Vec p = At + Go * (curveTime / 4.2);
            double top = Bounds.Top + 130 * k;
            c1 = new Vec(Clamp(p.X, Bounds.Left + 90 * k, Bounds.Right - 90 * k), Clamp(p.Y, top, Math.Max(top, Home.Y - 60 * k)));
            double way = Home.X >= c1.X ? 1 : -1;
            // Kept as a distance from the cushion, which may be moved meanwhile.
            c2 = new Vec(Clamp(Home.X - way * 270 * k, Bounds.Left + 90 * k, Bounds.Right - 90 * k) - Home.X, -80 * k);
            curveStart = Time;
            Wear(Gear.Wing, Flight.Fly);
        }

        void StepCurve(double dt)
        {
            double u = Clamp((Time - curveStart) / curveTime, 0, 1);
            Vec was = At;
            if (Gear == Gear.Hop)
            {
                At = Vec.Mix(c0, Home, u);
                At.Y -= 4 * hopHigh * u * (1 - u);
                ArmL.Target = ArmR.Target = 1;
                Squash.Target = 0.1 * Math.Cos(u * Math.PI * 2);
            }
            else
            {
                double e = 1 - Math.Pow(1 - u, 1.4), f = 1 - e;
                At = c0 * (f * f * f) + c1 * (3 * f * f * e) + (Home + c2) * (3 * f * e * e) + Home * (e * e * e);
                ArmL.Target = ArmR.Target = 0.55 + 0.1 * Math.Sin(Time * 9);
                Squash.Target = 0;
            }
            Go = (At - was) * (1 / Math.Max(dt, 0.0001));
            double calm = Clamp((1 - u) / 0.2, 0, 1);
            Lean.Target = Clamp(Go.X * (Gear == Gear.Wing ? 0.036 : 0.02) / k, -30, 30) * calm;
            if (u >= 1) Land(Gear == Gear.Hop ? 0.6 : 0.7);
        }

        void Land(double hard)
        {
            Sink.Speed += 330 * k * hard;
            Squash.Speed -= 6.5 * hard;
            Lean.Target = 0;
            Lean.Speed *= 0.3;
            Go = new Vec();
            Thrust = 0;
            SinceLanding = 0;
            Gear = Gear.None;
            onErrand = returning = false;
            LetGoOfTrip();
            Enter(Flight.Sit);
            Dust(3, 1);
            if (errandWaits) { errandWaits = false; Errand(errand); }
        }

        void Dust(int count, double wide)
        {
            for (int side = -1; side <= 1; side += 2)
                for (int i = 1; i <= count; i++)
                    Smoke(Home + new Vec(side * (26 + 9 * i) * k * wide, 0), new Vec(side * 62 * i * k, -26 * i * k), 0.34 + 0.09 * i, 9 * k);
        }

        void StepDrop(double dt)
        {
            dropSpeed += Gravity * dt;
            Seat.Y += dropSpeed * dt;
            Seat.X += (SeatGoal.X - Seat.X) * Near(10, dt);
            if (Seat.Y < SeatGoal.Y) return;
            Seat.Y = SeatGoal.Y;
            Dropping = false;
            if (!Sitting) return;
            Sink.Speed += 260 * k;
            Squash.Speed -= 4;
            SinceLanding = 0;
            Dust(3, 1.6);
        }

        // ---- a trip with the cushion ----

        void StepTrip(double dt)
        {
            // On foot only along the ground: the window it goes to moved up or down.
            if (Trip == Trip.Go && Striding && Math.Abs(SeatGoal.Y - tripFrom.Y) > 6 * k) FromHere();
            tripTime += dt * tripRate;
            Vec was = At;
            double ground = Tall * k;
            Vec from = tripFrom + new Vec(0, ground), to = SeatGoal + new Vec(0, ground), over = new Vec(0, -Overhead - ground);
            ArmL.Target = ArmR.Target = 1;
            switch (Trip)
            {
                case Trip.Lift:
                    {
                        // A hop to the ground while the cushion goes up behind it, onto its claws.
                        double u = Clamp(tripTime / LiftSeconds, 0, 1);
                        At = Vec.Mix(liftFrom, from, u);
                        At.Y -= 4 * 40 * k * u * (1 - u);
                        Seat = Vec.Mix(tripFrom, At + over, Smooth((u - 0.1) / 0.75));
                        Squash.Target = 0.08 * Math.Cos(u * Math.PI * 2);
                        Lean.Target = 0;
                        if (u < 1) break;
                        Squash.Speed -= 2.6;
                        Trip = Trip.Go;
                        tripTime = 0;
                        Striding = Math.Abs(to.Y - from.Y) < 4 * k;
                        break;
                    }
                case Trip.Go:
                    {
                        double far = (to - from).Len, u;
                        if (Striding)
                        {
                            // On foot: 40 cells a second, gently away and gently to a stop.
                            double all = Clamp(far / (160 * k) + 0.25, 0.5, 7), ease = Math.Min(0.25, all / 2), t = Math.Min(all, tripTime);
                            double run = t < ease ? t * t / (2 * ease) : t > all - ease ? all - ease - (all - t) * (all - t) / (2 * ease) : t - ease / 2;
                            u = Clamp(run / (all - ease), 0, 1);
                            At = Vec.Mix(from, to, u);
                            double beat = Math.Abs(Math.Sin(tripTime / 0.16 * Math.PI / 2 * 2));
                            At.Y -= 2.2 * k * beat;
                            Lean.Target = Clamp((At.X - was.X) / dt * 0.03 / k, -6, 6);
                            Squash.Target = 0;
                            if (tripTime >= all) { Trip = Trip.Put; tripTime = 0; At = to; }
                        }
                        else
                        {
                            double all = Clamp(0.8 + far / (520 * k), 1.1, 4.5);
                            u = Clamp(tripTime / all, 0, 1);
                            double e = u * u * u * (u * (u * 6 - 15) + 10);
                            At = Vec.Mix(from, to, e);
                            At.Y -= 4 * Math.Min(70 * k, 24 * k + far * 0.12) * u * (1 - u);
                            At.Y = Math.Max(At.Y, Math.Min(Math.Min(from.Y, to.Y), Bounds.Top + Overhead + ground + 6 * k));
                            Vec go = (At - was) * (1 / dt);
                            Lean.Target = Clamp(go.X * 0.02 / k, -14, 14);
                            Squash.Target = Clamp(-go.Y / (9000 * k), -0.04, 0.08);
                            Thrust = Clamp(0.6 - go.Y / (900 * k), 0.3, 1);
                            JetSmoke(1 / 30.0);
                            if (u >= 1) { Trip = Trip.Put; tripTime = 0; Thrust = 0; }
                        }
                        // The cushion trails a little behind, as a thing held up does.
                        Vec held = At + over;
                        Seat.X += (held.X - Seat.X) * Near(30, dt * tripRate);
                        Seat.Y += (held.Y - Seat.Y) * Near(45, dt * tripRate);
                        break;
                    }
                case Trip.Put:
                    {
                        double u = Clamp(tripTime / PutSeconds, 0, 1);
                        At = Vec.Mix(to, SeatGoal, u);
                        At.Y -= 4 * 46 * k * u * (1 - u);
                        Seat = Vec.Mix(to + over, SeatGoal, Smooth(u / 0.75));
                        Squash.Target = 0.1 * Math.Cos(u * Math.PI * 2);
                        Lean.Target = 0;
                        if (u < 1) break;
                        Seat = seatWas = SeatGoal;
                        At = Home;
                        Land(0.6);
                        break;
                    }
            }
        }

        // ---- puffs ----

        void Smoke(Vec at, Vec go, double life, double size) { Puffs.Add(new Puff { At = at, Go = go, Life = life, Size = size, Ink = Color.FromArgb(200, 196, 190) }); }

        void StepPuffs(double dt)
        {
            foreach (var p in Puffs)
            {
                p.Age += dt;
                if (p.Letter == null) p.Go = p.Go * Math.Exp(-5 * dt);
                p.At = p.At + p.Go * dt;
            }
            Puffs.RemoveAll(delegate (Puff p) { return p.Age >= p.Life; });
        }
    }
}
