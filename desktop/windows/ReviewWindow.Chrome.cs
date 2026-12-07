using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button generateDiagrams;

    static Button Compact(string title, int width, Action action)
    {
        var control = Button(title, action);
        control.AutoSize = false;
        control.Size = new Size(width, 25);
        control.Margin = new Padding(3, 0, 0, 0);
        return control;
    }

    static TableLayoutPanel Row(params int[] sizes)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = sizes.Length,
            RowCount = 1, Margin = Padding.Empty };
        foreach (var size in sizes) row.ColumnStyles.Add(new ColumnStyle(
            size == 0 ? SizeType.Percent : SizeType.Absolute, size == 0 ? 100 : size));
        return row;
    }

    static void Fill(TableLayoutPanel row, Control child, int column, int height = 38)
    {
        var container = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 7, 0) };
        child.AutoSize = false;
        child.Dock = DockStyle.Top;
        child.Height = height;
        container.Controls.Add(child);
        row.Controls.Add(container, column, 0);
    }

    static Panel Entry(Control child)
    {
        var border = new ReviewEntry();
        border.Controls.Add(child);
        child.Dock = DockStyle.Fill;
        child.Font = ReviewStyle.Mono;
        child.BackColor = ReviewStyle.Panel;
        border.Layout += (sender, e) => {
            int inset = Math.Max(0, (border.ClientSize.Height - child.PreferredSize.Height) / 2);
            var padding = new Padding(8, inset, 8, 0);
            if (border.Padding != padding) border.Padding = padding;
        };
        return border;
    }

    void SetupHeader()
    {
        chrome = new TableLayoutPanel { Dock = DockStyle.Top, Height = 178, RowCount = 4,
            ColumnCount = 1, Padding = new Padding(10, 10, 4, 5), Margin = Padding.Empty };
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        chrome.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(chrome);

        var command = Row(0, 0, 61, 71, 51, 45);
        command.ColumnStyles[0].SizeType = SizeType.Absolute;
        command.ColumnStyles[0].Width = 0;
        mode.Items.AddRange(new[] { "Pull request", "Branch" });
        mode.SelectedIndex = 0;
        var source = Row(0, 126, 77);
        source.ColumnStyles[1].Width = 0;
        source.ColumnStyles[2].Width = 82;
        target.BorderStyle = BorderStyle.None;
        baseRef.BorderStyle = BorderStyle.None;
        Fill(source, Entry(target), 0);
        Fill(source, Entry(baseRef), 1);
        var browseBranches = Button("Find", () => { target.Focus(); SearchReviewSources(); });
        browseBranches.AccessibleName = "Find a pull request or branch";
        Fill(source, browseBranches, 2);
        mode.SelectedIndexChanged += (sender, e) => {
            bool branchMode = mode.SelectedIndex == 1;
            source.ColumnStyles[1].Width = branchMode ? 126 : 0;
            source.GetControlFromPosition(1, 0).Visible = branchMode;
            source.PerformLayout();
        };
        source.GetControlFromPosition(1, 0).Hide();
        target.AccessibleName = "Pull request number, title, or branch";
        command.Controls.Add(source, 1, 0);
        Fill(command, Button("Home", () => ShowOverview(true)), 2);
        Fill(command, Button("Refresh", RefreshCurrentReview), 3);
        var sidebarButton = Button("◫", ToggleChat);
        sidebarButton.AccessibleName = "Toggle review sidebar";
        Fill(command, sidebarButton, 4);
        Fill(command, Button("?", ShowHelp), 5);
        chrome.Controls.Add(command, 0, 0);

        var meta = Row(0, 223, 100);
        revision.Font = ReviewStyle.Mono;
        revision.Dock = DockStyle.Fill;
        revision.TextAlign = ContentAlignment.MiddleLeft;
        meta.Controls.Add(revision, 0, 0);
        status.Font = ReviewStyle.Mono;
        status.Dock = DockStyle.Fill;
        status.AutoSize = false;
        status.TextAlign = ContentAlignment.MiddleRight;
        status.Padding = Padding.Empty;
        meta.Controls.Add(status, 1, 0);
        lightMode.Font = ReviewStyle.Mono;
        lightMode.Margin = Padding.Empty;
        lightMode.AutoSize = false;
        lightMode.Dock = DockStyle.Fill;
        lightMode.CheckedChanged += (sender, e) => {
            ReviewStyle.Theme(lightMode.Checked);
            ReviewStyle.Apply(this);
            boxLabel.ForeColor = ReviewStyle.Accent;
            surface.SetDark(!lightMode.Checked);
            codeSurface.SetDark(!lightMode.Checked);
            if (!painting && captureDirectory == null) Send(Request("theme", "light", lightMode.Checked), ignored => { }, false);
        };
        meta.Controls.Add(lightMode, 2, 0);
        chrome.Controls.Add(meta, 0, 1);

        var context = contextRow = Row(124, 116, 187, 0);
        overviewAction = Button("Back to overview", () => {
            if (pullRequestOverview.Visible) OpenDiffMap();
            else ShowOverview(false);
        });
        Fill(context, overviewAction, 0);
        github = Button("View on GitHub", ViewOnGitHub);
        github.Enabled = false;
        Fill(context, github, 1);
        Fill(context, update, 2);
        generateDiagrams = Button("Generate diagrams", GenerateOrStopDiagrams);
        generateDiagrams.Visible = false;
        var generateArea = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        generateArea.Controls.Add(generateDiagrams);
        diagramAction = Compact("Review flow", 102, OpenFlowReview);
        diagramAction.Height = 38;
        diagramAction.Visible = false;
        generateArea.Controls.Add(diagramAction);
        reviewChatAction = Compact("Review with agent", 135, OpenPrReviewChat);
        reviewChatAction.Height = 38;
        reviewChatAction.Visible = false;
        generateArea.Controls.Add(reviewChatAction);
        context.Controls.Add(generateArea, 3, 0);
        chrome.Controls.Add(context, 0, 2);

        var flows = flowControls = Row(84, 359, 96, 67, 0, 200, 104, 96);
        flowNumber.Font = ReviewStyle.Bold;
        flowNumber.AutoSize = false;
        flowNumber.Dock = DockStyle.Top;
        flowNumber.Height = 38;
        flowNumber.Margin = Padding.Empty;
        flowNumber.TextAlign = ContentAlignment.MiddleLeft;
        flows.Controls.Add(flowNumber, 0, 0);
        Fill(flows, Entry(flowPicker), 1);
        flowPicker.SelectedIndexChanged += (sender, e) => {
            int first;
            if (!painting && flowPicker.SelectedItem != null &&
                flowStarts.TryGetValue(flowPicker.SelectedItem.ToString(), out first))
                SelectItem(first);
        };
        nextFlow = Button("Next flow →", () => {
            if (flowPicker.SelectedIndex + 1 < flowPicker.Items.Count) flowPicker.SelectedIndex++;
        });
        Fill(flows, nextFlow, 2);
        files = Button("Files", ShowChangedFiles);
        Fill(flows, files, 3);
        Fill(flows, meter, 5);
        folderAction = Button("Back to folders", ShowFolders);
        Fill(flows, folderAction, 6);
        flowDetailsAction = Button("Flow details", ShowFlowDetails);
        Fill(flows, flowDetailsAction, 7);
        flowRow = Row(0, 0);
        flowRow.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, 0);
        flowRow.Controls.Add(flows, 0, 0);
        flowRow.Controls.Add(sidebarStrip, 1, 0);
        chrome.Controls.Add(flowRow, 0, 3);
        chrome.Resize += (sender, e) => AlignSidebar();
        flows.Resize += (sender, e) => {
            var width = flows.ClientSize.Width;
            SizeFlowPicker();
            flows.ColumnStyles[5].Width = width < 1070 ? 135 : 200;
            flows.ColumnStyles[6].Width = width < 940 ? 0 : 104;
            flows.ColumnStyles[7].Width = width < 850 ? 0 : 96;
        };
        workspace.BringToFront();
    }

    void UpdateChrome(Dictionary<string, object> data)
    {
        string head = Field(data, "head");
        string merge = Field(data, "merge");
        if (merge.Length > 10) merge = merge.Substring(0, 10);
        if (head.Length > 10) head = head.Substring(0, 10);
        var flowStats = Value(data, "flow_stats") as Dictionary<string, object>;
        meter.Total = Convert.ToInt32(Value(flowStats ?? data, "boxes"));
        meter.Done = Convert.ToInt32(Value(flowStats ?? data, "approved"));
        meter.AccessibleName = meter.Done + " of " + meter.Total + " boxes approved";
        meter.Visible = !showingFolderMap;
        meter.Invalidate();
        int fileCount = items.Count(item => Field(item, "kind") == "file");
        revision.Text = fileCount + " files · " + merge + " → " + head + (showingFolderMap ? " · Diff map" : " · Flow diagrams");
        files.Text = (flowStats == null ? fileCount : Convert.ToInt32(Value(flowStats, "files"))) + " files";
        github.Visible = github.Enabled = Field(data, "pr").Length != 0;
        flowStarts.Clear();
        flowPicker.Items.Clear();
        for (int i = 0; i < items.Count; i++) {
            var flow = Field(items[i], "flow");
            if (Field(items[i], "kind") == "box" && !flowStarts.ContainsKey(flow)) {
                flowStarts.Add(flow, i);
                flowPicker.Items.Add(flow);
            }
        }
        if (showingFolderMap || flowPicker.Items.Count == 0) flowPicker.Items.Add("Changed files");
        var activeFlow = Value(data, "active_flow");
        var activeBox = items.FirstOrDefault(item => Field(item, "kind") == "box" && Equals(Value(item, "group"), activeFlow));
        var current = activeBox != null ? Field(activeBox, "flow") : items.Count > index ? Field(items[index], "flow") : "";
        flowPicker.SelectedIndex = Math.Max(0, flowPicker.Items.IndexOf(current));
        flowPicker.Enabled = flowStarts.Count != 0;
        generateDiagrams.Visible = fileCount > 0 && flowStarts.Count == 0;
        flowNumber.Text = flowStarts.Count == 0 ? "Diff map" :
            "Flow " + (flowPicker.SelectedIndex + 1) + " of " + flowStarts.Count;
        bool multipleFlows = !showingFolderMap && flowStarts.Count > 1;
        flowNumber.Visible = nextFlow.Visible = multipleFlows;
        flowControls.ColumnStyles[0].Width = multipleFlows ? 84 : 0;
        flowControls.ColumnStyles[2].Width = multipleFlows ? 96 : 0;
        nextFlow.Enabled = flowPicker.SelectedIndex + 1 < flowPicker.Items.Count;
        folderAction.Text = showingFolderMap ? "Back to flow" : "Back to folders";
        folderAction.Visible = !showingFolderMap || flowStarts.Count != 0;
        SizeFlowPicker();
    }

    void SizeFlowPicker()
    {
        int claimed = TextRenderer.MeasureText(flowPicker.Text, ReviewStyle.Mono).Width + 52;
        int available = Math.Max(164, flowControls.ClientSize.Width - 645);
        flowControls.ColumnStyles[1].Width = Math.Min(Math.Min(359, available), Math.Max(195, claimed));
    }

    static string SourceLine(Dictionary<string, object> data, object focused)
    {
        var lines = ArrayField(data, "code_rows");
        int row = Convert.ToInt32(focused);
        return row >= 0 && row < lines.Length ? Field((Dictionary<string, object>)lines[row], "number") : "";
    }

    void RenderRecent(Dictionary<string, object> data)
    {
        if (!home.Visible || homeTitle.Text != "Open a review") return;
        var history = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Margin = Padding.Empty, Tag = "panel" };
        var cached = new HashSet<string>(ArrayField(data, "cached_prs").Select(item => Convert.ToString(item)));
        var last = Value(data, "last") as Dictionary<string, object>;
        if (Field(last, "pr").Length == 0 && Field(last, "branch").Length > 0) {
            var resume = (ReviewButton)Button("Resume " + Field(last, "branch"), () => SendReview(Request("resume-cached")));
            resume.Primary = true;
            history.Controls.Add(resume);
        }
        var entries = ArrayField(data, "recent").OfType<Dictionary<string, object>>()
            .Where(item => Field(item, "mode") == "pr").ToArray();
        if (entries.Length > 0)
            history.Controls.Add(new Label { Text = "Pull request history", AutoSize = true,
                Font = ReviewStyle.Bold, Margin = new Padding(3, 5, 3, 9), Tag = "panel" });
        foreach (var entry in entries) {
            string value = Field(entry, "value");
            ulong number;
            if (!ulong.TryParse(value, out number)) continue;
            bool canResume = cached.Contains(value);
            string title = Field(entry, "title");
            if (title.Length == 0) title = "Pull request #" + value;
            var row = new ReviewHistoryRow("#" + value, title) { Size = new Size(760, 52),
                Margin = new Padding(3, 0, 3, 6), Tag = "panel" };
            var button = (ReviewButton)Button(canResume ? "Resume" : "Open", () => {
                if (canResume) SendReview(Request("resume-cached", "pr", number));
                else OpenPullRequest(number, true);
            });
            button.AccessibleName = button.Text + " PR #" + value + " " + title;
            button.AutoSize = false;
            button.Bounds = new Rectangle(row.Width - 106, 9, 96, 34);
            button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            row.Controls.Add(button);
            history.Controls.Add(row);
        }
        homeActions.Controls.Add(history);
        EventHandler resizeHistory = (sender, args) => {
            int width = Math.Max(240, Math.Min(760, overviewLayout.ClientSize.Width - overviewLayout.Padding.Horizontal - 28));
            foreach (var row in history.Controls.OfType<ReviewEntry>()) row.Width = width;
        };
        overviewLayout.ClientSizeChanged += resizeHistory;
        history.Disposed += (sender, args) => overviewLayout.ClientSizeChanged -= resizeHistory;
        resizeHistory(this, EventArgs.Empty);
        ReviewStyle.Apply(history);
    }

    void ShowOverview(bool dashboard)
    {
        ShowHomeSurface(!dashboard);
        while (homeActions.Controls.Count > 0) homeActions.Controls[0].Dispose();
        var pr = visualState == null ? null : Value(visualState, "overview") as Dictionary<string, object>;
        if (!dashboard && pr != null) {
            ShowPullRequestOverview(pr);
            return;
        }
        if (!dashboard && Field(visualState, "pr").Length > 0) {
            var selection = visualState;
            var loaded = false;
            var heading = "Pull request #" + Field(selection, "pr");
            homeTitle.Text = heading;
            homeDetail.Text = "Loading PR details…";
            Action unavailable = () => {
                if (loaded || visualState != selection || !home.Visible || homeTitle.Text != heading) return;
                homeDetail.Text = "PR details are unavailable. Your cached review is ready.";
                homeActions.Controls.Add(Button("Retry", () => ShowOverview(false)));
                homeActions.Controls.Add(Button("Review flow", ShowBoard));
            };
            if (busy) {
                unavailable();
                return;
            }
            Send(Request("pr-overview"), overview => {
                if (visualState != selection || !home.Visible || homeTitle.Text != heading || overview == null) return;
                loaded = true;
                if (Equals(Value(overview, "revision_changed"), true))
                    ShowRevisionNotice(Field(overview, "head") + ":" + Field(overview, "base"));
                else
                    selection["overview"] = overview;
                ShowPullRequestOverview(overview);
            }, true, unavailable);
            return;
        }
        if (dashboard) {
            homeTitle.Text = "Open a review";
            homeDetail.Text = "Search for a pull request or branch.";
            if (captureDirectory != null) {
                if (Field(visualState, "branch").Length > 0)
                    homeActions.Controls.Add(Button(Field(visualState, "branch"), ShowBoard));
            } else {
                Send(Request("recent"), RenderRecent, false);
            }
        } else {
            homeTitle.Text = "Review overview";
            homeDetail.Text = visualState == null ? "Open a pull request or branch to start a review."
                : Field(visualState, "branch") + " → " + Field(visualState, "base");
            var open = (ReviewButton)Button("Open review", () => {
                if (visualState == null) OpenReview(); else ShowBoard();
            });
            open.Primary = true;
            open.AutoSize = false;
            open.Size = new Size(108, 38);
            homeActions.Controls.Add(open);
        }
    }

    void ShowHomeSurface(bool context)
    {
        HidePullRequestOverview();
        flowRow.Hide();
        contextRow.Visible = context;
        chrome.Height = context ? 119 : 77;
        side.Hide();
        home.Show();
        home.BringToFront();
    }

    void ShowBoard()
    {
        HidePullRequestOverview();
        home.Hide();
        flowRow.Show();
        contextRow.Show();
        chrome.Height = 178;
        side.Show();
        side.BringToFront();
    }

    void ShowChangedFiles()
    {
        var first = items.FindIndex(item => Field(item, "kind") == "file");
        if (first < 0) return;
        using (var dialog = new Form { Text = "Changed files", Width = 760, Height = 480,
            StartPosition = FormStartPosition.CenterParent, BackColor = ReviewStyle.Panel }) {
            var list = new ListBox { Dock = DockStyle.Fill, Font = ReviewStyle.Mono };
            list.Items.AddRange(items.Skip(first).Select(item => Field(item, "path")).Cast<object>().ToArray());
            list.DoubleClick += (sender, e) => { if (list.SelectedIndex >= 0) dialog.DialogResult = DialogResult.OK; };
            dialog.Controls.Add(list);
            var open = Button("Open file", () => { if (list.SelectedIndex >= 0) dialog.DialogResult = DialogResult.OK; });
            open.Dock = DockStyle.Bottom;
            dialog.Controls.Add(open);
            if (dialog.ShowDialog(this) == DialogResult.OK) SelectItem(first + list.SelectedIndex);
        }
    }

    void ShowFlowDetails()
    {
        if (items.Count <= index) return;
        var item = items[index];
        ShowReviewDialog("Flow details", Field(item, "title") + "\n\n" + Field(item, "summary"), null);
    }

    const string ShortcutDescription = "← / →   Previous or next box\n↑ / ↓   Previous or next step\nCtrl + ← / →   Switch flows\nEnter / Space / V   Approve the selected box or evidence\nCtrl + click   Go to definition\nCtrl + F   Search changed text";

    void ShowHelp()
    {
        ShowReviewDialog("Keyboard shortcuts", ShortcutDescription, null);
    }

    void ViewOnGitHub()
    {
        if (visualState == null) return;
        string repository = Field(visualState, "repo");
        ulong number;
        if (!System.Text.RegularExpressions.Regex.IsMatch(repository, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$") ||
            !ulong.TryParse(Field(visualState, "pr"), out number)) return;
        Process.Start("https://github.com/" + repository + "/pull/" + number);
    }

    void MarkFile()
    {
        if (visualState == null) return;
        string name = Field(visualState, "path");
        var item = items.FindIndex(entry => Field(entry, "kind") == "file" && Field(entry, "path") == name);
        if (item < 0) return;
        var approveFile = Request("approve", "index", item);
        approveFile.Add("value", !Equals(Value(items[item], "approved"), true));
        approveFile.Add("stay", true);
        SendReview(approveFile);
    }
}
