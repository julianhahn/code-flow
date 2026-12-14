using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly FlowLayoutPanel pullRequestList = new FlowLayoutPanel {
        AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Visible = false
    };
    readonly SourceInput pullRequestSearch = new SourceInput { Width = 255, AccessibleName = "Search pull requests" };
    readonly SourceInput authorSearch = new SourceInput { Width = 150, AccessibleName = "GitHub author" };
    readonly ComboBox pullRequestSort = new ReviewPicker { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
    sealed class InboxGrid : DataGridView
    {
        public InboxGrid() { DoubleBuffered = true; }
    }

    readonly InboxGrid pullRequestGrid = new InboxGrid {
        ReadOnly = true, VirtualMode = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        Height = 445, Width = 950, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None
    };
    static readonly Font InboxSummaryFont = new Font(ReviewStyle.Body.FontFamily, 11);
    const TextFormatFlags InboxSummaryFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    static readonly Font InboxTitle = new Font(ReviewStyle.Body.FontFamily, 12, FontStyle.Bold);
    readonly Timer pullRequestTimer = new Timer { Interval = 300 };
    Dictionary<string, object>[] cachedPullRequests, shownPullRequests = new Dictionary<string, object>[0];
    readonly Dictionary<string, string> pullRequestSummaries = new Dictionary<string, string>();
    string listAuthor = "", pendingAuthor = "", pullRequestError = "";
    readonly Dictionary<string, string> stackGoals = new Dictionary<string, string>();
    readonly Dictionary<string, int> stackCoverage = new Dictionary<string, int>();
    bool fetchingPullRequests, partialInbox;
    Button personalScope;

    static readonly Font StackGoalFont = new Font(ReviewStyle.Body.FontFamily, 13.5f, FontStyle.Bold);
    static readonly Font PositionFont = new Font(ReviewStyle.Body.FontFamily, 11, FontStyle.Bold);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr window, string name, string classes);

    void SetupPullRequestList()
    {
        pullRequestSearch.Hint = "Title, author, branch, or description";
        authorSearch.Hint = "GitHub username";
        var controls = new Panel { Height = 120, Padding = Padding.Empty, Tag = "overview-stats",
            Margin = new Padding(0, 0, 0, 16) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 255));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        Fill(layout, OverviewText("Search pull requests", ReviewStyle.Bold, "overview-stats", 0), 0);
        Fill(layout, OverviewText("Sort by", ReviewStyle.Bold, "overview-stats", 0), 1);
        pullRequestSearch.BorderStyle = authorSearch.BorderStyle = BorderStyle.None;
        var searchField = Entry(pullRequestSearch);
        var authorField = Entry(authorSearch);
        pullRequestSearch.Font = authorSearch.Font = ReviewStyle.Body;
        layout.Controls.Add(searchField, 0, 1);
        layout.Controls.Add(Entry(pullRequestSort), 1, 1);
        layout.Controls.Add(Button("Refresh PRs", () => LoadPullRequests(listAuthor)), 2, 1);
        var authors = Row(248, 126, 96, 0);
        Fill(authors, authorField, 0, 36);
        Fill(authors, Button("Find by author", () => {
            if (authorSearch.Text.Trim().Length != 0) LoadPullRequests(authorSearch.Text.Trim());
        }), 1, 36);
        personalScope = Button("Your PRs", () => LoadPullRequests(""));
        Fill(authors, personalScope, 2, 36);
        personalScope.Visible = false;
        layout.Controls.Add(authors, 0, 2);
        layout.SetColumnSpan(authors, 3);
        foreach (Control control in layout.Controls) {
            control.Dock = DockStyle.Fill;
            control.Margin = layout.GetRow(control) == 1 ? new Padding(0, 0, 7, 10) : Padding.Empty;
        }
        pullRequestSort.Font = ReviewStyle.Body;
        controls.Controls.Add(layout);
        var heading = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        var title = OverviewText(homeTitle.Text, new Font(ReviewStyle.Body.FontFamily, 24, FontStyle.Bold), "overview-title", 0);
        var count = OverviewText(homeDetail.Text, ReviewStyle.Body, "overview-muted", 0);
        count.Margin = new Padding(14, 15, 0, 0);
        homeTitle.TextChanged += (sender, e) => title.Text = homeTitle.Text;
        homeDetail.TextChanged += (sender, e) => count.Text = homeDetail.Text;
        heading.Controls.Add(title);
        heading.Controls.Add(count);
        pullRequestList.Controls.Add(heading);
        pullRequestList.Controls.Add(controls);
        pullRequestList.Controls.Add(pullRequestGrid);
        overviewLayout.Controls.Add(pullRequestList);
        Action sizeInbox = () => {
            int available = overviewLayout.ClientSize.Width - overviewLayout.Padding.Horizontal;
            int width = Math.Max(340, Math.Min(1080, available - 16));
            pullRequestList.Margin = new Padding(Math.Max(0, (available - width) / 2), 10, 0, 0);
            controls.Width = pullRequestGrid.Width = width;
            pullRequestGrid.Height = Math.Max(100, overviewLayout.ClientSize.Height - overviewLayout.Padding.Vertical
                - heading.Height - heading.Margin.Vertical - controls.Height - controls.Margin.Vertical - 16);
            ResizeInboxRows();
        };
        overviewLayout.SizeChanged += (sender, e) => sizeInbox();
        pullRequestList.VisibleChanged += (sender, e) => {
            overviewLayout.AutoScroll = !pullRequestList.Visible;
            homeTitle.Visible = homeDetail.Visible = homePurpose.Visible = homeActions.Visible = !pullRequestList.Visible;
            if (pullRequestList.Visible) sizeInbox();
        };
        pullRequestSort.Items.AddRange(new[] {
            "Created · newest first", "Created · oldest first",
            "Review requested · newest first", "Review requested · oldest first"
        });
        pullRequestSort.SelectedIndex = 0;
        pullRequestGrid.ColumnHeadersVisible = false;
        pullRequestGrid.CellBorderStyle = DataGridViewCellBorderStyle.None;
        pullRequestGrid.BorderStyle = BorderStyle.None;
        pullRequestGrid.RowTemplate.Height = 112;
        pullRequestGrid.RowHeightInfoNeeded += (sender, e) => {
            e.Height = InboxRowHeight(e.RowIndex);
        };
        pullRequestGrid.Columns.Add(new DataGridViewTextBoxColumn {
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        StylePullRequestList();
        pullRequestGrid.CellValueNeeded += (sender, e) =>
            e.Value = e.RowIndex >= 0 && e.RowIndex < shownPullRequests.Length
                ? Field(shownPullRequests[e.RowIndex], "title") : "";
        pullRequestGrid.Margin = Padding.Empty;
        pullRequestGrid.Paint += PaintInboxLoading;
        pullRequestGrid.CellPainting += PaintPullRequest;
        string pressedPr = null;
        bool doublePress = false;
        pullRequestGrid.MouseDown += (sender, e) => {
            int row = InboxCardAt(e.Location);
            pressedPr = e.Button == MouseButtons.Left && row >= 0 ? Field(shownPullRequests[row], "number") : null;
            doublePress = e.Clicks == 2;
        };
        pullRequestGrid.MouseUp += (sender, e) => {
            string pressed = pressedPr;
            pressedPr = null;
            if (e.Button != MouseButtons.Left || pressed == null) return;
            int row = InboxCardAt(e.Location);
            if (row < 0 || Field(shownPullRequests[row], "number") != pressed) return;
            var cell = pullRequestGrid.GetCellDisplayRectangle(0, row, false);
            int titleTop = cell.Top + StackHeaderHeight(row) + 13;
            if (doublePress || (e.Y >= titleTop && e.Y < titleTop + 22))
                OpenListedPullRequest(row);
        };
        pullRequestGrid.KeyDown += (sender, e) => {
            if (e.KeyCode == Keys.Enter && pullRequestGrid.CurrentCell != null) {
                e.SuppressKeyPress = true;
                OpenListedPullRequest(pullRequestGrid.CurrentCell.RowIndex);
            }
        };
        pullRequestSearch.TextChanged += (sender, e) => FilterPullRequests(true);
        pullRequestSort.SelectedIndexChanged += (sender, e) => FilterPullRequests(true);
        pullRequestTimer.Tick += (sender, e) => {
            if (busy) return;
            if (fetchingPullRequests) {
                Send(Request("home-pr-status"), data => {
                    if (Equals(Value(data, "loading"), true)) {
                        if (cachedPullRequests == null && Value(data, "preview") != null) {
                            cachedPullRequests = ArrayField(data, "preview").OfType<Dictionary<string, object>>().ToArray();
                            partialInbox = true;
                            listAuthor = pendingAuthor;
                            if (pullRequestList.Visible) FilterPullRequests();
                        }
                        return;
                    }
                    fetchingPullRequests = false;
                    pullRequestGrid.Invalidate();
                    if (Field(data, "error").Length != 0) {
                        pullRequestTimer.Stop();
                        pullRequestError = Field(data, "error");
                        if (pullRequestList.Visible) homeDetail.Text = pullRequestError;
                        return;
                    }
                    updatedInbox = DateTime.Now.ToString("HH:mm:ss");
                    partialInbox = false;
                    listAuthor = pendingAuthor;
                    cachedPullRequests = ArrayField(data, "pull_requests").OfType<Dictionary<string, object>>().ToArray();
                    stackGoals.Clear();
                    stackCoverage.Clear();
                    pullRequestSummaries.Clear();
                    summaryMeasurements.Clear();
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
        foreach (var scroll in pullRequestGrid.Controls.OfType<ScrollBar>())
            SetWindowTheme(scroll.Handle, lightMode.Checked ? null : "DarkMode_Explorer", null);
        pullRequestGrid.BackgroundColor = ReviewStyle.Canvas;
        pullRequestGrid.GridColor = ReviewStyle.Line;
        pullRequestGrid.ColumnHeadersDefaultCellStyle.BackColor = ReviewStyle.Canvas;
        pullRequestGrid.ColumnHeadersDefaultCellStyle.ForeColor = ReviewStyle.Muted;
        pullRequestGrid.DefaultCellStyle.BackColor = ReviewStyle.Panel;
        pullRequestGrid.DefaultCellStyle.ForeColor = ReviewStyle.Ink;
        pullRequestGrid.DefaultCellStyle.SelectionBackColor = ReviewStyle.Selected;
        pullRequestGrid.DefaultCellStyle.SelectionForeColor = ReviewStyle.Ink;
    }

    string StackNumber(int index)
    {
        if (index < 0 || index >= shownPullRequests.Length) return "";
        var stack = Value(shownPullRequests[index], "stack") as Dictionary<string, object>;
        return stack == null ? "" : Field(stack, "number");
    }

    bool EndsStack(int index)
    {
        string number = StackNumber(index);
        return number.Length != 0 && number != StackNumber(index + 1);
    }

    bool StartsStack(int index)
    {
        string number = StackNumber(index);
        return number.Length != 0 && number != StackNumber(index - 1);
    }

    int StackHeaderHeight(int row)
    {
        if (!StartsStack(row)) return 0;
        string goal;
        if (!stackGoals.TryGetValue(StackNumber(row), out goal)) return 30;
        if (!lightMode.Checked)
            return 65 + TextRenderer.MeasureText(goal, StackGoalFont,
                new Size(Math.Max(1, pullRequestGrid.Columns[0].Width - 36), 0), InboxSummaryFlags).Height;
        int width = Math.Max(1, pullRequestGrid.Columns[0].Width - 54);
        return 64 + TextRenderer.MeasureText(goal, InboxSummaryFont, new Size(width, 0), InboxSummaryFlags).Height;
    }

    int InboxRowHeight(int row)
    {
        if (row < 0 || row >= shownPullRequests.Length) return 94;
        bool stacked = StackNumber(row).Length != 0;
        int width = pullRequestGrid.Columns[0].Width - (stacked ? 60 : 9) - 24;
        bool wide = width >= 725;
        int summaryWidth = Math.Max(1, width - (wide ? 255 : 0));
        return 88 + SummaryHeight(shownPullRequests[row], summaryWidth) +
            (wide ? 0 : 19) + StackHeaderHeight(row) + (EndsStack(row) ? 12 : 0);
    }

    readonly Dictionary<string, Tuple<string, int, int>> summaryMeasurements =
        new Dictionary<string, Tuple<string, int, int>>();

    int SummaryHeight(Dictionary<string, object> pr, int width)
    {
        if (partialInbox) return InboxSummaryFont.Height + 2;
        string summary;
        string number = Field(pr, "number");
        if (!pullRequestSummaries.TryGetValue(number, out summary) || string.IsNullOrEmpty(summary)) return 0;
        Tuple<string, int, int> measure;
        if (summaryMeasurements.TryGetValue(number, out measure) && measure.Item1 == summary && measure.Item2 == width)
            return measure.Item3;
        int height = TextRenderer.MeasureText(summary, InboxSummaryFont, new Size(width, 0), InboxSummaryFlags).Height;
        summaryMeasurements[number] = Tuple.Create(summary, width, height);
        return height;
    }

    void ResizeInboxRows()
    {
        if (pullRequestGrid.RowCount != 0) pullRequestGrid.UpdateRowHeightInfo(0, true);
    }

    void PaintInboxLoading(object sender, PaintEventArgs e)
    {
        if (cachedPullRequests != null || pullRequestError.Length != 0) return;
        int width = pullRequestGrid.ClientSize.Width - 7;
        if (width <= 0) return;
        using (var accent = new SolidBrush(ReviewStyle.Accent))
        using (var paper = new SolidBrush(ReviewStyle.Panel))
        using (var line = new SolidBrush(ReviewStyle.Line)) {
            e.Graphics.FillRectangle(accent, 0, 0, width, 2);
            TextRenderer.DrawText(e.Graphics, "Getting your reviews from GitHub", InboxTitle,
                new Point(0, 16), ReviewStyle.Accent);
            TextRenderer.DrawText(e.Graphics, "Looking for review requests, assignments and your own pull requests.",
                ReviewStyle.Body, new Rectangle(0, 43, width, 42), ReviewStyle.Muted, TextFormatFlags.WordBreak);
            for (int i = 0; i < 3; i++) {
                int top = (width < 510 ? 96 : 78) + i * 100;
                e.Graphics.FillRectangle(paper, 0, top, width, 90);
                int y = top + 18;
                foreach (int percent in new[] { 42, 70, 21 }) {
                    using (var bar = ReviewStyle.Outline(new Rectangle(16, y, width * percent / 100, 10), 4))
                        e.Graphics.FillPath(line, bar);
                    y += 22;
                }
            }
        }
    }

    void PaintDarkStack(Graphics graphics, Rectangle bounds, int header, int row,
        Dictionary<string, object> stack, TextFormatFlags flags)
    {
        int left = bounds.Left + 3;
        int top = bounds.Top;
        if (header != 0) {
            string id = Field(stack, "number");
            int total = Convert.ToInt32(Value(stack, "size"));
            using (var marker = new SolidBrush(ReviewStyle.Marker))
                graphics.FillRectangle(marker, left, top + 5, 5, 16);
            TextRenderer.DrawText(graphics, "Stack #" + id + "  ·  " + total + " pull requests",
                ReviewStyle.Bold, new Rectangle(left + 15, top + 4, bounds.Width - 30, 20), ReviewStyle.Ink, flags);
            string goal;
            if (stackGoals.TryGetValue(id, out goal)) {
                int count = stackCoverage[id];
                string coverage = count < total ? "  ·  Based on " + count + " of " + total + " PRs" : "";
                TextRenderer.DrawText(graphics, "Stack goal · AI" + coverage, ReviewStyle.Bold,
                    new Rectangle(left + 15, top + 28, bounds.Width - 30, 20), ReviewStyle.Marker, flags);
                TextRenderer.DrawText(graphics, goal, StackGoalFont,
                    new Rectangle(left + 14, top + 50, bounds.Width - 36, header - 50), ReviewStyle.Ink, InboxSummaryFlags);
            }
        }
        int cx = left + 16, cy = top + header + 28;
        int start = header > 0 ? cy : top;
        int finish = EndsStack(row) ? cy : bounds.Bottom;
        using (var rail = new SolidBrush(ReviewStyle.StackRail))
            graphics.FillRectangle(rail, cx - 1, start, 2, finish - start);
        var circle = new Rectangle(cx - 16, cy - 16, 32, 32);
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        using (var fill = new SolidBrush(ReviewStyle.StackBlue)) graphics.FillEllipse(fill, circle);
        graphics.Restore(state);
        TextRenderer.DrawText(graphics, Field(stack, "position"), PositionFont, circle, Color.White,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    static Color[] InboxTone(string state)
    {
        switch (state) {
            case "You approved": case "Approved": return ReviewStyle.InboxColors["Approved"];
            case "Merged": return ReviewStyle.InboxColors["Merged"];
            case "Review requested": case "Review required": return ReviewStyle.InboxColors["Review"];
            case "New commits since approval": return ReviewStyle.InboxColors["Changed"];
            case "Changes requested": case "You requested changes": return ReviewStyle.InboxColors["Blocked"];
            default: return null;
        }
    }

    void PaintPullRequest(object sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= shownPullRequests.Length) return;
        var pr = shownPullRequests[e.RowIndex];
        var stack = Value(pr, "stack") as Dictionary<string, object>;
        var bounds = e.CellBounds;
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        bool darkStack = stack != null && !lightMode.Checked;
        using (var background = new SolidBrush(darkStack ? ReviewStyle.StackPaper : ReviewStyle.Panel))
        using (var selection = new SolidBrush(ReviewStyle.Selected))
        using (var border = new Pen(ReviewStyle.Line)) {
            using (var canvas = new SolidBrush(ReviewStyle.Canvas)) e.Graphics.FillRectangle(canvas, bounds);
            int header = StackHeaderHeight(e.RowIndex);
            if (darkStack) {
                PaintDarkStack(e.Graphics, bounds, header, e.RowIndex, stack, flags);
            } else if (stack != null) {
                bool end = EndsStack(e.RowIndex);
                var group = Rectangle.Inflate(bounds, -3, 0);
                if (header != 0) { group.Y += 3; group.Height -= 3; }
                if (end) group.Height -= 4;
                e.Graphics.FillRectangle(selection, group);
                e.Graphics.DrawLine(border, group.Left, group.Top, group.Left, group.Bottom);
                e.Graphics.DrawLine(border, group.Right, group.Top, group.Right, group.Bottom);
                if (header != 0) {
                    e.Graphics.DrawLine(border, group.Left, group.Top, group.Right, group.Top);
                    TextRenderer.DrawText(e.Graphics, "Stack #" + Field(stack, "number") + "  ·  " +
                        Field(stack, "size") + " pull requests", ReviewStyle.Bold,
                        new Rectangle(group.Left + 12, group.Top + 6, group.Width - 24, 20), ReviewStyle.Ink, flags);
                    string goal;
                    string id = Field(stack, "number");
                    if (stackGoals.TryGetValue(id, out goal)) {
                        int available = stackCoverage[id];
                        int total = Convert.ToInt32(Value(stack, "size"));
                        string source = available < total ? "  ·  Based on " + available + " of " + total + " PRs" : "";
                        TextRenderer.DrawText(e.Graphics, "Stack goal · AI" + source, ReviewStyle.Bold,
                            new Rectangle(group.Left + 22, group.Top + 28, group.Width - 44, 20), ReviewStyle.Accent, flags);
                        TextRenderer.DrawText(e.Graphics, goal, InboxSummaryFont,
                            new Rectangle(group.Left + 22, group.Top + 50, group.Width - 48, header - 54),
                            ReviewStyle.Ink, InboxSummaryFlags);
                    }
                }
                if (end) e.Graphics.DrawLine(border, group.Left, group.Bottom, group.Right, group.Bottom);
                int markerTop = bounds.Top + header + 16;
                using (var rail = new Pen(ReviewStyle.Accent, 2)) e.Graphics.DrawLine(rail, bounds.Left + 24, header == 0 ? bounds.Top : markerTop,
                    bounds.Left + 24, end ? markerTop + 12 : bounds.Bottom);
                var marker = new Rectangle(bounds.Left + 13, markerTop, 22, 22);
                e.Graphics.FillEllipse(background, marker);
                using (var circle = new Pen(ReviewStyle.Accent)) e.Graphics.DrawEllipse(circle, marker);
                TextRenderer.DrawText(e.Graphics, Field(stack, "position"), ReviewStyle.Bold, marker,
                    ReviewStyle.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            var card = InboxCardBounds(e.RowIndex, bounds, header);
            if (card.Width <= 0) return;
            string reviewState = Field(pr, "review_status");
            var tone = InboxTone(reviewState);
            if (tone != null) background.Color = tone[0];
            using (var shape = ReviewStyle.Outline(card, darkStack ? 6 : 9)) {
                var smoothing = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(background, shape);
                if (tone != null) {
                    var saved = e.Graphics.Save();
                    e.Graphics.SetClip(new Rectangle(card.X, card.Y, 4, card.Height), CombineMode.Intersect);
                    using (var edge = new SolidBrush(tone[1])) e.Graphics.FillPath(edge, shape);
                    e.Graphics.Restore(saved);
                }
                if (selected && pullRequestGrid.Focused) {
                    using (var focus = new Pen(ReviewStyle.Ink)) e.Graphics.DrawPath(focus, shape);
                } else if (!darkStack) e.Graphics.DrawPath(border, shape);
                e.Graphics.SmoothingMode = smoothing;
            }
            int x = card.Left + 12;
            int y = card.Top + 14;
            int width = Math.Max(1, card.Width - 24);
            bool roomForDates = width >= 725;
            int copyWidth = roomForDates ? width - 255 : width;
            string number = Field(pr, "number");
            TextRenderer.DrawText(e.Graphics, Field(pr, "title") + "  #" + number, InboxTitle,
                new Rectangle(x, y, copyWidth, 22), ReviewStyle.Ink, flags);
            int summaryHeight = SummaryHeight(pr, copyWidth);
            string summary;
            if (partialInbox) {
                TextRenderer.DrawText(e.Graphics, "Summary pending", InboxSummaryFont,
                    new Rectangle(x, y + 27, copyWidth, summaryHeight), ReviewStyle.Muted, flags);
            } else if (summaryHeight > 0 && pullRequestSummaries.TryGetValue(number, out summary)) {
                TextRenderer.DrawText(e.Graphics, summary, InboxSummaryFont, new Rectangle(x, y + 27, copyWidth, summaryHeight),
                    darkStack ? ReviewStyle.StackCopy : ReviewStyle.Ink, InboxSummaryFlags);
            }
            int metaY = y + 34 + summaryHeight;
            int stateWidth = reviewState.Length == 0 ? 0 : Math.Min(copyWidth,
                TextRenderer.MeasureText(reviewState, ReviewStyle.Bold).Width + 10);
            if (stateWidth > 0) TextRenderer.DrawText(e.Graphics, reviewState, ReviewStyle.Bold,
                new Rectangle(x, metaY, stateWidth, 20), tone == null ? ReviewStyle.Muted : tone[1], flags);
            TextRenderer.DrawText(e.Graphics, "@" + Field(pr, "author") + (Field(pr, "branch").Length == 0 ? "" : "  ·  " + Field(pr, "branch")),
                ReviewStyle.Body, new Rectangle(x + stateWidth, metaY, Math.Max(0, copyWidth - stateWidth), 19), darkStack ? ReviewStyle.StackMuted : ReviewStyle.Muted, flags);
            var requested = ShortDate(Field(pr, "requested_at"));
            string created = ShortDate(Field(pr, "created_at"));
            if (requested.Length == 0) requested = partialInbox ? "Pending" : "—";
            if (roomForDates) {
                DrawInboxDate(e.Graphics, "Created", created, x + copyWidth, y + 27, flags);
                DrawInboxDate(e.Graphics, "Review requested", requested, x + copyWidth + 105, y + 27, flags);
            } else {
                TextRenderer.DrawText(e.Graphics, "Created " + created + "    ·    Review requested " + requested,
                    ReviewStyle.Body, new Rectangle(x, metaY + 19, width, 19), ReviewStyle.Muted, flags);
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

    Rectangle InboxCardBounds(int row, Rectangle bounds, int header)
    {
        bool stacked = StackNumber(row).Length != 0;
        bool darkStack = stacked && !lightMode.Checked;
        int inset = !stacked ? 3 : darkStack ? 49 : 44;
        int right = !stacked ? 6 : darkStack ? 11 : 16;
        int bottomSpace = EndsStack(row) ? 20 : 8;
        return new Rectangle(bounds.X + inset, bounds.Y + header + 4, bounds.Width - inset - right, bounds.Height - header - bottomSpace);
    }

    int InboxCardAt(Point point)
    {
        int row = pullRequestGrid.HitTest(point.X, point.Y).RowIndex;
        if (row < 0 || row >= shownPullRequests.Length) return -1;
        var cell = pullRequestGrid.GetCellDisplayRectangle(0, row, false);
        return InboxCardBounds(row, cell, StackHeaderHeight(row)).Contains(point) ? row : -1;
    }

    string pendingInboxNumber;
    bool openingInboxPr;

    void OpenListedPullRequest(int row)
    {
        if (row < 0 || row >= shownPullRequests.Length) return;
        if (openingInboxPr || pendingInboxNumber != null) return;
        // A refresh may reorder the grid before the service is free.
        pendingInboxNumber = Field(shownPullRequests[row], "number");
        DispatchInboxOpen();
    }

    void DispatchInboxOpen()
    {
        if (busy || pendingInboxNumber == null) return;
        string number = pendingInboxNumber;
        pendingInboxNumber = null;
        if (!pullRequestList.Visible) return;
        openingInboxPr = true;
        mode.SelectedIndex = 0;
        target.Text = number;
        OpenReview();
    }

    void LoadStartupPullRequests()
    {
        if (cachedPullRequests == null && !fetchingPullRequests && pullRequestError.Length == 0 &&
            captureDirectory == null) LoadPullRequests("");
    }

    void ShowPullRequestList(bool fetch = true)
    {
        pullRequestList.Show();
        if (cachedPullRequests != null) FilterPullRequests();
        else {
            homeDetail.Text = pullRequestError;
            if (fetch) LoadStartupPullRequests();
        }
    }

    const string RefreshingInbox = "Checking GitHub for new reviews and merges";
    string updatedInbox = "";

    void LoadPullRequests(string author)
    {
        if (busy || fetchingPullRequests) return;
        pendingAuthor = author;
        pullRequestError = "";
        if (pullRequestList.Visible) homeDetail.Text = cachedPullRequests == null ? "" : RefreshingInbox;
        pullRequestGrid.Invalidate();
        Send(Request("home-prs", "author", author), data => {
            fetchingPullRequests = true;
            pullRequestTimer.Start();
        }, false);
    }

    void ApplyPullRequestSummaries(Dictionary<string, object> data)
    {
        foreach (var item in ArrayField(data, "stack_goals")) {
            var pair = ((System.Collections.IEnumerable)item).Cast<object>().ToArray();
            if (pair.Length != 2 || string.IsNullOrWhiteSpace(Convert.ToString(pair[1]))) continue;
            string id = Convert.ToString(pair[0]);
            stackCoverage[id] = cachedPullRequests.Count(entry => {
                var member = Value(entry, "stack") as Dictionary<string, object>;
                return member != null && Field(member, "number") == id;
            });
            stackGoals[id] = Convert.ToString(pair[1]);
        }
        foreach (var item in ArrayField(data, "summaries")) {
            var pair = ((System.Collections.IEnumerable)item).Cast<object>().ToArray();
            if (pair.Length == 2) pullRequestSummaries[Convert.ToString(pair[0])] = Convert.ToString(pair[1]);
        }
        if (!fetchingPullRequests && !Equals(Value(data, "running"), true)) pullRequestTimer.Stop();
        if (pullRequestList.Visible) { ResizeInboxRows(); pullRequestGrid.Invalidate(); }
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

    void FilterPullRequests(bool resetPosition = false)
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
        var results = ordered.SelectMany(group => group.OrderBy(pr => {
            var stack = Value(pr, "stack") as Dictionary<string, object>;
            return stack == null ? 0 : Convert.ToInt32(Value(stack, "position"));
        })).ToArray();
        // Shrinking validates the outgoing current cell synchronously. Keep the old
        // data available until it leaves. Growing needs the new data first.
        pullRequestGrid.SuspendLayout();
        try {
            // A smaller nonzero RowCount removes each trailing row separately,
            // repeatedly validating and scrolling a selection near the bottom.
            if (results.Length < pullRequestGrid.RowCount) pullRequestGrid.RowCount = 0;
            shownPullRequests = results;
            if (results.Length > pullRequestGrid.RowCount) pullRequestGrid.RowCount = results.Length;
            ResizeInboxRows();
            if (resetPosition && results.Length > 0 && pullRequestGrid.Visible) {
                pullRequestGrid.CurrentCell = pullRequestGrid[0, 0];
                pullRequestGrid.FirstDisplayedScrollingRowIndex = 0;
            }
        } finally {
            pullRequestGrid.ResumeLayout();
        }
        pullRequestGrid.Invalidate();
        homeTitle.Text = listAuthor.Length == 0 ? "Your pull requests" : "Pull requests by " + listAuthor;
        personalScope.Visible = listAuthor.Length != 0;
        homeDetail.Text = pullRequestError.Length != 0 ? pullRequestError :
            partialInbox ? shownPullRequests.Length + (fetchingPullRequests ? " found · Loading branches, stacks and review dates" : " found · Incomplete") :
            fetchingPullRequests ? RefreshingInbox :
            (shownPullRequests.Length == 1 ? "1 pull request" : shownPullRequests.Length == 0 ? "No matching pull requests." : shownPullRequests.Length + " pull requests") +
            (updatedInbox.Length == 0 ? "" : "  \u00b7  Updated " + updatedInbox);
    }
}
