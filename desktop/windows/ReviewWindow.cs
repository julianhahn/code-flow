using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

sealed class ReviewWindow : Form
{
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 112 };
    readonly TextBox target = new TextBox { Width = 190 };
    readonly TextBox baseRef = new TextBox { Text = "origin/main", Width = 116 };
    readonly Label status = new Label { AutoSize = true, Padding = new Padding(6) };
    readonly Label heading = new Label { AutoSize = false, Dock = DockStyle.Fill };
    readonly Label path = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly ComboBox steps = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TreeView map = new TreeView { Dock = DockStyle.Fill, HideSelection = false, FullRowSelect = true };
    readonly RichTextBox diff = CodeView();
    readonly RichTextBox conversation = CodeView();
    readonly TextBox question = new TextBox { Dock = DockStyle.Fill, Multiline = true };
    readonly SplitContainer side = new SplitContainer { Dock = DockStyle.Fill, Panel2Collapsed = true };
    readonly Button approve = new Button { AutoSize = true };
    readonly Button update = new Button { AutoSize = true, Visible = false };
    Process backend;
    bool painting, busy;
    int index;
    List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();

    static RichTextBox CodeView()
    {
        return new RichTextBox { Dock = DockStyle.Fill, WordWrap = false, ReadOnly = true,
            BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText,
            Font = new Font(FontFamily.GenericMonospace, 10), BorderStyle = BorderStyle.None, DetectUrls = false };
    }

    static Button Button(string label, Action click)
    {
        var control = new Button { Text = label, AutoSize = true };
        control.Click += (sender, args) => click();
        return control;
    }

    public ReviewWindow(string[] args)
    {
        Text = Environment.GetEnvironmentVariable("CODE_FLOW_WINDOW_TITLE") ?? "Code Flow — Review";
        WindowState = FormWindowState.Maximized;
        MinimumSize = new Size(700, 460);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        KeyPreview = true;
        Controls.Add(side);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        Controls.Add(toolbar);
        toolbar.BringToFront();
        mode.Items.AddRange(new[] { "Pull request", "Branch" });
        mode.SelectedIndex = 0;
        baseRef.Visible = false;
        mode.SelectedIndexChanged += (sender, e) => { baseRef.Visible = mode.SelectedIndex == 1; };
        toolbar.Controls.AddRange(new Control[] { mode, target, baseRef,
            Button("Open review", OpenReview), Button("Chat", ToggleChat), Button("GTK client", OpenGtk), update, status });
        target.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenReview(); } };

        var body = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 150 };
        side.Panel1.Controls.Add(body);
        body.Panel1.Controls.Add(map);
        var reader = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
        heading.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        reader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        reader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Panel2.Controls.Add(reader);
        reader.Controls.Add(heading);
        reader.Controls.Add(steps);
        reader.Controls.Add(path);
        reader.Controls.Add(diff);
        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        reader.Controls.Add(nav);
        nav.Controls.AddRange(new Control[] { Button("Previous", () => MoveSelection(-1)), Button("Next", () => MoveSelection(1)), approve });
        approve.Click += (sender, e) => Approve();

        var chat = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(9), ColumnCount = 1, RowCount = 3 };
        chat.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        chat.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        conversation.WordWrap = true;
        side.Panel2.Controls.Add(chat);
        chat.Controls.Add(conversation);
        chat.Controls.Add(question);
        chat.Controls.Add(Button("Send", Ask));
        map.AfterSelect += (sender, e) => { if (!painting && e.Node.Tag is int) SelectItem((int)e.Node.Tag); };
        steps.SelectedIndexChanged += (sender, e) => {
            if (!painting && steps.SelectedIndex >= 0)
                SendReview(Request("step", "index", steps.SelectedIndex));
        };
        approve.Enabled = false;
        steps.Enabled = false;
        heading.Text = "Open a pull request or branch";
        Shown += (sender, e) => {
            body.SplitterDistance = Math.Max(220, body.Width / 3);
            side.SplitterDistance = Math.Max(350, side.Width * 3 / 4);
            Send(Request("check-update"), result => {
                if (result == null) return;
                var version = Field(result, "version");
                update.Text = "Install Code Flow " + version;
                update.Visible = true;
                update.Click += (s, a) => Send(Request("install-update", "version", version), ignored => Close());
            }, false, () => {
                if (args.Contains("--desktop-smoke")) Send(Request("ping"), ignored => Close(), false);
                else SendReview(Request("resume"));
            });
        };
        FormClosed += (sender, e) => {
            if (backend == null) return;
            try { backend.StandardInput.Close(); } catch (IOException) { }
        };
        KeyDown += (sender, e) => {
            if (ActiveControl == target || ActiveControl == baseRef || question.ContainsFocus || steps.ContainsFocus || mode.ContainsFocus)
                return;
            switch (e.KeyCode) {
                case Keys.Enter: case Keys.V: case Keys.Space:
                    if (e.Modifiers != Keys.None || diff.ContainsFocus || conversation.ContainsFocus) return;
                    Approve(); break;
                case Keys.Left: if (diff.ContainsFocus) return; MoveSelection(-1); break;
                case Keys.Right: if (diff.ContainsFocus) return; MoveSelection(1); break;
                default: return;
            }
            e.SuppressKeyPress = true;
        };
    }

    void ToggleChat()
    {
        side.Panel2Collapsed = !side.Panel2Collapsed;
        if (!side.Panel2Collapsed) {
            side.SplitterDistance = side.Width * 3 / 4;
            question.Focus();
        }
    }

    ProcessStartInfo BackendInfo(string arguments)
    {
        var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "code-flow.exe");
        return new ProcessStartInfo(exe, arguments) { WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
            UseShellExecute = false, CreateNoWindow = true };
    }

    void OpenGtk()
    {
        try { Process.Start(BackendInfo("")); Close(); }
        catch (Exception error) { status.Text = error.Message; }
    }

    Dictionary<string, object> Call(Dictionary<string, object> request)
    {
        if (backend == null || backend.HasExited) {
            var info = BackendInfo("--desktop-service");
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            backend = Process.Start(info);
        }
        byte[] line = Encoding.UTF8.GetBytes(json.Serialize(request) + "\n");
        backend.StandardInput.BaseStream.Write(line, 0, line.Length);
        backend.StandardInput.BaseStream.Flush();
        string response = backend.StandardOutput.ReadLine();
        if (response == null) throw new IOException("The Code Flow review process stopped.");
        var envelope = json.Deserialize<Dictionary<string, object>>(response);
        if (envelope.ContainsKey("error")) throw new IOException(Convert.ToString(envelope["error"]));
        return envelope["ok"] as Dictionary<string, object>;
    }

    async void Send(Dictionary<string, object> request, Action<Dictionary<string, object>> done,
        bool showStatus = true, Action finished = null)
    {
        if (busy) return;
        busy = true;
        if (showStatus) status.Text = "Working…";
        try {
            var response = await Task.Run(() => Call(request));
            busy = false;
            if (IsDisposed) return;
            if (showStatus) status.Text = "";
            done(response);
        }
        catch (Exception error) {
            busy = false;
            if (!IsDisposed && showStatus) status.Text = error.Message;
        }
        if (!IsDisposed && finished != null) finished();
    }

    static Dictionary<string, object> Request(string op, string key = null, object value = null)
    {
        var request = new Dictionary<string, object> { { "op", op } };
        if (key != null) request.Add(key, value);
        return request;
    }

    static object Value(Dictionary<string, object> data, string key)
    {
        object value;
        return data.TryGetValue(key, out value) ? value : null;
    }

    static string Field(Dictionary<string, object> data, string key)
    { return Convert.ToString(Value(data, key)); }

    static object[] ArrayField(Dictionary<string, object> data, string key)
    { return (Value(data, key) as System.Collections.IEnumerable ?? new object[0]).Cast<object>().ToArray(); }

    void OpenReview()
    {
        var request = Request("open");
        if (mode.SelectedIndex == 0) {
            ulong number;
            if (!ulong.TryParse(target.Text, out number) || number == 0) {
                status.Text = "Enter a pull request number.";
                return;
            }
            request.Add("pr", number);
        } else {
            request.Add("branch", target.Text.Trim());
            request.Add("base", baseRef.Text.Trim());
        }
        SendReview(request);
    }

    void SendReview(Dictionary<string, object> request)
    { Send(request, data => { if (data != null) Render(data); }); }

    void MoveSelection(int offset) { SelectItem(index + offset); }
    void SelectItem(int selected)
    {
        if (selected >= 0 && selected < items.Count)
            SendReview(Request("select", "index", selected));
    }

    void Approve()
    {
        if (index >= 0 && index < items.Count)
            SendReview(Request("approve", "value", !Equals(Value(items[index], "approved"), true)));
    }

    void Ask()
    {
        string prompt = question.Text.Trim();
        if (prompt.Length == 0 || busy) return;
        var request = Request("ask", "question", prompt);
        request.Add("selection", diff.SelectedText);
        conversation.AppendText("You\n" + prompt + "\n\n");
        question.Clear();
        Send(request, data => {
            var start = conversation.TextLength;
            conversation.AppendText("Code Flow\n" + Field(data, "answer") + "\n\n");
            conversation.Select(start, 0);
            conversation.ScrollToCaret();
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

    void Render(Dictionary<string, object> data)
    {
        painting = true;
        items = ArrayField(data, "items").Cast<Dictionary<string, object>>().ToList();
        if (!target.Focused) {
            var pr = Field(data, "pr");
            mode.SelectedIndex = pr.Length == 0 ? 1 : 0;
            target.Text = pr.Length == 0 ? Field(data, "branch") : pr;
            baseRef.Text = Field(data, "base");
        }
        index = Convert.ToInt32(Value(data, "selected"));
        status.Text = Field(data, "approved") + " / " + Field(data, "boxes") + " boxes approved";
        map.BeginUpdate();
        map.Nodes.Clear();
        TreeNode section = null;
        TreeNode active = null;
        string flow = null;
        for (int i = 0; i < items.Count; i++) {
            var item = items[i];
            string current = Field(item, "flow");
            if (flow != current) { flow = current; section = map.Nodes.Add(flow); }
            bool approved = Equals(Value(item, "approved"), true);
            int depth = Math.Min(8, Convert.ToInt32(Value(item, "depth")));
            string title = Field(item, "kind") == "file" ? Field(item, "path") : Field(item, "title");
            var node = section.Nodes.Add(new string(' ', depth * 2) + (approved ? "✓  " : "○  ") + title);
            node.Tag = i;
            if (i == index) active = node;
        }
        map.ExpandAll();
        if (active != null) { map.SelectedNode = active; active.EnsureVisible(); }
        map.EndUpdate();
        steps.Items.Clear();
        steps.Items.AddRange(ArrayField(data, "steps"));
        steps.Enabled = steps.Items.Count > 1;
        if (steps.Items.Count > 0) steps.SelectedIndex = Convert.ToInt32(Value(data, "step"));
        var itemSelected = active != null ? items[index] : null;
        heading.Text = steps.SelectedItem as string ?? (active != null ? Field(itemSelected, "title") : "No changes in this review");
        path.Text = Field(data, "path");
        approve.Enabled = active != null;
        bool marked = active != null && Equals(Value(itemSelected, "approved"), true);
        approve.Text = marked ? "Undo approval" : "Approve and continue";
        RenderDiff(Field(data, "diff"), Value(data, "row"), ArrayField(data, "syntax"));
        painting = false;
    }

    void RenderDiff(string content, object focus, object[] spans)
    {
        diff.Text = content;
        var lines = diff.Lines;
        var focusedRow = focus == null ? -1 : Convert.ToInt32(focus);
        for (int row = 0; row < lines.Length; row++) {
            var line = lines[row];
            Color color = row == focusedRow ? Color.FromArgb(216, 236, 255)
                : line.StartsWith("+") ? Color.FromArgb(228, 245, 232)
                : line.StartsWith("-") ? Color.FromArgb(255, 232, 232) : Color.Empty;
            if (color.IsEmpty || line.Length == 0) continue;
            diff.Select(diff.GetFirstCharIndexFromLine(row), line.Length);
            diff.SelectionBackColor = color;
        }
        foreach (System.Collections.IEnumerable entry in spans) {
            var span = entry.Cast<object>().ToArray();
            int row = Convert.ToInt32(span[1]);
            if (row >= lines.Length) continue;
            int first = Convert.ToInt32(span[2]);
            int last = Convert.ToInt32(span[3]);
            int start = Utf16Index(lines[row], first);
            int end = Utf16Index(lines[row], last);
            diff.Select(diff.GetFirstCharIndexFromLine(row) + start, end - start);
            switch (Convert.ToString(span[0])) {
                case "definition": case "call": diff.SelectionColor = Color.FromArgb(0, 76, 146); break;
                case "keyword": diff.SelectionColor = Color.FromArgb(112, 42, 140); break;
                case "string": diff.SelectionColor = Color.FromArgb(48, 101, 34); break;
                case "comment": diff.SelectionColor = Color.FromArgb(76, 92, 113); break;
                case "type": diff.SelectionColor = Color.FromArgb(0, 105, 112); break;
                case "constant": diff.SelectionColor = Color.FromArgb(128, 65, 14); break;
            }
        }
        int position = focusedRow < 0 ? 0 : diff.GetFirstCharIndexFromLine(focusedRow);
        diff.Select(Math.Max(0, position), 0);
        diff.ScrollToCaret();
    }

    static int Utf16Index(string line, int count)
    {
        int position = 0;
        for (int i = 0; i < count && position < line.Length; i++)
            position += Char.IsHighSurrogate(line[position]) && position + 1 < line.Length ? 2 : 1;
        return position;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ReviewWindow(args));
    }
}
