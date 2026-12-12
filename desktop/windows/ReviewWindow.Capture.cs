using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    protected override bool ShowWithoutActivation
    {
        get { return captureDirectory != null && !capturePresentedResize; }
    }

    void CaptureFixture(bool prOverviewOnly, bool sidebarResize)
    {
        var request = Request("resume");
        request["flow_diff"] = true;
        Send(request, data => {
            if (data == null) {
                Environment.ExitCode = 1;
                Close();
                return;
            }
            Render(data);
            Directory.CreateDirectory(captureDirectory);
            if (sidebarResize) {
                if (capturePresentedResize) SendReview(Request("folders"), CaptureSidebarResize);
                else CaptureSidebarResize();
                return;
            }
            if (captureWideSidebar) {
                ToggleChat();
                Send(Request("history"), history => {
                    if (history != null) DisplayHistory(history);
                    CaptureWindow("sidebar-4k");
                    Close();
                }, false);
                return;
            }
            if (prOverviewOnly) {
                if (Value(data, "overview") == null) {
                    Environment.ExitCode = 1;
                } else {
                    ShowOverview(false);
                    CaptureWindow("pull-request-overview");
                    lightMode.Checked = false;
                    CaptureWindow("pull-request-overview-dark");
                }
                Close();
                return;
            }
            CaptureWindow("review");
            Send(Request("branch-options", "query", "FEAT PUB"), branches => {
                if (!ArrayField(branches, "options").Contains("origin/feature/publishing"))
                    throw new InvalidOperationException("The branch picker fixture did not find the review branch.");
                using (var picker = BuildBranchPicker(branches)) CaptureWindow("branch-picker", picker);
                CaptureScrollableDiff();
                Render(data);
                ApplyCodeFont(18);
                CaptureWindow("diff-large-font");
                using (var options = BuildCodeOptions()) CaptureWindow("code-options", options);
                ApplyCodeFont(13);
                generateDiagrams.Text = StopDiagramsLabel;
                generateDiagrams.Show();
                status.Text = "Generating diagrams…";
                CaptureWindow("generating");
                generateDiagrams.Hide();
                generateDiagrams.Text = GenerateDiagramsLabel;
                status.Text = "";
                CaptureMapWindows();
            }, false);
        });
    }

    void CaptureProgressiveReview()
    {
        Directory.CreateDirectory(captureDirectory);
        ShowOverview(true);
        ShowPullRequestList();
        var inboxFixture = Environment.GetEnvironmentVariable("CODE_FLOW_INBOX_FIXTURE");
        if (!string.IsNullOrEmpty(inboxFixture)) {
            var entries = json.Deserialize<Dictionary<string, object>[]>(File.ReadAllText(inboxFixture));
            cachedPullRequests = entries.Select(pr => {
                string number = Field(pr, "id");
                pullRequestSummaries[number] = Field(pr, "summary");
                var item = new Dictionary<string, object>(pr);
                item["number"] = number;
                item["created_at"] = Field(pr, "created");
                item["requested_at"] = Field(pr, "requested");
                if (Value(pr, "stack") != null) {
                    item["stack"] = new Dictionary<string, object> {
                        { "number", Value(pr, "stack") }, { "position", Value(pr, "position") },
                        { "size", entries.Count(other => Equals(Value(other, "stack"), Value(pr, "stack"))) }
                    };
                }
                return item;
            }).ToArray();
            listAuthor = authorSearch.Text = "alex";
            cachedPullRequests = cachedPullRequests.Where(pr => Field(pr, "author") == "alex").ToArray();
            pullRequestSort.SelectedIndex = 1;
            FilterPullRequests();
            if (shownPullRequests.Length != 3 || !StartsStack(1) ||
                pullRequestGrid.Rows[1].Height <= pullRequestGrid.Rows[0].Height ||
                pullRequestGrid.Width > 1080)
                throw new InvalidOperationException("The saved inbox fixture did not render as a bounded, grouped list.");
            int usableSummaryWidth = pullRequestGrid.Columns[0].Width - 44 - 16 - 24 - 255;
            int longSummaryHeight = TextRenderer.MeasureText(pullRequestSummaries["41"], InboxSummaryFont,
                new Size(usableSummaryWidth, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            if (longSummaryHeight <= 35 || pullRequestGrid.Rows[1].Height < 30 + 76 + longSummaryHeight)
                throw new InvalidOperationException("The long-summary fixture did not reserve space for all wrapped lines.");
            if (overviewLayout.VerticalScroll.Visible)
                throw new InvalidOperationException("The inbox must scroll in one pane.");
            int oldHeight = pullRequestGrid.Rows[1].Height;
            var goal = Field(entries.Single(pr => Field(pr, "id") == "41"), "stackGoal");
            ApplyPullRequestSummaries(new Dictionary<string, object> {
                { "stack_goals", new object[] { new object[] { 7, goal } } }, { "running", true }
            });
            if (pullRequestGrid.Rows[1].Height <= oldHeight)
                throw new InvalidOperationException("The stack goal must have its own space above the first PR.");
            CaptureWindow("author-inbox");
            var originalSize = ClientSize;
            ClientSize = new Size(700, 650);
            mode.SelectedIndex = 1;
            CaptureWindow("header-narrow-branch");
            mode.SelectedIndex = 0;
            lightMode.Checked = false;
            CaptureWindow("header-narrow-dark");
            lightMode.Checked = true;
            ClientSize = originalSize;
            pullRequestSearch.Text = "feature/publishing";
            if (shownPullRequests.Length != 1 || StackHeaderHeight(0) <= 30)
                throw new InvalidOperationException("Filtering lost the stack goal.");
            CaptureWindow("filtered-stack-goal");
            pullRequestSearch.Clear();
            listAuthor = authorSearch.Text = "";
            pullRequestSort.SelectedIndex = 0;
            var sample = cachedPullRequests[0];
            var stackFixture = Path.Combine(Path.GetDirectoryName(inboxFixture), "review-stack.fixture.json");
            var members = json.Deserialize<Dictionary<string, object>[]>(File.ReadAllText(stackFixture));
            cachedPullRequests = members.Select((entry, i) => {
                var row = new Dictionary<string, object>(sample);
                foreach (var field in entry) row[field.Key] = field.Value;
                string number = Field(entry, "id");
                row["number"] = number;
                row["stack"] = new Dictionary<string, object> {
                    { "number", 17 }, { "size", members.Length }, { "position", i + 1 }
                };
                pullRequestSummaries[number] = Field(entry, "summary");
                return row;
            }).ToArray();
            stackGoals["17"] = Field(members[0], "stackGoal");
            stackCoverage["17"] = members.Length;
            FilterPullRequests();
            CaptureWindow("stack-light");
            lightMode.Checked = false;
            CaptureWindow("dark-stack");
            using (var error = BuildReviewDialog("Couldn’t open review",
                "Review checkout not found. Set CODE_FLOW_REVIEW_ROOT to a separate clone of your repository.", null))
                CaptureWindow("open-error", error);
            pullRequestSearch.Text = "feature/history";
            CaptureWindow("dark-stack-filtered");
            pullRequestSearch.Clear();
            CaptureWindow("dark-stack-restored");
            lightMode.Checked = true;
            cachedPullRequests = Enumerable.Range(0, 427).Select(i => {
                var row = new Dictionary<string, object>(sample);
                row["stack"] = null;
                row["number"] = (1000 + i).ToString();
                row["title"] = (i < 70 ? "SDF export " : "Draft export ") + (i + 1);
                pullRequestSummaries[Field(row, "number")] = Field(sample, "summary");
                return row;
            }).ToArray();
            FilterPullRequests();
            pullRequestGrid.CurrentCell = pullRequestGrid[0, 426];
            pullRequestSearch.Focus();
            int searchFrame = 0;
            foreach (var query in new[] { "", "s", "sd", "sdf", "sdfzz", "sdf", "" }) {
                if (query == "sd" || query == "sdfzz")
                    pullRequestGrid.CurrentCell = pullRequestGrid[0, pullRequestGrid.RowCount - 1];
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                pullRequestSearch.Text = query;
                pullRequestGrid.Refresh();
                if (elapsed.ElapsedMilliseconds > 2000)
                    throw new InvalidOperationException("Inbox filter blocked the window for " + elapsed.ElapsedMilliseconds + "ms.");
                CaptureWindow("search-" + (searchFrame++).ToString("D3"));
                int expected = query.Length <= 1 ? 427 : query == "sdfzz" ? 0 : 70;
                if (pullRequestGrid.RowCount != expected || shownPullRequests.Length != expected)
                    throw new InvalidOperationException("Wrong result count for " + query + ": " + shownPullRequests.Length);
                if (expected > 0) {
                    if (query.Length > 0 && pullRequestGrid.FirstDisplayedScrollingRowIndex != 0)
                        throw new InvalidOperationException("Search left the first match off screen.");
                    var current = pullRequestGrid.CurrentCell;
                    if (current != null && Convert.ToString(current.Value) != Field(shownPullRequests[current.RowIndex], "title"))
                        throw new InvalidOperationException("Stale selection after filtering.");
                }
                if (query == "sdf") CaptureWindow("inbox-filtered");
            }
            cachedPullRequests = null;
            personalScope.Visible = false;
            homeTitle.Text = "Your pull requests";
            homeDetail.Text = "";
            stackGoals.Clear();
            pullRequestSummaries.Clear();
            pullRequestGrid.RowCount = 0;
        }
        foreach (var input in new[] { pullRequestSearch, authorSearch })
            if (input.Bottom >= input.Parent.Height)
                throw new InvalidOperationException("Inbox text covers its lower border.");
        CaptureWindow("inbox-loading");
        LoadPullRequests("");
        var clock = new Timer { Interval = 100 };
        var deadline = DateTime.UtcNow.AddSeconds(35);
        int frame = 0, stage = 0, dragStart = 0;
        clock.Tick += (sender, e) => {
            if (DateTime.UtcNow > deadline) {
                File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"),
                    "Progressive fixture stopped at stage " + stage + " · " + status.Text + " · " + homeDetail.Text
                    + " · " + pullRequestError);
                Environment.ExitCode = 1;
                clock.Dispose();
                Close();
                return;
            }
            if (frame % 2 == 0) CaptureWindow("progressive-" + (frame / 2).ToString("D3"));
            frame++;
            if (busy) return;
            switch (stage) {
            case 0:
                if (partialInbox) {
                    if (shownPullRequests.Length == 0) throw new InvalidOperationException("Empty preview.");
                    CaptureWindow("inbox-partial");
                    return;
                }
                if (!stackGoals.ContainsKey("7") || !pullRequestSummaries.ContainsKey("42") || shownPullRequests.Length == 0) return;
                CaptureWindow("personal-prs");
                OpenListedPullRequest(0);
                stage++;
                break;
            case 1:
                if (!generationTimer.Enabled || !items.Any(item => Field(item, "kind") == "box")) return;
                if (generatedOverview == null || Field(generatedOverview, "what") != "Reviewers can publish a prepared draft.") return;
                if (reviewReport != null) throw new InvalidOperationException("Review started before the second flow was ready.");
                var savedNotice = generationNotice;
                UpdateGeneration(new Dictionary<string, object> {
                    {"running", true}, {"elapsed", 60}, {"fallback", "Source available"},
                    {"status", "Preparing detailed flows"}, {"model", "fixture / low"}
                });
                if (!flowNotice.Visible || !flowNotice.Text.Contains("Source available"))
                    throw new InvalidOperationException("The source fallback notice is missing.");
                CaptureWindow("source-fallback");
                TrackGeneration("Resuming saved flows...");
                if (!flowNotice.Visible || !flowNotice.Text.Contains("Resuming"))
                    throw new InvalidOperationException("The recovery notice is missing.");
                CaptureWindow("resuming-flows");
                generationNotice = savedNotice;
                UpdateFlowNotice();
                var original = (Dictionary<string, object>)Value(visualState, "overview");
                var fixture = Path.Combine(Path.GetDirectoryName(inboxFixture), "review-goals.fixture.json");
                var goals = json.Deserialize<Dictionary<string, object>[]>(File.ReadAllText(fixture));
                var sample = new Dictionary<string, object>(original);
                sample["flows"] = goals;
                sample["title"] = "Calculate named deductions before VAT on German invoices";
                sample["files"] = 47;
                sample["additions"] = 1231;
                sample["deletions"] = 77;
                sample["source"] = "deduction-rules";
                sample["target"] = "main";
                sample["purpose"] = "New invoice chains can deduct eligible amounts before tax.";
                var savedOverview = generatedOverview;
                generatedOverview = null;
                PullRequestCard(sample);
                var headers = pullRequestOverview.Controls[0].Controls.OfType<Button>()
                    .Where(b => b.Name == "review-goal").ToList();
                if (headers.Count != 6) throw new InvalidOperationException("Expected six diagrams covering 22 paths.");
                CaptureWindow("review-goals");
                headers[0].PerformClick();
                var paths = pullRequestOverview.Controls[0].Controls.OfType<Label>()
                    .Where(l => l.Name == "review-path").ToList();
                if (paths.Count != 22 || paths.Count(l => l.Visible) != 4)
                    throw new InvalidOperationException("Expanding a goal must reveal its paths only.");
                CaptureWindow("review-goals-open");
                headers[0].PerformClick();
                if (paths.Any(l => l.Visible)) throw new InvalidOperationException("Goal stayed expanded.");
                generatedOverview = savedOverview;
                PullRequestCard(original);
                var action = pullRequestOverview.Controls[0].Controls.OfType<ReviewButton>()
                    .Single(button => button.Text == "Review by flow");
                CaptureWindow("pr-flow-plan");
                action.PerformClick();
                ToggleChat();
                CaptureWindow("first-flow-while-generating");
                stage++;
                break;
            case 2:
                if (frame % 6 != 0) return;
                File.Delete(Path.Combine(Environment.GetEnvironmentVariable("HOME"), "native-hold-second-flow"));
                stage++;
                break;
            case 3:
                var finding = reviewFindings == null ? null : reviewFindings.Controls.OfType<Button>().FirstOrDefault();
                if (finding == null) return;
                CaptureWindow("automatic-findings");
                finding.PerformClick();
                stage++;
                break;
            case 4:
                if (!path.Text.EndsWith("publish.ts")) return;
                CaptureWindow("linked-finding");
                if (!surface.ClickFinding(0))
                    throw new InvalidOperationException("The generated map has no clickable finding row.");
                stage++;
                break;
            case 5:
                if (!path.Text.EndsWith("publish.ts")) throw new InvalidOperationException("The map finding lost the selected source.");
                ShowOverview(false);
                CaptureWindow("pr-flow-plan-complete");
                OpenFlowReview();
                dragStart = frame;
                stage++;
                break;
            case 6:
                int tick = frame - dragStart;
                side.SplitterDistance = (int)(side.Width * (.775 - Math.Min(tick, 10) * .029));
                if (tick == 11) {
                    if (codeSurface.Width < 200 || surface.Width < 160)
                        throw new InvalidOperationException("The widened sidebar hid part of the review.");
                    CaptureWindow("widened-findings-sidebar");
                    lightMode.Checked = false;
                    CaptureWindow("widened-findings-sidebar-dark");
                }
                if (tick < 15) return;
                clock.Dispose();
                Close();
                break;
            }
        };
        clock.Start();
    }

    void CaptureSidebarResize()
    {
        var clock = new Timer { Interval = 65 };
        int frame = 0;
        clock.Tick += (sender, e) => {
            if (capturePresentedResize && sidebarTabsBar.Visible) {
                var tabs = sidebarTabsBar.RectangleToScreen(sidebarTabsBar.ClientRectangle);
                var content = sidebarContent.RectangleToScreen(sidebarContent.ClientRectangle);
                if (tabs.Left != content.Left || tabs.Right != content.Right || tabs.Bottom != content.Top ||
                    sidebarTabs.Values.Any(tab => !tabs.Contains(tab.RectangleToScreen(tab.ClientRectangle))))
                    throw new InvalidOperationException("The tab bar must touch the content and contain every tab.");
            }
            if (capturePresentedResize) {
                var origin = PointToScreen(Point.Empty);
                using (var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height)) {
                    using (var graphics = Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(origin, Point.Empty, ClientSize);
                    bitmap.Save(Path.Combine(captureDirectory, "native-sidebar-resize-" + frame.ToString("D3") + ".png"));
                }
            }
            if (frame == 4) {
                if (capturePresentedResize) lightMode.Checked = false;
                ToggleChat();
            }
            if (frame >= 9 && frame < 24)
                side.SplitterDistance = (int)(side.Width * (.775 - (frame - 9) * .023));
            if (frame >= 28 && frame < 43)
                side.SplitterDistance = (int)(side.Width * (.43 + (frame - 28) * .023));
            if (frame == 46) ToggleChat();
            if (capturePresentedResize && frame == 49) ToggleChat();
            if (capturePresentedResize && frame == 53 && conversation.Controls.Count < 2)
                throw new InvalidOperationException("Reopening Chat must show the already loaded conversation.");
            if (capturePresentedResize && frame == 57) ToggleChat();
            if (capturePresentedResize && frame == 61) ShowOverview(false);
            if (capturePresentedResize && frame == 65) ToggleChat();
            if (capturePresentedResize && frame == 68 &&
                (!home.Visible || !sidebarContent.Visible || !sidebarTabsBar.Visible || reviewBody.Visible))
                throw new InvalidOperationException("The overview and review sidebar must be visible together.");
            if (capturePresentedResize && frame == 73) ShowBoard();
            if (capturePresentedResize && frame == 76 && (!surface.Visible || !codeSurface.Visible || !sidebarContent.Visible))
                throw new InvalidOperationException("The GPU panes must return with the sidebar still open.");
            if (capturePresentedResize && frame == 79) ToggleChat();
            if (!capturePresentedResize) CaptureWindow("sidebar-resize-" + frame.ToString("D3"));
            if (++frame == (capturePresentedResize ? 83 : 52)) {
                clock.Stop();
                clock.Dispose();
                Close();
            }
        };
        clock.Start();
    }

    void CaptureScrollableDiff()
    {
        const string definition = "const publishDocument = (document) => publishWithDocuments(document, { mode: ";
        var rows = Enumerable.Range(1, 85).Select(index => new DiffSurface.Line {
            Number = index.ToString(), Sign = "+", Kind = "inserted",
            Text = definition + "'" + new string('x', 126) + "' });",
            File = "apps/docs-frontend/src/Review.tsx"
        }).ToArray();
        codeSurface.ShowDiff("scrollbar-fixture", rows, new DiffSurface.Token[0], -1);
        CaptureWindow("diff-scrollbars");
    }

    void CaptureMapWindows()
    {
        surface.ShowAllConnections(true);
        CaptureWindow("full-connections");
        surface.ShowAllConnections(false);
        surface.PanDrag(60, 40, true);
        CaptureWindow("middle-drag");
        surface.PanDrag(-60, -40, true);
        selectedEvidence.UnionWith(evidenceItems.Take(2));
        surface.MarkEvidence(selectedEvidence);
        CaptureWindow("evidence");
        selectedEvidence.Clear();
        surface.MarkEvidence(selectedEvidence);
        ToggleChat();
        Send(Request("history"), CaptureSidebarWindows, false);
    }

    void CaptureSidebarWindows(Dictionary<string, object> data)
    {
        if (data != null) DisplayHistory(data);
        CaptureWindow("sidebar");
        ShowSidebar("Files");
        CaptureWindow("files");
        ShowSidebar("Conversations");
        RenderThreads(new object[] { new Dictionary<string, object> {
            {"id", "sample"}, {"title", "Review comment"},
            {"comments", new object[] { new Dictionary<string, object> {
                {"author", new Dictionary<string, object> {{"login", "Reviewer"}}},
                {"body", "Can we make this condition easier to read?"}
            } }}
        } });
        CaptureWindow("conversations");
        ShowSidebar("Notes");
        RenderNotes(new Dictionary<string, object> {
            {"text", "Check that the publication updates the document status."},
            {"version", "fixture"}, {"spans", new object[0]}
        });
        CaptureWindow("notes");
        ShowSidebar("Chat");
        lightMode.Checked = false;
        CaptureWindow("dark");
        lightMode.Checked = true;
        ShowRevisionNotice("fixture");
        CaptureWindow("refresh");
        HideRevisionNotice();
        using (var help = BuildReviewDialog("Keyboard shortcuts", ShortcutDescription, null))
            CaptureWindow("shortcuts", help);
        using (var edit = BuildReviewDialog("Review proposed edit", "plancraft/plancraft · #42 · feature/publishing",
            "@@ -1 +1 @@\n-export const publish = () => false;\n+export const publish = () => true;"))
            CaptureWindow("edit", edit);
        using (var definition = BuildReviewDialog("publish", "pkgs/docs-worker/src/publish.ts:1",
            "export const publish = () => true;", false, Request("open-in-zed", "path", "pkgs/docs-worker/src/publish.ts")))
            CaptureWindow("definition", definition);
        ShowOverview(false);
        CaptureWindow("overview");
        ShowOverview(true);
        CaptureWindow("dashboard");
        if (!side.Panel2Collapsed) ToggleChat();
        OpenFolders(() => {
            CaptureWindow("folders");
            SendReview(Request("folders", "hide_specs", true), () => {
                CaptureWindow("folders-filtered");
                lightMode.Checked = false;
                SendReview(Request("folders", "hide_specs", false), () => {
                    CaptureWindow("folders-dark");
                    lightMode.Checked = true;
                    var find = new Message();
                    if (!ProcessCmdKey(ref find, Keys.Control | Keys.F)) {
                        Environment.ExitCode = 1;
                        Close();
                        return;
                    }
                    searchEntry.Text = "published";
                    SearchDiff(0, () => {
                        CaptureWindow("diff-search");
                        searchEntry.Text = "no matching text";
                        SearchDiff(0, () => {
                            CaptureWindow("diff-search-empty");
                            Close();
                        });
                    });
                });
            });
        });
    }

    void CaptureWindow(string name, Form dialog = null)
    {
        PerformLayout();
        if (side.Visible && codeSurface.Visible && codeSurface.ClientSize.Height < 100)
            throw new InvalidOperationException("The selected review's code pane is clipped in " + name + ".");
        var output = Path.Combine(captureDirectory, "native-" + name + ".png");
        using (var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height)) {
            using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(BackColor);
            foreach (Control child in Controls.Cast<Control>().Reverse())
                if (child.Visible && child.Width > 0 && child.Height > 0)
                    child.DrawToBitmap(bitmap, child.Bounds);
            if (side.Visible) {
                CompositeScene(bitmap, surface, surface.CaptureFrame, "map");
                CompositeScene(bitmap, codeSurface, codeSurface.CaptureFrame, "diff");
            }
            CaptureRichText(bitmap, this, Point.Empty, ClientRectangle);
            if (dialog != null) {
                dialog.Opacity = 0;
                dialog.Show(this);
                var content = dialog.Controls[0];
                using (var modal = new Bitmap(content.Width, content.Height))
                using (var graphics = Graphics.FromImage(bitmap))
                using (var shade = new SolidBrush(Color.FromArgb(85, 25, 37, 52))) {
                    content.DrawToBitmap(modal, new Rectangle(0, 0, modal.Width, modal.Height));
                    CaptureRichText(modal, content, Point.Empty, content.ClientRectangle);
                    graphics.FillRectangle(shade, 0, 0, bitmap.Width, bitmap.Height);
                    graphics.DrawImageUnscaled(modal, (bitmap.Width - modal.Width) / 2, (bitmap.Height - modal.Height) / 2);
                }
                dialog.Hide();
            }
            bitmap.Save(output);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TextBounds
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TextPage
    {
        public IntPtr Surface, Target;
        public TextBounds Content, Page;
        public int First, Last;
    }

    const int FormatRange = 0x0439;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, ref TextPage page);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, IntPtr page);

    static void CaptureRichText(Bitmap bitmap, Control parent, Point origin, Rectangle clip)
    {
        foreach (Control child in parent.Controls) {
            if (!child.Visible) continue;
            var position = new Point(origin.X + child.Left, origin.Y + child.Top);
            var bounds = Rectangle.Intersect(clip, new Rectangle(position, child.ClientSize));
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
            var text = child as RichTextBox;
            if (text == null) {
                CaptureRichText(bitmap, child, position, bounds);
                continue;
            }
            if (text.TextLength == 0) continue;
            using (var graphics = Graphics.FromImage(bitmap))
            using (var background = new SolidBrush(text.BackColor)) {
                graphics.SetClip(bounds);
                graphics.FillRectangle(background, bounds);
                float xScale = 1440f / graphics.DpiX, yScale = 1440f / graphics.DpiY;
                var area = new TextBounds {
                    Left = (int)((position.X + 2) * xScale), Top = (int)((position.Y + 1) * yScale),
                    Right = (int)((position.X + child.Width - 2) * xScale),
                    Bottom = (int)((position.Y + child.Height) * yScale)
                };
                var hdc = graphics.GetHdc();
                try {
                    var page = new TextPage { Surface = hdc, Target = hdc, Content = area, Page = area,
                        First = text.GetCharIndexFromPosition(Point.Empty), Last = -1 };
                    SendMessage(text.Handle, FormatRange, new IntPtr(1), ref page);
                    SendMessage(text.Handle, FormatRange, IntPtr.Zero, IntPtr.Zero);
                } finally { graphics.ReleaseHdc(hdc); }
            }
        }
    }

    void CompositeScene(Bitmap window, Control view, Func<string, bool> capture, string name)
    {
        if (!view.Visible) return;
        var path = Path.Combine(captureDirectory, "surface-" + name + ".bmp");
        if (!capture(path)) throw new InvalidOperationException("Failed to capture the " + name + " surface.");
        using (var frame = Image.FromFile(path))
        using (var graphics = Graphics.FromImage(window))
            graphics.DrawImageUnscaled(frame, PointToClient(view.PointToScreen(Point.Empty)));
        File.Delete(path);
    }
}
