using System;
using System.Drawing;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    int codeFontSize = 13;

    void ApplyCodeFont(int size)
    {
        if (codeFontSize == size) return;
        codeFontSize = size;
        codeSurface.SetFontSize(size);
        diff.ZoomFactor = size / 13f;
    }

    void ShowCodeOptions()
    {
        if (visualState == null || busy) return;
        using (var dialog = BuildCodeOptions()) dialog.ShowDialog(this);
    }

    Form BuildCodeOptions()
    {
        var dialog = new Form { Text = "Code options", Icon = Icon, ClientSize = new Size(420, 200),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, Font = ReviewStyle.Body };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(17), BackColor = ReviewStyle.Panel };
        foreach (int height in new[] { 40, 37, 38, 48 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Code options", Dock = DockStyle.Fill,
            Font = new Font(ReviewStyle.Body.FontFamily, 18, FontStyle.Bold) }, 0, 0);

        var fontRow = Row(0, 77);
        fontRow.Controls.Add(new Label { Text = "Code font size", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        var size = new NumericUpDown { Minimum = 8, Maximum = 24, Value = codeFontSize,
            AccessibleName = "Code font size in pixels", Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 0) };
        fontRow.Controls.Add(size, 1, 0);
        layout.Controls.Add(fontRow, 0, 1);

        var textOnly = new CheckBox { Text = "Use text view", Checked = !codeSurface.Visible,
            Dock = DockStyle.Fill, Enabled = codeSurface.Available };
        layout.Controls.Add(textOnly, 0, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        var apply = (ReviewButton)Compact("Apply", 74, () => {
            int chosenSize = (int)size.Value;
            bool showGpu = !textOnly.Checked && codeSurface.Available;
            dialog.Close();
            codeSurface.Visible = showGpu;
            diff.Visible = !showGpu;
            if (!showGpu) RenderDiff(Field(visualState, "diff"), Value(visualState, "row"), ArrayField(visualState, "syntax"));
            if (chosenSize != codeFontSize)
                Send(Request("code-font-size", "size", chosenSize), data => ApplyCodeFont(chosenSize));
        });
        apply.Primary = true;
        apply.Height = 33;
        actions.Controls.Add(apply);
        var cancel = Compact("Cancel", 68, dialog.Close);
        cancel.Height = 33;
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions, 0, 3);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        return dialog;
    }
}
