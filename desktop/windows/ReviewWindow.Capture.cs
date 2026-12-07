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
        get { return captureDirectory != null; }
    }

    void CaptureFixture(bool prOverviewOnly)
    {
        // Exact-number search skips the branch request and failed requests
        // supply no response. Both must produce an empty option list.
        if (ArrayField(null, "options").Length != 0) {
            Environment.ExitCode = 1;
            Close();
            return;
        }
        var request = Request("resume");
        request["flow_diff"] = true;
        Send(request, data => {
            if (data == null) {
                Environment.ExitCode = 1;
                Close();
                return;
            }
            target.Text = "search in progress";
            Render(data);
            if (target.Text != "search in progress") {
                Environment.ExitCode = 1;
                Close();
                return;
            }
            var pr = Field(data, "pr");
            target.Text = pr.Length == 0 ? Field(data, "branch") : pr;
            Directory.CreateDirectory(captureDirectory);
            if (captureWideSidebar) {
                ToggleChat();
                Send(Request("history"), history => {
                    if (history != null) DisplayHistory(history);
                    CaptureWindow("sidebar-4k");
                    CaptureDividerDrag("divider-4k", false);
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
                    Send(Request("pr-options", "query", "document publishing"), results => {
                        if (ArrayField(results, "options").Length == 0) {
                            Environment.ExitCode = 1;
                        } else {
                            using (var picker = BuildSourcePicker(true, "document publishing", results))
                                CaptureWindow("pr-finder", picker);
                        }
                        lightMode.Checked = false;
                        CaptureWindow("pull-request-overview-dark");
                        lightMode.Checked = true;
                        Send(Request("pr-review-prompt"), prompt => {
                            ComposePrReview(prompt);
                            if (side.Panel2Collapsed || !question.Text.StartsWith("Review PR #42")) {
                                Environment.ExitCode = 1;
                                Close();
                                return;
                            }
                            CaptureWindow("pr-review-draft");
                            target.Clear();
                            ShowOverview(true);
                            revision.Text = "";
                            Send(Request("recent"), recent => {
                                RenderRecent(recent);
                                CaptureWindow("pr-history");
                                Close();
                            }, false);
                        }, false);
                    }, false);
                    return;
                }
                Close();
                return;
            }
            CaptureWindow("review");
            CaptureDividerDrag("divider", true);
            Send(Request("branch-options", "query", "FEAT PUB"), branches => {
                if (!ArrayField(branches, "options").Contains("origin/feature/publishing"))
                    throw new InvalidOperationException("The branch picker fixture did not find the review branch.");
                using (var picker = BuildSourcePicker(false, fixture: branches)) CaptureWindow("branch-picker", picker);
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

    void CaptureDividerDrag(string name, bool bothDirections)
    {
        const int down = 0x0201, move = 0x0200, up = 0x0202;
        int original = body.SplitterDistance;
        int originalMapWidth = surface.Width;
        int originalCodeWidth = codeSurface.Width;
        int start = body.SplitterRectangle.Left + body.SplitterWidth / 2;
        int y = body.ClientSize.Height / 2;
        Action<int, int, int> mouse = (message, buttons, x) =>
            SendMessage(body.Handle, message, new IntPtr(buttons), new IntPtr((y << 16) | x));
        mouse(down, 1, start);
        int first = (int)(body.Width * 0.60);
        int final = bothDirections ? (int)(body.Width * 0.36) : first;
        try {
            foreach (int distance in new[] { first, final }.Distinct()) {
                int delta = distance - original;
                mouse(move, 1, start + delta);
                // The live divider coalesces pointer events on the UI thread.
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (body.SplitterDistance != distance && deadline.ElapsedMilliseconds < 300) {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(1);
                }
                if (body.SplitterDistance != distance || surface.Width != originalMapWidth + delta ||
                    codeSurface.Width != originalCodeWidth - delta) {
                    var error = "The divider did not resize both panes before release. " +
                        distance + " / " + body.SplitterDistance + " / " + surface.Width + " / " + codeSurface.Width;
                    File.WriteAllText(Path.Combine(captureDirectory, "divider-error.txt"), error);
                    throw new InvalidOperationException(error);
                }
                CaptureWindow(name + (distance == first && bothDirections ? "-right" : ""));
            }
            mouse(up, 0, start + final - original);
            mouse(move, 0, start);
            if (body.SplitterDistance != final || body.Capture)
                throw new InvalidOperationException("The divider did not stay at the released position.");
        } finally {
            if (body.Capture) mouse(up, 0, body.SplitterDistance + start - original);
            body.SplitterDistance = original;
        }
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
        referenceMode = true;
        UpdateReferenceMode();
        using (var options = BuildMapOptions()) CaptureWindow("map-options", options);
        referenceMode = false;
        mapTitle.Text = "Flow map";
        UpdateReferenceMode();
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
