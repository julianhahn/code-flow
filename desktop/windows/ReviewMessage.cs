using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

sealed class ReviewMessage : TableLayoutPanel
{
    readonly bool own;
    readonly Label heading;
    internal string Body { get; private set; }

    internal void EnableClipboard(KeyEventHandler handler)
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        KeyDown += handler;
        WireChildren(this, handler);
    }

    void WireChildren(Control parent, KeyEventHandler handler)
    {
        parent.MouseDown += (sender, e) => Focus();
        foreach (Control child in parent.Controls) {
            if (child is RichTextBox) child.KeyDown += handler;
            else WireChildren(child, handler);
        }
    }

    internal ReviewMessage(string who, string raw, object[] blocks)
    {
        Body = raw;
        own = who == "You" || who.StartsWith("You · ", StringComparison.Ordinal);
        ColumnCount = 1;
        RowCount = 1;
        AutoSize = true;
        WrapContents();
        heading = new Label {
            Text = who, Font = ReviewStyle.Bold, ForeColor = ReviewStyle.Accent,
            AutoSize = true, UseMnemonic = false, Tag = own ? "selected" : "panel",
            BackColor = own ? ReviewStyle.Selected : ReviewStyle.Panel
        };
        Controls.Add(heading);
        if (blocks == null || blocks.Length == 0)
            AddProse("text", new[] { new Dictionary<string, object> {{"text", raw}, {"style", 0}} });
        else foreach (var block in blocks.Cast<Dictionary<string, object>>()) {
            var kind = Convert.ToString(block["kind"]);
            if (kind == "table") AddTable(List(block["table"]));
            else AddProse(kind, List(block["runs"]).Cast<Dictionary<string, object>>());
        }
    }

    internal void FitWidth(int available)
    {
        // An autosized table otherwise grows to the unwrapped attachment name.
        // Set the content limit before measuring the height of the message.
        SuspendLayout();
        try {
            heading.MaximumSize = new Size(Math.Max(1, available - Padding.Horizontal - heading.Margin.Horizontal), 0);
            // FlowLayoutPanel asks autosized children for their preferred size
            // on every append. Constrain both bounds so only height can vary.
            MinimumSize = new Size(available, 0);
            MaximumSize = new Size(available, 0);
        } finally { ResumeLayout(true); }
    }

    void WrapContents()
    {
        Margin = new Padding(own ? 12 : 0, 3, 0, 12);
        Padding = new Padding(10);

        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : ReviewStyle.Canvas);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = ReviewStyle.Outline(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8))
        using (var fill = new SolidBrush(own ? ReviewStyle.Selected : ReviewStyle.Panel))
        using (var border = new Pen(ReviewStyle.Line)) {
            e.Graphics.FillPath(fill, shape);
            e.Graphics.DrawPath(border, shape);
        }
    }

    static object[] List(object value)
    { return (value as IEnumerable ?? new object[0]).Cast<object>().ToArray(); }

    void AddProse(string kind, IEnumerable<Dictionary<string, object>> runs)
    {
        var face = kind == "code" ? ReviewStyle.Mono : ReviewStyle.Body;
        var prose = new RichTextBox {
            Font = face, ReadOnly = true, DetectUrls = true, WordWrap = kind != "code",
            ForeColor = ReviewStyle.Ink, BackColor = own ? ReviewStyle.Selected : kind == "code" ? ReviewStyle.Canvas : ReviewStyle.Panel,
            BorderStyle = BorderStyle.None, ScrollBars = kind == "code" ? RichTextBoxScrollBars.Horizontal : RichTextBoxScrollBars.None,
            Width = 130, Height = 22, Margin = new Padding(3, 2, 3, 6), TabStop = false
        };
        prose.Tag = own ? "selected" : "panel";
        prose.ContentsResized += (sender, e) => {
            int height = Math.Max(20, e.NewRectangle.Height + (kind == "code" ? 12 : 3));
            if (prose.Height != height) prose.Height = height;
        };
        foreach (var run in runs) {
            var style = Convert.ToInt32(run["style"]);
            var effects = FontStyle.Regular;
            if ((style & 1) != 0 || kind == "heading") effects |= FontStyle.Bold;
            if ((style & 2) != 0 || kind == "quote") effects |= FontStyle.Italic;
            if ((style & 4) != 0) effects |= FontStyle.Strikeout;
            var family = (style & 8) != 0 ? ReviewStyle.Mono.FontFamily : face.FontFamily;
            using (var font = new Font(family, face.Size, effects)) {
                prose.Select(prose.TextLength, 0);
                prose.SelectionFont = font;
                prose.AppendText(Convert.ToString(run["text"]));
            }
        }
        prose.Select(0, 0);
        prose.LinkClicked += (sender, e) => {
            Uri url;
            if (Uri.TryCreate(e.LinkText, UriKind.Absolute, out url) &&
                (url.Scheme == "https" || url.Scheme == "http"))
                System.Diagnostics.Process.Start(url.AbsoluteUri);
        };
        Resize += (sender, e) => prose.Width = Math.Max(70, Width - 27);
        Controls.Add(prose);
    }

    void AddTable(object[] rows)
    {
        var cells = rows.Select(List).ToArray();
        int columns = cells.Length == 0 ? 0 : cells.Max(row => row.Length);
        if (columns == 0) return;
        var grid = new TableLayoutPanel {
            ColumnCount = columns, RowCount = cells.Length, CellBorderStyle = TableLayoutPanelCellBorderStyle.Single,
            AutoSize = true, BackColor = ReviewStyle.Panel, Margin = new Padding(3, 5, 3, 7)
        };
        var labels = new List<Label>();
        for (int col = 0; col < columns; col++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        for (int row = 0; row < cells.Length; row++) {
            for (int col = 0; col < cells[row].Length; col++) {
                string text = string.Concat(List(cells[row][col]).Cast<Dictionary<string, object>>().Select(run => Convert.ToString(run["text"])));
                var label = new Label { Text = text, AutoSize = true, Padding = new Padding(3),
                    Font = row == 0 ? ReviewStyle.Bold : ReviewStyle.Body, MaximumSize = new Size(100, 0) };
                labels.Add(label);
                grid.Controls.Add(label, col, row);
            }
        }
        Resize += (sender, e) => {
            grid.MinimumSize = new Size(Math.Max(100, Width - 26), 0);
            foreach (var label in labels) label.MaximumSize = new Size(Math.Max(35, grid.Width / columns - 5), 0);
        };
        Controls.Add(grid);
    }
}
