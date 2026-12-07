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
    FlowLayoutPanel overviewLayout;
    Button overviewAction, diagramAction, reviewChatAction;
    string reviewRevision;

    void ShowPullRequestOverview(Dictionary<string, object> pr)
    {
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
        reviewChatAction.Show();
        diagramAction.Visible = flowStarts.Count > 0;
        generateDiagrams.Visible = flowStarts.Count == 0 && items.Count > 0;
        ((ReviewButton)diagramAction).Primary = true;
        ((ReviewButton)generateDiagrams).Primary = true;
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
        diagramAction.Hide();
        reviewChatAction.Hide();
        ((ReviewButton)generateDiagrams).Primary = false;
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
        SelectItem(items.FindIndex(item => Field(item, "kind") == "box"));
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
        content.Controls.Add(OverviewText("PURPOSE", ReviewStyle.Bold, "overview-muted", 10));
        content.Controls.Add(OverviewText(Field(pr, "purpose"), ReviewStyle.Body, "panel", 14));
        content.Controls.Add(OverviewText("From the PR description · Full details and discussion on GitHub",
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
