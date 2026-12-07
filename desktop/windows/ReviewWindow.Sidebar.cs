using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button stopChat;
    string chatToken, reviewDraftPr;
    Label chatSettings;
    void SetupSidebar()
    {
        var tabs = Row(58, 55, 110, 63, 0);
        tabs.Tag = "panel";
        tabs.Height = 43;
        tabs.Dock = DockStyle.Top;
        tabs.Padding = new Padding(5, 0, 0, 0);
        tabs.BackColor = ReviewStyle.Panel;
        foreach (var name in new[] { "Chat", "Files", "Conversations", "Notes" }) {
            var tab = (ReviewButton)Button(name, () => ShowSidebar(name));
            tab.Tab = true;
            tab.SelectedTab = name == "Chat";
            sidebarTabs.Add(name, tab);
            Fill(tabs, tab, tabs.Controls.Count, 38);
        }
        sidebarStrip.Controls.Add(tabs);
        side.Panel2.Controls.Add(sidebarContent);
        sidebarContent.BringToFront();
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
        chatSettings = new Label { Text = "Model / effort · checked when sending",
            Dock = DockStyle.Fill, Font = ReviewStyle.Mono, ForeColor = ReviewStyle.Muted };
        head.Controls.Add(chatSettings, 0, 1);
        head.SetColumnSpan(chatSettings, 2);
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
        conversation.Resize += (sender, e) => {
            foreach (Control row in conversation.Controls) row.Width = Math.Max(40, conversation.ClientSize.Width - 25);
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
            if (visualState == null || captureDirectory != null) return;
            var scope = Field(visualState, "pr") + "|" + Field(visualState, "branch");
            if (scope == displayedChat) return;
            Send(Request("history"), data => {
                if (data == null) return;
                displayedChat = scope;
                DisplayHistory(data);
            }, false);
        } else if (name == "Files") ShowFiles();
        else if (name == "Notes") ShowNotes();
        else ShowThreads();
    }


    void DisplayHistory(Dictionary<string, object> data)
    {
        while (conversation.Controls.Count > 0) conversation.Controls[0].Dispose();
        chatText.Clear();
        foreach (var item in ArrayField(data, "history").Cast<Dictionary<string, object>>())
            AppendMessage(Field(item, "role") == "user" ? "You" : "Agent", Field(item, "text"), false, ArrayField(item, "blocks"));
    }

    void AppendMessage(string who, string text, bool reveal = true, object[] blocks = null)
    {
        if (text.Length == 0) return;
        chatText.Add(who + "\n" + text + "\n");
        var card = new ReviewMessage(who, text, blocks);
        card.Width = Math.Max(40, conversation.ClientSize.Width - (who == "You" ? 37 : 25));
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

    void AlignSidebar()
    {
        if (flowRow == null) return;
        flowRow.ColumnStyles[1].Width = side.Panel2Collapsed ? 0 : (int)(workspace.ClientSize.Width * 0.225);
        sidebarStrip.Visible = !side.Panel2Collapsed;
    }

    void ToggleChat()
    {
        side.Panel2Collapsed = !side.Panel2Collapsed;
        AlignSidebar();
        if (!side.Panel2Collapsed) {
            side.SplitterDistance = (int)(side.Width * 0.775);
            ShowSidebar("Chat");
        }
    }

    void OpenPrReviewChat()
    {
        Send(Request("pr-review-prompt"), ComposePrReview, false);
    }

    void ComposePrReview(Dictionary<string, object> data)
    {
        string prompt = Field(data, "prompt");
        if (prompt.Length == 0) return;
        ShowBoard();
        if (side.Panel2Collapsed) ToggleChat();
        else ShowSidebar("Chat");
        reviewDraftPr = Field(visualState, "pr");
        chat.RowStyles[2].Height = 120;
        chatSettings.Text = "PR review preset · settings checked when sending";
        question.ScrollBars = ScrollBars.Vertical;
        question.Text = prompt.Replace("\n", Environment.NewLine);
        question.SelectionStart = 0;
        question.Focus();
    }

    void Ask()
    {
        string prompt = question.Text.Trim();
        if (prompt.Length == 0 || busy) return;
        var request = Request("ask", "question", prompt);
        bool wholePr = reviewDraftPr != null && reviewDraftPr == Field(visualState, "pr");
        request["review_preset"] = wholePr;
        if (!wholePr && codeSurface.Visible && codeSurface.SelectedFile == "") {
            status.Text = "Select code from one file to ask about it.";
            return;
        }
        if (!wholePr) {
            request.Add("selection", codeSurface.Visible ? codeSurface.SelectedText : diff.SelectedText);
            if (codeSurface.Visible && codeSurface.SelectedFile != null)
                request.Add("selection_file", codeSurface.SelectedFile);
        }
        reviewDraftPr = null;
        chat.RowStyles[2].Height = 38;
        question.ScrollBars = ScrollBars.None;
        chatSettings.Text = "Model / effort · checked when sending";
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
