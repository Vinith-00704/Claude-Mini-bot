// The floating character: a window with per-pixel transparency, so only the
// character is drawn and clicks on the empty corners pass through to whatever
// is underneath.
//
// It draws what SeatModel says (Seat.cs) and tells of a press; AppSeat.cs tells
// a click from a drag. Right-click asks for the quick-actions menu.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MiniBot
{
    /// <summary>A borderless window painted with a per-pixel alpha bitmap.</summary>
    public class LayeredForm : Form
    {
        public LayeredForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW;
                return p;
            }
        }

        public void SetBitmap(Bitmap bitmap, byte opacity)
        {
            if (!IsHandleCreated) return;
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBitmap);
                var size = new Native.SIZE { cx = bitmap.Width, cy = bitmap.Height };
                var source = new Native.POINT { x = 0, y = 0 };
                var blend = new Native.BLENDFUNCTION
                {
                    BlendOp = Native.AC_SRC_OVER, BlendFlags = 0, SourceConstantAlpha = opacity, AlphaFormat = Native.AC_SRC_ALPHA
                };
                Native.UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref size, memDc, ref source, 0, ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    Native.SelectObject(memDc, old);
                    Native.DeleteObject(hBitmap);
                }
                Native.DeleteDC(memDc);
            }
        }
    }

    public class BotWindow : Pane
    {
        /// <summary>The left button went down on Mini, there on the screen. AppSeat.cs follows the hand from then on.</summary>
        public event Action<Point> Pressed;
        public event Action<Point> MenuRequested;
        public event Action DropHover;                        // a drag with files is over the bot (raised again and again while it stays)
        public event Action<string[], PointF> FilesDropped;   // files or folders were dropped: their paths, and where on the bot

        public Look Look = new Look();
        public Meal Meal;           // while it is eating, or waiting for a drop
        public string Phase = "idle";
        public bool Listening;
        public int Opacity100 = 100;
        /// <summary>The hand holds Mini in the air.</summary>
        public bool IsDragging;
        /// <summary>The top left of Mini's body (Painter.WindowSize): the window is larger, with room for a parachute.</summary>
        public Point Body { get; private set; }

        string lastKey = "";
        bool hadMeal;

        public BotWindow()
        {
            Text = "Mini Bot";
            AllowDrop = true;
        }

        static bool HasFiles(DragEventArgs e) { return e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop); }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            Accept(e);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            Accept(e);
        }

        void Accept(DragEventArgs e)
        {
            e.Effect = HasFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
            if (e.Effect != DragDropEffects.None && DropHover != null) DropHover();
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            if (!HasFiles(e) || FilesDropped == null) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            FilesDropped(paths, new PointF(e.X - Body.X, e.Y - Body.Y));
        }

        /// <summary>Draws Mini where the model has it, if anything visible changed. `gaze` is where its eyes look in the air.</summary>
        public void Draw(SeatModel m, double t, Vec gaze, bool force)
        {
            if (Meal != null && Meal.Done) Meal = null;
            Look.Meal = Meal;
            Look.NoShadow = true;
            if ((Meal != null) != hadMeal) { hadMeal = Meal != null; force = true; }   // the last frame of a meal, and the plain bot after it
            Body = SeatArt.BodyAt(m, Look);
            bool crab = !Look.IsCustom && (Look.Avatar == "clawd" || Look.Avatar == "custom");
            // Null while the picture changes all the time.
            string pose = m.Moving || m.Puffs.Count > 0 ? null : crab ? Clawd.PoseKey(Look, Phase, Listening, t)
                : Painter.IsAnimated(Look, Phase, Listening) ? null : "";
            string key = Look.ArtKey + Look.Accent + Look.Size + Look.Idle + Look.Speed + Look.Reduced
                + Phase + Listening + Opacity100 + (Look.Override != null) + Body.X + "," + Body.Y + pose;
            if (!force && pose != null && key == lastKey) return;
            lastKey = pose == null ? "" : key;

            double k = m.K;
            Room((int)(360 * k), (int)(344 * k));
            var g = Begin((int)Math.Floor(m.At.X) - PaneWidth / 2, (int)Math.Floor(m.At.Y - 236 * k));
            SeatArt.Bot(g, m, Look, Phase, Listening, t, gaze);
            if (m.Sitting && !m.Dropping && m.Below.Target == 0) SeatArt.Cushion(g, m, true);
            SeatArt.Puffs(g, m);
            Finish(Opacity100);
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

    /// <summary>A small window that never takes the keyboard focus, for the access indicator.</summary>
    public class NoActivateForm : Form
    {
        public NoActivateForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                return p;
            }
        }
    }
}
