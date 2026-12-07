using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    string filesFilter = "";
    bool showHiddenThreads;

    void SidebarPage(string title, Control body, params Control[] tools)
    {
        while (sidebarView.Controls.Count > 0) sidebarView.Controls[0].Dispose();
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, tools.Length == 0 ? 0 : 37));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(new Label { Text = title, Font = ReviewStyle.Bold, Dock = DockStyle.Fill }, 0, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
        actions.Controls.AddRange(tools);
        page.Controls.Add(actions, 0, 1);
        body.Dock = DockStyle.Fill;
        page.Controls.Add(body, 0, 2);
        sidebarView.Controls.Add(page);
    }

    void ShowFiles()
    {
        var list = new ListBox { BorderStyle = BorderStyle.FixedSingle, Font = ReviewStyle.Mono,
            BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, HorizontalScrollbar = true };
        var search = new TextBox { Width = 205, Text = filesFilter, Font = ReviewStyle.Body,
            AccessibleName = "Filter changed files" };
        var rows = new List<int>();
        Action filter = () => {
            list.BeginUpdate();
            list.Items.Clear();
            rows.Clear();
            for (int i = 0; i < items.Count; i++) {
                var item = items[i];
                var path = Field(item, "path");
                if (Field(item, "kind") != "file" ||
                    path.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                rows.Add(i);
                list.Items.Add((Equals(Value(item, "approved"), true) ? "✓  " : "○  ") + path);
            }
            list.EndUpdate();
        };
        search.TextChanged += (sender, e) => { filesFilter = search.Text; filter(); };
        Action open = () => { if (list.SelectedIndex >= 0) SelectItem(rows[list.SelectedIndex]); };
        list.DoubleClick += (sender, e) => open();
        list.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; open(); } };
        SidebarPage("Changed files", list, search, Compact("Open file", 80, open));
        filter();
    }

    void ShowThreads()
    {
        var empty = new Label { Text = visualState != null && Field(visualState, "pr").Length != 0
            ? "Loading conversations…" : "Open a pull request to see its conversations.", AutoSize = true };
        SidebarPage("Review conversations", empty);
        if (visualState == null || Field(visualState, "pr").Length == 0) return;
        Send(Request("conversations"), data => {
            if (data != null && displayedTab == "Conversations") RenderThreads(ArrayField(data, "threads"));
        });
    }

    void RenderThreads(object[] threads)
    {
        var list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        var show = new CheckBox { Text = "Show hidden", AutoSize = true, Checked = showHiddenThreads };
        show.CheckedChanged += (sender, e) => { showHiddenThreads = show.Checked; RenderThreads(threads); };
        SidebarPage("Review conversations", list, show, Compact("Refresh", 72, ShowThreads));
        foreach (var item in threads.Cast<Dictionary<string, object>>()) {
            bool hidden = Equals(Value(item, "hidden"), true);
            if (hidden && !showHiddenThreads) continue;
            var caption = new Label { Text = Field(item, "title"), AutoSize = true, Font = ReviewStyle.Bold };
            list.Controls.Add(caption);
            foreach (var comment in ArrayField(item, "comments").Cast<Dictionary<string, object>>()) {
                var author = Value(comment, "author") as Dictionary<string, object>;
                var card = new ReviewMessage(author == null ? "Reviewer" : Field(author, "login"), Field(comment, "body"), null) {
                    Width = Math.Max(150, list.ClientSize.Width - 25)
                };
                list.Controls.Add(card);
                list.Resize += (sender, e) => card.Width = Math.Max(150, list.ClientSize.Width - 25);
            }
            list.Controls.Add(Compact(hidden ? "Show thread" : "Hide thread", 100, () => {
                var request = Request("hide-thread", "id", Field(item, "id"));
                request.Add("hide", !hidden);
                Send(request, ignored => ShowThreads());
            }));
        }
        if (list.Controls.Count == 0) list.Controls.Add(new Label { Text = "No conversations to show.", AutoSize = true });
    }

    void ShowNotes()
    {
        var empty = new Label { Text = visualState != null && Field(visualState, "pr").Length != 0
            ? "Loading notes…" : "Open a pull request to edit its notes.", AutoSize = true };
        SidebarPage("Review notes", empty);
        if (visualState == null || Field(visualState, "pr").Length == 0) return;
        Send(Request("notes"), data => {
            if (data != null && displayedTab == "Notes") RenderNotes(data);
        });
    }

    void RenderNotes(Dictionary<string, object> data)
    {
        string version = Field(data, "version");
        var editor = new RichTextBox { Font = ReviewStyle.Body, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink,
            Text = Field(data, "text"), AcceptsTab = true, DetectUrls = false,
            BorderStyle = BorderStyle.FixedSingle, ReadOnly = version.Length == 0 };
        var formats = new[] {
            new { Name = "bold", Style = FontStyle.Bold },
            new { Name = "italic", Style = FontStyle.Italic },
            new { Name = "underline", Style = FontStyle.Underline }
        };
        foreach (var raw in ArrayField(data, "spans").Cast<System.Collections.IEnumerable>()) {
            var span = raw.Cast<object>().ToArray();
            if (span.Length != 3) continue;
            var style = formats.FirstOrDefault(entry => entry.Name == Convert.ToString(span[0]));
            if (style == null) continue;
            int first = DiffSurface.Utf16Index(editor.Text, Convert.ToInt32(span[1]));
            int last = DiffSurface.Utf16Index(editor.Text, Convert.ToInt32(span[2]));
            for (int index = first; index < last; index++) {
                editor.Select(index, 1);
                var existing = editor.SelectionFont ?? editor.Font;
                using (var font = new Font(existing, existing.Style | style.Style)) editor.SelectionFont = font;
            }
        }
        editor.Select(0, 0);

        Action<FontStyle> toggle = effect => {
            if (editor.ReadOnly) return;
            var old = editor.SelectionFont ?? editor.Font;
            using (var font = new Font(old, old.Style ^ effect)) editor.SelectionFont = font;
            editor.Focus();
        };
        var save = Compact("Save note", 90, () => {
            if (editor.ReadOnly || busy) return;
            var note = editor.Text;
            var selection = editor.SelectionStart;
            var selectionLength = editor.SelectionLength;
            var spans = new List<object[]>();
            var starts = Enumerable.Repeat(-1, formats.Length).ToArray();
            int scalar = 0;
            for (int offset = 0; offset <= note.Length;) {
                int length = offset == note.Length ? 0 : Char.IsSurrogatePair(note, offset) ? 2 : 1;
                editor.Select(offset, length);
                var active = length == 0 ? FontStyle.Regular : (editor.SelectionFont ?? editor.Font).Style;
                for (int i = 0; i < formats.Length; i++) {
                    if ((active & formats[i].Style) != 0) {
                        if (starts[i] < 0) starts[i] = scalar;
                    } else if (starts[i] >= 0) {
                        spans.Add(new object[] { formats[i].Name, starts[i], scalar });
                        starts[i] = -1;
                    }
                }
                if (length == 0) break;
                offset += length;
                scalar++;
            }
            editor.Select(selection, selectionLength);
            var request = Request("save-note", "text", note);
            request.Add("spans", spans);
            request.Add("version", version);
            Send(request, saved => { version = Field(saved, "version"); status.Text = "Note saved."; });
        });
        save.Enabled = !editor.ReadOnly;
        SidebarPage("Review notes", editor,
            Compact("Bold", 55, () => toggle(FontStyle.Bold)), Compact("Italic", 55, () => toggle(FontStyle.Italic)),
            Compact("Underline", 74, () => toggle(FontStyle.Underline)), save);
    }
}
