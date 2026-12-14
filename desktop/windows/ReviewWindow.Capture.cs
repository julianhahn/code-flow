using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    void WheelChat(Control recipient, int ticks)
    {
        var point = conversation.PointToScreen(new Point(52, conversation.ClientSize.Height / 2));
        for (int i = 0; i < Math.Abs(ticks); i++)
            if (!PostMessage(recipient.Handle, 0x020A, (IntPtr)((Math.Sign(ticks) * 120) << 16),
                (IntPtr)((point.X & 65535) | (point.Y << 16))))
                throw new InvalidOperationException("Could not post chat wheel input.");
    }

    protected override bool ShowWithoutActivation
    {
        get { return captureDirectory != null && !capturePresentedResize; }
    }

    void CaptureApprovalKeys()
    {
        var checks = new Queue<Action>();
        Action<Keys> press = key => {
            var args = new KeyEventArgs(key);
            OnKeyDown(args);
            if (!args.SuppressKeyPress) throw new InvalidOperationException("Approval shortcut was ignored: " + key);
        };
        checks.Enqueue(() => SelectItem(1));
        checks.Enqueue(() => press(Keys.Space));
        checks.Enqueue(() => {
            CaptureWindow("evidence-first");
            if (!focusedEvidence || index != evidenceItems[0] || !Equals(Value(items[1], "approved"), true))
                throw new InvalidOperationException("Space missed the first remaining file.");
            press(Keys.V);
        });
        checks.Enqueue(() => {
            CaptureWindow("evidence-advanced");
            if (!focusedEvidence || index != evidenceItems[2] || Value(visualState, "row") == null)
                throw new InvalidOperationException("V did not advance down the first evidence column.");
            Navigate(-1, "box");
        });
        checks.Enqueue(() => press(Keys.Space));
        checks.Enqueue(() => {
            if (index != evidenceItems[0] || !focusedEvidence || approve.Text != "Approve changes")
                throw new InvalidOperationException("Undo moved away from the first file.");
            CaptureWindow("evidence-undone");
            SelectItem(1);
        });
        checks.Enqueue(() => press(Keys.V));
        checks.Enqueue(() => {
            if (index != 1 || Equals(Value(items[1], "approved"), true))
                throw new InvalidOperationException("V failed to undo the box in place.");
            SelectItem(0);
        });
        var timer = new Timer { Interval = 115 };
        int frame = 0;
        timer.Tick += (sender, e) => {
            CaptureWindow("approval-frame-" + (frame++).ToString("D3"));
            if (busy || frame % 2 == 0) return;
            if (checks.Count > 0) checks.Dequeue()();
            else { timer.Dispose(); Close(); }
        };
        timer.Start();
    }

    void CaptureSearchReturn()
    {
        int start = index, stage = 0, frame = 0;
        var origin = visualState;
        var timer = new Timer { Interval = 110 };
        var deadline = DateTime.UtcNow.AddSeconds(12);
        timer.Tick += (sender, e) => {
            try {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Search return stalled at " + stage);
                if (busy) return;
                CaptureWindow("search-return-" + (frame++).ToString("D3"));
                var key = new Message();
                switch (stage++) {
                case 0:
                    var step = Request("select", "index", start);
                    step["step"] = 1;
                    SendReview(step);
                    break;
                case 1:
                case 5:
                case 9:
                    origin = visualState;
                    if (stage == 6) {
                        codeSurface.Visible = false;
                        diff.Visible = true;
                        RenderTextDiff(visualState);
                        int at = diff.Text.IndexOf("published", StringComparison.Ordinal);
                        diff.Select(at, 9);
                    }
                    OpenDiffSearch();
                    if (stage == 6 && searchEntry.Text != "published")
                        throw new InvalidOperationException("Find ignored the selected name.");
                    searchEntry.Text = "published";
                    SearchDiff(0);
                    break;
                case 2:
                case 6:
                case 10:
                    if (!searchNext.Enabled || showingFolderMap != (stage == 11))
                        throw new InvalidOperationException("Search left its original map or missed a result.");
                    if (!showingFolderMap && (!path.Text.EndsWith("document.ts") || editorTarget == null ||
                        Field(editorTarget, "path") != path.Text || approve.Enabled || markFile.Enabled ||
                        index != Convert.ToInt32(Value(origin, "selected"))))
                        throw new InvalidOperationException("Cross-flow preview changed selection or kept stale file actions.");
                    OpenDiffSearch();
                    if (stage == 7) {
                        if (diff.SelectedText != "published") throw new InvalidOperationException("Wrong text hit");
                        codeSurface.Visible = true;
                        diff.Visible = false;
                        ((Button)searchBar.GetControlFromPosition(4, 0)).PerformClick();
                    }
                    else ProcessCmdKey(ref key, Keys.Escape);
                    break;
                case 3:
                case 7:
                case 11:
                    if (searchBar.Visible || new[] { "active_flow", "selected", "step", "evidence_focus", "path" }
                        .Any(k => Field(origin, k) != Field(visualState, k)))
                        throw new InvalidOperationException("Find failed to restore " + Field(origin, "path") + " at stage " + stage);
                    if (stage == 4) {
                        var file = Request("select", "index", evidenceItems.First());
                        file["evidence"] = true;
                        SendReview(file);
                    }
                    else if (stage == 8) OpenFolders();
                    else SendReview(Request("select", "index", start));
                    break;
                case 12:
                    origin = visualState;
                    lightMode.Checked = false;
                    ToggleChat();
                    OpenDiffSearch();
                    searchEntry.Text = "published";
                    SearchDiff(0);
                    break;
                case 13:
                    SearchDiff(1);
                    if (searchCount.Text != "2 / 2" || Field(editorTarget, "line") != "3")
                        throw new InvalidOperationException("Next missed the second hit.");
                    SearchDiff(-1);
                    if (Field(editorTarget, "line") != "2") throw new InvalidOperationException("Previous missed the first hit.");
                    ProcessCmdKey(ref key, Keys.Escape);
                    break;
                case 14:
                    if (showingFolderMap || searchBar.Visible || index != start || !surface.ContainsFocus)
                        throw new InvalidOperationException("Closing a pending search lost the flow or keyboard focus.");
                    ToggleChat();
                    lightMode.Checked = true;
                    timer.Dispose();
                    CaptureStreamingChat();
                    break;
                }
            } catch (Exception failure) {
                timer.Dispose();
                File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), failure.ToString());
                Environment.ExitCode = 1;
                Close();
            }
        };
        timer.Start();
    }

    void CaptureStreamingChat()
    {
        var fixture = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(
            Environment.GetEnvironmentVariable("CODE_FLOW_CHAT_FIXTURE")));
        string root = Environment.GetEnvironmentVariable("HOME");
        Action<string> gate = name => File.WriteAllText(Path.Combine(root, name), "");
        var timer = new Timer { Interval = 120 };
        int frame = 0, stage = 0, length = 0;
        int wheelStart = 0;
        Rectangle divider = Rectangle.Empty, composer = Rectangle.Empty;
        Action checkChatSize = () => {
            if (side.Panel2.Bounds != divider || question.RectangleToScreen(question.ClientRectangle) != composer)
                throw new InvalidOperationException("The divider or composer moved during Send.");
            foreach (var card in conversation.Controls.OfType<ReviewMessage>()) {
                if (card.Width != ChatRowWidth(card))
                    throw new InvalidOperationException("Chat card shrank to " + card.Width + " instead of " + ChatRowWidth(card));
            }
        };
        var started = DateTime.UtcNow;
        ToggleChat();
        Send(Request("history"), data => {
            DisplayHistory(data);
            codeSurface.CaptureSelection(3);
            question.Text = Field(fixture, "question");
            stage = -2;
            for (int i = 0; i < 10; ++i) AppendMessage("Agent", Field(fixture, "detail"), false);
            lightMode.Checked = false;
            AppendMessage(Field(fixture, "longTitle"), Field(fixture, "longQuestion"));
            AppendMessage("Agent", Field(fixture, "first"));
            int originalWidth = side.SplitterDistance;
            int resizeFrame = 0;
            foreach (int offset in new[] { 0, 25, 50, 75, 50, 25, 0, -50, -100, -50, 0 }) {
                side.SplitterDistance = Math.Min(originalWidth + offset,
                    side.ClientSize.Width - side.Panel2MinSize - side.SplitterWidth);
                FollowChat();
                CaptureWindow("attachment-frame-" + (resizeFrame++).ToString("D3"));
                if (resizeFrame == 1) CaptureWindow("chat-long-attachment");
                if (conversation.HorizontalScroll.Visible || conversation.Controls.Cast<Control>()
                    .Any(row => row.Right > conversation.ClientSize.Width ||
                        row.Controls.Cast<Control>().Any(child => child.Right > row.ClientSize.Width))) {
                    File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), "Long source label overflows Chat at frame " + resizeFrame);
                    Environment.ExitCode = 1;
                    Close();
                    return;
                }
            }
            started = DateTime.UtcNow;
            divider = side.Panel2.Bounds;
            composer = question.RectangleToScreen(question.ClientRectangle);
            CaptureWindow("chat-before-send");
            Send(Request("ping"), ignored => {}, false);
            var newline = new KeyEventArgs(Keys.Shift | Keys.Enter);
            QuestionKeyDown(question, newline);
            if (newline.SuppressKeyPress || question.Text.Length == 0)
                throw new InvalidOperationException("Shift+Enter submitted a draft.");
            var submit = new KeyEventArgs(Keys.Enter);
            QuestionKeyDown(question, submit);
            if (!submit.SuppressKeyPress) throw new InvalidOperationException("Enter inserted a newline.");
            var sent = conversation.Controls.OfType<ReviewMessage>().Last();
            CaptureWindow("chat-sending");
            try { checkChatSize(); }
            catch (InvalidOperationException failure) {
                File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), failure.Message);
                Environment.ExitCode = 1;
                Close();
                return;
            }
            lightMode.Checked = true;
            if (question.Text.Length != 0 || !chatText.Last().Contains(Field(fixture, "question")) ||
                sent.Top < 0 || sent.Bottom > conversation.ClientSize.Height)
            {
                File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), "The submitted question is not visible while the service is busy.");
                Environment.ExitCode = 1;
                Close();
                return;
            }
            timer.Start();
        });
        timer.Tick += (sender, e) => {
            CaptureWindow("chat-frame-" + (frame++).ToString("D3"));
            checkChatSize();
            if ((DateTime.UtcNow - started).TotalSeconds > 12)
                throw new TimeoutException("Chat stalled in stage " + stage + " " + status.Text);
            if (stage == -2 && File.Exists(Path.Combine(root, "chat-prompt")) && busy && frame > 12)
                throw new InvalidOperationException("The agent turn blocks navigation.");
            if (busy) return;
            var stream = conversation.Controls.Find("streaming-answer", true).FirstOrDefault();
            switch (stage) {
            case -2:
                if (stream == null || !stream.Text.Contains(Field(fixture, "first"))) return;
                stopChat.PerformClick();
                stage++;
                break;
            case -1:
                if (chatToken != null) return;
                if (!chatText.Any(t => t.Contains("[Incomplete]")) || !sendChat.Enabled)
                    throw new InvalidOperationException("Cancellation lost the partial reply or blocked the next turn.");
                CaptureWindow("chat-stopped");
                question.Text = Field(fixture, "question");
                sendChat.PerformClick();
                if (question.Text.Length != 0 || !chatText.Last().Contains(Field(fixture, "question")))
                    throw new InvalidOperationException("The retry was not displayed immediately.");
                stage++;
                break;
            case 0:
                if (stream == null || !stream.Text.Contains(Field(fixture, "first"))) return;
                CaptureWindow("streaming-chat");
                if (!(stream is RichTextBox))
                    throw new InvalidOperationException("The streaming answer cannot be selected for copying.");
                var prose = (RichTextBox)stream;
                string excerpt = Field(fixture, "excerpt"), copied = "";
                readChatClipboard = () => copied;
                writeChatClipboard = value => copied = value;
                Action<Control, Keys> shortcut = (control, key) => {
                    control.Focus();
                    var args = new KeyEventArgs(Keys.Control | key);
                    typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic).Invoke(control, new object[] { args });
                    if (!args.SuppressKeyPress) throw new InvalidOperationException("Unhandled chat shortcut " + key);
                };
                var sent = conversation.Controls.OfType<ReviewMessage>().First(item => item.Body.Contains("When does"));
                shortcut(sent, Keys.C);
                if (copied != sent.Body) throw new InvalidOperationException("Could not copy the whole question.");
                prose.Select(prose.Text.IndexOf(excerpt, StringComparison.Ordinal), excerpt.Length);
                shortcut(prose, Keys.C);
                question.Text = "Why replace me?";
                question.Select(4, 10);
                shortcut(prose, Keys.V);
                if (question.Text != "Why " + excerpt + "?" || !prose.Text.Contains(excerpt) || !question.Focused)
                    throw new InvalidOperationException("Paste did not replace the selected draft text.");
                question.SelectAll();
                shortcut(sent, Keys.V);
                if (question.Text != excerpt) throw new InvalidOperationException("Paste from a sent message failed.");
                CaptureWindow("chat-pasted");
                CaptureWindow("chat-frame-" + (frame++).ToString("D3"));
                question.Clear();
                surface.Focus();
                // Exercise navigation before the status request can complete on the UI thread.
                PollChat();
                OnKeyDown(new KeyEventArgs(Keys.Right));
                stage++;
                break;
            case 1:
                if (!path.Text.EndsWith(Field(fixture, "nextFile")) || !codeSurface.SelectedText.Equals(""))
                    throw new InvalidOperationException("Navigation left stale Chat context.");
                gate("more");
                stage++;
                break;
            case 2:
                if (stream == null || stream.Text.Length < 1000) return;
                if (stream.Parent.Bottom > conversation.ClientSize.Height + 4)
                    throw new InvalidOperationException("The streamed reply did not follow its last line.");
                CaptureWindow("chat-following");
                CaptureWindow("wheel-000");
                wheelStart = conversation.AutoScrollPosition.Y;
                WheelChat(stream, 1);
                stage = 20;
                break;
            case 20:
                if (conversation.AutoScrollPosition.Y <= wheelStart)
                    throw new InvalidOperationException("Wheel over a reply failed to scroll up.");
                CaptureWindow("wheel-001");
                WheelChat(question, 160);
                stage = 21;
                break;
            case 21:
                if (conversation.AutoScrollPosition.Y != 0)
                    throw new InvalidOperationException("Wheel routed to the composer missed chat.");
                CaptureWindow("wheel-002");
                stage = 2;
                length = stream.Text.Length;
                gate("bottom");
                stage++;
                break;
            case 3:
                if (stream == null || stream.Text.Length <= length) return;
                if (conversation.AutoScrollPosition.Y != 0)
                    throw new InvalidOperationException("Reading earlier messages was interrupted.");
                CaptureWindow("chat-scrolled-up");
                CaptureWindow("wheel-003");
                WheelChat(question, -1);
                stage = 22;
                break;
            case 22:
                if (conversation.AutoScrollPosition.Y >= 0)
                    throw new InvalidOperationException("Wheel failed to scroll down.");
                CaptureWindow("wheel-004");
                WheelChat(stream, -160);
                stage = 23;
                break;
            case 23:
                if (conversation.DisplayRectangle.Bottom > conversation.ClientSize.Height + 4)
                    throw new InvalidOperationException("Wheel failed to return to latest.");
                CaptureWindow("wheel-005");
                stage = 3;
                gate("finish");
                stage++;
                break;
            case 4:
                if (chatToken != null) return;
                if (!chatText.Any(t => t.Contains(Field(fixture, "last"))))
                    throw new InvalidOperationException("The final text is missing.");
                CaptureWindow("chat-final");
                Send(Request("history"), data => {
                    DisplayHistory(data);
                    if (!chatText.Any(t => t.Contains("Review.tsx") && t.Contains("L2")))
                        throw new InvalidOperationException("History lost the selected attachment.");
                    conversation.AutoScrollPosition = Point.Empty;
                    CaptureWindow("chat-restored");
                    timer.Dispose();
                    Close();
                });
                stage++;
                break;
            }
        };
    }

    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);

    void CaptureIdentifier(Point at)
    {
        var xy = new IntPtr((at.Y << 16) | at.X);
        foreach (int msg in new[] { 0x201, 0x202, 0x203, 0x202 })
            SendMessage(codeSurface.Handle, msg, new IntPtr(msg == 0x202 ? 0 : 1), xy);
        CaptureWindow("identifier-selection");
        if (codeSurface.SelectedText != "prepareModel")
            throw new InvalidOperationException("Double-click lost the identifier on mouse release.");
        var keys = new byte[256];
        GetKeyboardState(keys);
        var held = (byte[])keys.Clone();
        held[(int)Keys.ControlKey] = 128;
        Action<Control, Keys> press = (control, key) => {
            var msg = Message.Create(control.Handle, 0x100, (IntPtr)key, IntPtr.Zero);
            if (!control.PreProcessMessage(ref msg))
                SendMessage(control.Handle, 0x100, (IntPtr)key, IntPtr.Zero);
        };
        bool testClipboard = Environment.GetEnvironmentVariable("CODE_FLOW_TEST_CLIPBOARD") == "1" &&
            Clipboard.GetDataObject().GetFormats(false).All(format => format == DataFormats.UnicodeText);
        var previous = testClipboard ? Clipboard.GetText() : "";
        try {
            SetKeyboardState(held);
            if (testClipboard) {
                press(codeSurface, Keys.C);
                if (Clipboard.GetText() != "prepareModel") throw new InvalidOperationException("Ctrl+C failed.");
            }
            press(codeSurface, Keys.F);
            if (!searchBar.Visible || searchEntry.Text != "prepareModel")
                throw new InvalidOperationException("Ctrl+F missed double-click selection.");
            if (testClipboard) {
                searchEntry.Clear();
                press(searchEntry, Keys.V);
                if (searchEntry.Text != "prepareModel") throw new InvalidOperationException("Copy/paste failed.");
                CaptureWindow("identifier-paste");
            }
        } finally {
            SetKeyboardState(keys);
            if (testClipboard && Clipboard.GetText() == "prepareModel") {
                if (previous.Length == 0) Clipboard.Clear();
                else Clipboard.SetText(previous);
            }
        }
        CloseDiffSearch();
    }

    void CaptureDefinitions()
    {
        var timer = new Timer { Interval = 180 };
        int stage = 0;
        var started = DateTime.UtcNow;
        timer.Tick += (sender, e) => {
            var dialog = OwnedForms.FirstOrDefault(form => form.Visible);
            try {
                if ((DateTime.UtcNow - started).TotalSeconds > 12)
                    throw new TimeoutException("Definition lookup stalled at " + stage + " " + status.Text);
                if (busy) return;
                if (stage == 0) {
                    var request = Request("select", "index", 0);
                    request["step"] = 1;
                    stage++;
                    SendReview(request);
                    return;
                }
                if (stage == 5) { timer.Dispose(); Close(); return; }
                if (stage == 2 && !showingFolderMap) {
                    if (dialog != null || !path.Text.EndsWith("model.ts") || Field(editorTarget, "line") != "39" ||
                        Field(editorTarget, "column") != "17" || !searchBar.Visible)
                        throw new InvalidOperationException("Ctrl+click failed to jump to the changed declaration.");
                    CaptureWindow("identifier-definition");
                    stage = 6;
                    CloseDiffSearch();
                    return;
                }
                if (stage == 6) {
                    if (searchBar.Visible || index != 0 || !path.Text.EndsWith("Review.tsx"))
                        throw new InvalidOperationException("Could not return from declaration.");
                    CaptureWindow("identifier-return");
                    stage = 1;
                    SendReview(Request("select", "index", items.FindIndex(item => Field(item, "kind") == "file" &&
                        Field(item, "path").EndsWith("Review.tsx"))));
                    return;
                }
                if (stage == 1 || stage == 3) {
                    bool text = stage == 3;
                    var control = text ? (Control)diff : codeSurface;
                    Point at;
                    if (text) {
                        int offset = diff.Text.IndexOf("prepareModel(document)", StringComparison.Ordinal);
                        if (offset < 0) throw new InvalidOperationException("Text view missing imported call");
                        at = diff.GetPositionFromCharIndex(offset + 2);
                    } else at = codeSurface.CaptureSymbol("prepareModel");
                    if (!showingFolderMap) CaptureIdentifier(at);
                    CaptureWindow(text ? "text-call" : "gpu-call");
                    if (!text) Send(Request("ping"), ignored => {}, false);
                    var state = new byte[256];
                    GetKeyboardState(state);
                    var held = (byte[])state.Clone();
                    held[(int)Keys.ControlKey] = 128;
                    stage++;
                    try {
                        SetKeyboardState(held);
                        var click = new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y + 1, 0);
                        control.GetType().GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.NonPublic).Invoke(control, new object[] { click });
                    } finally { SetKeyboardState(state); }
                    return;
                }
                if (dialog == null) return;
                var code = dialog.Controls[0].Controls.OfType<RichTextBox>().Single();
                CaptureWindow(stage == 2 ? "definition-gpu" : "definition-text", dialog);
                int declaration = code.Text.IndexOf("prepareModel", StringComparison.Ordinal);
                if (declaration < 0 || !code.ClientRectangle.Contains(code.GetPositionFromCharIndex(declaration)))
                    throw new InvalidOperationException("Declaration at L39 is not highlighted in view");
                if (code.SelectionLength != 0) throw new InvalidOperationException("System selection masks definition syntax.");
                var colors = new HashSet<int>();
                foreach (string token in new[] { "// Prepare", "export", "prepareModel", "Draft", "document.name" }) {
                    code.Select(code.Text.IndexOf(token, StringComparison.Ordinal), 1);
                    colors.Add(code.SelectionColor.ToArgb());
                    if (token == "prepareModel" && code.SelectionBackColor.ToArgb() != ReviewStyle.Selected.ToArgb())
                        throw new InvalidOperationException("Missing declaration tint.");
                }
                if (colors.Count != 5) throw new InvalidOperationException("Definition syntax colors missing.");
                if (stage == 4) {
                    stage++;
                    dialog.Controls[0].Controls.OfType<FlowLayoutPanel>().Single().Controls
                        .OfType<Button>().Single(button => button.Text == "Open in Zed").PerformClick();
                    return;
                }
                dialog.Close();
                stage++;
                lightMode.Checked = false;
                codeSurface.Visible = false;
                diff.Visible = true;
                Render(visualState);
            } catch (Exception failure) {
                timer.Dispose();
                File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), failure.ToString());
                Environment.ExitCode = 1;
                if (dialog != null) dialog.Close();
                Close();
            }
        };
        timer.Start();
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
            if (Environment.GetEnvironmentVariable("CODE_FLOW_DEFINITION_FIXTURE") == "1") {
                CaptureDefinitions();
                return;
            }
            if (Environment.GetEnvironmentVariable("CODE_FLOW_SOURCE_FIXTURE") == "1") {
                lightMode.Checked = false;
                var timer = new Timer { Interval = 200 };
                int frame = 0;
                timer.Tick += (sender, e) => {
                    if (busy) return;
                    CaptureWindow("source-frame-" + frame.ToString("D3"));
                    if (++frame == 3) Navigate(1, "step");
                    if (frame == 6) Navigate(-1, "step");
                    if (frame == 9) {
                        timer.Dispose();
                        var flow = (Dictionary<string, object>)Value(visualState, "flow_diff");
                        codeSurface.CaptureSelection(Convert.ToInt32(Value(flow, "row")));
                        var first = (Dictionary<string, object>)Value(codeSurface.SelectedRange, "first");
                        if (Field(first, "line") != "6" || Field(first, "side") != "head" ||
                            !codeSurface.SelectedFile.EndsWith("Review.tsx")) {
                            File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), "Source attachment lost its line or side.");
                            Environment.ExitCode = 1;
                        }
                        Close();
                    }
                };
                timer.Start();
                return;
            }
            if (Environment.GetEnvironmentVariable("CODE_FLOW_CHAT_FIXTURE") != null) {
                CaptureSearchReturn();
                return;
            }
            if (Environment.GetEnvironmentVariable("CODE_FLOW_OFFLINE_APPROVAL") == "1") {
                CaptureApprovalKeys();
                return;
            }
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

    // Run only with an isolated state copy. Navigation updates the review position.
    void CheckOverviewAction()
    {
        var action = pullRequestOverview.Controls[0].Controls.OfType<ReviewButton>()
            .Single(button => button.Text == "Review by flow");
        int bottom = PointToClient(action.PointToScreen(new Point(0, action.Height))).Y;
        if (bottom > Math.Min(ClientSize.Height, 700))
            throw new InvalidOperationException("Review by flow fell below the laptop viewport at " + bottom);
    }

    void CaptureSavedReview()
    {
        if (Environment.GetEnvironmentVariable("CODE_FLOW_CAPTURE_ISOLATED") != "1")
            throw new InvalidOperationException("Run the saved review capture through windows_saved_review.py.");
        Directory.CreateDirectory(captureDirectory);
        SendReview(Request("resume"), () => {
            if (visualState == null || reviewReport == null || generationTimer.Enabled)
                throw new InvalidOperationException("A completed comparison with a saved report is required.");
            var overview = (Dictionary<string, object>)Value(visualState, "overview");
            var titles = ArrayField(overview, "flows").Cast<Dictionary<string, object>>()
                .Select(f => Field(f, "title")).ToArray();
            if (!flowPicker.Items.Cast<string>().SequenceEqual(titles))
                throw new InvalidOperationException("The saved plan and picker disagree.");
            var checks = new Queue<Action>();
            checks.Enqueue(() => ShowOverview(false));
            checks.Enqueue(() => { CaptureWindow("saved-overview"); CheckOverviewAction(); OpenFlowReview(); });
            checks.Enqueue(() => { CaptureWindow("saved-first"); if (side.Panel2Collapsed) ToggleChat(); });
            checks.Enqueue(() => CaptureWindow("saved-sidebar"));
            foreach (var button in reviewFindings.Controls.OfType<Button>().ToArray()) {
                int number = (int)button.Tag;
                var finding = (Dictionary<string, object>)ArrayField(reviewReport, "findings")[number];
                var target = (Dictionary<string, object>)Value(finding, "target");
                checks.Enqueue(() => {
                    var link = reviewFindings.Controls.OfType<Button>().Single(b => Equals(b.Tag, number));
                    link.PerformClick();
                });
                checks.Enqueue(() => {
                    if (!Equals(Value(items[index], "group"), Value(target, "flow")) ||
                        !Equals(Value(items[index], "node"), Value(target, "node")) ||
                        (Value(target, "step") != null && !Equals(Value(visualState, "step"), Value(target, "step"))) ||
                        Field(visualState, "path") != Field(items[index], "path"))
                        throw new InvalidOperationException("Saved finding missed its source: " + number);
                    CaptureWindow("saved-finding-" + number);
                    var link = reviewFindings.Controls.OfType<Button>().Single(b => Equals(b.Tag, number));
                    var detail = reviewFindings.Controls[reviewFindings.Controls.IndexOf(link) + 1];
                    int top = reviewFindings.Top + link.Top;
                    if (!((ReviewButton)link).CurrentFinding || (number == 0 && reviewFindings.Top < 0) ||
                        top < 0 || (detail.Bottom - link.Top + 35 < conversation.ClientSize.Height &&
                        reviewFindings.Top + detail.Bottom > conversation.ClientSize.Height))
                        throw new InvalidOperationException("The selected finding detail was outside the sidebar: " + number);
                });
            }
            checks.Enqueue(() => { if (!side.Panel2Collapsed) ToggleChat(); });
            for (int i = 0; i < titles.Length; ++i) {
                int slot = i;
                checks.Enqueue(() => ShowOverview(false));
                checks.Enqueue(() => {
                    var plan = pullRequestOverview.Controls[0];
                    var link = plan.Controls.Find("open-diagram", true).OfType<Button>()
                        .Single(b => b.Text == titles[slot]);
                    pullRequestOverview.ScrollControlIntoView(link);
                    if (slot == 0) CaptureWindow("saved-plan");
                    link.PerformClick();
                });
                checks.Enqueue(() => {
                    if (pullRequestOverview.Visible || flowPicker.SelectedIndex != slot || index != flowStarts[titles[slot]] || Field(visualState, "active_flow_title") != titles[slot])
                        throw new InvalidOperationException("The picker skipped a saved diagram.");
                    CaptureWindow("saved-flow-" + slot);
                });
            }
            var timer = new Timer { Interval = 115 };
            var deadline = DateTime.UtcNow.AddSeconds(55);
            int frame = 0;
            timer.Tick += (sender, e) => {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Saved review replay stalled.");
                CaptureWindow("saved-frame-" + (frame++).ToString("D3"));
                if (busy || frame % 2 == 0 || (pullRequestOverview.Visible && overviewTimer.Enabled)) return;
                if (checks.Count > 0) { checks.Dequeue()(); return; }
                timer.Dispose();
                Close();
            };
            timer.Start();
        });
    }

    void ActivateInboxCard(string action)
    {
        pullRequestGrid.Focus();
        pullRequestGrid.CurrentCell = pullRequestGrid[0, 0];
        var cell = pullRequestGrid.GetCellDisplayRectangle(0, 0, false);
        Action<int, bool> click = (offset, twice) => {
            var xy = new IntPtr(((cell.Top + offset) << 16) | (cell.Left + 145));
            foreach (int msg in twice ? new[] { 0x201, 0x202, 0x203, 0x202 } : new[] { 0x201, 0x202 })
                SendMessage(pullRequestGrid.Handle, msg, new IntPtr(msg == 0x202 ? 0 : 1), xy);
        };
        int top = StackHeaderHeight(0);
        click(10, true);
        click(top + 50, false);
        if (busy) throw new InvalidOperationException("Header or single body click opened a PR.");
        if (action == "enter") {
            var msg = Message.Create(pullRequestGrid.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            if (!pullRequestGrid.PreProcessMessage(ref msg))
                SendMessage(pullRequestGrid.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
        } else {
            if (action == "poll") Send(Request("ping"), ignored => {}, false);
            click(top + (action == "title" ? 22 : 50), action != "title");
            if (action == "poll") {
                // Simulate a refreshed list putting another PR in the clicked row.
                shownPullRequests[0] = new Dictionary<string, object>(shownPullRequests[0]);
                shownPullRequests[0]["number"] = 777;
            }
        }
    }

    void CaptureProgressiveReview()
    {
        Directory.CreateDirectory(captureDirectory);
        ShowOverview(true);
        ShowPullRequestList();
        var openAction = Environment.GetEnvironmentVariable("CODE_FLOW_OPEN_ACTION");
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
            updatedInbox = "10:34:12";
            stackGoals["17"] = Field(members[0], "stackGoal");
            stackCoverage["17"] = members.Length;
            FilterPullRequests();
            CaptureWindow("stack-light");
            lightMode.Checked = false;
            CaptureWindow("dark-stack");
            fetchingPullRequests = true;
            FilterPullRequests();
            CaptureWindow("stack-refreshing");
            if (!homeDetail.Text.Contains("reviews and merges"))
                throw new InvalidOperationException("Refresh does not explain what GitHub is checking.");
            fetchingPullRequests = false;
            FilterPullRequests();
            if (!homeDetail.Text.Contains("Updated")) throw new InvalidOperationException("Refresh time missing.");
            CaptureWindow("stack-updated");
            using (var error = BuildReviewDialog("Couldn’t open review",
                "Review checkout not found. Set CODE_FLOW_REVIEW_ROOT to a separate clone of your repository.", null))
                CaptureWindow("open-error", error);
            pullRequestSearch.Text = "feature/history";
            CaptureWindow("dark-stack-filtered");
            pullRequestSearch.Clear();
            CaptureWindow("dark-stack-restored");
            lightMode.Checked = true;
            updatedInbox = "";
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
                ActivateInboxCard(openAction ?? "poll");
                stage++;
                break;
            case 1:
                if (visualState == null || Field(visualState, "pr") != "42") {
                    throw new InvalidOperationException("Inbox failed to open PR 42 via " + (openAction ?? "double-click while polling"));
                }
                if (openAction != null) {
                    CaptureWindow("opened-" + openAction);
                    clock.Dispose();
                    Close();
                    return;
                }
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
                generatedOverview = json.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(Path.Combine(Path.GetDirectoryName(fixture), "long-overview.fixture.json")));
                string originalNotice = generationNotice;
                generationNotice = "00:02 · Tracing Correct or cancel an invoice · Review model · Effort medium · Receiving output · Codex ACP";
                UpdateFlowNotice();
                var originalItems = items;
                items = goals.Where(g => Equals(Value(g, "ready"), true)).Select(g =>
                    new Dictionary<string, object> { { "kind", "box" }, { "flow", Field(g, "title") } }).ToList();
                PullRequestCard(sample);
                if (pullRequestOverview.Controls[0].Controls.Find("open-diagram", true).Length != 2)
                    throw new InvalidOperationException("Only the two ready titles should be links.");
                CaptureWindow("long-overview");
                var stages = pullRequestOverview.Controls.Find("data-stage", true);
                if (!pullRequestOverview.Controls.Find("data-definition", true).Any(c => c.Text.Contains("documents.ts") && c.Text.Contains("463")) ||
                    stages.Length != 3 || stages.Any(c => c.Width < 100 || c.Height < 40 ||
                    c.Controls.Cast<Control>().Any(item => item.Right > c.Width || item.Bottom > c.Height))) {
                    File.WriteAllText(Path.Combine(captureDirectory, "failure.txt"), "Data journey missing or clipped.");
                    Environment.ExitCode = 1;
                    Close();
                    return;
                }
                CheckOverviewAction();
                lightMode.Checked = false;
                CaptureWindow("long-overview-dark");
                lightMode.Checked = true;
                var headers = pullRequestOverview.Controls[0].Controls.Find("review-goal", true).OfType<Button>().ToList();
                if (headers.Count != 6) throw new InvalidOperationException("Expected six diagrams covering 22 paths.");
                pullRequestOverview.ScrollControlIntoView(headers.Last());
                CaptureWindow("review-goals");
                int previousIndex = index;
                headers[0].PerformClick();
                var paths = pullRequestOverview.Controls[0].Controls.OfType<Label>()
                    .Where(l => l.Name == "review-path").ToList();
                if (paths.Count != 22 || paths.Count(l => l.Visible) != 4)
                    throw new InvalidOperationException("Expanding a goal must reveal its paths only.");
                CaptureWindow("review-goals-open");
                headers[0].PerformClick();
                if (paths.Any(l => l.Visible)) throw new InvalidOperationException("Goal stayed expanded.");
                if (index != previousIndex || busy) throw new InvalidOperationException("Expanding paths changed the selection.");
                generationNotice = originalNotice;
                UpdateFlowNotice();
                items = originalItems;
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
                var threads = chat.Controls.Find("chat-threads", true).OfType<ComboBox>().SingleOrDefault();
                if (threads == null || threads.Items.Count < 2)
                    throw new InvalidOperationException("Missing finding conversation.");
                question.Text = "General draft";
                threads.SelectedIndex = 1;
                stage = 41;
                break;
            case 41:
                if (question.Text != "" || reviewFindings == null ||
                    !reviewFindings.Controls.Cast<Control>().Any(c => c.Text == "Finding 1"))
                    throw new InvalidOperationException("Wrong finding thread or leaked draft.");
                CaptureWindow("finding-thread");
                chat.Controls.Find("chat-threads", true).OfType<ComboBox>().Single().SelectedIndex = 0;
                stage = 42;
                break;
            case 42:
                if (question.Text != "General draft") throw new InvalidOperationException("General draft lost.");
                question.Clear();
                CaptureWindow("general-chat-return");
                stage = 4;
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
                lightMode.Checked = true;
                side.SplitterDistance = (int)(side.Width * .775);
                ClearProgressiveReview();
                SendReview(Request("resume"));
                stage = 10;
                break;
            case 10:
                if (reviewReport == null || reviewFindings == null || generationTimer.Enabled)
                    throw new InvalidOperationException("Reopening a complete comparison must restore the review.");
                CaptureWindow("restored-findings");
                var firstFinding = (Dictionary<string, object>)ArrayField(reviewReport, "findings")[0];
                var savedTitle = firstFinding["title"];
                var savedDetail = firstFinding["detail"];
                var longFinding = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(
                    Path.Combine(Path.GetDirectoryName(inboxFixture), "finding.fixture.json")));
                var shortDescription = visualState["active_flow_description"];
                visualState["active_flow_description"] = longFinding["flow"];
                UpdateFlowNotice();
                firstFinding["title"] = longFinding["title"];
                firstFinding["detail"] = longFinding["detail"];
                ShowAutomaticFindings();
                ++reportRevision;
                RenderMap(visualState);
                CaptureWindow("long-finding");
                lightMode.Checked = false;
                CaptureWindow("long-finding-dark");
                lightMode.Checked = true;
                var noticeSize = flowNotice.GetPreferredSize(new Size(flowNotice.Width, 0));
                if (!flowNotice.Visible || !flowNotice.Text.EndsWith("verified.") || flowNotice.Height < noticeSize.Height)
                    throw new InvalidOperationException("The flow explanation was clipped at " + flowNotice.Height +
                        "px and needs " + noticeSize.Height + "px.");
                var fullSize = ClientSize;
                ClientSize = new Size(1280, 760);
                CaptureWindow("long-explanation-laptop");
                if (conversation.HorizontalScroll.Visible || reviewFindings.Right > conversation.ClientSize.Width ||
                    !question.Visible || question.Bottom > chat.ClientSize.Height)
                    throw new InvalidOperationException("Chat overflow at laptop width. Viewport " +
                        conversation.ClientSize + ", scroll " + conversation.DisplayRectangle + ", report " +
                        reviewFindings.Bounds + ", children " + string.Join(", ", conversation.Controls
                            .Cast<Control>().Select(c => c.GetType().Name + c.Bounds)));
                if (flowNotice.Height < flowNotice.GetPreferredSize(new Size(flowNotice.Width, 0)).Height ||
                    flowNotice.Width > noticeViewport.ClientSize.Width || noticeViewport.VerticalScroll.Visible)
                    throw new InvalidOperationException("The explanation was clipped after resizing.");
                ClientSize = fullSize;
                visualState["active_flow_description"] = string.Join(" ", Enumerable.Repeat(flowNotice.Text, 6));
                UpdateFlowNotice();
                if (!noticeViewport.VerticalScroll.Visible || noticeViewport.HorizontalScroll.Visible ||
                    noticeViewport.Height > 4 * flowNotice.Font.Height + flowNotice.Padding.Vertical)
                    throw new InvalidOperationException("The long explanation must scroll vertically inside the header.");
                noticeViewport.AutoScrollPosition = new Point(0, flowNotice.Height);
                CaptureWindow("long-description-end");
                visualState["active_flow_description"] = shortDescription;
                UpdateFlowNotice();
                if (noticeViewport.AutoScrollPosition.Y != 0 || noticeViewport.Height != 32)
                    throw new InvalidOperationException("The next short explanation did not reset its height or scroll.");
                var longLink = reviewFindings.Controls.OfType<Button>().First();
                if (longLink.Height < 48 || longLink.Right > conversation.ClientSize.Width ||
                    !reviewFindings.Controls.OfType<Label>().Any(l => l.Text.Contains("Medium priority")))
                    throw new InvalidOperationException("The long finding was clipped or its priority was unexplained.");
                firstFinding["title"] = savedTitle;
                firstFinding["detail"] = savedDetail;
                ShowAutomaticFindings();
                ++reportRevision;
                RenderMap(visualState);
                if (!surface.ClickFinding(0))
                    throw new InvalidOperationException("The saved map finding is missing after resume.");
                stage = 11;
                break;
            case 11:
                if (!path.Text.EndsWith("publish.ts"))
                    throw new InvalidOperationException("A saved finding opened the wrong file.");
                var stateRoot = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
                var cache = Path.Combine(stateRoot, "code-flow", "authored-flows-v15");
                var bundleFile = Directory.GetFiles(cache, "*.json").Single();
                var bundle = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(bundleFile));
                bundle["flows"] = ArrayField(bundle, "flows").Reverse().ToArray();
                var reversed = Path.Combine(captureDirectory, "second-finished-first.json");
                File.WriteAllText(reversed, json.Serialize(bundle));
                SendReview(Request("import-flow", "path", reversed));
                stage = 7;
                break;
            case 7:
                CaptureWindow("recovered-order");
                if (flowPicker.SelectedIndex != 1 || !path.Text.EndsWith("publish.ts") ||
                    Convert.ToString(flowPicker.Items[0]) != "Prepare the draft")
                    throw new InvalidOperationException("Recovery reordered the picker or lost the selected source.");
                Navigate(-1, "flow");
                stage++;
                break;
            case 8:
                CaptureWindow("recovered-order-previous");
                if (flowPicker.SelectedIndex != 0 || !path.Text.EndsWith("Review.tsx"))
                    throw new InvalidOperationException("Backward navigation skipped the retried first diagram.");
                Navigate(1, "flow");
                stage++;
                break;
            case 9:
                CaptureWindow("recovered-order-forward");
                if (flowPicker.SelectedIndex != 1 || !path.Text.EndsWith("publish.ts"))
                    throw new InvalidOperationException("Forward navigation lost the second diagram.");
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
        var sampleDefinition = Request("open-in-zed", "path", "pkgs/docs-worker/src/publish.ts");
        sampleDefinition["line"] = 1;
        sampleDefinition["syntax"] = new object[] {
            new object[] { "keyword", 0, 0, 6 }, new object[] { "keyword", 0, 7, 12 },
            new object[] { "definition", 0, 13, 20 }, new object[] { "constant", 0, 29, 33 }
        };
        using (var definition = BuildReviewDialog("publish", "pkgs/docs-worker/src/publish.ts:1",
            "export const publish = () => true;", false, sampleDefinition))
            CaptureWindow("definition", definition);
        ShowOverview(false);
        CaptureWindow("overview");
        ShowOverview(true);
        CaptureWindow("dashboard");
        if (!side.Panel2Collapsed) ToggleChat();
        OpenFolders(() => {
            CaptureWindow("folders");
            CaptureFolderMoves();
        });
    }

    void CaptureFolderMoves()
    {
        var moves = new Queue<Tuple<Keys, string, string>>();
        moves.Enqueue(Tuple.Create(Keys.Down, "model.spec.ts", "folders-down"));
        moves.Enqueue(Tuple.Create(Keys.Right, "Review.tsx", "folders-right"));
        moves.Enqueue(Tuple.Create(Keys.Down, "Review.tsx", "folders-boundary"));
        moves.Enqueue(Tuple.Create(Keys.Left, "document.ts", "folders-left"));
        moves.Enqueue(Tuple.Create(Keys.V, "model.spec.ts", "folders-advanced"));
        moves.Enqueue(Tuple.Create(Keys.Up, "document.ts", "folders-up"));
        moves.Enqueue(Tuple.Create(Keys.Space, "document.ts", "folders-undone"));
        var timer = new Timer { Interval = 90 };
        var deadline = DateTime.UtcNow.AddSeconds(20);
        int frame = 0;
        Tuple<Keys, string, string> expected = null;
        timer.Tick += (sender, e) => {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Folder navigation stalled.");
            CaptureWindow("folder-frame-" + (frame++).ToString("D3"));
            if (busy || frame % 3 != 0) return;
            if (expected != null) {
                if (!Field(visualState, "path").EndsWith("/" + expected.Item2))
                    throw new InvalidOperationException("Wrong folder destination in " + expected.Item3);
                if ((expected.Item1 == Keys.Up || expected.Item1 == Keys.Space) &&
                    Equals(Value(items[index], "approved"), true) != (expected.Item1 == Keys.Up))
                    throw new InvalidOperationException("Folder approval did not persist correctly.");
                CaptureWindow(expected.Item3);
            }
            if (moves.Count > 0) {
                expected = moves.Dequeue();
                var key = new KeyEventArgs(expected.Item1);
                OnKeyDown(key);
                if (!key.SuppressKeyPress) throw new InvalidOperationException("Ignored folder key " + expected.Item1);
                return;
            }
            timer.Dispose();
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
        };
        timer.Start();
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
                bool alreadyShown = dialog.Visible;
                if (!alreadyShown) {
                    dialog.Opacity = 0;
                    dialog.Show(this);
                }
                var content = dialog.Controls[0];
                using (var modal = new Bitmap(content.Width, content.Height))
                using (var graphics = Graphics.FromImage(bitmap))
                using (var shade = new SolidBrush(Color.FromArgb(85, 25, 37, 52))) {
                    content.DrawToBitmap(modal, new Rectangle(0, 0, modal.Width, modal.Height));
                    CaptureRichText(modal, content, Point.Empty, content.ClientRectangle);
                    graphics.FillRectangle(shade, 0, 0, bitmap.Width, bitmap.Height);
                    graphics.DrawImageUnscaled(modal, (bitmap.Width - modal.Width) / 2, (bitmap.Height - modal.Height) / 2);
                }
                if (!alreadyShown) dialog.Hide();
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

    [DllImport("gdi32.dll")]
    static extern int SaveDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern bool RestoreDC(IntPtr dc, int state);

    [DllImport("gdi32.dll")]
    static extern int IntersectClipRect(IntPtr dc, int left, int top, int right, int bottom);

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
                int state = SaveDC(hdc);
                try {
                    // EM_FORMATRANGE draws directly into the HDC, bypassing the
                    // managed Graphics clip for partially scrolled messages.
                    IntersectClipRect(hdc, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                    var page = new TextPage { Surface = hdc, Target = hdc, Content = area, Page = area,
                        First = text.GetCharIndexFromPosition(Point.Empty), Last = -1 };
                    SendMessage(text.Handle, FormatRange, new IntPtr(1), ref page);
                    SendMessage(text.Handle, FormatRange, IntPtr.Zero, IntPtr.Zero);
                } finally { RestoreDC(hdc, state); graphics.ReleaseHdc(hdc); }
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
