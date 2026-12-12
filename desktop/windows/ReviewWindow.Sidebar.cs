using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button stopChat;
    string chatToken;
    bool sidebarRepaintPending;
    bool chatHistoryPending;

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
        head.Controls.Add(new Label { Text = "Review chat · Codex ACP", Font = ReviewStyle.Mono,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        head.Controls.Add(Compact("Copy chat", 78, () => {
            if (chatText.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, chatText));
        }), 1, 0);
        var settings = new Label { Text = "Model / effort · checked when sending",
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
        question.AccessibleName = "Ask a question or request a change";
        chat.Controls.Add(question);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var send = (ReviewButton)Compact("Send", 64, Ask);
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
                foreach (Control row in conversation.Controls)
                    if (row != reviewFindings) row.Width = ChatRowWidth(row);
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
        var scope = Field(visualState, "pr") + "|" + Field(visualState, "branch");
        if (scope == displayedChat) return;
        chatHistoryPending = true;
        BeginInvoke((Action)(() => {
            if (IsDisposed) return;
            chatHistoryPending = false;
            if (busy) return;
            Send(Request("history"), data => {
                if (data == null || visualState == null ||
                    scope != Field(visualState, "pr") + "|" + Field(visualState, "branch")) return;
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
            foreach (var item in ArrayField(data, "history").Cast<Dictionary<string, object>>())
                AppendMessage(Field(item, "role") == "user" ? "You" : "Agent", Field(item, "text"), false, ArrayField(item, "blocks"));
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
        var card = new ReviewMessage(who, text, blocks);
        card.Width = ChatRowWidth(card);
        conversation.Controls.Add(card);
        if (reveal) conversation.ScrollControlIntoView(card.Controls[0]);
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

    void Ask()
    {
        string prompt = question.Text.Trim();
        if (prompt.Length == 0 || busy) return;
        var request = Request("ask", "question", prompt);
        if (codeSurface.Visible && codeSurface.SelectedFile == "") {
            status.Text = "Select code from one file to ask about it.";
            return;
        }
        request.Add("selection", codeSurface.Visible ? codeSurface.SelectedText : diff.SelectedText);
        if (codeSurface.Visible && codeSurface.SelectedFile != null)
            request.Add("selection_file", codeSurface.SelectedFile);
        chatToken = Guid.NewGuid().ToString("N");
        request["cancel_token"] = chatToken;
        stopChat.Enabled = true;
        AppendMessage("You", prompt);
        question.Clear();
        Send(request, data => {
            AppendMessage("Agent", Field(data, "answer"), true, ArrayField(data, "blocks"));
            var proposal = Field(data, "diff");
            if (proposal.Length > 0) ShowDraft(Field(data, "target"), proposal);
        }, true, () => {
            if (chatToken != null) {
                try { File.Delete(CancelMarker(chatToken)); }
                catch (IOException) { }
            }
            chatToken = null;
            stopChat.Enabled = false;
        });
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
