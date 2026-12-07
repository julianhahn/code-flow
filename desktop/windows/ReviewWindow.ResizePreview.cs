using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    [DllImport("code-flow-map.dll")] static extern bool cf_map_copy_resize_frame(
        IntPtr window, IntPtr pixels, int stride, int width, int height);

    const uint RedrawResizeChildren = 0x0001 | 0x0080 | 0x0100; // INVALIDATE | ALLCHILDREN | UPDATENOW
    [DllImport("user32.dll")] static extern bool RedrawWindow(
        IntPtr window, IntPtr rect, IntPtr region, uint flags);

    DragPreview dividerPreview;

    void StartDividerPreview()
    {
        if (dividerPreview != null || IsDisposed || body.ClientSize.Width <= 0 ||
            body.ClientSize.Height <= 0) return;
        dividerPreview = new DragPreview {
            Bounds = body.Bounds, Anchor = AnchorStyles.Top | AnchorStyles.Left,
            AccessibleRole = AccessibleRole.None, TabStop = false,
        };
        DrawDividerPreview();
        if (dividerPreview.Frame == null) {
            dividerPreview.Dispose();
            dividerPreview = null;
            return;
        }
        body.Parent.Controls.Add(dividerPreview);
        dividerPreview.BringToFront();
        dividerPreview.Update();
    }

    void DrawDividerPreview()
    {
        if (dividerPreview == null || dividerPreview.IsDisposed) return;
        var size = body.ClientSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        var frame = dividerPreview.BackBuffer(size);
        body.DrawToBitmap(frame, new Rectangle(Point.Empty, size));
        var contents = frame.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, frame.PixelFormat);
        bool complete;
        try {
            complete = CopyResizeSurface(surface, surface.Available, contents) &&
                CopyResizeSurface(codeSurface, codeSurface.Available, contents);
        } finally {
            frame.UnlockBits(contents);
        }
        // Keep the previous complete frame if either GPU surface is recovering.
        if (!complete) return;
        if (diff.Visible) CaptureRichText(frame, body, Point.Empty, body.ClientRectangle);
        dividerPreview.PresentFrame();
    }

    bool CopyResizeSurface(Control view, bool available, BitmapData frame)
    {
        if (!available || !view.Visible) return true;
        var offset = body.PointToClient(view.PointToScreen(Point.Empty));
        if (offset.X < 0 || offset.Y < 0 || offset.X + view.Width > frame.Width ||
            offset.Y + view.Height > frame.Height || view.Width <= 0 || view.Height <= 0) return false;
        var pixels = IntPtr.Add(frame.Scan0, offset.Y * frame.Stride + offset.X * 4);
        return cf_map_copy_resize_frame(view.Handle, pixels, frame.Stride, view.Width, view.Height);
    }

    void StopDividerPreview()
    {
        var preview = dividerPreview;
        if (preview == null) return;
        dividerPreview = null;
        preview.Dispose();
        if (body.IsHandleCreated)
            RedrawWindow(body.Handle, IntPtr.Zero, IntPtr.Zero, RedrawResizeChildren);
    }

    sealed class DragPreview : Control
    {
        public Bitmap Frame { get; private set; }
        Bitmap backBuffer;

        public Bitmap BackBuffer(Size size)
        {
            if (backBuffer == null || backBuffer.Size != size) {
                if (backBuffer != null) backBuffer.Dispose();
                backBuffer = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
            }
            return backBuffer;
        }

        public void PresentFrame()
        {
            var previous = Frame;
            Frame = backBuffer;
            backBuffer = previous;
            Size = Frame.Size;
            Invalidate();
            Update();
        }

        public DragPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0084) {
                message.Result = new IntPtr(-1); // HTTRANSPARENT
                return;
            }
            base.WndProc(ref message);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Frame != null) e.Graphics.DrawImageUnscaled(Frame, 0, 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (Frame != null) Frame.Dispose();
                if (backBuffer != null) backBuffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
