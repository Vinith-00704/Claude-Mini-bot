// The cushion's own window, the pane that it and Mini are drawn on, and the clock that draws them once per screen refresh.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>
    /// A see-through window whose picture and place change together, in one call, so that nothing trembles as it moves. The
    /// picture lives in memory Windows reads directly: no copy is made for each frame.
    /// </summary>
    public class Pane : LayeredForm
    {
        IntPtr dc, bitmap, before;
        Bitmap canvas;
        Graphics g;
        int left, top;
        protected int PaneWidth, PaneHeight;

        /// <summary>Gives the pane its size; what was drawn is gone when it changes.</summary>
        protected void Room(int width, int height)
        {
            if (canvas != null && width == PaneWidth && height == PaneHeight) return;
            Free();
            PaneWidth = width;
            PaneHeight = height;
            var info = new Native.BITMAPINFO { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            IntPtr bits;
            dc = Native.CreateCompatibleDC(IntPtr.Zero);
            bitmap = Native.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
            before = Native.SelectObject(dc, bitmap);
            canvas = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            g = Graphics.FromImage(canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        }

        /// <summary>An empty picture whose top left is at (x, y) of the screen: what is drawn next is in screen coordinates.</summary>
        protected Graphics Begin(int x, int y)
        {
            left = x;
            top = y;
            g.ResetTransform();
            g.Clear(Color.Transparent);
            g.TranslateTransform(-x, -y);
            return g;
        }

        protected void Finish(int opacity100)
        {
            if (!IsHandleCreated) return;
            g.Flush(FlushIntention.Sync);
            var at = new Native.POINT { x = left, y = top };
            var size = new Native.SIZE { cx = PaneWidth, cy = PaneHeight };
            var from = new Native.POINT();
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER, AlphaFormat = Native.AC_SRC_ALPHA,
                SourceConstantAlpha = (byte)(255 * Math.Max(20, Math.Min(100, opacity100)) / 100)
            };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, dc, ref from, 0, ref blend, Native.ULW_ALPHA);
        }

        void Free()
        {
            if (g != null) g.Dispose();
            if (canvas != null) canvas.Dispose();
            g = null;
            canvas = null;
            if (dc != IntPtr.Zero)
            {
                Native.SelectObject(dc, before);
                Native.DeleteObject(bitmap);
                Native.DeleteDC(dc);
                dc = IntPtr.Zero;
            }
        }

        protected override void Dispose(bool disposing)
        {
            Free();
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
    }

    /// <summary>The cushion. It never takes the keyboard, and Mini's own window always lies over it.</summary>
    public class CushionWindow : Pane
    {
        /// <summary>The left button went down on it, there on the screen.</summary>
        public event Action<Point> Pressed;
        public event Action<Point> MenuRequested;
        string drawn = "";

        public CushionWindow() { Text = "Mini's cushion"; }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_NOACTIVATE;
                return p;
            }
        }

        /// <summary>The room under the cushion for its shadow and the name.</summary>
        public static int Under(double k) { return (int)Math.Ceiling(8 * k) + Painter.LabelHeight(); }

        /// <summary>Draws it where the model has it, with `name` under it (null for none), if anything changed.</summary>
        public void Draw(SeatModel m, Look look, string name, int opacity100, bool force)
        {
            double k = m.K;
            string key = m.Seat.X.ToString("0.0") + "," + m.Seat.Y.ToString("0.0") + "," + m.Sink.Value.ToString("0.0") + "," + m.Tilt.Value.ToString("0.0")
                + "," + k + "|" + name + "|" + opacity100 + "|" + (m.Trip == Trip.None && !m.Dropping);
            if (!force && key == drawn) return;
            drawn = key;
            int wide = Math.Max((int)Math.Ceiling(204 * k), Painter.WindowSize(look).Width);
            Room(wide, (int)Math.Ceiling((40 + SeatModel.Tall) * k) + Under(k) + 4);
            int x = (int)Math.Round(m.Seat.X) - wide / 2, y = (int)Math.Floor(m.Seat.Y - 40 * k);
            var g = Begin(x, y);
            SeatArt.Cushion(g, m, false);
            if (name != null)
            {
                g.TranslateTransform(x, 0);
                Painter.DrawName(g, name, wide, (float)(Math.Round(m.Seat.Y + (SeatModel.Tall + 5) * k)));
            }
            Finish(opacity100);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Pressed != null) Pressed(PointToScreen(e.Location));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right && MenuRequested != null) MenuRequested(PointToScreen(e.Location));
        }
    }

    /// <summary>
    /// Calls the window thread once per screen refresh while it runs, and sleeps otherwise. While a call waits to be
    /// taken or is being drawn no other is made, so a slow PC draws fewer frames and the window thread always gets to the mouse.
    /// </summary>
    public class FrameClock : IDisposable
    {
        readonly Action frame;
        readonly SynchronizationContext ui;
        readonly ManualResetEvent go = new ManualResetEvent(false);
        volatile bool waiting, done;
        public bool Running { get; private set; }

        public FrameClock(SynchronizationContext ui, Action frame)
        {
            this.ui = ui;
            this.frame = frame;
            new Thread(Loop) { IsBackground = true, Name = "Mini frames" }.Start();
        }

        public void Run() { if (!Running && !done) { Running = true; go.Set(); } }
        public void Stop() { if (Running) { Running = false; go.Reset(); } }

        void Loop()
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                go.WaitOne();
                if (done) return;
                double before = watch.Elapsed.TotalMilliseconds;
                int failed = Native.DwmFlush();
                // With the screen off there is no refresh to wait for.
                if (failed != 0 || watch.Elapsed.TotalMilliseconds - before < 2) Thread.Sleep(failed != 0 ? 16 : 4);
                if (waiting || done) continue;
                waiting = true;
                try { ui.Post(delegate { try { if (!done && Running) frame(); } finally { waiting = false; } }, null); }
                catch (Exception) { waiting = false; }   // the window loop has ended
            }
        }

        public void Dispose()
        {
            done = true;
            Running = false;
            go.Set();
        }
    }
}
