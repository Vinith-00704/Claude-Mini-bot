// What the PC says about itself, read by the bot as an ordinary user (no driver, no administrator rights, no shell):
//
//   Processor      "Processor Information" "% Processor Utility" (as Task Manager), else "Processor" "% Processor Time"
//   Memory         GlobalMemoryStatusEx: total and available
//   Graphics       "GPU Engine" "Utilization Percentage", the 3D engines summed per adapter, the busiest adapter
//   VRAM           nvidia-smi: used and total from one card's line; without it, used only, from "GPU Adapter Memory"
//                  "Dedicated Usage" (the fullest adapter), and no share
//   Graphics °C    nvidia-smi
//   System °C      "Thermal Zone Information": the board's sensor near the processor, never called "CPU"
//   Drive          the system drive's size and free space
//   Battery        Windows' power status
//   Network        any interface that is up, not loopback or a tunnel, with a gateway
//   Up             how long Windows has been running
//
// Each reading is taken in its own try: one that fails, or that the PC does not have, is absent for that round, never
// guessed. Readings stay in this process: nothing here posts, logs or writes them anywhere.
//
// Read is slow the first time (the counters load, nvidia-smi takes about a second): the owner calls it off the window
// thread, one at a time. The graphics counters are read only when asked (`full`), nvidia-smi only when asked and at
// the pace asked (every 5 s at most while the panel is open, once a minute for the `hot` reaction), from one of two
// fixed paths, without a shell or a window, and killed after 3 s (then not run for 10 minutes). Dispose frees the
// counters; a read still running frees them when it ends.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>One round of readings. A null is a reading the PC did not give this round.</summary>
    public class Readings
    {
        public double? Cpu, Memory, Gpu, Vram, SystemC, GpuC, DriveUsed;   // percentages, and degrees Celsius
        public double? MemUsedGb, MemTotalGb, VramUsedGb, VramTotalGb, DriveFreeGb;
        public int? Battery;
        public bool? Charging, Online;   // Charging: the charger is plugged in (the power line), whatever the battery does
        public bool? BatteryCharging;    // the battery itself is taking charge (a full battery on the charger is not)
        public TimeSpan Up;
        public DateTime At;   // UTC

        /// <summary>The hotter of System and Graphics, or null when neither is there.</summary>
        public double? Hotter
        {
            get
            {
                if (SystemC.HasValue && GpuC.HasValue) return Math.Max(SystemC.Value, GpuC.Value);
                return SystemC.HasValue ? SystemC : GpuC;
            }
        }

        /// <summary>The system drive's free share, from its used share.</summary>
        public double? DriveFree { get { return DriveUsed.HasValue ? 100 - DriveUsed.Value : (double?)null; } }
    }

    public class Sensors : IDisposable
    {
        const double Gb = 1024.0 * 1024.0 * 1024.0;
        const ulong RetryMs = 60000, HelperBackOffMs = 600000, HelperKeepExtraMs = 10000;
        const int HelperTimeoutMs = 3000;

        // nvidia-smi's pace is kept for the whole process, not per instance: switching the readings off and on again
        // does not run it sooner. Only one round runs at a time (the owner sees to it), so these need no lock.
        static ulong helperAt, helperBackOffUntil;
        static bool helperRan;

        readonly object gate = new object();
        volatile Readings last;
        volatile bool disposeWanted;
        bool freed;

        PerformanceCounter cpu;
        bool cpuPrimed;
        ulong cpuRetryAt;

        Dictionary<string, CounterSample> gpuBefore;   // the 3D engines' last samples, for the share of the time between two rounds
        ulong gpuRetryAt, vramRetryAt, thermalRetryAt;

        string helper;          // nvidia-smi's path, or null when it is not in either place
        bool helperLooked;
        ulong helperGotAt, helperKeepMs;
        double? helperC, helperUsedMb, helperTotalMb;

        /// <summary>The latest round, or null before the first.</summary>
        public Readings Last { get { return last; } }

        /// <summary>
        /// One round. `full` adds the graphics counters (while the strip or the panel shows); `helperEveryMs` above 0
        /// lets nvidia-smi run for the graphics card's temperature and memory, at most once in that many milliseconds
        /// (5 s while the panel is open, a minute for the `hot` reaction).
        /// </summary>
        public void Read(bool full, int helperEveryMs)
        {
            lock (gate)
            {
                if (disposeWanted || freed) return;
                var r = new Readings { At = DateTime.UtcNow };
                ulong tick = Native.GetTickCount64();
                r.Up = TimeSpan.FromMilliseconds(tick);
                ReadCpu(r, tick);
                ReadMemory(r);
                ReadDrive(r);
                ReadBattery(r);
                ReadNetwork(r);
                ReadThermal(r, tick);
                if (full) { ReadGpu(r, tick); ReadVram(r, tick); }
                else gpuBefore = null;
                // Switched off meanwhile: the round ends without starting a program.
                if (helperEveryMs > 0 && !disposeWanted) ReadHelper(r, tick, (ulong)helperEveryMs);
                if (r.VramUsedGb.HasValue && r.VramTotalGb.HasValue && r.VramTotalGb.Value > 0)
                    r.Vram = Clamp(r.VramUsedGb.Value / r.VramTotalGb.Value * 100);
                last = r;
                if (disposeWanted) Free();
            }
            // Dispose came while this round held the counters: they are freed now.
            if (disposeWanted && System.Threading.Monitor.TryEnter(gate))
            {
                try { Free(); }
                finally { System.Threading.Monitor.Exit(gate); }
            }
        }

        static double Clamp(double v) { return Math.Max(0, Math.Min(100, v)); }

        void ReadCpu(Readings r, ulong tick)
        {
            try
            {
                if (cpu == null)
                {
                    if (tick < cpuRetryAt) return;
                    cpuRetryAt = tick + RetryMs;
                    if (PerformanceCounterCategory.Exists("Processor Information"))
                    {
                        try { cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true); cpu.NextValue(); }
                        catch (Exception) { if (cpu != null) cpu.Dispose(); cpu = null; }
                    }
                    if (cpu == null && PerformanceCounterCategory.Exists("Processor"))
                        cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                    if (cpu == null) return;
                    cpuPrimed = false;
                }
                float v = cpu.NextValue();
                // The first value of a counter is always 0: it needs two samples. That round has no reading.
                if (!cpuPrimed) { cpuPrimed = true; return; }
                if (float.IsNaN(v) || float.IsInfinity(v)) return;
                r.Cpu = Clamp(v);
            }
            catch (Exception)
            {
                if (cpu != null) cpu.Dispose();
                cpu = null;
            }
        }

        /// <summary>Memory in use: total less available, as Task Manager shows it.</summary>
        static void ReadMemory(Readings r)
        {
            try
            {
                var m = new Native.MEMORYSTATUSEX();
                m.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
                if (!Native.GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return;
                double total = m.ullTotalPhys, used = total - Math.Min(total, (double)m.ullAvailPhys);
                r.Memory = Clamp(used / total * 100);
                r.MemTotalGb = total / Gb;
                r.MemUsedGb = used / Gb;
            }
            catch (Exception) { }
        }

        static void ReadDrive(Readings r)
        {
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                double total = d.TotalSize, free = d.TotalFreeSpace;
                if (total <= 0) return;
                r.DriveUsed = Clamp((total - free) / total * 100);
                r.DriveFreeGb = free / Gb;
            }
            catch (Exception) { }
        }

        static void ReadBattery(Readings r)
        {
            try
            {
                var power = SystemInformation.PowerStatus;
                var status = power.BatteryChargeStatus;
                if ((status & BatteryChargeStatus.NoSystemBattery) != 0 || status == BatteryChargeStatus.Unknown) return;
                float share = power.BatteryLifePercent;
                if (share < 0 || share > 1) return;
                r.Battery = (int)Math.Round(share * 100);
                if (power.PowerLineStatus == PowerLineStatus.Online) r.Charging = true;
                else if (power.PowerLineStatus == PowerLineStatus.Offline) r.Charging = false;
                r.BatteryCharging = (status & BatteryChargeStatus.Charging) != 0;
            }
            catch (Exception) { }
        }

        static void ReadNetwork(Readings r)
        {
            try
            {
                bool online = false;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        if (nic.GetIPProperties().GatewayAddresses.Count > 0) { online = true; break; }
                    }
                    catch (Exception) { }
                }
                r.Online = online;
            }
            catch (Exception) { }
        }

        /// <summary>
        /// The hottest thermal zone that reads sensibly. A zone gives tenths of a kelvin ("High Precision Temperature") or
        /// kelvin ("Temperature"); one outside 1-120 °C counts as absent.
        /// </summary>
        void ReadThermal(Readings r, ulong tick)
        {
            if (tick < thermalRetryAt) return;
            try
            {
                var all = new PerformanceCounterCategory("Thermal Zone Information").ReadCategory();
                var fine = all["High Precision Temperature"];
                var coarse = all["Temperature"];
                double? hottest = null;
                var names = new List<string>();
                if (fine != null) foreach (string name in fine.Keys) names.Add(name);
                if (coarse != null) foreach (string name in coarse.Keys) if (!names.Contains(name)) names.Add(name);
                foreach (var name in names)
                {
                    double kelvin;
                    if (fine != null && fine.Contains(name) && fine[name].RawValue > 0) kelvin = fine[name].RawValue / 10.0;
                    else if (coarse != null && coarse.Contains(name) && coarse[name].RawValue > 0) kelvin = coarse[name].RawValue;
                    else continue;
                    double c = kelvin - 273.15;
                    if (c < 1 || c > 120) continue;
                    if (!hottest.HasValue || c > hottest.Value) hottest = c;
                }
                r.SystemC = hottest;
            }
            catch (Exception) { thermalRetryAt = tick + RetryMs; }
        }

        /// <summary>
        /// The busiest graphics adapter: each adapter's 3D engines summed over the time since the last round, capped at
        /// 100. The whole category is read in one call (a millisecond once loaded), so the list of engines is new each round.
        /// </summary>
        void ReadGpu(Readings r, ulong tick)
        {
            if (tick < gpuRetryAt) return;
            try
            {
                var all = new PerformanceCounterCategory("GPU Engine").ReadCategory();
                var use = all["Utilization Percentage"];
                if (use == null) { gpuBefore = null; return; }
                var now = new Dictionary<string, CounterSample>();
                var perAdapter = new Dictionary<string, double>();
                bool any = false;
                foreach (string name in use.Keys)
                {
                    if (!name.EndsWith("engtype_3d", StringComparison.OrdinalIgnoreCase)) continue;
                    var sample = use[name].Sample;
                    now[name] = sample;
                    any = true;
                    CounterSample before;
                    if (gpuBefore == null || !gpuBefore.TryGetValue(name, out before)) continue;
                    float share = CounterSample.Calculate(before, sample);
                    if (float.IsNaN(share) || float.IsInfinity(share)) continue;
                    string adapter = Adapter(name);
                    double sum;
                    perAdapter.TryGetValue(adapter, out sum);
                    perAdapter[adapter] = sum + share;
                }
                bool first = gpuBefore == null;
                gpuBefore = now;
                if (!any || first) return;
                double busiest = 0;
                foreach (var v in perAdapter.Values) busiest = Math.Max(busiest, v);
                r.Gpu = Clamp(busiest);
            }
            catch (Exception) { gpuBefore = null; gpuRetryAt = tick + RetryMs; }
        }

        /// <summary>The adapter part of an engine's name ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D" is "luid_0x0_0x1_phys_0").</summary>
        static string Adapter(string engine)
        {
            int from = engine.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            int to = engine.IndexOf("_eng_", StringComparison.OrdinalIgnoreCase);
            return from >= 0 && to > from ? engine.Substring(from, to - from).ToLowerInvariant() : engine.ToLowerInvariant();
        }

        void ReadVram(Readings r, ulong tick)
        {
            if (tick < vramRetryAt) return;
            try
            {
                var used = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory()["Dedicated Usage"];
                if (used == null) return;
                double most = -1;
                foreach (InstanceData d in used.Values) most = Math.Max(most, d.RawValue);
                if (most >= 0) r.VramUsedGb = most / Gb;
            }
            catch (Exception) { vramRetryAt = tick + RetryMs; }
        }

        // ---- nvidia-smi ----

        /// <summary>Only these two places: never found through PATH or a shell.</summary>
        static string FindHelper()
        {
            var places = new List<string>();
            string programs = Environment.GetEnvironmentVariable("ProgramFiles");
            string windows = Environment.GetEnvironmentVariable("SystemRoot");
            if (!string.IsNullOrEmpty(programs)) places.Add(Path.Combine(programs, "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"));
            if (!string.IsNullOrEmpty(windows)) places.Add(Path.Combine(windows, "System32", "nvidia-smi.exe"));
            foreach (var p in places)
            {
                try { if (File.Exists(p)) return p; }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>The panel opened: a back-off after a hung nvidia-smi ends (it is tried again, once).</summary>
        public static void HelperBackOffEnds() { helperBackOffUntil = 0; }

        void ReadHelper(Readings r, ulong tick, ulong everyMs)
        {
            if (!helperLooked) { helperLooked = true; helper = FindHelper(); }
            if (helper == null) return;
            if (tick >= helperBackOffUntil && (!helperRan || tick - helperAt >= everyMs))
            {
                helperRan = true;
                helperAt = tick;
                bool hung = RunHelper();
                helperAt = Native.GetTickCount64();
                helperKeepMs = everyMs + HelperKeepExtraMs;
                // One that had to be killed is not run again for 10 minutes, or until the panel is next opened.
                if (hung) helperBackOffUntil = helperAt + HelperBackOffMs;
            }
            // Between runs the last answer stands until the next is due (and a little more); an older one is not used.
            if (helperGotAt == 0 || Native.GetTickCount64() - helperGotAt > helperKeepMs) return;
            r.GpuC = helperC;
            // Graphics memory used and its total from the same card's line; then Windows' own figure is not used.
            if (helperUsedMb.HasValue && helperTotalMb.HasValue)
            {
                r.VramUsedGb = helperUsedMb.Value / 1024.0;
                r.VramTotalGb = helperTotalMb.Value / 1024.0;
            }
        }

        static double? Number(string text, double min, double max)
        {
            double v;
            if (!double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return null;
            return v >= min && v <= max ? v : (double?)null;
        }

        /// <summary>Runs nvidia-smi once. True when it did not end in 3 s and had to be killed.</summary>
        bool RunHelper()
        {
            helperC = null;
            helperUsedMb = null;
            helperTotalMb = null;
            try
            {
                var info = new ProcessStartInfo(helper, "--query-gpu=temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    WorkingDirectory = Path.GetDirectoryName(helper)
                };
                // Nothing of the bot's own goes with it.
                var names = new List<string>();
                foreach (string key in info.EnvironmentVariables.Keys) if (key.StartsWith("MINI_BOT", StringComparison.OrdinalIgnoreCase)) names.Add(key);
                foreach (var key in names) info.EnvironmentVariables.Remove(key);
                string text;
                using (var p = Process.Start(info))
                {
                    if (p == null) return false;
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(HelperTimeoutMs))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        try { p.WaitForExit(1000); } catch (Exception) { }
                        return true;
                    }
                    if (!output.Wait(1000)) return false;
                    text = output.Result ?? "";
                }
                // One line per card: "45, 312, 4096". The hottest card's temperature; the memory of the card with the
                // most, used and total from that one line.
                foreach (var line in text.Split('\n'))
                {
                    var parts = line.Split(',');
                    if (parts.Length < 3) continue;
                    var c = Number(parts[0], 1, 120);
                    if (c.HasValue && (!helperC.HasValue || c.Value > helperC.Value)) helperC = c;
                    var used = Number(parts[1], 0, 1e7);
                    var total = Number(parts[2], 1, 1e7);
                    if (used.HasValue && total.HasValue && (!helperTotalMb.HasValue || total.Value > helperTotalMb.Value))
                    {
                        helperTotalMb = total;
                        helperUsedMb = Math.Min(used.Value, total.Value);
                    }
                }
                helperGotAt = Native.GetTickCount64();
            }
            catch (Exception) { }
            return false;
        }
        // ---- a quick look for one number, with no counters (Customize's Play, the practice switch) ----

        /// <summary>Battery, memory and the system drive only: each a single cheap call, safe on the window thread.</summary>
        public static Readings Quick()
        {
            var r = new Readings { At = DateTime.UtcNow, Up = TimeSpan.FromMilliseconds(Native.GetTickCount64()) };
            ReadMemory(r);
            ReadDrive(r);
            ReadBattery(r);
            return r;
        }

        // ---- freeing ----

        /// <summary>Frees the counters now, or, while a round is being read, as soon as it ends. Never waits.</summary>
        public void Dispose()
        {
            disposeWanted = true;
            if (!System.Threading.Monitor.TryEnter(gate)) return;
            try { Free(); }
            finally { System.Threading.Monitor.Exit(gate); }
        }

        void Free()
        {
            if (freed) return;
            freed = true;
            if (cpu != null) { try { cpu.Dispose(); } catch (Exception) { } cpu = null; }
            gpuBefore = null;
            last = null;
        }
    }
}
