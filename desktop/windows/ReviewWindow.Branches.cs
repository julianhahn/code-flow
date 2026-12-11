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
        using (var dialog = BuildBranchPicker()) dialog.ShowDialog(this);
    }

    Form BuildBranchPicker(Dictionary<string, object> fixture = null)
    {
        var dialog = new Form { Text = "Browse branches", Icon = Icon, ClientSize = new Size(480, 340),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, Font = ReviewStyle.Body };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(17), BackColor = ReviewStyle.Panel };
        foreach (int height in new[] { 40, 35, 29 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Browse branches", Dock = DockStyle.Fill,
            Font = new Font(ReviewStyle.Body.FontFamily, 18, FontStyle.Bold) }, 0, 0);
        var query = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Find a branch" };
        var queryFrame = Entry(query);
        queryFrame.Dock = DockStyle.Fill;
        layout.Controls.Add(queryFrame, 0, 1);
        var help = new Label { Text = "Type part of a branch name.", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = ReviewStyle.Muted };
        layout.Controls.Add(help, 0, 2);
        var results = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = ReviewStyle.Mono,
            AccessibleName = "Matching branches", BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink };
        layout.Controls.Add(results, 0, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        layout.Controls.Add(actions, 0, 4);
        var cancel = Compact("Cancel", 68, dialog.Close);
        cancel.Height = 33;
        dialog.CancelButton = cancel;
        Action useBranch = () => {
            var branch = results.SelectedItem as string;
            if (branch == null) return;
            target.Text = branch;
            dialog.DialogResult = DialogResult.OK;
        };
        var select = (ReviewButton)Compact("Use branch", 103, useBranch);
        select.Height = 33;
        select.Primary = true;
        select.Enabled = false;
        actions.Controls.Add(select);
        actions.Controls.Add(cancel);
        dialog.AcceptButton = select;
        results.SelectedIndexChanged += (sender, e) => { select.Enabled = results.SelectedIndex >= 0; };
        results.DoubleClick += (sender, e) => useBranch();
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
            results.Items.AddRange(ArrayField(data, "options").OfType<string>().ToArray());
            if (results.Items.Count != 0) results.SelectedIndex = 0;
            results.EndUpdate();
            help.Text = results.Items.Count == 0 ? "No matching branches." : "Type part of a branch name.";
        };

        var timer = new Timer { Interval = 180 };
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
            var request = Request("branch-options", "query", term);
            if (refresh) request["fetch"] = true;
            help.Text = refresh ? "Fetching branches…" : "Looking up branches…";
            try {
                var response = await Task.Run(() => Probe(request));
                if (dialog.IsDisposed) return;
                if (response == null) throw new IOException("The branch lookup timed out.");
                if (term == query.Text.Trim()) display(response);
            } catch (IOException error) {
                if (!dialog.IsDisposed) help.Text = error.Message;
            } catch (System.ComponentModel.Win32Exception error) {
                if (!dialog.IsDisposed) help.Text = error.Message;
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
        fetch = Compact("Fetch", 68, async () => await search(true));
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
}
