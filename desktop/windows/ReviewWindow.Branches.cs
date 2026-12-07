using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    void ShowBranchPicker()
    {
        if (busy) return;
        using (var dialog = BuildSourcePicker(false)) dialog.ShowDialog(this);
    }

    void ShowPullRequestPicker(string initial = "")
    {
        if (busy) return;
        using (var dialog = BuildSourcePicker(true, initial)) {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            OpenPullRequest((ulong)dialog.Tag, true);
        }
    }

    Form BuildSourcePicker(bool pullRequests, string initial = "", Dictionary<string, object> fixture = null)
    {
        var title = pullRequests ? "Find a pull request" : "Browse branches";
        var hint = pullRequests ? "Enter a PR number or words from the title." : "Type part of a branch name.";
        var dialog = new Form { Text = title, Icon = Icon, ClientSize = new Size(pullRequests ? 650 : 480, 340),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, Font = ReviewStyle.Body };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(17), BackColor = ReviewStyle.Panel };
        foreach (int height in new[] { 40, 35, 29 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 18, FontStyle.Bold) }, 0, 0);
        var query = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = title, Text = initial };
        var queryFrame = Entry(query);
        queryFrame.Dock = DockStyle.Fill;
        layout.Controls.Add(queryFrame, 0, 1);
        var help = new Label { Text = hint, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = ReviewStyle.Muted };
        layout.Controls.Add(help, 0, 2);
        var results = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = ReviewStyle.Mono,
            AccessibleName = pullRequests ? "Matching pull requests" : "Matching branches", HorizontalScrollbar = true, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink };
        layout.Controls.Add(results, 0, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        layout.Controls.Add(actions, 0, 4);
        var cancel = Compact("Cancel", 68, dialog.Close);
        cancel.Height = 33;
        dialog.CancelButton = cancel;
        Action useChoice = () => {
            var choice = results.SelectedItem as ReviewSourceChoice;
            if (choice == null) return;
            if (pullRequests) dialog.Tag = choice.Number;
            else target.Text = choice.Label;
            dialog.DialogResult = DialogResult.OK;
        };
        var select = (ReviewButton)Compact(pullRequests ? "Open PR" : "Use branch", 103, useChoice);
        select.Height = 33;
        select.Primary = true;
        select.Enabled = false;
        actions.Controls.Add(select);
        actions.Controls.Add(cancel);
        dialog.AcceptButton = select;
        results.SelectedIndexChanged += (sender, e) => { select.Enabled = results.SelectedIndex >= 0; };
        results.DoubleClick += (sender, e) => useChoice();
        query.KeyDown += (sender, e) => {
            if (e.KeyCode == Keys.Down && results.Items.Count > 0) {
                results.Focus();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        Action<Dictionary<string, object>> display = data => {
            results.BeginUpdate();
            results.Items.Clear();
            var options = ArrayField(data, "options");
            results.Items.AddRange(pullRequests
                ? options.OfType<Dictionary<string, object>>().Select(dataItem => {
                    ulong number;
                    if (!ulong.TryParse(Field(dataItem, "number"), out number) || number == 0) return null;
                    return new ReviewSourceChoice { Number = number,
                        Label = "#" + number + "  " + Field(dataItem, "title") };
                }).Where(choice => choice != null).ToArray()
                : options.OfType<string>().Select(branch => new ReviewSourceChoice { Label = branch }).ToArray());
            if (results.Items.Count != 0) results.SelectedIndex = 0;
            results.EndUpdate();
            help.Text = results.Items.Count > 0 ? hint :
                (pullRequests ? "No matching pull requests." : "No matching branches.");
        };

        var timer = new Timer { Interval = pullRequests ? 350 : 180 };
        bool loading = false;
        Button fetch = null;
        Func<bool, Task> search = async refresh => {
            if (loading) return;
            timer.Stop();
            loading = true;
            fetch.Enabled = false;
            select.Enabled = false;
            results.Enabled = false;
            string term = query.Text.Trim();
            var request = Request(pullRequests ? "pr-options" : "branch-options", "query", term);
            if (refresh) request["fetch"] = true;
            help.Text = pullRequests ? "Searching GitHub…" : (refresh ? "Fetching branches…" : "Looking up branches…");
            try {
                var response = await Task.Run(() => Probe(request));
                if (dialog.IsDisposed) return;
                if (response == null) throw new IOException("The lookup timed out.");
                if (term == query.Text.Trim()) display(response);
            } catch (IOException error) {
                if (!dialog.IsDisposed) help.Text = pullRequests ? PullRequestSearchError(error.Message) : error.Message;
            } catch (System.ComponentModel.Win32Exception error) {
                if (!dialog.IsDisposed) help.Text = pullRequests ? PullRequestSearchError(error.Message) : error.Message;
            } finally {
                loading = false;
                if (!dialog.IsDisposed) {
                    fetch.Enabled = true;
                    if (term != query.Text.Trim()) timer.Start();
                    else {
                        results.Enabled = true;
                        select.Enabled = results.SelectedIndex >= 0;
                    }
                }
            }
        };
        fetch = Compact(pullRequests ? "Retry" : "Fetch", 68, async () => await search(!pullRequests));
        fetch.Height = 33;
        actions.Controls.Add(fetch);
        timer.Tick += async (sender, e) => { timer.Stop(); await search(false); };
        query.TextChanged += (sender, e) => {
            results.Items.Clear();
            timer.Stop();
            if (!loading) timer.Start();
        };
        dialog.Disposed += (sender, e) => timer.Dispose();
        dialog.ActiveControl = query;
        if (fixture != null) display(fixture);
        else dialog.Shown += async (sender, e) => await search(false);
        return dialog;
    }
    sealed class ReviewSourceChoice
    {
        public ulong Number;
        public string Label;
        public override string ToString() { return Label; }
    }

    static string PullRequestSearchError(string error)
    {
        if (error.Contains("404")) return "No pull request found. Check the number and repository access.";
        if (error.Contains("401")) return "Sign in to GitHub with gh auth login, then retry.";
        if (error.Contains("403") || error.Contains("429")) return "GitHub denied or limited this search. Check access or retry.";
        return "Could not search GitHub. Check your connection and retry.";
    }
}
