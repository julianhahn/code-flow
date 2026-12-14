using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class ReviewStyle
{
    internal static readonly System.Collections.Generic.Dictionary<string, Color[]> InboxColors =
        new System.Collections.Generic.Dictionary<string, Color[]>();
    internal static Color StackBlue, StackRail, StackPaper, StackCopy, StackMuted;
    internal static Color Canvas, Panel, Ink, Line, Accent, Selected, Muted, ActionColor, Marker;
    internal static readonly Font Mono = new Font("Consolas", 9.5f);
    internal static readonly Font Body = new Font("Arial", 10.5f);
    internal static readonly Font Bold = new Font("Arial", 10.5f, FontStyle.Bold);
    static readonly System.Collections.Generic.Dictionary<string,object> Tokens;

    static ReviewStyle()
    {
        using (var stream = typeof(ReviewStyle).Assembly.GetManifestResourceStream("CodeFlow.Tokens.json"))
        using (var reader = new System.IO.StreamReader(stream))
            Tokens = new System.Web.Script.Serialization.JavaScriptSerializer()
                .Deserialize<System.Collections.Generic.Dictionary<string,object>>(reader.ReadToEnd());
        Theme(true);
    }

    internal static void Theme(bool light)
    {
        var dark = (System.Collections.Generic.Dictionary<string,object>)Tokens["dark"];
        Func<string,Color> color = key => ColorTranslator.FromHtml((string)
            (!light && dark.ContainsKey(key) ? dark[key] : Tokens[key]));
        foreach (var tone in new[] { "Approved", "Review", "Merged", "Changed", "Blocked" })
            InboxColors[tone] = new[] { color("inbox" + tone), color("inbox" + tone + "Ink") };
        StackBlue = ColorTranslator.FromHtml((string)dark["stackBlue"]);
        StackRail = ColorTranslator.FromHtml((string)dark["stackRail"]);
        StackPaper = ColorTranslator.FromHtml((string)dark["stackPaper"]);
        StackCopy = ColorTranslator.FromHtml((string)dark["stackCopy"]);
        StackMuted = ColorTranslator.FromHtml((string)dark["stackMuted"]);
        Canvas = color("canvas");
        Panel = color("panel");
        Ink = color("ink");
        Line = color("line");
        Accent = color("accent");
        Selected = color("selected");
        Muted = color("muted");
        ActionColor = color("action");
        Marker = color("marker");
    }

    internal static void Apply(Control control)
    {
        if (control is ReviewButton) control.Invalidate();
        else {
            string tag = control.Tag as string;
            bool overview = tag != null && tag.StartsWith("overview-", StringComparison.Ordinal);
            bool light = Panel.GetBrightness() > 0.5f;
            control.ForeColor = tag == "overview-accent" ? Accent : tag == "overview-muted" ? Muted :
                tag == "overview-added" || tag == "overview-stat-added"
                    ? ColorTranslator.FromHtml(light ? "#226338" : "#8AD5A0") :
                tag == "overview-removed" || tag == "overview-stat-removed"
                    ? ColorTranslator.FromHtml(light ? "#A13636" : "#FFA2A2") : Ink;
            control.BackColor = control.Parent != null && control.Parent.Name == "data-stage" ? Panel :
                tag == "selected" ? Selected :
                overview ? Canvas :
                Equals(control.Tag, "panel") || (control is Label && control.Parent != null && Equals(control.Parent.Tag, "panel")) || control is TextBox || control is RichTextBox || control is ComboBox ||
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
    internal bool FindingLink { get; set; }
    internal bool CurrentFinding { get; set; }
    const TextFormatFlags FindingFlags = TextFormatFlags.Left | TextFormatFlags.WordBreak |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

    internal void FitFinding(int width)
    {
        var measured = TextRenderer.MeasureText(Text, Font, new Size(Math.Max(1, width - 20), int.MaxValue), FindingFlags);
        Size = new Size(width, measured.Height + 18);
    }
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
        Color fill = Primary ? ReviewStyle.ActionColor : (hovered && Enabled) || CurrentFinding ? ReviewStyle.Selected : ReviewStyle.Panel;
        Color ink = Primary ? Color.White : SelectedTab ? ReviewStyle.Accent : Enabled ? ReviewStyle.Ink : ReviewStyle.Muted;
        e.Graphics.Clear(Parent != null ? Parent.BackColor : ReviewStyle.Canvas);
        if (Equals(Tag, "home-link")) {
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                hovered ? ReviewStyle.Ink : ReviewStyle.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
            return;
        }
        if (Tab) {
            TextRenderer.DrawText(e.Graphics, Text, SelectedTab ? ReviewStyle.Bold : Font, ClientRectangle,
                ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.NoPadding);
            if (SelectedTab) {
                using (var stripe = new SolidBrush(ReviewStyle.Accent)) e.Graphics.FillRectangle(stripe, 0, Height - 3, Width, 3);
            }
            return;
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = ReviewStyle.Outline(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), e.Graphics.DpiX / 16))
        using (var paint = new SolidBrush(fill))
        using (var line = new Pen(Focused ? ReviewStyle.Marker : CurrentFinding ? ReviewStyle.Accent : Primary ? ReviewStyle.ActionColor : ReviewStyle.Line))
        {
            e.Graphics.FillPath(paint, shape);
            e.Graphics.DrawPath(line, shape);
        }
        if (FindingLink) {
            var bounds = Rectangle.Inflate(ClientRectangle, -10, -8);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, ReviewStyle.Accent, FindingFlags);
        } else TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink,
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
sealed class SourceInput : TextBox
{
    internal string Hint;

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        const int PaintMessage = 0x000F, PrintClient = 0x0318;
        if (message.Msg != PaintMessage && message.Msg != PrintClient) return;
        if (TextLength != 0) return;
        using (var graphics = message.Msg == PrintClient && message.WParam != IntPtr.Zero
            ? Graphics.FromHdc(message.WParam) : CreateGraphics()) {
            TextRenderer.DrawText(graphics, Hint, Font, ClientRectangle, ReviewStyle.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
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

sealed class ReviewPicker : ComboBox
{
    internal ReviewPicker()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var fill = new SolidBrush(selected ? ReviewStyle.Selected : ReviewStyle.Panel))
            e.Graphics.FillRectangle(fill, e.Bounds);
        if (e.Index >= 0)
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, e.Bounds, ReviewStyle.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(ReviewStyle.Panel);
        var text = new Rectangle(0, 0, Math.Max(0, Width - 24), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, text, Enabled ? ReviewStyle.Ink : ReviewStyle.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        float x = Width - 10, y = Height / 2f - 1;
        using (var ink = new Pen(ReviewStyle.Ink, 1.5f)) {
            e.Graphics.DrawLine(ink, x - 4, y - 1, x, y + 3);
            e.Graphics.DrawLine(ink, x, y + 3, x + 4, y - 1);
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0318 && message.WParam != IntPtr.Zero) {
            using (var graphics = Graphics.FromHdc(message.WParam))
                OnPaint(new PaintEventArgs(graphics, ClientRectangle));
            return;
        }
        base.WndProc(ref message);
    }
}
