using System;
using System.Windows.Forms;

sealed class LiveReviewSplit : SplitContainer
{
    public event Action<int> ResizeViewport;

    public event Action ResizeFrameChanged;

    bool dragging, framePending;
    int grabOffset, pendingPointer;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || IsSplitterFixed || Panel1Collapsed || Panel2Collapsed ||
            !SplitterRectangle.Contains(e.Location)) {
            base.OnMouseDown(e);
            return;
        }

        grabOffset = e.X - SplitterDistance;
        if (ResizeViewport != null) ResizeViewport(ClientSize.Width);
        dragging = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) {
            base.OnMouseMove(e);
            return;
        }

        pendingPointer = e.X;
        if (framePending) return;
        framePending = true;
        BeginInvoke((MethodInvoker)delegate {
            framePending = false;
            if (dragging) MoveDivider(pendingPointer);
        });
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) {
            base.OnMouseUp(e);
            return;
        }

        MoveDivider(e.X);
        FinishDrag();
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture && dragging) FinishDrag();
        base.OnMouseCaptureChanged(e);
    }

    void FinishDrag()
    {
        dragging = false;
        if (ResizeViewport != null) ResizeViewport(0);
    }

    void MoveDivider(int x)
    {
        int maximum = ClientSize.Width - SplitterWidth - Panel2MinSize;
        if (maximum < Panel1MinSize) return;
        int distance = Math.Max(Panel1MinSize, Math.Min(maximum, x - grabOffset));
        if (distance == SplitterDistance) return;
        SplitterDistance = distance;
        if (ResizeFrameChanged != null) ResizeFrameChanged();
    }
}
