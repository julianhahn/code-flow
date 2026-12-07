using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    static extern IntPtr SetReviewCue(IntPtr window, int message, IntPtr param, string text);

    Action SearchReviewSources;

    void SetupPullRequestSuggestions()
    {
        target.HandleCreated += (sender, e) =>
            SetReviewCue(target.Handle, 0x1501, new IntPtr(1), "Search by PR number, title, or branch");
        var list = new ListBox { Font = ReviewStyle.Body, AccessibleName = "Pull request and branch suggestions",
            IntegralHeight = false, Visible = false, TabStop = false };
        var delay = new Timer { Interval = 350 };
        bool searching = false;
        Action hide = () => { delay.Stop(); list.Hide(); };
        Action choose = () => {
            var choice = list.SelectedItem as ReviewSourceChoice;
            if (choice == null) return;
            hide();
            if (choice.Number > 0) OpenPullRequest(choice.Number, true);
            else {
                mode.SelectedIndex = 1;
                target.Text = choice.Label.Substring("Branch  ".Length);
                OpenReview();
                hide();
            }
        };
        Controls.Add(list);
        list.MouseClick += (sender, e) => {
            if (list.IndexFromPoint(e.Location) != ListBox.NoMatches) choose();
        };
        mode.SelectedIndexChanged += (sender, e) => hide();
        target.TextChanged += (sender, e) => {
            hide();
            if (target.Focused && target.Text.Trim().Length != 0)
                delay.Start();
        };
        target.Leave += (sender, e) => BeginInvoke((MethodInvoker)delegate {
            if (!list.Focused) hide();
        });
        list.Leave += (sender, e) => hide();
        target.KeyDown += (sender, e) => {
            if (e.KeyCode == Keys.Escape && list.Visible) hide();
            else if (e.KeyCode == Keys.Enter) {
                if (list.Visible && list.SelectedIndex >= 0) choose();
                else SearchReviewSources();
            } else if (list.Visible && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)) {
                int next = list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1);
                list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, next));
            } else return;
            e.SuppressKeyPress = true;
        };
        Func<string, string, Task<Dictionary<string, object>>> lookup = async (op, query) => {
            try { return await Task.Run(() => Probe(Request(op, "query", query))); }
            catch (IOException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
        };
        SearchReviewSources = async () => {
            delay.Stop();
            if (searching || !target.Focused) return;
            var query = target.Text.Trim();
            var digits = query.StartsWith("#", StringComparison.Ordinal) ? query.Substring(1) : query;
            ulong requestNumber;
            bool exactNumber = ulong.TryParse(digits, out requestNumber) && requestNumber > 0;
            searching = true;
            var prs = lookup("pr-options", query);
            var branches = exactNumber ? Task.FromResult<Dictionary<string, object>>(null) : lookup("branch-options", query);
            await Task.WhenAll(prs, branches);
            searching = false;
            if (IsDisposed || !target.Focused) return;
            if (target.Text.Trim() != query) { delay.Start(); return; }
            list.Items.Clear();
            list.Items.AddRange(ArrayField(prs.Result, "options").OfType<Dictionary<string, object>>().Take(5)
                .Select(pr => {
                    ulong number;
                    if (!ulong.TryParse(Field(pr, "number"), out number) || number == 0) return null;
                    return new ReviewSourceChoice { Number = number,
                        Label = "#" + number + "  " + Field(pr, "title") };
                }).Where(choice => choice != null).ToArray());
            list.Items.AddRange(ArrayField(branches.Result, "options").OfType<string>().Take(5)
                .Select(branch => new ReviewSourceChoice { Label = "Branch  " + branch }).ToArray());
            if (list.Items.Count == 0) {
                status.Text = prs.Result == null && branches.Result == null
                    ? "Could not load suggestions. Try again." : "No matching pull requests or branches.";
                return;
            }
            status.Text = "";
            var origin = PointToClient(target.PointToScreen(new Point(0, target.Height + 7)));
            list.Bounds = new Rectangle(origin.X, origin.Y, Math.Min(target.Width, 680),
                list.ItemHeight * list.Items.Count + 4);
            list.BackColor = ReviewStyle.Panel;
            list.ForeColor = ReviewStyle.Ink;
            list.SelectedIndex = 0;
            list.Show();
            list.BringToFront();
        };
        delay.Tick += (sender, e) => SearchReviewSources();
        FormClosed += (sender, e) => delay.Dispose();
    }
}
