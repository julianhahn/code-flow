using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button generateDiagrams;
    Action layoutCommands;
    readonly Panel noticeViewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true,
        Margin = new Padding(3, 0, 3, 0), Tag = "panel" };
    readonly Label flowNotice = new Label { TextAlign = ContentAlignment.MiddleLeft,
        Margin = Padding.Empty, UseMnemonic = false };
    string generationNotice = "";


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
        chrome = new TableLayoutPanel { Dock = DockStyle.Top, Height = 187, RowCount = 5,
            ColumnCount = 1, Padding = new Padding(10, 10, 4, 5), Margin = Padding.Empty };
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        chrome.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(chrome);

        var command = Row(106, 145, 407, 83, 0, 82, 110, 63);
        mode.Items.AddRange(new[] { "Pull request", "Branch" });
        mode.SelectedIndex = 0;
        var source = Row(0, 126, 77);
        source.ColumnStyles[1].Width = 0;
        source.ColumnStyles[2].Width = 0;
        target.BorderStyle = BorderStyle.None;
        baseRef.BorderStyle = BorderStyle.None;
        target.Hint = "PR number";
        mode.SelectedIndexChanged += (sender, e) => {
            target.Hint = mode.SelectedIndex == 0 ? "PR number" : "Branch";
            target.Invalidate();
        };
        Fill(source, Entry(target), 0);
        Fill(source, Entry(baseRef), 1);
        var browseBranches = Button("Browse", ShowBranchPicker);
        browseBranches.AccessibleName = "Browse branches";
        Fill(source, browseBranches, 2);
        mode.SelectedIndexChanged += (sender, e) => {
            bool branchMode = mode.SelectedIndex == 1;
            if (layoutCommands != null) layoutCommands();
            source.GetControlFromPosition(1, 0).Visible = branchMode;
            source.GetControlFromPosition(2, 0).Visible = branchMode;
            source.PerformLayout();
        };
        source.GetControlFromPosition(1, 0).Hide();
        source.GetControlFromPosition(2, 0).Hide();
        var homeLink = Button("Code Flow", () => ShowOverview(true));
        homeLink.AccessibleName = "Home";
        homeLink.Tag = "home-link";
        var brand = new Font(ReviewStyle.Body.FontFamily, 13, FontStyle.Bold);
        Fill(command, homeLink, 0);
        Fill(command, Entry(mode), 1);
        mode.Font = target.Font = baseRef.Font = ReviewStyle.Body;
        command.Controls.Add(source, 2, 0);
        var open = (ReviewButton)Button("Open", OpenReview);
        open.Primary = true;
        open.Font = ReviewStyle.Bold;
        Fill(command, open, 3);
        var sidebarButton = Button("Sidebar", ToggleChat);
        sidebarButton.AccessibleName = "Toggle review sidebar";
        Fill(command, sidebarButton, 5);
        Fill(command, lightMode, 6);
        Fill(command, Button("Help", ShowHelp), 7);
        chrome.Controls.Add(command, 0, 0);
        var meta = Row(0, 223, 0);
        meta.ColumnStyles[2].SizeType = SizeType.Absolute;
        var themeSlot = lightMode.Parent;
        chrome.Paint += (sender, e) => {
            using (var rule = new Pen(ReviewStyle.Line))
                e.Graphics.DrawLine(rule, command.Left, command.Bottom + 1, command.Right - 7, command.Bottom + 1);
        };
        layoutCommands = () => {
            bool inbox = home.Visible && !contextRow.Visible;
            int width = chrome.ClientSize.Width - chrome.Padding.Horizontal;
            int inset = inbox ? Math.Max(0, (width - 1087) / 2) : 0;
            width -= inset * 2;
            bool small = width < 890;
            bool branch = mode.SelectedIndex == 1;
            var sizes = small ? new[] { 78, 135, 0, 74, 0, 70, 0, 52 }
                              : new[] { 106, 145, 0, 83, 0, 82, 110, 63 };
            sizes[2] = Math.Max(140, Math.Min(branch ? 667 : 407, width - sizes.Sum()));
            command.SuspendLayout();
            command.Margin = new Padding(inset, 0, inset, 3);
            for (int i = 0; i < sizes.Length; i++)
                if (i != 4) command.ColumnStyles[i].Width = sizes[i];
            source.ColumnStyles[1].Width = branch ? (small ? 98 : 126) : 0;
            source.ColumnStyles[2].Width = branch ? (small ? 69 : 77) : 0;
            homeLink.Font = small ? ReviewStyle.Bold : brand;
            open.Text = inbox ? "Open" : "Refresh";
            if (small != (lightMode.Parent == meta)) {
                meta.ColumnStyles[2].Width = small ? 100 : 0;
                if (small) meta.Controls.Add(lightMode, 2, 0);
                else themeSlot.Controls.Add(lightMode);
                lightMode.Height = small ? 23 : 38;
            }
            command.ResumeLayout(true);
        };
        chrome.SizeChanged += (sender, e) => layoutCommands();
        ReviewStyle.Apply(command);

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
        lightMode.Font = ReviewStyle.Body;
        lightMode.Margin = Padding.Empty;
        lightMode.AutoSize = false;
        lightMode.TextAlign = ContentAlignment.MiddleLeft;
        lightMode.CheckedChanged += (sender, e) => {
            ReviewStyle.Theme(lightMode.Checked);
            ReviewStyle.Apply(this);
            StylePullRequestList();
            ResizeInboxRows();
            pullRequestGrid.Invalidate();
            boxLabel.ForeColor = ReviewStyle.Accent;
            surface.SetDark(!lightMode.Checked);
            codeSurface.SetDark(!lightMode.Checked);
            if (!painting && captureDirectory == null) Send(Request("theme", "light", lightMode.Checked), ignored => { }, false);
        };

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
        context.Controls.Add(generateArea, 3, 0);
        chrome.Controls.Add(context, 0, 2);

        var flows = flowControls = Row(84, 359, 112, 75, 0, 200, 127, 110, 110);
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
        previewAction = Button("Preview…", ShowFlowPreview);
        Fill(flows, previewAction, 8);
        chrome.Controls.Add(flows, 0, 3);
        chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        chrome.Controls.Add(noticeViewport, 0, 4);
        noticeViewport.Controls.Add(flowNotice);
        int noticeWidth = chrome.ClientSize.Width;
        chrome.SizeChanged += (sender, e) => {
            if (noticeWidth == chrome.ClientSize.Width) return;
            noticeWidth = chrome.ClientSize.Width;
            SizeFlowNotice();
        };
        flowNotice.Font = ReviewStyle.Body;
        flowNotice.Tag = "panel";
        flowNotice.Padding = new Padding(12, 6, 6, 6);
        flowNotice.Paint += (sender, e) => {
            using (var mark = new SolidBrush(ReviewStyle.Marker))
                e.Graphics.FillRectangle(mark, 0, 0, 3, flowNotice.Height);
        };
        noticeViewport.Visible = false;
        flows.Resize += (sender, e) => {
            var width = flows.ClientSize.Width;
            flows.ColumnStyles[5].Width = width < 1070 ? 135 : 200;
            flows.ColumnStyles[6].Width = width < 940 ? 0 : 127;
            flows.ColumnStyles[7].Width = width < 850 ? 0 : 110;
            SizeFlowPicker();
        };
        workspace.BringToFront();
    }

    void UpdateChrome(Dictionary<string, object> data)
    {
        bool supportsPreview = Field(data, "pr").Length != 0 && Value(data, "active_flow") != null &&
            string.Equals(Field(data, "repo"), "plancraft/plancraft", StringComparison.OrdinalIgnoreCase);
        previewAction.Visible = supportsPreview;
        flowControls.ColumnStyles[8].Width = supportsPreview ? 110 : 0;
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
        int visibleFiles = flowStats == null ? fileCount : Convert.ToInt32(Value(flowStats, "files"));
        files.Text = visibleFiles + (visibleFiles == 1 ? " file" : " files");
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
        var current = Field(data, "active_flow_title");
        if (showingFolderMap) current = "Changed files";
        else if (current.Length > 0 && !flowPicker.Items.Contains(current)) flowPicker.Items.Add(current);
        flowPicker.SelectedIndex = Math.Max(0, flowPicker.Items.IndexOf(current));
        flowPicker.Enabled = flowStarts.Count != 0;
        generateDiagrams.Visible = generationTimer.Enabled || (fileCount > 0 && flowStarts.Count == 0);
        var overview = Value(data, "overview") as Dictionary<string, object>;
        int total = overview == null ? 0 : ArrayField(overview, "flows").Length;
        bool partial = total > flowStarts.Count && flowStarts.Count > 0;
        flowNumber.Text = flowStarts.Count == 0 ? "Diff map" :
            "Flow " + (flowPicker.SelectedIndex + 1) + " of " + flowPicker.Items.Count +
            (partial ? " ready · " + total + " planned" : "");
        bool multipleFlows = !showingFolderMap && (flowStarts.Count > 1 || partial);
        flowNumber.Visible = nextFlow.Visible = multipleFlows;
        flowControls.ColumnStyles[0].Width = multipleFlows ? (partial ?
            TextRenderer.MeasureText(flowNumber.Text, flowNumber.Font).Width + 10 : 84) : 0;
        flowControls.ColumnStyles[2].Width = multipleFlows ? 112 : 0;
        nextFlow.Enabled = flowPicker.SelectedIndex + 1 < flowPicker.Items.Count;
        folderAction.Text = showingFolderMap ? "Back to flow" : "Back to folders";
        folderAction.Enabled = !showingFolderMap || flowStarts.Count != 0;
        SizeFlowPicker();
    }

    void SizeFlowPicker()
    {
        int claimed = TextRenderer.MeasureText(flowPicker.Text, ReviewStyle.Mono).Width + 52;
        int occupied = flowControls.ColumnStyles.Cast<ColumnStyle>()
            .Where((style, index) => index != 1 && style.SizeType == SizeType.Absolute)
            .Sum(style => (int)style.Width);
        int available = Math.Max(110, flowControls.ClientSize.Width - occupied);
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
        if (!home.Visible || homeTitle.Text != "Recent reviews") return;
        foreach (var item in ArrayField(data, "recent").OfType<Dictionary<string, object>>()) {
            bool isPullRequest = Field(item, "mode") == "pr";
            string value = Field(item, "value");
            string compare = Field(item, "base");
            var itemButton = Button(Field(item, "title"), () => {
                mode.SelectedIndex = isPullRequest ? 0 : 1;
                target.Text = value;
                if (!isPullRequest) baseRef.Text = compare.Length > 0 ? compare : "origin/main";
                OpenReview();
            });
            itemButton.AccessibleName = (isPullRequest ? "Pull request " : "Branch ") + value;
            homeActions.Controls.Add(itemButton);
        }
    }

    void ShowOverview(bool dashboard)
    {
        ShowHomeSurface(!dashboard);
        pullRequestList.Visible = false;
        while (homeActions.Controls.Count > 0) homeActions.Controls[0].Dispose();
        var pr = visualState == null ? null : Value(visualState, "overview") as Dictionary<string, object>;
        if (!dashboard && pr != null) {
            ShowPullRequestOverview(pr);
            return;
        }
        if (dashboard) {
            homeTitle.Text = "Your pull requests";
            homeDetail.Text = "Open a pull request or branch to start a review.";
            homePurpose.Text = "";
            if (captureDirectory != null) {
                if (visualState != null)
                    homeActions.Controls.Add(Button(Field(visualState, "branch"), ShowBoard));
            } else {
                ShowPullRequestList();
            }
        } else {
            homeTitle.Text = "Review overview";
            homeDetail.Text = visualState == null ? "Open a pull request or branch to start a review."
                : Field(visualState, "branch") + " → " + Field(visualState, "base");
            homePurpose.Text = "";
            var open = (ReviewButton)Button("Open review", () => {
                if (visualState == null) OpenReview(); else ShowBoard();
            });
            open.Primary = true;
        open.Font = ReviewStyle.Bold;
            open.AutoSize = false;
            open.Size = new Size(108, 38);
            homeActions.Controls.Add(open);
        }
    }

    void ShowHomeSurface(bool context)
    {
        HidePullRequestOverview();
        contextRow.Visible = context;
        chrome.RowStyles[2].Height = context ? 46 : 0;
        reviewBody.Hide();
        home.Show();
        home.BringToFront();
        flowControls.Hide();
        UpdateFlowNotice();
    }

    void ShowBoard()
    {
        HidePullRequestOverview();
        home.Hide();
        contextRow.Show();
        chrome.RowStyles[2].Height = 46;
        reviewBody.Show();
        reviewBody.BringToFront();
        flowControls.Show();
        UpdateFlowNotice();
    }

    void UpdateFlowNotice()
    {
        if (chrome == null || chrome.RowStyles.Count < 5) return;
        if (layoutCommands != null) layoutCommands();
        bool dashboard = home.Visible && !contextRow.Visible;
        var description = !home.Visible && visualState != null ? Field(visualState, "active_flow_description") : "";
        var text = generationNotice.Length == 0 ? description : generationNotice;
        if (flowNotice.Text != text) {
            noticeViewport.AutoScrollPosition = Point.Empty;
            flowNotice.Text = text;
        }
        noticeViewport.Visible = !dashboard && text.Length != 0;
        SizeFlowNotice();
    }

    void SizeFlowNotice()
    {
        int height = 0;
        if (noticeViewport.Visible) {
            int width = Math.Max(100, chrome.ClientSize.Width - chrome.Padding.Horizontal - noticeViewport.Margin.Horizontal);
            int limit = 4 * flowNotice.Font.Height + flowNotice.Padding.Vertical;
            int required = Math.Max(32, flowNotice.GetPreferredSize(new Size(width, 0)).Height);
            height = Math.Min(limit, required);
            if (required > limit) {
                width -= SystemInformation.VerticalScrollBarWidth;
                required = flowNotice.GetPreferredSize(new Size(width, 0)).Height;
            }
            flowNotice.Size = new Size(width, required);
        }
        if (chrome.RowStyles[4].Height != height) chrome.RowStyles[4].Height = height;
        var baseHeight = home.Visible
            ? (contextRow.Visible ? 128 : 82) : 187;
        if (chrome.Height != baseHeight + height) chrome.Height = baseHeight + height;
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
