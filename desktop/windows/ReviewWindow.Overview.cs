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
    static readonly Font OverviewBody = new Font(ReviewStyle.Body.FontFamily, 11);
    FlowLayoutPanel overviewLayout;
    Button overviewAction;
    string reviewRevision;

    readonly Timer overviewTimer = new Timer { Interval = 500 };
    Dictionary<string, object> generatedOverview;
    string overviewKey, overviewStatus;

    void SetupOverviewGeneration()
    {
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
        home.Tag = "panel";
        home.BackColor = ReviewStyle.Panel;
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

    void PullRequestCard(Dictionary<string, object> pr)
    {
        while (pullRequestOverview.Controls.Count != 0) pullRequestOverview.Controls[0].Dispose();
        var card = new ReviewEntry { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(28), Tag = "panel" };
        var content = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Tag = "panel" };
        card.Controls.Add(content);
        pullRequestOverview.Controls.Add(card);
        string checks = Field(pr, "checks");
        string decision = Field(pr, "decision");
        content.Controls.Add(OverviewText("PULL REQUEST  #" + Field(visualState, "pr"), ReviewStyle.Bold, "overview-accent", 10));
        content.Controls.Add(OverviewText(Field(pr, "title"), homeTitle.Font, "panel", 15));
        string purpose = generatedOverview == null ? Field(pr, "purpose") : Field(generatedOverview, "what");
        if (purpose.Length != 0) {
            content.Controls.Add(OverviewText("What changes", ReviewStyle.Bold, "overview-muted", 5));
            content.Controls.Add(OverviewText(purpose, OverviewBody, "panel", 14));
        }

        if (generatedOverview != null) {
            foreach (var path in ArrayField(generatedOverview, "paths").OfType<Dictionary<string, object>>())
                content.Controls.Add(OverviewBadge(Field(path, "from") + "  →  " + Field(path, "to"), "overview-stats", 8));
            foreach (string key in new[] { "where_changed", "who", "how" })
                content.Controls.Add(OverviewText(Field(generatedOverview, key), OverviewBody, "panel", 5));
            foreach (var detail in ArrayField(generatedOverview, "details").OfType<string>())
                content.Controls.Add(OverviewText("• " + detail, ReviewStyle.Body, "overview-muted", 5));
        } else if (!string.IsNullOrEmpty(overviewStatus)) {
            content.Controls.Add(OverviewText(overviewStatus, ReviewStyle.Body, "overview-muted", 8));
        }

        content.Controls.Add(OverviewBadge(Field(pr, "state") + " · " + decision,
            decision == "Changes requested" ? "overview-stat-removed" : "overview-stats", 12));
        content.Controls.Add(OverviewText(Field(pr, "source") + " → " + Field(pr, "target"),
            ReviewStyle.Mono, "overview-muted", 12));
        content.Controls.Add(OverviewBadge(checks,
            checks == "Checks: no failures" ? "overview-stat-added" : "overview-stats", 16));
        if (Value(pr, "files") != null) {
            var stats = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12), Margin = new Padding(0, 0, 0, 18), Tag = "overview-stats" };
            foreach (var stat in new[] {
                OverviewText(OverviewCount(pr, "files") + " changed files", ReviewStyle.Bold, "overview-stats", 0),
                OverviewText("+" + OverviewCount(pr, "additions") + " added", ReviewStyle.Bold, "overview-stat-added", 0),
                OverviewText("−" + OverviewCount(pr, "deletions") + " removed", ReviewStyle.Bold, "overview-stat-removed", 0)
            }) {
                stat.Margin = new Padding(0, 0, 21, 0);
                stats.Controls.Add(stat);
            }
            content.Controls.Add(stats);
            content.SizeChanged += (sender, e) => stats.MinimumSize = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
        }
        var flows = ArrayField(pr, "flows").OfType<Dictionary<string, object>>().ToList();
        if (flows.Count > 0) {
            var journey = new FlowLayoutPanel { AutoSize = true, Padding = Padding.Empty,
                Margin = new Padding(0, 0, 0, 12), Tag = "panel" };
            for (int i = 0; i < flows.Count; i++) {
                if (i > 0)
                    journey.Controls.Add(OverviewText("→", ReviewStyle.Bold, "overview-accent", 0));
                var stage = OverviewBadge(Field(flows[i], "title"), "overview-stats", 4);
                stage.Margin = new Padding(0, 0, 8, 4);
                journey.Controls.Add(stage);
            }
            content.Controls.Add(journey);
            content.Controls.Add(OverviewText("Flows you’ll review", ReviewStyle.Bold, "overview-muted", 8));
            for (int i = 0; i < flows.Count; i++) {
                var flow = flows[i];
                content.Controls.Add(OverviewText((i + 1) + ". " + Field(flow, "title"),
                    ReviewStyle.Bold, "panel", 3));
                string description = Field(flow, "description");
                if (description.Length != 0)
                    content.Controls.Add(OverviewText(description, OverviewBody, "panel", 8));
            }
            content.SizeChanged += (sender, e) =>
                journey.MaximumSize = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
        }
        if (Convert.ToInt64(Value(pr, "files") ?? 0) > 0 || flows.Count != 0) {
            var review = (ReviewButton)Button("Review by flow", OpenFlowReview);
            review.Primary = true;
            review.AutoSize = false;
            review.Size = new Size(134, 38);
            review.Margin = new Padding(0, 4, 0, 10);
            content.Controls.Add(review);
        }
        content.Controls.Add(OverviewText("Full details and discussion on GitHub",
            ReviewStyle.Body, "overview-muted", 0));
        content.SizeChanged += (sender, e) => {
            var limit = new Size(Math.Max(100, content.ClientSize.Width - 6), 0);
            foreach (Label label in content.Controls.OfType<Label>()) label.MaximumSize = limit;
        };
        ReviewStyle.Apply(card);
    }

    static Control OverviewBadge(string text, string color, int margin)
    {
        var space = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = new Padding(0, 0, 0, margin), Padding = new Padding(9, 3, 9, 3),
            Tag = color };
        space.Controls.Add(OverviewText(text, ReviewStyle.Bold, color, 0));
        return space;
    }

    static string OverviewCount(Dictionary<string, object> pr, string key)
    {
        return Convert.ToInt64(Value(pr, key)).ToString("N0", CultureInfo.CurrentCulture);
    }
}
