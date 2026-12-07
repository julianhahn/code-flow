using System;
using System.Windows.Forms;

sealed class LiveReviewSplit : SplitContainer
{
    bool dragging;
    int grabOffset;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || IsSplitterFixed || Panel1Collapsed || Panel2Collapsed ||
            !SplitterRectangle.Contains(e.Location)) {
            base.OnMouseDown(e);
            return;
        }

        grabOffset = e.X - SplitterDistance;
        dragging = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) {
            base.OnMouseMove(e);
            return;
        }

        MoveDivider(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) {
            base.OnMouseUp(e);
            return;
        }

        MoveDivider(e.X);
        dragging = false;
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) dragging = false;
        base.OnMouseCaptureChanged(e);
    }

    void MoveDivider(int x)
    {
        int maximum = ClientSize.Width - SplitterWidth - Panel2MinSize;
        if (maximum < Panel1MinSize) return;
        int distance = Math.Max(Panel1MinSize, Math.Min(maximum, x - grabOffset));
        if (distance != SplitterDistance) SplitterDistance = distance;
    }
}
