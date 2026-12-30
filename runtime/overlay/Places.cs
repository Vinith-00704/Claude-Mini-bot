// Where Mini may stand when it leaves its spot: the taskbar, the top edge of a window, the edge of the screen, beside
// the pointer, and home.
//
// Windows are read as rectangles and stacking order only (no titles, no contents, no pixels), only when a move asks
// (Find, Follow, StillThere), and never more than 4 times a second: a list younger than 250 ms is used again.
//
// A window counts when it is visible, not minimized, not cloaked, has a caption, is not a tool window, is not one of
// the bot's own, is at least 200 x 120 and is not maximized (a maximized window has no top edge: the taskbar is used).
// A spot on a top edge is usable when the bot placed there (feet on the edge) is inside the work area of the monitor
// that holds home, covers no window in front of that one, keeps off the caption buttons (the right-hand 150 px of the
// edge), and touches nothing the bot must keep clear of (the prompt panel, the preview, the place the person types,
// the pointer, the strip where the access badge shows).
//
// "The bot" here is its window measured down to its feet: its width, and the height from the window's top to the
// line its feet stand on. Points are where that window's top-left goes.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>Where a move can take the bot: the real desktop, or the small one in Customize.</summary>
    public interface IStage
    {
        /// <summary>Where the person keeps the bot.</summary>
        Point Home { get; }
        /// <summary>A spot for the bot (`bot` is its size down to its feet) at a place, or null when there is none; `standingOn` is the window under its feet, if any.</summary>
        Point? Find(string place, Size bot, out IntPtr standingOn);
        /// <summary>Where a bot standing on a window at `now` is after that window moved (`now` when it did not), or null when the window is not there.</summary>
        Point? Follow(IntPtr standingOn, Point now);
        /// <summary>False when the window is gone, minimized, hidden or maximized.</summary>
        bool StillThere(IntPtr standingOn);
        /// <summary>The pointer, for eyes that follow it.</summary>
        Point Pointer { get; }
        /// <summary>Whether a held pose may take this rectangle: nothing to keep clear, and no window in front of the one stood on.</summary>
        bool Clear(Rectangle r, IntPtr standingOn);
        /// <summary>
        /// For a bot already there (riding a window, holding a pose): clear of what to keep clear and of windows in
        /// front, the pointer left out (the hand dragging the window, or reaching for Mini, is right there); with
        /// `inWorkArea`, also wholly inside the work area (a carried spot; a held pose has not moved, and may hang below
        /// the taskbar's edge or half off the screen's edge). `canFall` says whether the taskbar is straight below it.
        /// </summary>
        bool StillClear(Rectangle r, IntPtr standingOn, bool inWorkArea, out bool canFall);
        /// <summary>Whether a cushion that Mini put at `r` itself should not stay: a window came in front of the one it stands on, the person types there, or it is not wholly on the screen.</summary>
        bool InTheWay(Rectangle r, IntPtr standingOn);
    }

    public static class Places
    {
        static uint ownId;

        /// <summary>This process's id, read once.</summary>
        public static uint OwnId
        {
            get
            {
                if (ownId == 0) using (var me = Process.GetCurrentProcess()) ownId = (uint)me.Id;
                return ownId;
            }
        }

        /// <summary>
        /// A full-screen window in front: a game, a video or a presentation (Windows says so, or the window in front
        /// covers its whole monitor and is not merely maximized). The desktop itself and the bot's own windows are not.
        /// </summary>
        public static bool FullScreenInFront()
        {
            int state;
            if (Native.SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3 || state == 4)) return true;
            IntPtr front = Native.GetForegroundWindow();
            if (front == IntPtr.Zero) return false;
            uint pid, shellPid;
            Native.GetWindowThreadProcessId(front, out pid);
            if (pid == OwnId) return false;
            IntPtr shell = Native.GetShellWindow();
            if (shell != IntPtr.Zero)
            {
                Native.GetWindowThreadProcessId(shell, out shellPid);
                if (shellPid == pid) return false;   // the desktop
            }
            Native.RECT r;
            if (!Native.GetWindowRect(front, out r)) return false;
            var monitor = Screen.FromHandle(front).Bounds;
            bool covers = r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
            if (!covers) return false;
            bool caption = (Native.GetWindowLong(front, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION;
            return !(caption && Native.IsZoomed(front));
        }

        /// <summary>The taskbar's rectangle on a monitor, or an empty one when it has none showing (one that hides itself).</summary>
        public static Rectangle Taskbar(Screen on)
        {
            if (on.Primary)
            {
                var data = new Native.APPBARDATA();
                data.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.APPBARDATA));
                if (Native.SHAppBarMessage(Native.ABM_GETTASKBARPOS, ref data) != UIntPtr.Zero)
                {
                    var r = Rectangle.FromLTRB(data.rc.Left, data.rc.Top, data.rc.Right, data.rc.Bottom);
                    if (r.IntersectsWith(on.Bounds) && !on.WorkingArea.Contains(r)) return r;
                }
            }
            // The widest strip between the monitor's edge and its work area.
            var b = on.Bounds;
            var w = on.WorkingArea;
            var strips = new[]
            {
                Rectangle.FromLTRB(b.Left, w.Bottom, b.Right, b.Bottom),
                Rectangle.FromLTRB(b.Left, b.Top, b.Right, w.Top),
                Rectangle.FromLTRB(b.Left, b.Top, w.Left, b.Bottom),
                Rectangle.FromLTRB(w.Right, b.Top, b.Right, b.Bottom)
            };
            var best = strips.OrderByDescending(s => s.Width > 0 && s.Height > 0 ? Math.Min(s.Width, s.Height) : 0).First();
            return best.Width > 0 && best.Height > 0 ? best : Rectangle.Empty;
        }

        /// <summary>Where the person is typing, on the screen, or an empty rectangle when no caret shows.</summary>
        public static Rectangle Caret()
        {
            var info = new Native.GUITHREADINFO();
            info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.GUITHREADINFO));
            if (!Native.GetGUIThreadInfo(0, ref info) || info.hwndCaret == IntPtr.Zero) return Rectangle.Empty;
            var p = new Native.POINT { x = info.rcCaret.Left, y = info.rcCaret.Top };
            if (!Native.ClientToScreen(info.hwndCaret, ref p)) return Rectangle.Empty;
            return new Rectangle(p.x, p.y, Math.Max(1, info.rcCaret.Right - info.rcCaret.Left), Math.Max(1, info.rcCaret.Bottom - info.rcCaret.Top));
        }

        /// <summary>Whether Windows' animation effects are on (Settings, Accessibility, Visual effects).</summary>
        public static bool AnimationsOn()
        {
            int on;
            return !Native.SystemParametersInfo(Native.SPI_GETCLIENTAREAANIMATION, 0, out on, 0) || on != 0;
        }
    }

    /// <summary>The real desktop.</summary>
    public class RealStage : IStage
    {
        class Seen
        {
            public IntPtr Handle;
            public Rectangle Bounds;
            public bool Counts;   // it has a top edge Mini may stand on
        }

        readonly Func<Point> home;
        readonly Func<Rectangle[]> keepClear;
        readonly Func<Point> now;
        readonly Random random = new Random();
        readonly uint ownPid = Places.OwnId;
        readonly Dictionary<IntPtr, Rectangle> known = new Dictionary<IntPtr, Rectangle>();
        List<Seen> windows;
        ulong readAt;

        public RealStage(Func<Point> home, Func<Rectangle[]> keepClear) : this(home, keepClear, null) { }

        /// <summary>`now` is where the bot's window is, for the screen edge at its height.</summary>
        public RealStage(Func<Point> home, Func<Rectangle[]> keepClear, Func<Point> now)
        {
            this.home = home;
            this.keepClear = keepClear;
            this.now = now;
        }

        public Point Home { get { return home(); } }

        public Point Pointer { get { return Cursor.Position; } }

        /// <summary>The visible top-level windows, front first, read again only when the last list is 250 ms old.</summary>
        List<Seen> Windows()
        {
            ulong tick = Native.GetTickCount64();
            if (windows != null && tick - readAt < 250) return windows;
            var list = new List<Seen>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == ownPid) return true;
                int style = Native.GetWindowLong(h, Native.GWL_STYLE);
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                if ((style & Native.WS_CAPTION) != Native.WS_CAPTION || (ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                Native.RECT r;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
                var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (bounds.Width <= 0 || bounds.Height <= 0) return true;
                list.Add(new Seen
                {
                    Handle = h,
                    Bounds = bounds,
                    Counts = bounds.Width >= 200 && bounds.Height >= 120 && !Native.IsZoomed(h)
                });
                return true;
            }, IntPtr.Zero);
            windows = list;
            readAt = tick;
            return list;
        }

        Rectangle WorkArea { get { return Screen.FromPoint(home()).WorkingArea; } }

        /// <summary>What to keep clear, and the pointer grown by Ui.Px(80): Mini never goes to a spot under it.</summary>
        static Rectangle[] WithPointer(Rectangle[] keep)
        {
            var p = Cursor.Position;
            int m = Ui.Px(80);
            var all = new List<Rectangle>(keep);
            all.Add(new Rectangle(p.X - m, p.Y - m, 2 * m + 1, 2 * m + 1));
            return all.ToArray();
        }

        bool Touches(Rectangle r, Rectangle[] keep)
        {
            foreach (var k in keep) if (!k.IsEmpty && k.IntersectsWith(r)) return true;
            return false;
        }

        /// <summary>Covers no window in front of window number `index` (all of them when it is -1).</summary>
        static bool Uncovered(Rectangle r, List<Seen> list, int index)
        {
            int end = index < 0 ? list.Count : index;
            for (int j = 0; j < end; j++) if (list[j].Bounds.IntersectsWith(r)) return false;
            return true;
        }

        public Point? Find(string place, Size bot, out IntPtr standingOn)
        {
            standingOn = IntPtr.Zero;
            var work = WorkArea;
            var keep = WithPointer(keepClear());
            switch (place)
            {
                case "home":
                    return home();
                case "floor":
                    // Straight down from home, whatever is there: for a cushion whose window is gone.
                    return new Point(Math.Max(work.Left, Math.Min(home().X, work.Right - bot.Width)), work.Bottom - bot.Height);
                case "taskbar":
                    {
                        int y = work.Bottom - bot.Height;
                        int span = work.Width - bot.Width;
                        if (span < 0) return null;
                        for (int tries = 0; tries < 16; tries++)
                        {
                            int x = work.Left + random.Next(span + 1);
                            if (!Touches(new Rectangle(x, y, bot.Width, bot.Height), keep)) return new Point(x, y);
                        }
                        return null;
                    }
                case "screen-edge":
                    {
                        int at = now != null ? now().Y : home().Y;
                        // At its height, but below the strip at the top where the access badge shows.
                        int y = Math.Max(work.Top + Ui.Px(40), Math.Min(at, work.Bottom - bot.Height));
                        var sides = random.Next(2) == 0 ? new[] { -1, 1 } : new[] { 1, -1 };
                        foreach (var side in sides)
                        {
                            int x = side < 0 ? work.Left - bot.Width / 2 : work.Right - bot.Width / 2;
                            var r = new Rectangle(x, y, bot.Width, bot.Height);
                            var shown = Rectangle.Intersect(r, work);
                            var hidden = side < 0 ? Rectangle.FromLTRB(r.Left, r.Top, work.Left, r.Bottom) : Rectangle.FromLTRB(work.Right, r.Top, r.Right, r.Bottom);
                            // The hidden half must be off every screen, not on the next monitor.
                            if (Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(hidden))) continue;
                            if (!Touches(shown, keep)) return new Point(x, y);
                        }
                        return null;
                    }
                case "cursor":
                    {
                        var p = Cursor.Position;
                        if (!work.Contains(p)) return null;
                        var sides = random.Next(2) == 0 ? new[] { -1, 1 } : new[] { 1, -1 };
                        foreach (var side in sides)
                        {
                            int gap = Ui.Px(80) + random.Next(Ui.Px(80) + 1);
                            int x = side > 0 ? p.X + gap : p.X - gap - bot.Width;
                            int y = Math.Max(work.Top, Math.Min(p.Y - bot.Height / 2, work.Bottom - bot.Height));
                            var r = new Rectangle(x, y, bot.Width, bot.Height);
                            if (work.Contains(r) && !r.Contains(p) && !Touches(r, keep)) return new Point(x, y);
                        }
                        return null;
                    }
                case "window-top":
                    {
                        var list = Windows();
                        var edges = new List<KeyValuePair<Seen, List<int>>>();
                        int step = Math.Max(4, Ui.Px(12));
                        for (int i = 0; i < list.Count; i++)
                        {
                            var w = list[i];
                            if (!w.Counts) continue;
                            int y = w.Bounds.Top - bot.Height;
                            int from = Math.Max(w.Bounds.Left, work.Left);
                            int to = Math.Min(w.Bounds.Right - Ui.Px(150), work.Right) - bot.Width;
                            if (y < work.Top || w.Bounds.Top > work.Bottom || to < from) continue;
                            var spots = new List<int>();
                            for (int x = from; x <= to; x += step)
                            {
                                var r = new Rectangle(x, y, bot.Width, bot.Height);
                                if (work.Contains(r) && Uncovered(r, list, i) && !Touches(r, keep)) spots.Add(x);
                            }
                            if (spots.Count > 0) edges.Add(new KeyValuePair<Seen, List<int>>(w, spots));
                        }
                        if (edges.Count == 0) return null;
                        var edge = edges[random.Next(edges.Count)];
                        standingOn = edge.Key.Handle;
                        known[edge.Key.Handle] = edge.Key.Bounds;
                        return new Point(edge.Value[random.Next(edge.Value.Count)], edge.Key.Bounds.Top - bot.Height);
                    }
            }
            return null;
        }

        Seen Of(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return null;
            foreach (var w in Windows()) if (w.Handle == handle) return w;
            return null;
        }

        public Point? Follow(IntPtr standingOn, Point at)
        {
            var w = Of(standingOn);
            if (w == null) return null;
            // Where it is now, not a quarter of a second ago: the cushion keeps up with a window that is dragged.
            Native.RECT now;
            if (Native.DwmGetWindowAttribute(standingOn, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out now, 16) == 0 && now.Right > now.Left)
                w.Bounds = Rectangle.FromLTRB(now.Left, now.Top, now.Right, now.Bottom);
            Rectangle before;
            if (!known.TryGetValue(standingOn, out before)) before = w.Bounds;
            known[standingOn] = w.Bounds;
            if (known.Count > 16) { known.Clear(); known[standingOn] = w.Bounds; }
            if (before == w.Bounds) return at;
            // A window dragged or resized carries Mini: it keeps its place from the left end of the edge.
            return new Point(at.X + w.Bounds.Left - before.Left, at.Y + w.Bounds.Top - before.Top);
        }

        public bool StillClear(Rectangle r, IntPtr standingOn, bool inWorkArea, out bool canFall)
        {
            var work = WorkArea;
            canFall = r.Left >= work.Left && r.Right <= work.Right && r.Bottom <= work.Bottom;
            if ((inWorkArea && !work.Contains(r)) || Touches(r, keepClear())) return false;
            if (standingOn == IntPtr.Zero) return true;
            var list = Windows();
            int index = list.FindIndex(w => w.Handle == standingOn);
            return index < 0 || Uncovered(r, list, index);
        }

        public bool InTheWay(Rectangle r, IntPtr standingOn)
        {
            if (!WorkArea.Contains(r)) return true;
            // The lower part, where the cushion and Mini are: over it is only room for a hat.
            var solid = Rectangle.FromLTRB(r.Left, r.Top + r.Height / 3, r.Right, r.Bottom);
            var caret = Places.Caret();
            if (!caret.IsEmpty && Rectangle.Inflate(caret, Ui.Px(40), Ui.Px(24)).IntersectsWith(solid)) return true;
            if (standingOn == IntPtr.Zero) return false;
            var list = Windows();
            int index = list.FindIndex(w => w.Handle == standingOn);
            return index > 0 && !Uncovered(solid, list, index);
        }

        public bool StillThere(IntPtr standingOn)
        {
            var w = Of(standingOn);
            return w != null && w.Counts;
        }

        public bool Clear(Rectangle r, IntPtr standingOn)
        {
            if (Touches(r, WithPointer(keepClear()))) return false;
            if (standingOn == IntPtr.Zero) return true;
            var list = Windows();
            int index = list.FindIndex(w => w.Handle == standingOn);
            return index >= 0 && Uncovered(r, list, index);
        }
    }
}
