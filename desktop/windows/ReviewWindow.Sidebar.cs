using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow : IMessageFilter
{
    double chatWheelRemainder;

    bool IMessageFilter.PreFilterMessage(ref Message message)
    {
        const int WmMouseWheel = 0x020A;
        if (message.Msg != WmMouseWheel || !conversation.Visible || !Enabled) return false;
        var targetControl = Control.FromChildHandle(message.HWnd);
        if (targetControl == null || targetControl.FindForm() != this) return false;

        // Wheel messages can target the focused editor even with the pointer over a reply.
        long position = message.LParam.ToInt64();
        var pointer = new Point(unchecked((short)position), unchecked((short)(position >> 16)));
        if (!conversation.RectangleToScreen(conversation.ClientRectangle).Contains(pointer)) return false;

        int lines = SystemInformation.MouseWheelScrollLines;
        int height = conversation.ClientSize.Height;
        int bottom = Math.Max(0, conversation.DisplayRectangle.Height - height);
        double pixels = lines < 0 ? height : lines * conversation.Font.Height;
        int delta = unchecked((short)(message.WParam.ToInt64() >> 16));
        double offset = -conversation.AutoScrollPosition.Y + chatWheelRemainder - pixels * delta / 120.0;
        offset = Math.Max(0, Math.Min(bottom, offset));
        int next = (int)Math.Round(offset);
        chatWheelRemainder = offset - next;
        if (next != -conversation.AutoScrollPosition.Y)
            conversation.AutoScrollPosition = new Point(0, next);
        return true;
    }

    Button stopChat, sendChat;
    Label chatRuntime;
    RichTextBox streamedReply;
    ReviewMessage streamingCard;
    string runtimeName = "";
    readonly Timer chatTimer = new Timer { Interval = 120 };
    string chatToken;
    Action<bool> pendingChat;
    bool sidebarRepaintPending;
    bool chatHistoryPending;
    readonly Label chatHeading = new Label { Text = "Review chat \u00b7 Codex ACP", Font = ReviewStyle.Mono,
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    readonly ComboBox chatThreads = new ReviewPicker { Name = "chat-threads", AccessibleName = "Chat thread",
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 540 };
    int chatFinding = -1;
    readonly Dictionary<int, string> threadDrafts = new Dictionary<int, string>();

    string ChatScope()
    {
        return Field(visualState, "pr") + "|" + Field(visualState, "branch") + "|" + Field(visualState, "head") + "|" + chatFinding;
    }

    void ResetThreads()
    {
        chatThreads.SelectedIndexChanged -= ChangeThread;
        chatThreads.Items.Clear();
        chatThreads.Items.Add("General PR chat");
        if (reviewReport != null)
            foreach (var finding in ArrayField(reviewReport, "findings").Cast<Dictionary<string, object>>())
                chatThreads.Items.Add(chatThreads.Items.Count + ". " + Field(finding, "title"));
        chatThreads.SelectedIndex = 0;
        chatHeading.Visible = chatThreads.Items.Count == 1;
        chatThreads.Visible = chatThreads.Items.Count > 1;
        chatThreads.Enabled = chatToken == null && chatThreads.Items.Count > 1;
        chatFinding = -1;
        threadDrafts.Clear();
        chatThreads.SelectedIndexChanged += ChangeThread;
    }

    void ChangeThread(object sender, EventArgs args)
    {
        int next = chatThreads.SelectedIndex - 1;
        if (next == chatFinding) return;
        if (busy || chatToken != null) { chatThreads.SelectedIndex = chatFinding + 1; return; }
        threadDrafts[chatFinding] = question.Text;
        chatFinding = next;
        string draft;
        question.Text = threadDrafts.TryGetValue(next, out draft) ? draft : "";
        var request = Request("history");
        if (next >= 0) request["chat_finding"] = next;
        var scope = ChatScope();
        displayedChat = null;
        DisplayHistory(new Dictionary<string, object>());
        Send(request, data => {
            if (data == null || scope != ChatScope()) return;
            displayedChat = scope;
            DisplayHistory(data);
            FollowChat();
        });
    }

    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr window, IntPtr rect, IntPtr region, uint flags);

    void RepaintSidebarLayout()
    {
        if (sidebarRepaintPending || !IsHandleCreated || IsDisposed) return;
        sidebarRepaintPending = true;
        BeginInvoke((Action)(() => {
            sidebarRepaintPending = false;
            if (IsDisposed) return;
            // Invalidate the parent and child HWNDs together after the splitter has
            // moved the two DirectX surfaces and the native sidebar controls.
            const uint invalidate = 0x0001, erase = 0x0004, children = 0x0080, updateNow = 0x0100;
            RedrawWindow(workspace.Handle, IntPtr.Zero, IntPtr.Zero, invalidate | erase | children | updateNow);
        }));
    }
    void SetupSidebar()
    {
        var sidebar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Margin = Padding.Empty, Padding = Padding.Empty, Tag = "panel" };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var tabs = sidebarTabsBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4,
            RowCount = 1, Margin = Padding.Empty, Padding = new Padding(6, 0, 6, 1), Tag = "panel" };
        tabs.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        tabs.Paint += (sender, e) => {
            using (var border = new Pen(ReviewStyle.Line))
                e.Graphics.DrawLine(border, 0, tabs.Height - 1, tabs.Width, tabs.Height - 1);
        };
        var widths = new[] { 21f, 17f, 41f, 21f };
        foreach (var name in new[] { "Chat", "Files", "Conversations", "Notes" }) {
            var tab = (ReviewButton)Button(name, () => ShowSidebar(name));
            tab.Tab = true;
            tab.SelectedTab = name == "Chat";
            tab.Dock = DockStyle.Fill;
            tab.Margin = Padding.Empty;
            var column = sidebarTabs.Count;
            tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, widths[column]));
            sidebarTabs.Add(name, tab);
            tabs.Controls.Add(tab, column, 0);
        }
        sidebarContent.Margin = Padding.Empty;
        sidebarContent.Tag = "panel";
        chat.Tag = "panel";
        sidebar.Controls.Add(tabs, 0, 0);
        sidebar.Controls.Add(sidebarContent, 0, 1);
        side.Panel2.Controls.Add(sidebar);
        chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        chat.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        sidebarContent.Controls.Add(chat);
        var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = Padding.Empty };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 83));
        head.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        head.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        head.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        ResetThreads();
        var threadHeader = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        threadHeader.Controls.AddRange(new Control[] { chatHeading, chatThreads });
        head.Controls.Add(threadHeader, 0, 0);
        head.Controls.Add(Compact("Copy chat", 78, () => {
            if (chatText.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, chatText));
        }), 1, 0);
        var settings = chatRuntime = new Label { AutoEllipsis = true, Text = "Model / effort · checked when sending",
            Dock = DockStyle.Fill, Font = ReviewStyle.Body, ForeColor = ReviewStyle.Muted };
        head.Controls.Add(settings, 0, 1);
        head.SetColumnSpan(settings, 2);
        chatContext.Dock = DockStyle.Fill;
        chatContext.Font = ReviewStyle.Mono;
        chatContext.AutoEllipsis = true;
        head.Controls.Add(chatContext, 0, 2);
        head.SetColumnSpan(chatContext, 2);
        chat.Controls.Add(head);
        chat.Controls.Add(conversation);
        question.Font = ReviewStyle.Body;
        question.AcceptsReturn = true;
        question.KeyDown += QuestionKeyDown;
        question.AccessibleDescription = "Enter to send, Shift+Enter for a new line";
        question.AccessibleName = "Ask a question or request a change";
        chat.Controls.Add(question);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var send = (ReviewButton)Compact("Send", 64, Ask);
        sendChat = send;
        chatTimer.Tick += (sender, e) => PollChat();
        Application.AddMessageFilter(this);
        FormClosed += (sender, e) => {
            Application.RemoveMessageFilter(this);
            chatTimer.Dispose();
        };
        codeSurface.SelectionChanged += UpdateChatAttachment;
        send.Height = 36;
        send.Primary = true;
        actions.Controls.Add(send);
        stopChat = Compact("Stop", 55, StopChat);
        stopChat.Enabled = false;
        stopChat.Height = 36;
        actions.Controls.Add(stopChat);
        chat.Controls.Add(actions);
        sidebarContent.Controls.Add(sidebarView);
        conversation.SizeChanged += (sender, e) => {
            // Reserve the vertical scrollbar once, even while the old horizontal
            // scroll range is being discarded after a change of window width.
            conversation.SuspendLayout();
            try {
                foreach (Control row in conversation.Controls) {
                    if (row is ReviewMessage) ((ReviewMessage)row).FitWidth(ChatRowWidth(row));
                    else if (row != reviewFindings) row.Width = ChatRowWidth(row);
                }
                SizeReviewFindings();
            } finally { conversation.ResumeLayout(true); }
            conversation.PerformLayout();
        };
    }

    void ShowSidebar(string name)
    {
        displayedTab = name;
        foreach (var tab in sidebarTabs) {
            tab.Value.SelectedTab = tab.Key == name;
            tab.Value.Invalidate();
        }
        chat.Visible = name == "Chat";
        sidebarView.Visible = name != "Chat";
        sidebarView.BringToFront();
        if (name == "Chat") {
            chat.BringToFront();
            QueueChatHistory();
        } else if (name == "Files") ShowFiles();
        else if (name == "Notes") ShowNotes();
        else ShowThreads();
    }


    void QueueChatHistory()
    {
        if (chatHistoryPending || visualState == null || (captureDirectory != null && !capturePresentedResize)) return;
        var scope = ChatScope();
        if (scope == displayedChat) return;
        chatHistoryPending = true;
        BeginInvoke((Action)(() => {
            if (IsDisposed) return;
            chatHistoryPending = false;
            if (busy || chatToken != null) return;
            if (scope != ChatScope()) return;
            var request = Request("history");
            if (chatFinding >= 0) request["chat_finding"] = chatFinding;
            Send(request, data => {
                if (data == null || visualState == null || chatToken != null ||
                    scope != ChatScope()) return;
                displayedChat = scope;
                DisplayHistory(data);
            }, false);
        }));
    }

    void DisplayHistory(Dictionary<string, object> data)
    {
        conversation.SuspendLayout();
        try {
            while (conversation.Controls.Count > 0) conversation.Controls[0].Dispose();
            chatText.Clear();
            foreach (var item in ArrayField(data, "history").Cast<Dictionary<string, object>>()) {
                string who = Field(item, "role") == "user" ? QuestionTitle(Field(item, "file"),
                    Value(item, "selection_range") as Dictionary<string, object>,
                    Value(item, "focused_line") as Dictionary<string, object>) : "Agent";
                AppendMessage(who, Field(item, "text"), false, ArrayField(item, "blocks"));
            }
            ShowAutomaticFindings();
        } finally {
            conversation.ResumeLayout(true);
        }
        RepaintSidebarLayout();
    }

    int ChatRowWidth(Control row)
    {
        return Math.Max(40, conversation.Width - SystemInformation.VerticalScrollBarWidth -
            conversation.Padding.Horizontal - row.Margin.Horizontal - 2);
    }

    void AppendMessage(string who, string text, bool reveal = true, object[] blocks = null)
    {
        if (text.Length == 0) return;
        chatText.Add(who + "\n" + text + "\n");
        AddChatCard(new ReviewMessage(who, text, blocks));
        if (reveal) FollowChat();
    }

    void AddChatCard(ReviewMessage card)
    {
        card.EnableClipboard(ChatMessageKeyDown);
        card.FitWidth(ChatRowWidth(card));
        conversation.Controls.Add(card);
    }

    Func<string> readChatClipboard = Clipboard.GetText;
    Action<string> writeChatClipboard = Clipboard.SetText;

    void ChatMessageKeyDown(object sender, KeyEventArgs key)
    {
        if (key.KeyData != (Keys.Control | Keys.C) && key.KeyData != (Keys.Control | Keys.V)) return;
        key.SuppressKeyPress = true;
        try {
            ChatClipboard((Control)sender, key.KeyData, readChatClipboard, writeChatClipboard);
        } catch (ExternalException) {
            status.Text = "Clipboard unavailable. Try again.";
        }
    }

    void ChatClipboard(Control source, Keys keys, Func<string> read, Action<string> write)
    {
        if (keys == (Keys.Control | Keys.V)) {
            var value = read();
            if (value.Length == 0) return;
            int start = question.SelectionStart, length = question.SelectionLength;
            question.Focus();
            question.Select(start, length);
            question.SelectedText = value;
            question.ScrollToCaret();
            return;
        }
        var prose = source as RichTextBox;
        var card = (prose == null ? source : prose.Parent) as ReviewMessage;
        if (card == null) return;
        var text = prose != null && prose.SelectionLength > 0 ? prose.SelectedText :
            card == streamingCard ? streamedReply.Text : card.Body;
        if (!string.IsNullOrEmpty(text)) write(text);
    }

    static string CancelMarker(string token)
    {
        return Path.Combine(Path.GetTempPath(), "code-flow-cancel-" + token);
    }

    bool RequestCancellation(string token)
    {
        if (token == null) return false;
        try {
            File.WriteAllText(CancelMarker(token), "");
            status.Text = "Stopping…";
            return true;
        } catch (IOException error) {
            status.Text = error.Message;
            return false;
        }
    }

    void StopChat()
    {
        if (pendingChat != null) {
            var cancel = pendingChat;
            pendingChat = null;
            cancel(true);
            return;
        }
        if (RequestCancellation(chatToken)) stopChat.Enabled = false;
    }

    int savedSidebarWidth;

    void ToggleChat()
    {
        side.SuspendLayout();
        try {
            if (!side.Panel2Collapsed) {
                savedSidebarWidth = side.Panel2.Width;
                side.Panel2Collapsed = true;
            } else {
                side.Panel2Collapsed = false;
                var available = side.ClientSize.Width - side.SplitterWidth;
                var wanted = savedSidebarWidth > 0 ? savedSidebarWidth : (int)(available * .225);
                side.SplitterDistance = Math.Max(side.Panel1MinSize,
                    Math.Min(available - side.Panel2MinSize, available - wanted));
                ShowSidebar("Chat");
            }
        } finally {
            side.ResumeLayout(true);
        }
        RepaintSidebarLayout();
    }

    void FollowChat()
    {
        conversation.PerformLayout();
        conversation.AutoScrollPosition = new Point(0, conversation.DisplayRectangle.Height);
    }

    static string QuestionTitle(string file, Dictionary<string, object> range, Dictionary<string, object> focus)
    {
        return string.IsNullOrEmpty(file) ? "You" : "You · " + AttachmentLabel(file, range, focus);
    }

    static string AttachmentLabel(string file, Dictionary<string, object> range, Dictionary<string, object> focus)
    {
        var first = range == null ? focus : Value(range, "first") as Dictionary<string, object>;
        var last = range == null ? null : Value(range, "last") as Dictionary<string, object>;
        string title = Path.GetFileName(file);
        if (first != null && Field(first, "line").Length > 0) {
            title += " · " + Field(first, "side") + " L" + Field(first, "line");
            if (last != null && Field(last, "line").Length > 0 &&
                (Field(first, "line") != Field(last, "line") || Field(first, "side") != Field(last, "side")))
                title += " to " + Field(last, "side") + " L" + Field(last, "line");
        }
        return title;
    }

    void UpdateChatAttachment()
    {
        if (visualState == null) return;
        var selected = codeSurface.Visible ? codeSurface.SelectedFile : null;
        if (selected == null && previewLine != null) selected = path.Text;
        string file = selected ?? Field(visualState, "path");
        var range = codeSurface.Visible ? codeSurface.SelectedRange : null;
        string scope = Field(visualState, "pr").Length == 0 ? Field(visualState, "branch") : "PR #" + Field(visualState, "pr");
        chatContext.Text = selected == "" ? "Select code from one file." :
            range == null ? scope + " · " + file : AttachmentLabel(file, range, null);
    }

    void QuestionKeyDown(object sender, KeyEventArgs key)
    {
        if (key.KeyData != Keys.Enter) return;
        key.SuppressKeyPress = true;
        Ask();
    }

    void Ask()
    {
        string prompt = question.Text.Trim();
        if (prompt.Length == 0 || chatToken != null || visualState == null) return;
        var request = Request("start-chat", "question", prompt);
        if (chatFinding >= 0) request["chat_finding"] = chatFinding;
        if (previewLine != null) request["preview_line"] = previewLine;
        var selected = codeSurface.Visible ? codeSurface.SelectedFile : null;
        if (selected == null && previewLine != null) selected = path.Text;
        if (selected == "") { UpdateChatAttachment(); return; }
        var range = codeSurface.Visible ? codeSurface.SelectedRange : null;
        request.Add("selection", codeSurface.Visible ? codeSurface.SelectedText : diff.SelectedText);
        request.Add("selection_range", range);
        if (selected != null) request.Add("selection_file", selected);
        string title = QuestionTitle(selected ?? Field(visualState, "path"), range,
            previewLine ?? Value(visualState, "focused_line") as Dictionary<string, object>);
        chatToken = Guid.NewGuid().ToString("N");
        request["cancel_token"] = chatToken;
        ((ReviewButton)sendChat).Primary = false;
        chatThreads.Enabled = false;
        sendChat.Enabled = false;
        runtimeName = "";
        var original = visualState;
        chatRuntime.Text = "Sending question...";
        question.Clear();
        AppendMessage(title, prompt);
        RepaintSidebarLayout();
        stopChat.Enabled = true;

        // Snapshot the attachment now. Never silently drop a click during a
        // history read or generation poll, or send it against a different file.
        pendingChat = cancelled => {
            if (cancelled) {
                ChatNotSent(prompt, "Stopped before sending.");
                return;
            }
            if (visualState == null || new[] { "pr", "branch", "head", "merge", "path", "selected", "step" }
                .Any(key => Field(original, key) != Field(visualState, key))) {
                ChatNotSent(prompt, "The review selection changed. Check the source and retry.");
                return;
            }
            bool started = false;
            Send(request, data => {
                if (!Equals(Value(data, "running"), true)) return;
                started = true;
                chatRuntime.Text = "Connecting to Codex ACP...";
                streamingCard = new ReviewMessage("Agent", "Waiting for reply…", null);
                streamedReply = streamingCard.Controls.OfType<RichTextBox>().Single();
                streamedReply.Name = "streaming-answer";
                AddChatCard(streamingCard);
                FollowChat();
                chatTimer.Start();
            }, true, () => { if (!started) ChatNotSent(prompt, status.Text); });
        };
        DispatchPendingChat();
    }

    void DispatchPendingChat()
    {
        if (busy || pendingChat == null || IsDisposed) return;
        var dispatch = pendingChat;
        pendingChat = null;
        dispatch(false);
    }

    void ChatNotSent(string prompt, string reason)
    {
        FinishChat("Question not sent");
        if (question.Text.Length == 0) question.Text = prompt;
        AppendMessage("Not sent", string.IsNullOrWhiteSpace(reason) ? "Please try again." : reason);
    }

    void FinishChat(string error)
    {
        chatTimer.Stop();
        if (streamingCard != null) streamingCard.Dispose();
        streamingCard = null;
        streamedReply = null;
        if (chatToken != null) {
            try { File.Delete(CancelMarker(chatToken)); }
            catch (IOException) { }
        }
        chatToken = null;
        ((ReviewButton)sendChat).Primary = true;
        chatThreads.Enabled = chatThreads.Items.Count > 1;
        sendChat.Enabled = true;
        stopChat.Enabled = false;
        chatRuntime.Text = error.Length > 0 ? error : runtimeName.Length > 0 ? runtimeName : "Model / effort unavailable";
    }

    void PollChat()
    {
        if (busy || chatToken == null) return;
        bool received = false;
        Send(Request("chat-status", "cancel_token", chatToken), data => {
            received = true;
            bool detached = Equals(Value(data, "detached"), true) || streamedReply == null || streamedReply.IsDisposed;
            bool follow = conversation.DisplayRectangle.Bottom <= conversation.ClientSize.Height + 4;
            int scroll = -conversation.AutoScrollPosition.Y;
            if (!detached) {
                foreach (var item in ArrayField(data, "events").OfType<Dictionary<string, object>>()) {
                    var runtime = Value(item, "runtime") as Dictionary<string, object>;
                    if (runtime != null) runtimeName = (Field(runtime, "model").Length == 0 ? "Unknown model" : Field(runtime, "model")) +
                        " / " + (Field(runtime, "effort").Length == 0 ? "unknown effort" : Field(runtime, "effort"));
                    var delta = Field(item, "delta");
                    if (delta.Length > 0) {
                        if (streamedReply.Text == "Waiting for reply…") streamedReply.Text = "";
                        int start = streamedReply.SelectionStart, count = streamedReply.SelectionLength;
                        streamedReply.AppendText(delta);
                        streamedReply.Select(start, count);
                        chatRuntime.Text = runtimeName + " · Receiving reply";
                    } else if (Field(item, "status").Length > 0) chatRuntime.Text = Field(item, "status");
                }
            }
            if (detached && streamedReply != null) {
                streamingCard.Dispose();
                streamingCard = null;
                streamedReply = null;
            }
            if (!Equals(Value(data, "running"), true)) {
                string failure = Field(data, "failure");
                string answer = Field(data, "answer");
                if (!detached && failure.Length > 0) answer =
                    (streamedReply.Text == "Waiting for reply…" ? "" : streamedReply.Text + Environment.NewLine) + "[Incomplete] " + failure;
                FinishChat(failure);
                if (detached) { displayedChat = null; QueueChatHistory(); return; }
                AppendMessage("Agent", answer, false, ArrayField(data, "blocks"));
                var proposal = Field(data, "diff");
                if (proposal.Length > 0) ShowDraft(Field(data, "target"), proposal);
            }
            if (!detached) {
                if (follow) FollowChat();
                else conversation.AutoScrollPosition = new Point(0, scroll);
            }
        }, false, () => { if (!received) FinishChat("Chat disconnected. Reopen Chat to reload history."); });
    }

    void ShowDraft(string destination, string proposal)
    {
        if (ShowReviewDialog("Review proposed edit", destination, proposal) == DialogResult.OK)
            Send(Request("push"), data => {
                status.Text = "Edit pushed.";
                var head = Field(data, "commit");
                if (head.Length > 0) ShowRevisionNotice(head + ":" + Field(visualState, "base_oid"));
            });
    }
}
