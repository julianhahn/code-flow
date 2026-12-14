using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly Panel pullRequestOverview = new Panel {
        Dock = DockStyle.Fill, Visible = false, Padding = new Padding(16), AutoScroll = true
    };
    static readonly Font OverviewBody = new Font(ReviewStyle.Body.FontFamily, 14);
    static readonly Font OverviewSection = new Font(ReviewStyle.Body.FontFamily, 18, FontStyle.Bold);
    static readonly Font OverviewLabel = new Font(ReviewStyle.Body.FontFamily, 12, FontStyle.Bold);
    FlowLayoutPanel overviewLayout;
    Button overviewAction;
    string reviewRevision;

    readonly Timer overviewTimer = new Timer { Interval = 500 };
    Dictionary<string, object> generatedOverview;
    string overviewKey, overviewStatus;
    readonly HashSet<string> expandedGoals = new HashSet<string>();

    void SetupOverviewGeneration()
    {
        pullRequestOverview.ClientSizeChanged += (sender, e) => {
            int sideInset = Math.Max(16, (pullRequestOverview.ClientSize.Width - 1090) / 2);
            var inset = new Padding(sideInset, 38, sideInset, 24);
            if (pullRequestOverview.Padding != inset) pullRequestOverview.Padding = inset;
        };
        overviewTimer.Tick += (sender, e) => {
            if (busy) return;
            var key = overviewKey;
            Send(Request("pr-overview-status"), data => {
                if (key != overviewKey || Equals(Value(data, "running"), true)) return;
                overviewTimer.Stop();
                generatedOverview = Value(data, "overview") as Dictionary<string, object>;
                overviewStatus = Field(data, "error").Length == 0 ? "" : "FlowGen overview unavailable";
                var pr = Value(visualState, "overview") as Dictionary<string, object>;
                if (pullRequestOverview.Visible && pr != null) PullRequestCard(pr);
            }, false);
        };
        FormClosed += (sender, e) => overviewTimer.Dispose();
    }

    void ShowPullRequestOverview(Dictionary<string, object> pr)
    {
        string key = Field(visualState, "pr") + "/" + Field(visualState, "head") + "/" + Field(visualState, "base_oid");
        if (key != overviewKey) {
            expandedGoals.Clear();
            overviewKey = key;
            generatedOverview = null;
            overviewStatus = "Preparing the FlowGen overview…";
            overviewTimer.Start();
        }
        PullRequestCard(pr);
        overviewLayout.Hide();
        home.Padding = Padding.Empty;
        home.Tag = null;
        home.BackColor = ReviewStyle.Canvas;
        pullRequestOverview.Show();
        pullRequestOverview.BringToFront();
        reviewRevision = revision.Text;
        revision.Text = "Overview · Details and discussion on GitHub.";
        overviewAction.Text = "Open diff map";
        ((ReviewButton)overviewAction).Primary = false;
        contextRow.ColumnStyles[2].Width = update.Visible ? 187 : 0;
        generateDiagrams.Visible = generationTimer.Enabled;
    }

    void HidePullRequestOverview()
    {
        if (!pullRequestOverview.Visible) return;
        pullRequestOverview.Hide();
        home.Padding = new Padding(18);
        home.Tag = null;
        home.BackColor = ReviewStyle.Canvas;
        overviewLayout.Show();
        overviewAction.Text = "Back to overview";
        ((ReviewButton)overviewAction).Primary = false;
        contextRow.ColumnStyles[2].Width = 187;
        revision.Text = reviewRevision;
    }

    void OpenDiffMap()
    {
        OpenFolders();
    }

    void OpenFlowReview()
    {
        if (index >= 0 && index < items.Count && Field(items[index], "kind") == "box") {
            ShowBoard();
            return;
        }
        int first = items.FindIndex(item => Field(item, "kind") == "box");
        if (first >= 0) SelectItem(first);
        else if (generationTimer.Enabled || generationStarting) openProgressiveFlow = true;
        else BeginFlowGeneration(true);
    }

    static Label OverviewText(string text, Font font, string color, int margin)
    {
        return new Label { Text = text, AutoSize = true, Font = font, Tag = color,
            Margin = new Padding(0, 0, 0, margin), UseMnemonic = false };
    }

    static readonly Font OverviewCopy = new Font(ReviewStyle.Body.FontFamily, 12);

    static Control OverviewPair(string label, string result)
    {
        var row = new TableLayoutPanel { Name = "overview-pair", ColumnCount = 2, RowCount = 1,
            AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        row.Controls.Add(OverviewText(label, OverviewLabel, "overview-accent", 0), 0, 0);
        row.Controls.Add(OverviewText(result, OverviewCopy, "overview-body", 0), 1, 0);
        return row;
    }

    void AddFlowPlan(FlowLayoutPanel content, List<Dictionary<string, object>> flows)
    {
        bool compact = flows.Count > 0 && flows.All(f => ArrayField(f, "paths").Length > 0);
        var goals = flows.GroupBy(f => Field(f, "goal")).ToList();
        if (compact) goals = flows.GroupBy(f => Field(f, "title")).ToList();
        if (compact || (goals.Count > 1 && goals.Count < flows.Count && goals.All(g => g.Key.Length > 0))) {
            content.Controls.Add(OverviewText("Flows you’ll review", OverviewSection, "overview-title", 8));
            var starts = new Dictionary<string, int>();
            if (compact) {
                for (int i = 0; i < items.Count; i++) {
                    string title = Field(items[i], "flow");
                    if (Field(items[i], "kind") == "box" && !starts.ContainsKey(title)) starts.Add(title, i);
                }
            }
            int ready = flows.Count(f => Equals(Value(f, "ready"), true) && (!compact || starts.ContainsKey(Field(f, "title"))));
            content.Controls.Add(OverviewText(ready + " of " + flows.Count + " flows ready",
                ReviewStyle.Body, "overview-muted", 10));
            foreach (var group in goals) {
                var goal = group.Key;
                string caption = goal + "  ·  " + group.Count() + (group.Count() == 1 ? " flow" : " flows");
                var entries = group.ToList();
                if (compact) {
                    var diagram = entries[0];
                    entries = ArrayField(diagram, "paths").Select(name => new Dictionary<string, object> {
                        {"title", name}, {"ready", true}
                    }).ToList();
                    caption = entries.Count + (entries.Count == 1 ? " path" : " paths");
                }
                var paths = new List<Label>();
                bool open = expandedGoals.Contains(goal);
                var header = new ReviewButton { Name = "review-goal", Tag = "home-link",
                    Text = (open ? "▾  " : "▸  ") + caption, AutoSize = true, Font = OverviewLabel,
                    Margin = new Padding(0, 3, 0, 3) };
                header.Click += (sender, e) => {
                    open = !open;
                    if (open) expandedGoals.Add(goal); else expandedGoals.Remove(goal);
                    header.Text = (open ? "▾  " : "▸  ") + caption;
                    content.SuspendLayout();
                    foreach (var pathLabel in paths) pathLabel.Visible = open;
                    content.ResumeLayout(true);
                };
                if (compact) {
                    var diagram = group.First();
                    var row = new TableLayoutPanel { Name = "goal-row", ColumnCount = 2, RowCount = 1,
                        AutoSize = true, Margin = Padding.Empty, Padding = new Padding(0, 6, 0, 6) };
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                    int start;
                    if (starts.TryGetValue(goal, out start) && Equals(Value(diagram, "ready"), true)) {
                        var link = new ReviewButton { Name = "open-diagram", Tag = "home-link", Text = goal,
                            Font = OverviewLabel, AutoSize = true, Margin = new Padding(0, 3, 0, 3) };
                        link.Click += (sender, e) => SelectItem(start);
                        row.Controls.Add(link, 0, 0);
                    } else {
                        var title = OverviewText(goal + "  ·  Pending", OverviewLabel, "overview-title", 0);
                        title.Anchor = AnchorStyles.Left;
                        row.Controls.Add(title, 0, 0);
                    }
                    row.Controls.Add(header, 1, 0);
                    row.Paint += (sender, e) => {
                        using (var pen = new Pen(ReviewStyle.Line)) e.Graphics.DrawLine(pen, 0, 0, row.Width, 0);
                    };
                    content.Controls.Add(row);
                    string explanation = Field(diagram, "description");
                    if (explanation.Length > 0) {
                        var intro = OverviewText(explanation, OverviewCopy, "overview-body", 6);
                        intro.Visible = open;
                        paths.Add(intro);
                        content.Controls.Add(intro);
                    }
                } else content.Controls.Add(header);
                foreach (var flow in entries) {
                    string detail = Field(flow, "description");
                    var pathLabel = OverviewText(Field(flow, "title") +
                        (Equals(Value(flow, "ready"), true) ? "" : "  ·  Pending") +
                        (detail.Length == 0 ? "" : Environment.NewLine + detail),
                        ReviewStyle.Body, "overview-muted", 6);
                    pathLabel.Name = "review-path";
                    pathLabel.Margin = new Padding(24, 4, 0, 6);
                    pathLabel.Visible = open;
                    paths.Add(pathLabel);
                    content.Controls.Add(pathLabel);
                }
            }
        }
        else if (flows.Count > 0) {
            var journey = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(14, 6, 0, 2),
                Margin = new Padding(0, 0, 0, 16) };
            for (int i = 0; i < flows.Count; i++) {
                if (i > 0)
                    journey.Controls.Add(OverviewText("→", ReviewStyle.Bold, "overview-accent", 0));
                var stage = OverviewBadge(Field(flows[i], "title"), "overview-stats", 4);
                stage.Margin = new Padding(0, 0, 8, 4);
                journey.Controls.Add(stage);
            }
            journey.Paint += (sender, e) => {
                using (var marker = new SolidBrush(ReviewStyle.Marker))
                    e.Graphics.FillRectangle(marker, 0, 0, 3, journey.Height);
            };
            content.Controls.Add(journey);
            content.Controls.Add(OverviewText("Flows you’ll review", OverviewSection, "overview-title", 8));
            for (int i = 0; i < flows.Count; i++) {
                var flow = flows[i];
                var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, AutoSize = true,
                    Padding = new Padding(8, 12, 0, 12), Margin = Padding.Empty };
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var number = OverviewText((i + 1).ToString("00"), OverviewSection, "overview-accent", 0);
                row.Controls.Add(number, 0, 0);
                row.SetRowSpan(number, 2);
                row.Controls.Add(OverviewText(Field(flow, "title"), OverviewLabel, "overview-title", 4), 1, 0);
                row.Controls.Add(OverviewText(Field(flow, "description"), ReviewStyle.Body, "overview-muted", 0), 1, 1);
                row.Paint += (sender, e) => {
                    using (var pen = new Pen(ReviewStyle.Line)) e.Graphics.DrawLine(pen, 0, 0, row.Width, 0);
                };
                content.Controls.Add(row);
            }
            content.SizeChanged += (sender, e) =>
                journey.MaximumSize = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
        }
        if (flows.Count > 0) content.Controls.Add(new Panel { Height = 14, Width = 1, Margin = Padding.Empty });
    }

    static Label SourceLocation(Dictionary<string, object> site)
    {
        var file = Field(site, "file");
        var reference = OverviewText(file.Substring(file.LastIndexOf('/') + 1) +
            (Field(site, "side") == "base" ? "  Base L" : "  L") + Field(site, "line"), ReviewStyle.Mono, "overview-muted", 3);
        reference.AccessibleDescription = file;
        return reference;
    }

    void AddDataJourneys(FlowLayoutPanel content)
    {
        if (generatedOverview == null) return;
        var routes = ArrayField(generatedOverview, "journeys").OfType<Dictionary<string, object>>().ToList();
        if (routes.Count == 0) return;
        content.Controls.Add(OverviewText("How the data moves", OverviewSection, "overview-title", 8));
        foreach (var route in routes) {
            var title = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
            title.Controls.Add(OverviewText(Field(route, "name"), OverviewLabel, "overview-accent", 4));
            var site = Value(route, "definition") as Dictionary<string, object>;
            if (site != null) {
                var location = SourceLocation(site);
                location.Name = "data-definition";
                location.Margin = new Padding(14, 3, 0, 4);
                title.Controls.Add(location);
            }
            content.SizeChanged += (sender, e) => {
                int limit = Math.Max(100, content.ClientSize.Width - 6);
                title.MaximumSize = new Size(limit, 0);
                foreach (Control label in title.Controls) label.MaximumSize = new Size(limit - 16, 0);
            };
            content.Controls.Add(title);
            content.Controls.Add(OverviewText(Field(route, "change"), OverviewCopy, "overview-title", 10));
            var steps = ArrayField(route, "steps").OfType<Dictionary<string, object>>().ToList();
            var strip = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
            for (int i = 0; i < steps.Count; ++i) {
                var step = steps[i];
                var stage = new TableLayoutPanel { Name = "data-stage", Tag = "panel", ColumnCount = 1,
                    RowCount = 3, AutoSize = true, Padding = new Padding(12, 12, 12, 6), Margin = new Padding(0, 0, 10, 10) };
                stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                stage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                stage.Controls.Add(OverviewText((i == 0 ? "" : "\u2192  ") + (i + 1).ToString("00"), ReviewStyle.Bold, "overview-accent", 6));
                stage.Controls.Add(OverviewText(Field(step, "show"), OverviewCopy, "panel", 7));
                stage.Controls.Add(SourceLocation(step));
                stage.Paint += (sender, e) => {
                    using (var brush = new SolidBrush(ReviewStyle.Accent)) e.Graphics.FillRectangle(brush, 0, 0, stage.Width, 3);
                };
                strip.Controls.Add(stage);
            }
            content.SizeChanged += (sender, e) => {
                int width = Math.Max(120, content.ClientSize.Width - 6);
                int cols = Math.Max(1, Math.Min(steps.Count, width / 225));
                int cell = width / cols - 10;
                strip.SuspendLayout();
                strip.MaximumSize = new Size(width, 0);
                int height = 0;
                foreach (Control stage in strip.Controls) {
                    stage.MinimumSize = stage.MaximumSize = new Size(cell, 0);
                    foreach (Control label in stage.Controls) label.MaximumSize = new Size(cell - 24, 0);
                    height = Math.Max(height, stage.GetPreferredSize(new Size(cell, 0)).Height);
                }
                foreach (Control stage in strip.Controls) stage.MinimumSize = new Size(cell, height);
                strip.ResumeLayout(true);
            };
            content.Controls.Add(strip);
        }
    }

    void PullRequestCard(Dictionary<string, object> pr)
    {
        while (pullRequestOverview.Controls.Count != 0) pullRequestOverview.Controls[0].Dispose();
        var content = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
            WrapContents = false };
        content.SuspendLayout();
        pullRequestOverview.Controls.Add(content);
        string checks = Field(pr, "checks");
        string decision = Field(pr, "decision");
        content.Controls.Add(OverviewText("PULL REQUEST  #" + Field(visualState, "pr"), ReviewStyle.Bold, "overview-accent", 10));
        content.Controls.Add(OverviewText(Field(pr, "title"), homeTitle.Font, "overview-title", 15));
        string purpose = generatedOverview == null ? Field(pr, "purpose") : Field(generatedOverview, "what");
        if (purpose.Length != 0) {
            content.Controls.Add(OverviewText("What changes", OverviewLabel, "overview-title", 5));
            content.Controls.Add(OverviewText(purpose, OverviewBody, "overview-body", 14));
        }

        AddDataJourneys(content);
        var flows = ArrayField(pr, "flows").OfType<Dictionary<string, object>>().ToList();
        if (Convert.ToInt64(Value(pr, "files") ?? 0) > 0 || flows.Count != 0) {
            var review = (ReviewButton)Button("Review by flow", OpenFlowReview);
            review.Primary = true;
            review.AutoSize = false;
            review.Size = new Size(155, 40);
            review.Font = OverviewLabel;
            review.Margin = new Padding(0, 4, 0, 20);
            content.Controls.Add(review);
        }
        if (generatedOverview != null) {
            foreach (var path in ArrayField(generatedOverview, "paths").OfType<Dictionary<string, object>>())
                content.Controls.Add(OverviewPair(Field(path, "from"), Field(path, "to")));
        } else if (!string.IsNullOrEmpty(overviewStatus)) {
            content.Controls.Add(OverviewText(overviewStatus, ReviewStyle.Body, "overview-muted", 8));
        }
        AddFlowPlan(content, flows);
        if (generatedOverview != null) {
            foreach (var pair in new[] { Tuple.Create("Who", "who"), Tuple.Create("Where", "where_changed"), Tuple.Create("How", "how") }) {
                string fact = Field(generatedOverview, pair.Item2);
                if (fact.Length != 0) content.Controls.Add(OverviewPair(pair.Item1, fact));
            }
            foreach (var detail in ArrayField(generatedOverview, "details").OfType<string>())
                content.Controls.Add(OverviewText("• " + detail, ReviewStyle.Body, "overview-muted", 7));
        }

        var metadata = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        metadata.Controls.Add(OverviewBadge(Field(pr, "state") + " · " + decision,
            decision == "Changes requested" ? "overview-stat-removed" : "overview-stats", 0));
        metadata.Controls.Add(OverviewText(Field(pr, "source") + " → " + Field(pr, "target"),
            ReviewStyle.Mono, "overview-muted", 0));
        metadata.Controls.Add(OverviewBadge(checks,
            checks == "Checks: no failures" ? "overview-stat-added" : "overview-stats", 0));
        content.Controls.Add(metadata);
        if (Value(pr, "files") != null) {
            var stats = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 14, 0, 14), Margin = new Padding(0, 0, 0, 18), Tag = "overview-stats" };
            foreach (var stat in new[] {
                OverviewText(OverviewCount(pr, "files") + " changed files", ReviewStyle.Bold, "overview-stats", 0),
                OverviewText("+" + OverviewCount(pr, "additions") + " added", ReviewStyle.Bold, "overview-stat-added", 0),
                OverviewText("−" + OverviewCount(pr, "deletions") + " removed", ReviewStyle.Bold, "overview-stat-removed", 0)
            }) {
                stat.Margin = new Padding(0, 0, 21, 0);
                stats.Controls.Add(stat);
            }
            stats.Paint += (sender, e) => {
                using (var pen = new Pen(ReviewStyle.Line)) {
                    e.Graphics.DrawLine(pen, 0, 0, stats.Width, 0);
                    e.Graphics.DrawLine(pen, 0, stats.Height - 1, stats.Width, stats.Height - 1);
                }
            };
            content.Controls.Add(stats);
            content.SizeChanged += (sender, e) => stats.MinimumSize = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
        }
        content.Controls.Add(OverviewText("Full details and discussion on GitHub",
            ReviewStyle.Body, "overview-muted", 0));
        content.SizeChanged += (sender, e) => {
            var limit = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
            metadata.MaximumSize = limit;
            foreach (Label label in content.Controls.OfType<Label>()) {
                int available = Math.Max(60, limit.Width - label.Margin.Horizontal);
                label.MaximumSize = new Size(Equals(label.Tag, "overview-body") ? Math.Min(720, available) : available, 0);
            }
            foreach (var row in content.Controls.OfType<TableLayoutPanel>()) {
                row.MinimumSize = row.MaximumSize = limit;
                if (row.Name == "overview-pair") {
                    row.Controls[0].MaximumSize = new Size(Math.Max(30, limit.Width * 32 / 100 - 18), 0);
                    row.Controls[1].MaximumSize = new Size(Math.Max(60, limit.Width * 68 / 100 - 2), 0);
                    continue;
                }
                if (row.Name == "goal-row") {
                    row.Controls[0].MaximumSize = new Size(Math.Max(60, limit.Width - 128), 0);
                    continue;
                }
                foreach (Label label in row.Controls.OfType<Label>())
                    label.MaximumSize = new Size(Math.Max(60, limit.Width - 64), 0);
            }
        };
        ReviewStyle.Apply(content);
        content.ResumeLayout(true);
    }

    static Control OverviewBadge(string text, string color, int margin)
    {
        var space = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = new Padding(0, 0, 0, margin), Padding = new Padding(0, 0, 12, 0),
            Tag = color };
        space.Controls.Add(OverviewText(text, ReviewStyle.Bold, color, 0));
        return space;
    }

    static string OverviewCount(Dictionary<string, object> pr, string key)
    {
        return Convert.ToInt64(Value(pr, key)).ToString("N0", CultureInfo.CurrentCulture);
    }
}
