// When the PC's readings become something Mini reacts to. Each trigger fires once when it becomes true and not again
// until it has been false; for a level, false means past a margin, so a reading that hovers at the line does not fire
// again and again:
//
//   battery-low    at 20% or less, and again at 10% or less; ready again once charging or above 20%   (battery %)
//   charger-in     the charger is plugged in; charger-out: it is pulled out
//   cpu-busy       every reading of the last 30 s at 90% or more; false again below 80%                (processor %)
//   memory-high    memory 90% or more; false again below 85%                                           (memory %)
//   hot            System or Graphics at 85 °C or more, each judged on its own; false below 80 °C      (the hotter °C)
//   disk-low       the system drive 10% free or less; false again above 12% free                      (drive free %)
//   network-lost   no network any more; network-back: there is one again
//   welcome-back   the PC was unlocked (Unlocked)
//   late-night     once a night, between 01:00 and 05:00, while unlocked
//   window-gone    the window Mini stood on went (WindowGone)
//
// Nothing fires in the first 60 s; level triggers that are true then fire once after. A reading that is absent never
// changes a trigger: nothing fires and nothing is ready again on it. Only the number in brackets goes with a firing:
// the others pass none. This only decides; it never plays, tells or fixes anything.

using System;
using System.Collections.Generic;

namespace MiniBot
{
    public class PcTriggers
    {
        /// <summary>Every PC trigger, in the order the practice submenu lists them.</summary>
        public static readonly string[] All =
        {
            "battery-low", "charger-in", "charger-out", "cpu-busy", "memory-high", "hot", "disk-low",
            "network-lost", "network-back", "welcome-back", "late-night", "window-gone"
        };

        const double SettleSeconds = 60;

        // The night late-night last fired, for the whole process: switching React to my PC off and on again in the same
        // night does not fire it again.
        static DateTime lastNight = DateTime.MinValue;

        readonly DateTime born = DateTime.UtcNow;
        /// <summary>The session is locked: late-night waits for the unlock.</summary>
        public bool Locked;

        int batteryStage;        // 0 ready, 1 fired at 20% or less, 2 fired at 10% or less
        bool busy, memoryHigh, hotSystem, hotGraphics, diskLow;
        DateTime systemSeenAt = DateTime.MinValue, graphicsSeenAt = DateTime.MinValue;   // each source's last reading
        const double ForgetSeconds = 180;   // a source unread this long no longer counts as hot (it fires nothing)
        DateTime? busySince;     // the first of an unbroken run of readings at 90% or more
        DateTime lastCpuAt = DateTime.MinValue;
        bool? charging, online;
        bool unlocked, windowGone;
        DateTime seenAt = DateTime.MinValue;
        readonly List<KeyValuePair<string, int?>> practice = new List<KeyValuePair<string, int?>>();

        /// <summary>The PC was unlocked: welcome-back fires on the next check.</summary>
        public void Unlocked() { unlocked = true; }

        /// <summary>The window Mini stood on went: window-gone fires on the next check.</summary>
        public void WindowGone() { windowGone = true; }

        /// <summary>Practice only: fires a trigger on the next check, with the PC's real number for it or none.</summary>
        public void Practice(string trigger, int? number)
        {
            if (Array.IndexOf(All, trigger) >= 0) practice.Add(new KeyValuePair<string, int?>(trigger, number));
        }

        /// <summary>
        /// What fires now, each with its number or none. `r` may be null, or the round already seen: then only what
        /// was raised (an unlock, a window gone, practice) is looked at. `now` is UTC.
        /// </summary>
        public List<KeyValuePair<string, int?>> Check(Readings r, DateTime now)
        {
            var fired = new List<KeyValuePair<string, int?>>();
            bool settling = (now - born).TotalSeconds < SettleSeconds;
            if (r != null && r.At != seenAt)
            {
                seenAt = r.At;
                Battery(r, settling, fired);
                Changes(r, settling, fired);
                Cpu(r, settling, fired);
                if (r.Memory.HasValue) Level("memory-high", r.Memory.Value >= 90, r.Memory.Value < 85, ref memoryHigh, Whole(r.Memory), settling, fired);
                Hot(r, settling, fired);
                if (r.DriveFree.HasValue) Level("disk-low", r.DriveFree.Value <= 10, r.DriveFree.Value > 12, ref diskLow, Whole(r.DriveFree), settling, fired);
            }
            if (unlocked) { unlocked = false; if (!settling) fired.Add(new KeyValuePair<string, int?>("welcome-back", null)); }
            if (windowGone) { windowGone = false; if (!settling) fired.Add(new KeyValuePair<string, int?>("window-gone", null)); }
            if (!settling && !Locked)
            {
                var local = now.ToLocalTime();
                if (IsNight(local) && lastNight != local.Date)
                {
                    lastNight = local.Date;
                    fired.Add(new KeyValuePair<string, int?>("late-night", null));
                }
            }
            if (practice.Count > 0)
            {
                if (!settling) fired.AddRange(practice);
                practice.Clear();
            }
            return fired;
        }

        static bool IsNight(DateTime local) { return local.Hour >= 1 && local.Hour < 5; }

        static int? Whole(double? v) { return v.HasValue ? (int)Math.Round(v.Value, MidpointRounding.AwayFromZero) : (int?)null; }

        /// <summary>
        /// A level trigger: fires when `on` becomes true; ready again only once `off` (past the margin). In between it
        /// keeps what it was. While settling nothing is remembered, so what is true then fires once after.
        /// </summary>
        static void Level(string name, bool on, bool off, ref bool was, int? number, bool settling, List<KeyValuePair<string, int?>> fired)
        {
            if (settling) return;
            if (on && !was) { was = true; fired.Add(new KeyValuePair<string, int?>(name, number)); }
            else if (off) was = false;
        }

        /// <summary>
        /// hot: System and Graphics each keep their own state, changed only by their own reading, so a round without
        /// nvidia-smi's answer neither cools the card down nor fires again. It fires when the first of them gets hot.
        /// </summary>
        void Hot(Readings r, bool settling, List<KeyValuePair<string, int?>> fired)
        {
            if (settling) return;
            // A source not read for about 3 minutes (nvidia-smi not run on battery, or backed off after a hang) is
            // forgotten: false, without firing, so the other source can fire again. On mains its answer stands 70 s
            // and comes every 60-75 s, so a card that stays hot is never forgotten and never fires twice.
            if (!r.SystemC.HasValue && hotSystem && (r.At - systemSeenAt).TotalSeconds > ForgetSeconds) hotSystem = false;
            if (!r.GpuC.HasValue && hotGraphics && (r.At - graphicsSeenAt).TotalSeconds > ForgetSeconds) hotGraphics = false;
            bool before = hotSystem || hotGraphics;
            if (r.SystemC.HasValue) { systemSeenAt = r.At; hotSystem = r.SystemC.Value >= 85 || (hotSystem && r.SystemC.Value >= 80); }
            if (r.GpuC.HasValue) { graphicsSeenAt = r.At; hotGraphics = r.GpuC.Value >= 85 || (hotGraphics && r.GpuC.Value >= 80); }
            if (!before && (hotSystem || hotGraphics)) fired.Add(new KeyValuePair<string, int?>("hot", Whole(r.Hotter)));
        }

        void Battery(Readings r, bool settling, List<KeyValuePair<string, int?>> fired)
        {
            if (!r.Battery.HasValue) return;
            int b = r.Battery.Value;
            if (r.Charging == true || b > 20) { batteryStage = 0; return; }
            int stage = b <= 10 ? 2 : 1;
            if (stage <= batteryStage || settling) return;
            batteryStage = stage;
            fired.Add(new KeyValuePair<string, int?>("battery-low", b));
        }

        /// <summary>The charger and the network: a change from what was known fires; the first reading only sets what is known.</summary>
        void Changes(Readings r, bool settling, List<KeyValuePair<string, int?>> fired)
        {
            if (r.Charging.HasValue)
            {
                if (charging.HasValue && charging.Value != r.Charging.Value && !settling)
                    fired.Add(new KeyValuePair<string, int?>(r.Charging.Value ? "charger-in" : "charger-out", null));
                charging = r.Charging;
            }
            if (r.Online.HasValue)
            {
                if (online.HasValue && online.Value != r.Online.Value && !settling)
                    fired.Add(new KeyValuePair<string, int?>(r.Online.Value ? "network-back" : "network-lost", null));
                online = r.Online;
            }
        }

        void Cpu(Readings r, bool settling, List<KeyValuePair<string, int?>> fired)
        {
            // An absent reading changes nothing (the run of busy readings waits for the next one).
            if (!r.Cpu.HasValue) return;
            if (r.Cpu.Value >= 90)
            {
                // A gap longer than two slow rounds breaks the run: those 30 s were not all read.
                if (!busySince.HasValue || (r.At - lastCpuAt).TotalSeconds > 32) busySince = r.At;
            }
            else busySince = null;
            lastCpuAt = r.At;
            bool on = busySince.HasValue && (r.At - busySince.Value).TotalSeconds >= 30;
            Level("cpu-busy", on, r.Cpu.Value < 80, ref busy, Whole(r.Cpu), settling, fired);
        }

        /// <summary>
        /// Whether a trigger that fired a while ago is still true, against the latest readings `r` (null: none fresh at
        /// hand). Level triggers answer from their own state (true until past the margin); welcome-back and window-gone
        /// count as true while they are fresh (the caller keeps them 10 minutes at most).
        /// </summary>
        public bool IsTrue(string trigger, Readings r, DateTime now)
        {
            switch (trigger)
            {
                case "welcome-back":
                case "window-gone":
                    return true;
                case "late-night":
                    return IsNight(now.ToLocalTime());
            }
            if (r == null) return false;
            switch (trigger)
            {
                case "battery-low": return r.Battery.HasValue && r.Battery.Value <= 20 && r.Charging != true;
                case "charger-in": return r.Charging == true;
                case "charger-out": return r.Charging == false;
                case "cpu-busy": return busy;
                case "memory-high": return memoryHigh;
                case "hot": return hotSystem || hotGraphics;
                case "disk-low": return diskLow;
                case "network-lost": return r.Online == false;
                case "network-back": return r.Online == true;
            }
            return false;
        }

        /// <summary>
        /// The number a held reaction says when it is handed over, from the fresh readings `r`, or null to keep the one it
        /// fired with. For hot: the fresh reading of a source that is hot now, never one below 80 °C.
        /// </summary>
        public int? NumberNow(string trigger, Readings r)
        {
            if (trigger != "hot") return NumberFor(trigger, r);
            if (r == null) return null;
            double? best = null;
            if (hotSystem && r.SystemC.HasValue && r.SystemC.Value >= 80) best = r.SystemC;
            if (hotGraphics && r.GpuC.HasValue && r.GpuC.Value >= 80 && (!best.HasValue || r.GpuC.Value > best.Value)) best = r.GpuC;
            return Whole(best);
        }

        /// <summary>The number a trigger passes on, from readings `r`, or null when the PC gives none (or the trigger has none).</summary>
        public static int? NumberFor(string trigger, Readings r)
        {
            if (r == null) return null;
            switch (trigger)
            {
                case "battery-low": return r.Battery;
                case "cpu-busy": return Whole(r.Cpu);
                case "memory-high": return Whole(r.Memory);
                case "hot": return Whole(r.Hotter);
                case "disk-low": return Whole(r.DriveFree);
            }
            return null;
        }
    }
}
