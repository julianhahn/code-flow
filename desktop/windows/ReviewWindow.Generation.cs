using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly Timer generationTimer = new Timer { Interval = 220 };
    bool generationStarting, openProgressiveFlow;
    Control reviewFindings;
    int reportRevision;
    Dictionary<string, object> reviewReport;

    const string GenerateDiagramsLabel = "Generate diagrams";
    const string StopDiagramsLabel = "Stop generation";

    void SetupGeneration()
    {
        generationTimer.Tick += (sender, e) => {
            if (busy) return;
            var request = Request("flow-generation-status");
            request["flow_diff"] = true;
            Send(request, UpdateGeneration, false);
        };
        FormClosed += (sender, e) => generationTimer.Dispose();
    }

    void ClearProgressiveReview()
    {
        generationTimer.Stop();
        generationNotice = "";
        UpdateFlowNotice();
        reviewReport = null;
        ResetThreads();
        ++reportRevision;
        if (reviewFindings != null) reviewFindings.Dispose();
        reviewFindings = null;
    }

    void GenerateOrStopDiagrams()
    {
        if (generationTimer.Enabled) {
            Send(Request("stop-flow-generation"), ignored => status.Text = "Stopping…", false);
        } else {
            BeginFlowGeneration(true);
        }
    }

    void BeginFlowGeneration(bool openWhenReady)
    {
        if (generationStarting || generationTimer.Enabled || visualState == null) return;
        ClearProgressiveReview();
        openProgressiveFlow = openWhenReady;
        generationStarting = true;
        Send(Request("start-flow-generation"), data => {
            if (data == null || !Equals(Value(data, "running"), true)) return;
            TrackGeneration("Preparing flows…");
        }, true, () => generationStarting = false);
    }

    void TrackGeneration(string message)
    {
        generateDiagrams.Text = StopDiagramsLabel;
        generateDiagrams.Show();
        generationNotice = message;
        UpdateFlowNotice();
        generationTimer.Start();
    }

    void UpdateGeneration(Dictionary<string, object> data)
    {
        if (data == null) return;
        string fallback = Field(data, "fallback");
        bool sourceOnly = fallback.Length > 0;
        var snapshot = Value(data, "snapshot") as Dictionary<string, object>;
        if (snapshot != null) {
            bool keepOverview = pullRequestOverview.Visible && !openProgressiveFlow;
            bool keepHome = home.Visible && !pullRequestOverview.Visible && !openProgressiveFlow;
            Render(snapshot);
            if (keepOverview) ShowOverview(false);
            if (sourceOnly && openProgressiveFlow && !items.Any(item => Field(item, "kind") == "box")) OpenFolders();
            if (keepHome) ShowOverview(true);
            openProgressiveFlow = false;
        }
        if (sourceOnly && openProgressiveFlow && pullRequestOverview.Visible) {
            openProgressiveFlow = false;
            OpenFolders();
        }
        if (Equals(Value(data, "running"), true)) {
            if (sourceOnly && pullRequestOverview.Visible) fallback += ". Open diff map to review now.";
            var elapsed = TimeSpan.FromSeconds(Convert.ToDouble(Value(data, "elapsed")));
            generationNotice = elapsed.ToString(@"mm\:ss") + " · " + (sourceOnly ? fallback + " · " : "") + Field(data, "status") + " · " + Field(data, "model");
            UpdateFlowNotice();
            return;
        }
        generationTimer.Stop();
        generateDiagrams.Text = GenerateDiagramsLabel;
        generateDiagrams.Visible = !pullRequestOverview.Visible && !items.Any(item => Field(item, "kind") == "box");
        generationNotice = Field(data, "error");
        if (generationNotice.Length > 0) {
            generationNotice = (sourceOnly ? fallback + " · " : "") + generationNotice;
            generateDiagrams.Text = "Resume generation";
            generateDiagrams.Show();
        }
        UpdateFlowNotice();
        reviewReport = Value(data, "report") as Dictionary<string, object>;
        ResetThreads();
        ++reportRevision;
        if (visualState != null) RenderMap(visualState);
        ShowAutomaticFindings();
    }

    void OpenFinding(int number)
    {
        SendReview(Request("open-review-finding", "finding", number), () => {
            UpdateFindingFocus(number);
        });
    }

    void UpdateFindingFocus(int reveal = -1)
    {
        if (reviewFindings == null || reviewFindings.IsDisposed || reviewReport == null) return;
        var findings = ArrayField(reviewReport, "findings");
        var selected = index >= 0 && index < items.Count ? items[index] : null;
        foreach (var link in reviewFindings.Controls.OfType<ReviewButton>()) {
            int number = (int)link.Tag;
            var target = Value((Dictionary<string, object>)findings[number], "target") as Dictionary<string, object>;
            bool current = selected != null && target != null &&
                Equals(Value(selected, "group"), Value(target, "flow")) &&
                Equals(Value(selected, "node"), Value(target, "node")) &&
                (Value(target, "step") == null || Equals(Value(target, "step"), Value(visualState, "step")));
            if (current != link.CurrentFinding) {
                link.CurrentFinding = current;
                link.Invalidate();
            }
            if (number == reveal && current) {
                int row = reviewFindings.Controls.IndexOf(link);
                var previous = row > 0 ? reviewFindings.Controls[row - 1] : null;
                int top = previous != null && previous.Name == "finding-priority" ? previous.Top : link.Top;
                int offset = reviewFindings.Top - conversation.AutoScrollPosition.Y;
                if (number > 0) offset += top - reviewFindings.Padding.Top;
                conversation.AutoScrollPosition = new System.Drawing.Point(0, Math.Max(0, offset));
            }
        }
    }

    void ShowAutomaticFindings()
    {
        if (reviewFindings != null) reviewFindings.Dispose();
        reviewFindings = null;
        if (reviewReport == null) return;
        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        panel.Padding = new Padding(12, 8, 0, 0);
        panel.Paint += (sender, e) => {
            using (var stripe = new System.Drawing.SolidBrush(ReviewStyle.Marker))
                e.Graphics.FillRectangle(stripe, 0, 0, 3, panel.Height);
        };
        var section = OverviewText(chatFinding < 0 ? "Automatic PR review" : "Finding " + (chatFinding + 1), ReviewStyle.Bold, "overview-title", 8);
        panel.Controls.Add(section);
        var findings = ArrayField(reviewReport, "findings").OfType<Dictionary<string, object>>().ToArray();
        for (int i = 0; i < findings.Length; i++) {
            if (chatFinding >= 0 && i != chatFinding) continue;
            int number = i;
            var finding = findings[i];
            var title = Field(finding, "title");
            var priority = System.Text.RegularExpressions.Regex.Match(title,
                @"^(?:\[P([0-3])\]|P([0-3])\b)\s*(?:[-:\u2013\u2014]\s*)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (priority.Success && priority.Length < title.Length) {
                int level = int.Parse(priority.Groups[1].Success ? priority.Groups[1].Value : priority.Groups[2].Value);
                var names = new [] { "Critical", "High", "Medium", "Low" };
                var label = OverviewText(names[level] + " priority · P" + level, ReviewStyle.Bold, "overview-muted", 5);
                label.Name = "finding-priority";
                panel.Controls.Add(label);
                title = title.Substring(priority.Length);
            }
            if (Value(finding, "target") != null) {
                var jump = Button(title + " →", () => OpenFinding(number));
                jump.Tag = number;
                jump.AutoSize = false;
                jump.Font = ReviewStyle.Bold;
                jump.Margin = new Padding(0, 0, 0, 7);
                jump.AccessibleName = Field(finding, "title");
                ((ReviewButton)jump).FindingLink = true;
                panel.Controls.Add(jump);
            } else {
                panel.Controls.Add(OverviewText(title, ReviewStyle.Bold, "panel", 4));
            }
            panel.Controls.Add(OverviewText(Field(finding, "detail"), ReviewStyle.Body, "overview-body", 12));
        }
        panel.Controls.Add(OverviewText(Field(reviewReport, "summary"), ReviewStyle.Body, "overview-muted", 12));
        reviewFindings = panel;
        conversation.Controls.Add(panel);
        conversation.Controls.SetChildIndex(panel, 0);
        SizeReviewFindings();
        ReviewStyle.Apply(panel);
        UpdateFindingFocus();
    }
    void SizeReviewFindings()
    {
        if (reviewFindings == null || reviewFindings.IsDisposed) return;
        int width = ChatRowWidth(reviewFindings);
        var bounds = new System.Drawing.Size(width, 0);
        if (reviewFindings.MaximumSize != bounds) reviewFindings.MaximumSize = bounds;
        reviewFindings.SuspendLayout();
        try {
            foreach (Control row in reviewFindings.Controls) {
                var limit = new System.Drawing.Size(Math.Max(35, width - reviewFindings.Padding.Horizontal - row.Margin.Horizontal), 0);
                if (row.MaximumSize != limit) row.MaximumSize = limit;
                var link = row as ReviewButton;
                if (link != null && link.FindingLink) link.FitFinding(limit.Width);
            }
        } finally { reviewFindings.ResumeLayout(true); }
    }

}
