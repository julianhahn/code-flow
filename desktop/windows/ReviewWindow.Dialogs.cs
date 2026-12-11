using System;
using System.Drawing;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    DialogResult ShowReviewDialog(string title, string description, string diffText)
    {
        using (var dialog = BuildReviewDialog(title, description, diffText))
            return dialog.ShowDialog(this);
    }

    void ShowDefinition(string path, int line, int column)
    {
        if (visualState == null) return;
        var request = Request("definition", "path", path ?? Field(visualState, "path"));
        request.Add("line", line);
        request.Add("column", column);
        Send(request, data => {
            if (data == null) {
                ShowReviewDialog("Go to definition", "No definition was found in the review checkout.", null);
                return;
            }
            using (var dialog = BuildReviewDialog(Field(data, "name"),
                Field(data, "path") + ":" + Field(data, "line"), Field(data, "source"), false, data))
                dialog.ShowDialog(this);
        });
    }

    Form BuildReviewDialog(string title, string description, string diffText, bool allowPush = true,
        System.Collections.Generic.Dictionary<string, object> editor = null)
    {
        bool hasCode = diffText != null;
        bool edit = hasCode && allowPush;
        var dialog = new Form { Text = title, Icon = Icon, ClientSize = new Size(hasCode ? 760 : 550, hasCode ? 515 : 300),
            MinimumSize = new Size(480, 255), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, Font = ReviewStyle.Body };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(17), BackColor = ReviewStyle.Panel };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(hasCode ? SizeType.Absolute : SizeType.Percent, hasCode ? 30 : 100));
        layout.RowStyles.Add(new RowStyle(hasCode ? SizeType.Percent : SizeType.Absolute, hasCode ? 100 : 0));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = title, Font = new Font(ReviewStyle.Body.FontFamily, 18, FontStyle.Bold),
            ForeColor = ReviewStyle.Ink, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        layout.Controls.Add(new Label { Text = description, ForeColor = ReviewStyle.Muted, Dock = DockStyle.Fill,
            Font = hasCode ? ReviewStyle.Mono : ReviewStyle.Body }, 0, 1);
        if (hasCode) {
            var code = CodeView();
            code.BackColor = ReviewStyle.Canvas;
            code.ForeColor = ReviewStyle.Ink;
            code.Text = diffText;
            layout.Controls.Add(code, 0, 2);
            var rows = code.Lines;
            for (int line = 0; edit && line < rows.Length; line++) {
                var value = rows[line];
                if (value.Length == 0 || value.StartsWith("+++ ") || value.StartsWith("--- ") ||
                    (value[0] != '+' && value[0] != '-')) continue;
                code.Select(code.GetFirstCharIndexFromLine(line), value.Length);
                code.SelectionBackColor = value[0] == '+'
                    ? Color.FromArgb(234, 245, 236) : Color.FromArgb(255, 240, 239);
            }
            code.Select(0, 0);
        }
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        if (edit) {
            var push = (ReviewButton)Compact("Push edit", 92, () => dialog.DialogResult = DialogResult.OK);
            push.Primary = true;
            push.Height = 33;
            footer.Controls.Add(push);
        }
        var close = Compact(edit ? "Keep reviewing" : "Close", edit ? 107 : 67, () => dialog.DialogResult = DialogResult.Cancel);
        close.Height = 33;
        footer.Controls.Add(close);
        if (editor != null) {
            var open = Compact("Open in Zed", 95, () => {
                dialog.Close();
                OpenInZed(editor);
            });
            open.Height = 33;
            footer.Controls.Add(open);
        }
        dialog.CancelButton = close;
        layout.Controls.Add(footer, 0, 3);
        return dialog;
    }
}
