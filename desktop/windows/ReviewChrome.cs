using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class ReviewStyle
{
    internal static Color Canvas = Color.FromArgb(242, 244, 246);
    internal static Color Panel = Color.White;
    internal static Color Ink = Color.FromArgb(25, 37, 52);
    internal static Color Line = Color.FromArgb(182, 195, 210);
    internal static Color Accent = Color.FromArgb(7, 90, 182);
    internal static Color Selected = Color.FromArgb(230, 240, 252);
    internal static Color Muted = Color.FromArgb(62, 82, 106);
    internal static Font Mono = new Font("Consolas", 9);
    internal static Font Body = new Font("Segoe UI", 9);
    internal static Font Bold = new Font("Segoe UI", 9, FontStyle.Bold);

    internal static void Theme(bool light)
    {
        Canvas = ColorTranslator.FromHtml(light ? "#F2F4F6" : "#171D26");
        Panel = ColorTranslator.FromHtml(light ? "#FFFFFF" : "#202A35");
        Ink = ColorTranslator.FromHtml(light ? "#192534" : "#E4EDF7");
        Line = ColorTranslator.FromHtml(light ? "#B6C3D2" : "#535F72");
        Accent = ColorTranslator.FromHtml(light ? "#075AB6" : "#8BC0FF");
        Selected = ColorTranslator.FromHtml(light ? "#E6F0FC" : "#263D58");
        Muted = ColorTranslator.FromHtml(light ? "#3E526A" : "#B7C8DB");
    }

    internal static void Apply(Control control)
    {
        if (control is ReviewButton) control.Invalidate();
        else {
            control.ForeColor = Ink;
            control.BackColor = Equals(control.Tag, "panel") || control is TextBox || control is RichTextBox || control is ComboBox ||
                control is TabControl || control is TabPage || control is TreeView ? Panel : Canvas;
        }
        foreach (Control child in control.Controls) Apply(child);
    }

    internal static GraphicsPath Outline(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0) return path;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

sealed class ReviewButton : Button
{
    internal bool Primary { get; set; }
    internal bool Tab { get; set; }
    internal bool SelectedTab { get; set; }
    bool hovered;

    internal ReviewButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Font = ReviewStyle.Body;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color fill = Primary ? Color.FromArgb(7, 90, 182) : hovered && Enabled ? ReviewStyle.Selected : ReviewStyle.Panel;
        Color ink = Primary ? Color.White : Enabled ? ReviewStyle.Ink : ReviewStyle.Muted;
        e.Graphics.Clear(Parent != null ? Parent.BackColor : ReviewStyle.Canvas);
        if (Tab) {
            TextRenderer.DrawText(e.Graphics, Text, SelectedTab ? ReviewStyle.Bold : Font, ClientRectangle,
                ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (SelectedTab) {
                using (var stripe = new SolidBrush(ReviewStyle.Accent)) e.Graphics.FillRectangle(stripe, 0, Height - 3, Width, 3);
            }
            return;
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = ReviewStyle.Outline(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), e.Graphics.DpiX / 16))
        using (var paint = new SolidBrush(fill))
        using (var line = new Pen(Primary || Focused ? ReviewStyle.Accent : ReviewStyle.Line))
        {
            e.Graphics.FillPath(paint, shape);
            e.Graphics.DrawPath(line, shape);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

sealed class ReviewMeter : Control
{
    internal int Done;
    internal int Total;

    internal ReviewMeter()
    {
        AccessibleRole = AccessibleRole.ProgressBar;
        Font = ReviewStyle.Bold;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent.BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = ReviewStyle.Outline(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 7))
        using (var fill = new SolidBrush(ReviewStyle.Panel))
        using (var border = new Pen(ReviewStyle.Line))
        using (var track = new SolidBrush(ReviewStyle.Line))
        using (var value = new SolidBrush(ReviewStyle.Accent))
        {
            e.Graphics.FillPath(fill, shape);
            e.Graphics.DrawPath(border, shape);
            int length = Math.Max(0, Width - 18);
            e.Graphics.FillRectangle(track, 9, Height - 11, length, 4);
            if (Total > 0) e.Graphics.FillRectangle(value, 9, Height - 11, length * Done / Total, 4);
        }
        var label = Total == 0 ? "Changed files" : Total == Done ? "All boxes approved" : (Total - Done) + (Total - Done == 1 ? " box left" : " boxes left");
        TextRenderer.DrawText(e.Graphics, label, Font, new Rectangle(8, 3, Width - 47, 21), ReviewStyle.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, Done + "/" + Total, ReviewStyle.Mono,
            new Rectangle(Width - 47, 3, 39, 21), ReviewStyle.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}
sealed class ReviewEntry : Panel
{
    internal ReviewEntry()
    {
        DoubleBuffered = true;
        BackColor = ReviewStyle.Canvas;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : ReviewStyle.Canvas);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = ReviewStyle.Outline(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), e.Graphics.DpiX / 16))
        using (var fill = new SolidBrush(ReviewStyle.Panel))
        using (var line = new Pen(ReviewStyle.Line))
        {
            e.Graphics.FillPath(fill, shape);
            e.Graphics.DrawPath(line, shape);
        }
    }
}
