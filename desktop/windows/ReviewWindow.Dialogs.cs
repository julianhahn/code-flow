using System;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    DialogResult ShowReviewDialog(string title, string description, string diffText)
    {
        using (var dialog = BuildReviewDialog(title, description, diffText))
            return dialog.ShowDialog(this);
    }

    Action pendingDefinition;

    void TextDefinition(object sender, MouseEventArgs click)
    {
        if (click.Button != MouseButtons.Left || ModifierKeys != Keys.Control || visualState == null) return;
        int offset = diff.GetCharIndexFromPosition(click.Location);
        int row = diff.GetLineFromCharIndex(offset);
        if (allChanges != null) {
            if (row < 0 || row >= allChanges.Count) return;
            var line = allChanges[row];
            int number;
            if (line.Kind == "deleted" || line.Side == "base" || !int.TryParse(line.Number, out number)) return;
            int at = DiffSurface.SymbolColumn(line.Text, offset - diff.GetFirstCharIndexFromLine(row) - line.Sign.Length);
            if (at >= 0) ShowDefinition(line.File, number, at + 1);
            return;
        }
        var rows = ArrayField(visualState, "code_rows");
        if (row < 0 || row >= rows.Length) return;
        var source = rows[row] as System.Collections.Generic.Dictionary<string, object>;
        if (source == null || Field(source, "kind") == "deleted" || Value(source, "number") == null) return;
        var text = Field(source, "text");
        var rendered = diff.Lines[row];
        if (!rendered.EndsWith(text, StringComparison.Ordinal)) return;
        int column = offset - diff.GetFirstCharIndexFromLine(row) - (rendered.Length - text.Length);
        int symbol = DiffSurface.SymbolColumn(text, column);
        if (symbol >= 0) ShowDefinition(Field(visualState, "path"), Convert.ToInt32(Value(source, "number")), symbol + 1);
    }

    void ShowDefinition(string path, int line, int column)
    {
        if (visualState == null) return;
        if (busy) {
            var head = Field(visualState, "head");
            string file = path ?? Field(visualState, "path");
            pendingDefinition = () => {
                if (visualState != null && Field(visualState, "head") == head && !home.Visible)
                    ShowDefinition(file, line, column);
            };
            return;
        }
        var request = Request("definition", "path", path ?? Field(visualState, "path"));
        request.Add("line", line);
        request.Add("column", column);
        bool received = false;
        Send(request, data => {
            received = true;
            if (data == null) {
                ShowReviewDialog("Go to definition", "No definition was found in the review checkout.", null);
                return;
            }
            if (JumpToDefinition(data)) return;
            using (var dialog = BuildReviewDialog(Field(data, "name"),
                Field(data, "path") + ":" + Field(data, "line"), Field(data, "source"), false, data))
                dialog.ShowDialog(this);
        }, true, () => {
            if (!received) ShowReviewDialog("Go to definition", status.Text, null);
        });
        if (!received) status.Text = "Finding definition with TypeScript...";
    }

    // Build one formatted document. Selecting every token individually makes
    // opening large source files slow and moves the caret during formatting.
    static string DefinitionRtf(string source, object[] spans)
    {
        var palette = ReviewStyle.Canvas.GetBrightness() < .5f
            ? new[] { 0xc99be8, 0x80beff, 0x92cf86, 0xf2bc86, 0xb7c8db, 0x8dd8dc }
            : new[] { 0x8547a5, 0x00539f, 0x346525, 0x82400e, 0x4c5c71, 0x006970 };
        var rtf = new StringBuilder(@"{\rtf1\ansi\uc1{\fonttbl{\f0 Consolas;}}{\colortbl;");
        foreach (var rgb in new[] { ReviewStyle.Ink.ToArgb() }.Concat(palette)) {
            var c = Color.FromArgb(rgb);
            rtf.Append(@"\red").Append(c.R).Append(@"\green").Append(c.G).Append(@"\blue").Append(c.B).Append(';');
        }
        rtf.Append(@"}\f0\fs20\cf1 ");
        var tokens = spans.Cast<System.Collections.IEnumerable>().Select(s => s.Cast<object>().ToArray())
            .ToLookup(s => Convert.ToInt32(s[1]));
        var lines = source.Replace("\r\n", "\n").Split('\n');
        for (int row = 0; row < lines.Length; row++) {
            if (row > 0) rtf.Append(@"\par ");
            string line = lines[row];
            int pos = 0;
            foreach (var token in tokens[row].OrderBy(s => Convert.ToInt32(s[2]))) {
                int kind = DiffSurface.SyntaxKind(Convert.ToString(token[0]));
                if (kind < 0) continue;
                int first = DiffSurface.Utf16Index(line, Convert.ToInt32(token[2]));
                int last = DiffSurface.Utf16Index(line, Convert.ToInt32(token[3]));
                if (first < pos || last <= first) continue;
                AppendSource(rtf, line, pos, first);
                rtf.Append(@"{\cf").Append(kind + 2).Append(kind == 1 ? @"\b " : " ");
                AppendSource(rtf, line, first, last);
                rtf.Append('}');
                pos = last;
            }
            AppendSource(rtf, line, pos, line.Length);
        }
        return rtf.Append('}').ToString();
    }

    static void AppendSource(StringBuilder rtf, string line, int start, int end)
    {
        for (int i = start; i < end; i++) {
            char c = line[i];
            if (c == '\t') rtf.Append(@"\tab ");
            else if (c < 32 || c > 126) rtf.Append(@"\u").Append(unchecked((short)c)).Append('?');
            else {
                if (c == '\\' || c == '{' || c == '}') rtf.Append('\\');
                rtf.Append(c);
            }
        }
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
            var syntax = editor == null ? new object[0] : ArrayField(editor, "syntax");
            if (!edit && syntax.Length > 0) code.Rtf = DefinitionRtf(diffText, syntax);
            else code.Text = diffText;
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
            if (!edit && editor != null && Value(editor, "line") != null) {
                int row = Convert.ToInt32(Value(editor, "line")) - 1;
                if (row >= 0 && row < rows.Length) {
                    int start = code.GetFirstCharIndexFromLine(row);
                    code.Select(start, rows[row].Length);
                    code.SelectionBackColor = ReviewStyle.Selected;
                    code.Select(start, 0);
                    dialog.Shown += (sender, e) => {
                        code.Select(code.GetFirstCharIndexFromLine(Math.Min(rows.Length - 1, row + 8)), 0);
                        code.ScrollToCaret();
                        code.Select(start, 0);
                        code.ScrollToCaret();
                    };
                }
            }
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
            open.AccessibleDescription = "Open this file in a new Zed window at the reviewed revision";
            open.Height = 33;
            footer.Controls.Add(open);
        }
        dialog.CancelButton = close;
        layout.Controls.Add(footer, 0, 3);
        return dialog;
    }
}
