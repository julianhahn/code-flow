using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly FlowLayoutPanel pullRequestList = new FlowLayoutPanel {
        AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Visible = false
    };
    readonly TextBox pullRequestSearch = new TextBox { Width = 255, AccessibleName = "Search pull requests" };
    readonly TextBox authorSearch = new TextBox { Width = 150, AccessibleName = "GitHub author" };
    readonly ComboBox pullRequestSort = new ComboBox { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly DataGridView pullRequestGrid = new DataGridView {
        ReadOnly = true, VirtualMode = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        Height = 445, Width = 950, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None
    };
    Button openListedPullRequest;
    readonly Timer pullRequestTimer = new Timer { Interval = 300 };
    Dictionary<string, object>[] cachedPullRequests, shownPullRequests = new Dictionary<string, object>[0];
    readonly Dictionary<string, string> pullRequestSummaries = new Dictionary<string, string>();
    string listAuthor = "", pendingAuthor = "", pullRequestError = "";
    bool fetchingPullRequests;

    void SetupPullRequestList()
    {
        var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
        tools.Controls.Add(OverviewText("Search PRs", ReviewStyle.Bold, "overview-muted", 0));
        tools.Controls.Add(pullRequestSearch);
        tools.Controls.Add(pullRequestSort);
        tools.Controls.Add(Button("Refresh PRs", () => LoadPullRequests(listAuthor)));
        var authors = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 12) };
        authors.Controls.Add(OverviewText("GitHub author", ReviewStyle.Bold, "overview-muted", 0));
        authors.Controls.Add(authorSearch);
        authors.Controls.Add(Button("Find by author", () => {
            if (authorSearch.Text.Trim().Length != 0) LoadPullRequests(authorSearch.Text.Trim());
        }));
        authors.Controls.Add(Button("Your PRs", () => LoadPullRequests("")));
        pullRequestList.Controls.Add(tools);
        pullRequestList.Controls.Add(authors);
        pullRequestList.Controls.Add(pullRequestGrid);
        openListedPullRequest = Button("Open selected PR", () => {
            if (pullRequestGrid.CurrentCell != null) OpenListedPullRequest(pullRequestGrid.CurrentCell.RowIndex);
        });
        openListedPullRequest.Enabled = false;
        pullRequestList.Controls.Add(openListedPullRequest);
        overviewLayout.Controls.Add(pullRequestList);
        overviewLayout.SizeChanged += (sender, e) => {
            int width = Math.Max(460, overviewLayout.ClientSize.Width - 44);
            pullRequestGrid.Width = width;
            pullRequestGrid.Height = Math.Max(200, Math.Min(650, overviewLayout.ClientSize.Height - 250));
            tools.MaximumSize = authors.MaximumSize = new System.Drawing.Size(width, 0);
        };
        pullRequestSort.Items.AddRange(new[] {
            "Created · newest first", "Created · oldest first",
            "Review requested · newest first", "Review requested · oldest first"
        });
        pullRequestSort.SelectedIndex = 0;
        pullRequestGrid.ColumnHeadersVisible = false;
        pullRequestGrid.CellBorderStyle = DataGridViewCellBorderStyle.None;
        pullRequestGrid.BorderStyle = BorderStyle.None;
        pullRequestGrid.RowTemplate.Height = 116;
        pullRequestGrid.Columns.Add(new DataGridViewTextBoxColumn {
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        StylePullRequestList();
        pullRequestGrid.CellValueNeeded += (sender, e) =>
            e.Value = Field(shownPullRequests[e.RowIndex], "title");
        pullRequestGrid.CellPainting += PaintPullRequest;
        pullRequestGrid.CellDoubleClick += (sender, e) => OpenListedPullRequest(e.RowIndex);
        pullRequestGrid.KeyDown += (sender, e) => {
            if (e.KeyCode == Keys.Enter && pullRequestGrid.CurrentCell != null) {
                e.SuppressKeyPress = true;
                OpenListedPullRequest(pullRequestGrid.CurrentCell.RowIndex);
            }
        };
        pullRequestSearch.TextChanged += (sender, e) => FilterPullRequests();
        pullRequestSort.SelectedIndexChanged += (sender, e) => FilterPullRequests();
        pullRequestTimer.Tick += (sender, e) => {
            if (busy) return;
            if (fetchingPullRequests) {
                Send(Request("home-pr-status"), data => {
                    if (Equals(Value(data, "loading"), true)) return;
                    fetchingPullRequests = false;
                    if (Field(data, "error").Length != 0) {
                        pullRequestTimer.Stop();
                        pullRequestError = Field(data, "error");
                        if (pullRequestList.Visible) homeDetail.Text = pullRequestError;
                        return;
                    }
                    listAuthor = pendingAuthor;
                    cachedPullRequests = ArrayField(data, "pull_requests").OfType<Dictionary<string, object>>().ToArray();
                    pullRequestSummaries.Clear();
                    ApplyPullRequestSummaries(data);
                    if (pullRequestList.Visible) FilterPullRequests();
                }, false);
            } else {
                Send(Request("home-pr-summaries"), ApplyPullRequestSummaries, false);
            }
        };
        FormClosed += (sender, e) => pullRequestTimer.Dispose();
    }

    void StylePullRequestList()
    {
        pullRequestGrid.BackgroundColor = ReviewStyle.Panel;
        pullRequestGrid.GridColor = ReviewStyle.Line;
        pullRequestGrid.ColumnHeadersDefaultCellStyle.BackColor = ReviewStyle.Canvas;
        pullRequestGrid.ColumnHeadersDefaultCellStyle.ForeColor = ReviewStyle.Muted;
        pullRequestGrid.DefaultCellStyle.BackColor = ReviewStyle.Panel;
        pullRequestGrid.DefaultCellStyle.ForeColor = ReviewStyle.Ink;
        pullRequestGrid.DefaultCellStyle.SelectionBackColor = ReviewStyle.Selected;
        pullRequestGrid.DefaultCellStyle.SelectionForeColor = ReviewStyle.Ink;
    }

    void PaintPullRequest(object sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= shownPullRequests.Length) return;
        var pr = shownPullRequests[e.RowIndex];
        var stack = Value(pr, "stack") as Dictionary<string, object>;
        var bounds = e.CellBounds;
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        using (var background = new SolidBrush(ReviewStyle.Panel))
        using (var selection = new SolidBrush(ReviewStyle.Selected))
        using (var border = new Pen(ReviewStyle.Line)) {
            e.Graphics.FillRectangle(background, bounds);
            if (stack != null) {
                var rail = new Rectangle(bounds.X + 3, bounds.Y, 54, bounds.Height);
                e.Graphics.FillRectangle(selection, rail);
                e.Graphics.DrawLine(border, rail.Left + 26, rail.Top, rail.Left + 26, rail.Bottom);
                var marker = new Rectangle(rail.Left + 5, rail.Top + 35, 44, 44);
                e.Graphics.FillEllipse(background, marker);
                e.Graphics.DrawEllipse(border, marker);
                TextRenderer.DrawText(e.Graphics, Field(stack, "position") + "/" + Field(stack, "size"),
                    ReviewStyle.Bold, marker, ReviewStyle.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, "#" + Field(stack, "number"), ReviewStyle.Body,
                    new Rectangle(rail.Left, rail.Top + 78, rail.Width, 21), ReviewStyle.Muted, TextFormatFlags.HorizontalCenter);
            }
            int inset = stack == null ? 3 : 62;
            var card = new Rectangle(bounds.X + inset, bounds.Y + 4, bounds.Width - inset - 7, bounds.Height - 8);
            if (card.Width <= 0) return;
            e.Graphics.FillRectangle(selected ? selection : background, card);
            e.Graphics.DrawRectangle(border, card);
            int x = card.Left + 12;
            int y = card.Top + 9;
            int width = Math.Max(1, card.Width - 24);
            bool roomForDates = width >= 725;
            int copyWidth = roomForDates ? width - 255 : width;
            string number = Field(pr, "number");
            TextRenderer.DrawText(e.Graphics, Field(pr, "title") + "  #" + number, ReviewStyle.Bold,
                new Rectangle(x, y, copyWidth, 22), ReviewStyle.Ink, flags);
            string summary;
            if (pullRequestSummaries.TryGetValue(number, out summary)) {
                TextRenderer.DrawText(e.Graphics, summary, ReviewStyle.Body, new Rectangle(x, y + 23, copyWidth, 35),
                    ReviewStyle.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(e.Graphics, "@" + Field(pr, "author") + "  ·  " + Field(pr, "branch"),
                ReviewStyle.Body, new Rectangle(x, y + 60, copyWidth, 19), ReviewStyle.Muted, flags);
            var requested = ShortDate(Field(pr, "requested_at"));
            string created = ShortDate(Field(pr, "created_at"));
            if (requested.Length == 0) requested = "—";
            if (roomForDates) {
                DrawInboxDate(e.Graphics, "Created", created, x + copyWidth, y + 27, flags);
                DrawInboxDate(e.Graphics, "Review requested", requested, x + copyWidth + 105, y + 27, flags);
            } else {
                TextRenderer.DrawText(e.Graphics, "Created " + created + "    ·    Review requested " + requested,
                    ReviewStyle.Body, new Rectangle(x, y + 79, width, 19), ReviewStyle.Muted, flags);
            }
        }
        e.Handled = true;
    }

    static void DrawInboxDate(Graphics graphics, string label, string value, int x, int y, TextFormatFlags flags)
    {
        TextRenderer.DrawText(graphics, label, ReviewStyle.Body, new Rectangle(x, y, 145, 19), ReviewStyle.Muted, flags);
        TextRenderer.DrawText(graphics, value, ReviewStyle.Bold, new Rectangle(x, y + 20, 145, 19), ReviewStyle.Ink, flags);
    }

    static string ShortDate(string date)
    { return date.Length >= 10 ? date.Substring(0, 10) : date; }

    void OpenListedPullRequest(int row)
    {
        if (row < 0 || row >= shownPullRequests.Length) return;
        mode.SelectedIndex = 0;
        target.Text = Field(shownPullRequests[row], "number");
        OpenReview();
    }

    void LoadStartupPullRequests()
    {
        if (cachedPullRequests == null && !fetchingPullRequests && pullRequestError.Length == 0 &&
            captureDirectory == null) LoadPullRequests("");
    }

    void ShowPullRequestList()
    {
        pullRequestList.Show();
        if (cachedPullRequests != null) FilterPullRequests();
        else {
            homeDetail.Text = pullRequestError.Length == 0 ? "Loading your pull requests…" : pullRequestError;
            LoadStartupPullRequests();
        }
    }

    void LoadPullRequests(string author)
    {
        if (busy || fetchingPullRequests) return;
        pendingAuthor = author;
        pullRequestError = "";
        if (pullRequestList.Visible) homeDetail.Text = "Fetching pull requests…";
        Send(Request("home-prs", "author", author), data => {
            fetchingPullRequests = true;
            pullRequestTimer.Start();
        }, false);
    }

    void ApplyPullRequestSummaries(Dictionary<string, object> data)
    {
        foreach (var item in ArrayField(data, "summaries")) {
            var pair = ((System.Collections.IEnumerable)item).Cast<object>().ToArray();
            if (pair.Length == 2) pullRequestSummaries[Convert.ToString(pair[0])] = Convert.ToString(pair[1]);
        }
        if (!fetchingPullRequests && !Equals(Value(data, "running"), true)) pullRequestTimer.Stop();
        if (pullRequestList.Visible) pullRequestGrid.Invalidate();
    }

    static bool MatchesPullRequest(string token, string field)
    {
        if (field.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        if (token.Length < 4) return false;
        foreach (var word in System.Text.RegularExpressions.Regex.Split(field.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+")) {
            if (Math.Abs(word.Length - token.Length) > 1 || word.Length == 0) continue;
            int a = 0, b = 0, edits = 0;
            while (a < word.Length && b < token.Length && edits < 2) {
                if (word[a] == token[b]) { a++; b++; continue; }
                edits++;
                if (word.Length >= token.Length) a++;
                if (word.Length <= token.Length) b++;
            }
            if (edits + (word.Length - a) + (token.Length - b) <= 1) return true;
        }
        return false;
    }

    void FilterPullRequests()
    {
        if (cachedPullRequests == null) return;
        var query = pullRequestSearch.Text.Trim().ToLowerInvariant();
        var tokens = query.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var matches = cachedPullRequests.AsEnumerable();
        if (tokens.Length == 1 && cachedPullRequests.Any(pr =>
            Field(pr, "author").StartsWith(query, StringComparison.OrdinalIgnoreCase))) {
            matches = matches.Where(pr => Field(pr, "author").StartsWith(query, StringComparison.OrdinalIgnoreCase));
        } else if (tokens.Length > 0) {
            matches = matches.Where(pr => tokens.All(token => new[] { "title", "author", "branch", "description", "number" }
                .Any(key => MatchesPullRequest(token, Field(pr, key)))));
        }
        string sortKey = pullRequestSort.SelectedIndex >= 2 ? "requested_at" : "created_at";
        bool ascending = pullRequestSort.SelectedIndex % 2 == 1;
        var groups = matches.GroupBy(pr => {
            var stack = Value(pr, "stack") as Dictionary<string, object>;
            return stack == null ? "pr-" + Field(pr, "number") : "stack-" + Field(stack, "number");
        });
        Func<IGrouping<string, Dictionary<string, object>>, string> date = group =>
            (ascending ? group.Select(pr => Field(pr, sortKey)).Where(value => value.Length > 0).OrderBy(value => value)
                : group.Select(pr => Field(pr, sortKey)).OrderByDescending(value => value)).FirstOrDefault() ?? "";
        var ordered = groups.OrderBy(group => date(group).Length == 0)
            .ThenBy(group => date(group), Comparer<string>.Create((a, b) => string.CompareOrdinal(a, b) * (ascending ? 1 : -1)));
        shownPullRequests = ordered.SelectMany(group => group.OrderBy(pr => {
            var stack = Value(pr, "stack") as Dictionary<string, object>;
            return stack == null ? 0 : Convert.ToInt32(Value(stack, "position"));
        })).ToArray();
        pullRequestGrid.RowCount = shownPullRequests.Length;
        openListedPullRequest.Enabled = shownPullRequests.Length != 0;
        pullRequestGrid.Invalidate();
        homeTitle.Text = listAuthor.Length == 0 ? "Your pull requests" : "Pull requests by " + listAuthor;
        homeDetail.Text = shownPullRequests.Length == 0 ? "No matching pull requests." : shownPullRequests.Length + " pull requests";
    }
}
