using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly Timer searchTimer = new Timer { Interval = 180 };
    readonly RowStyle searchHeight = new RowStyle(SizeType.Absolute, 0);
    readonly TextBox searchEntry = new TextBox { MaxLength = 512, BorderStyle = BorderStyle.None,
        AccessibleName = "Search changed text" };
    readonly Label searchCount = new Label { Dock = DockStyle.Top, Height = 25, Margin = Padding.Empty,
        TextAlign = ContentAlignment.MiddleCenter, Font = ReviewStyle.Mono, Tag = "panel", AccessibleName = "Search results" };
    TableLayoutPanel searchBar;
    Button searchPrevious, searchNext;
    Dictionary<string, object> previewLine;
    int searchVersion;
    readonly List<Point> changeHits = new List<Point>();
    int changeIndex;
    string changeQuery, changeKey;
    Dictionary<string, object> searchOrigin;
    bool searchRequested, returningFromSearch;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    static extern IntPtr SetSearchCue(IntPtr window, int message, IntPtr alwaysShow, string text);

    void SetupDiffSearch(TableLayoutPanel reader)
    {
        searchBar = Row(0, 84, 83, 53, 56);
        searchBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        searchBar.Padding = new Padding(9, 6, 9, 3);
        searchBar.Tag = "panel";
        searchBar.Visible = false;
        Fill(searchBar, Entry(searchEntry), 0, 29);
        searchBar.Controls.Add(searchCount, 1, 0);
        searchPrevious = Compact("Previous", 78, () => SearchDiff(-1));
        searchNext = Compact("Next", 48, () => SearchDiff(1));
        searchBar.Controls.Add(searchPrevious, 2, 0);
        searchBar.Controls.Add(searchNext, 3, 0);
        var back = Compact("Back", 52, CloseDiffSearch);
        back.AccessibleDescription = "Return to where you started searching (Esc)";
        searchBar.Controls.Add(back, 4, 0);
        reader.Controls.Add(searchBar, 0, 4);
        searchEntry.HandleCreated += (sender, e) =>
            SetSearchCue(searchEntry.Handle, 0x1501, new IntPtr(1), "Search changed text");
        searchEntry.TextChanged += (sender, e) => ScheduleDiffSearch();
        searchTimer.Tick += (sender, e) => { if (!busy) SearchDiff(0); };
        SetSearchCount("0 matches", false);
    }

    void OpenDiffSearch()
    {
        if (visualState == null || home.Visible) return;
        if (returningFromSearch) return;
        if (!searchBar.Visible) {
            RememberFlowPosition();
            searchOrigin = visualState;
            searchRequested = false;
        }
        var selection = codeSurface.Visible ? codeSurface.SelectedText : diff.SelectedText;
        bool opening = !searchBar.Visible;
        searchHeight.Height = 40;
        searchBar.Show();
        if ((opening || codeSurface.ContainsFocus || diff.ContainsFocus) && !string.IsNullOrWhiteSpace(selection) && selection.Length <= 512 &&
            !selection.Contains("\n") && !selection.Contains("\r")) searchEntry.Text = selection.Trim();
        searchEntry.Focus();
        searchEntry.SelectAll();
    }

    void CloseDiffSearch()
    {
        searchVersion++;
        searchHeight.Height = 0;
        searchBar.Hide();
        searchEntry.Clear();
        searchTimer.Stop();
        codeSurface.ShowSearchMatch(-1);
        if (diff.Visible) diff.Select(diff.SelectionStart, 0);
        if (!home.Visible) surface.Focus();
        returningFromSearch = searchRequested;
        if (returningFromSearch) RestoreSearchOrigin();
        else searchOrigin = null;
    }

    void RestoreSearchOrigin()
    {
        // Search changes the service selection even when its reply is discarded.
        // Wait for that request to finish before sending the restoring selection.
        if (busy) return;
        searchTimer.Stop();
        returningFromSearch = searchRequested = false;
        var origin = searchOrigin;
        searchOrigin = null;
        if (origin == null || visualState == null || home.Visible ||
            new[] { "head", "merge", "pr", "branch", "view_id" }.Any(k => Field(origin, k) != Field(visualState, k))) return;
        var restore = Request("select", "index", Value(origin, "selected"));
        restore["step"] = Value(origin, "step");
        if (!Equals(Value(origin, "evidence_focus"), true)) {
            SendReview(restore);
            return;
        }

        // Other changes belong to a flow. Reestablish that scope in the
        // service without painting the intermediate box in the workspace.
        int anchor = items.FindIndex(item => Field(item, "kind") == "box" &&
            Equals(Value(item, "group"), Value(origin, "active_flow")));
        if (anchor < 0) return;
        restore["evidence"] = true;
        Send(Request("select", "index", anchor), ignored => SendReview(restore));
    }

    void SetSearchCount(string text, bool canNavigate)
    {
        searchCount.Text = text;
        searchCount.AccessibleDescription = text;
        searchPrevious.Enabled = searchNext.Enabled = canNavigate;
    }

    void ScheduleDiffSearch()
    {
        searchVersion++;
        if (!searchBar.Visible) return;
        searchTimer.Stop();
        codeSurface.ShowSearchMatch(-1);
        if (searchEntry.Text.Length == 0) SetSearchCount("0 matches", false);
        else {
            SetSearchCount("Searching…", false);
            searchTimer.Start();
        }
    }

    bool JumpToDefinition(Dictionary<string, object> location)
    {
        if (allChanges == null || showingFolderMap || returningFromSearch) return false;
        int row = allChanges.FindIndex(line => line.File == Field(location, "path") &&
            line.Number == Field(location, "line") && line.Kind != "deleted" && line.Side.Length == 0);
        if (row < 0) return false;
        string name = Field(location, "name");
        int column = Convert.ToInt32(Value(location, "column")) - 1;
        string text = allChanges[row].Text;
        if (name.Length == 0 || column < 0 || column + name.Length > text.Length) return false;
        codeSurface.ClearCodeSelection();
        OpenDiffSearch();
        searchEntry.Text = text.Substring(column, name.Length);
        searchTimer.Stop();
        searchRequested = true;
        SearchChanges(0, row, column);
        editorTarget = location;
        codePosition.Text = "Definition at line " + Field(location, "line");
        searchEntry.SelectAll();
        return true;
    }

    void SearchChanges(int direction, int targetRow = -1, int targetColumn = -1)
    {
        string query = searchEntry.Text;
        if (changeKey != codeKey || changeQuery != query) {
            changeKey = codeKey;
            changeQuery = query;
            changeHits.Clear();
            for (int row = 0; row < allChanges.Count; row++) {
                var line = allChanges[row];
                // Ignore headings, generated summaries and appended source excerpts.
                if (line.Number.Length == 0 || line.Side.Length != 0) continue;
                int at = 0;
                while ((at = line.Text.IndexOf(query, at, StringComparison.OrdinalIgnoreCase)) >= 0) {
                    changeHits.Add(new Point(at, row));
                    at += query.Length;
                }
            }
            direction = 0;
        }
        int count = changeHits.Count;
        if (count == 0) {
            SetSearchCount("0 matches", false);
            return;
        }
        changeIndex = direction == 0 ? 0 : (changeIndex + direction + count) % count;
        if (targetRow >= 0) {
            int target = changeHits.IndexOf(new Point(targetColumn, targetRow));
            if (target >= 0) changeIndex = target;
        }
        var hit = changeHits[changeIndex];
        var matched = allChanges[hit.Y];
        SetSearchCount((changeIndex + 1) + " / " + count, true);
        path.Text = matched.File;
        previewLine = new Dictionary<string, object> { { "line", Convert.ToInt32(matched.Number) },
            { "side", matched.Kind == "deleted" ? "base" : "head" } };
        UpdateChatAttachment();
        codePosition.Text = "Search result";
        markFile.Enabled = approve.Enabled = false;
        int number;
        editorTarget = matched.Kind == "deleted" || !int.TryParse(matched.Number, out number)
            ? null : new Dictionary<string, object> { { "path", matched.File }, { "line", number } };
        zedAction.Enabled = editorTarget != null;
        codeSurface.MatchText(hit.Y, hit.X, hit.X + query.Length);
        if (diff.Visible) {
            diff.HideSelection = false;
            diff.Select(diff.GetFirstCharIndexFromLine(hit.Y) + matched.Sign.Length + hit.X, query.Length);
            diff.ScrollToCaret();
        }
    }

    void SearchDiff(int direction, Action after = null)
    {
        if (busy || !searchBar.Visible || searchEntry.Text.Length == 0) return;
        if (searchTimer.Enabled) direction = 0;
        searchTimer.Stop();
        searchRequested = true;
        if (allChanges != null && !showingFolderMap) {
            SearchChanges(direction);
            if (after != null) after();
            return;
        }
        int version = searchVersion;
        var request = Request("search", "query", searchEntry.Text);
        request["direction"] = direction;
        if (showingFolderMap) request["visible_file"] = index;
        if (folderKey != null) request["known_folder"] = folderKey;
        Send(request, result => {
            if (!searchBar.Visible || searchVersion != version || result == null) return;
            var review = Value(result, "review") as Dictionary<string, object>;
            if (review != null) Render(review);
            var hit = Value(result, "hit") as Dictionary<string, object>;
            if (hit == null) {
                SetSearchCount("0 matches", false);
            } else {
                SetSearchCount(Field(result, "position") + " / " + Field(result, "total"), true);
                int row = Convert.ToInt32(Value(hit, "row"));
                int first = Convert.ToInt32(Value(hit, "first"));
                int last = Convert.ToInt32(Value(hit, "last"));
                if (editorTarget != null) editorTarget["line"] = Value(result, "head_line");
                codeSurface.ShowSearchMatch(row, first, last);
                if (diff.Visible && row < diff.Lines.Length) {
                    int gutter = Convert.ToInt32(Value(result, "gutter"));
                    string line = diff.Lines[row];
                    int start = DiffSurface.Utf16Index(line, gutter + first);
                    int end = DiffSurface.Utf16Index(line, gutter + last);
                    diff.HideSelection = false;
                    diff.Select(diff.GetFirstCharIndexFromLine(row) + start, end - start);
                    diff.ScrollToCaret();
                }
            }
            if (after != null) after();
        }, false, () => {
            if (searchBar.Visible && searchVersion == version && searchCount.Text == "Searching…")
                SetSearchCount("Search failed", false);
        });
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == (Keys.Control | Keys.F) && visualState != null && !home.Visible) {
            OpenDiffSearch();
            return true;
        }
        if (searchBar.Visible && keys == Keys.Escape) {
            CloseDiffSearch();
            return true;
        }
        if (searchEntry.ContainsFocus && keys == (Keys.Control | Keys.V)) {
            searchEntry.Paste();
            return true;
        }
        if (searchEntry.ContainsFocus && (keys == Keys.Enter || keys == (Keys.Shift | Keys.Enter))) {
            SearchDiff(keys == Keys.Enter ? 1 : -1);
            return true;
        }
        return base.ProcessCmdKey(ref message, keys);
    }
}
