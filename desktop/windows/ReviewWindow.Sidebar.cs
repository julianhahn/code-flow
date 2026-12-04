using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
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
        var settings = new Label { Text = "Model / effort · checked when sending",
            Dock = DockStyle.Fill, Font = ReviewStyle.Mono, ForeColor = ReviewStyle.Muted };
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
        var stop = Compact("Stop", 55, () => { });
        stop.Enabled = false;
        stop.Height = 36;
        actions.Controls.Add(stop);
        chat.Controls.Add(actions);
        sidebarMessage.Dock = DockStyle.Fill;
        sidebarMessage.Padding = new Padding(12);
        sidebarMessage.Visible = false;
        sidebarContent.Controls.Add(sidebarMessage);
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
        sidebarMessage.Visible = name != "Chat";
        sidebarMessage.BringToFront();
        if (name == "Chat") {
            chat.BringToFront();
            if (visualState == null) return;
            var scope = Field(visualState, "pr") + "|" + Field(visualState, "branch");
            if (scope == displayedChat) return;
            Send(Request("history"), data => {
                if (data == null) return;
                displayedChat = scope;
                while (conversation.Controls.Count > 0) conversation.Controls[0].Dispose();
                chatText.Clear();
                foreach (var item in ArrayField(data, "history").Cast<Dictionary<string, object>>())
                    AppendMessage(Field(item, "role") == "user" ? "You" : "Agent", Field(item, "text"), false);
            }, false);
        } else if (name == "Files") {
            sidebarMessage.Text = "Changed files\n\n" + string.Join("\n", items.Where(item => Field(item, "kind") == "file")
                .Select(item => (Equals(Value(item, "approved"), true) ? "✓  " : "○  ") + Field(item, "path")));
        } else if (name == "Notes") {
            sidebarMessage.Text = "Review notes";
            if (visualState != null && Field(visualState, "pr").Length != 0)
                Send(Request("notes"), data => sidebarMessage.Text = "Review notes\n\n" + Field(data, "text"), false);
        } else {
            sidebarMessage.Text = "Review conversations";
            if (visualState != null && Field(visualState, "pr").Length != 0)
                Send(Request("conversations"), data => sidebarMessage.Text = "Review conversations\n\n" +
                    string.Join("\n\n", ArrayField(data, "threads").Cast<Dictionary<string, object>>().Select(thread => Field(thread, "title"))), false);
        }
    }

    void AppendMessage(string who, string text, bool reveal = true)
    {
        if (text.Length == 0) return;
        chatText.Add(who + "\n" + text + "\n");
        var card = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, AutoSize = true,
            BackColor = who == "You" ? ReviewStyle.Selected : ReviewStyle.Panel,
            Width = Math.Max(40, conversation.ClientSize.Width - 25), Padding = new Padding(10),
            Margin = new Padding(who == "You" ? 11 : 0, 4, 0, 9) };
        card.Controls.Add(new Label { Text = who, Font = ReviewStyle.Bold, ForeColor = ReviewStyle.Accent, AutoSize = true });
        var body = new Label { Text = text, AutoSize = true, Font = ReviewStyle.Body,
            MaximumSize = new Size(Math.Max(30, card.Width - 25), 0) };
        card.Resize += (sender, e) => body.MaximumSize = new Size(Math.Max(30, card.Width - 25), 0);
        card.Controls.Add(body);
        conversation.Controls.Add(card);
        if (reveal) conversation.ScrollControlIntoView(card.Controls[0]);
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
        AppendMessage("You", prompt);
        question.Clear();
        Send(request, data => {
            AppendMessage("Agent", Field(data, "answer"));
            var proposal = Field(data, "diff");
            if (proposal.Length > 0) ShowDraft(Field(data, "target"), proposal);
        });
    }

    void ShowDraft(string destination, string proposal)
    {
        using (var dialog = new Form { Text = destination, Width = 860, Height = 620, StartPosition = FormStartPosition.CenterParent }) {
            var preview = CodeView();
            preview.Text = proposal;
            dialog.Controls.Add(preview);
            var push = new Button { Text = "Push edit", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
            dialog.Controls.Add(push);
            if (dialog.ShowDialog(this) == DialogResult.OK)
                Send(Request("push"), data => { status.Text = "Edit pushed. Reopen the review to load it."; });
        }
    }
}
