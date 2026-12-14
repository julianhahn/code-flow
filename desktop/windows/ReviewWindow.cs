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

sealed partial class ReviewWindow : Form
{
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    readonly ComboBox mode = new ReviewPicker();
    readonly SourceInput target = new SourceInput { Width = 190 };
    readonly TextBox baseRef = new TextBox { Text = "origin/main", Width = 116 };
    readonly Label status = new Label { AutoSize = true, Padding = new Padding(6) };
    readonly Label heading = new Label { AutoSize = false, Dock = DockStyle.Fill };
    readonly Label path = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly Label diffCounts = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
    readonly ComboBox steps = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly MapSurface surface = new MapSurface();
    readonly TreeView map = new TreeView { Dock = DockStyle.Fill, HideSelection = false, FullRowSelect = true };
    readonly RichTextBox diff = CodeView();
    readonly DiffSurface codeSurface = new DiffSurface();
    readonly FlowLayoutPanel conversation = new FlowLayoutPanel {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
    };
    readonly Label chatContext = new Label();
    readonly TableLayoutPanel chat = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
    readonly Dictionary<string, ReviewButton> sidebarTabs = new Dictionary<string, ReviewButton>();
    TableLayoutPanel sidebarTabsBar;
    TableLayoutPanel flowControls, chrome, contextRow;
    readonly Panel sidebarContent = new Panel { Dock = DockStyle.Fill };
    readonly List<string> chatText = new List<string>();
    readonly Panel sidebarView = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(12) };
    string displayedChat;
    string codeKey;
    List<DiffSurface.Line> allChanges;
    object[] allTokens;
    object allFocus;
    readonly string captureDirectory;
    readonly bool captureWideSidebar;
    readonly bool capturePresentedResize;
    string displayedTab = "Chat";
    readonly TextBox question = new TextBox { Dock = DockStyle.Fill, Multiline = true };
    readonly SplitContainer side = new SplitContainer { Dock = DockStyle.Fill, Panel2Collapsed = true };
    readonly SplitContainer reviewBody = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 150 };
    readonly ReviewButton approve = new ReviewButton { AutoSize = true };
    readonly Button update = new ReviewButton { AutoSize = true, Visible = false };
    readonly ReviewMeter meter = new ReviewMeter();
    readonly Label flowNumber = new Label();
    readonly ComboBox flowPicker = new ReviewPicker();
    readonly Label revision = new Label();
    readonly Label boxLabel = new Label();
    readonly Label details = new Label();
    readonly Label stepPosition = new Label();
    readonly Label codePosition = new Label();
    readonly CheckBox lightMode = new CheckBox { Text = "Light mode", Checked = true, AutoSize = true };
    readonly Panel home = new Panel { Dock = DockStyle.Fill };
    readonly Panel workspace = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 8) };
    readonly Label homeTitle = new Label();
    readonly Label homeDetail = new Label();
    readonly Label homePurpose = new Label();
    readonly FlowLayoutPanel homeActions = new FlowLayoutPanel { AutoSize = true };
    readonly Dictionary<string, int> flowStarts = new Dictionary<string, int>();
    Button nextFlow;
    Button files;
    Button github;
    Button markFile;
    Process backend;
    bool painting, busy;
    Dictionary<string, object> visualState;
    int index;
    readonly HashSet<int> selectedEvidence = new HashSet<int>();
    readonly List<int> evidenceItems = new List<int>();
    int evidencePivot = -1;
    bool focusedEvidence;
    string evidenceKey;
    List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();

    static RichTextBox CodeView()
    {
        return new RichTextBox { Dock = DockStyle.Fill, WordWrap = false, ReadOnly = true,
            BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText,
            Font = new Font(FontFamily.GenericMonospace, 10), BorderStyle = BorderStyle.None, DetectUrls = false };
    }

    static Button Button(string label, Action click)
    {
        var control = new ReviewButton { Text = label, AutoSize = true };
        control.Click += (sender, args) => click();
        return control;
    }

    public ReviewWindow(string[] args)
    {
        int captureIndex = Array.IndexOf(args, "--capture-review");
        captureDirectory = captureIndex >= 0 && captureIndex + 1 < args.Length ? args[captureIndex + 1] : null;
        captureWideSidebar = args.Contains("--capture-sidebar-wide");
        capturePresentedResize = args.Contains("--capture-presented-resize");
        Text = Environment.GetEnvironmentVariable("CODE_FLOW_WINDOW_TITLE") ?? "Code Flow — Review";
        using (var icon = typeof(ReviewWindow).Assembly.GetManifestResourceStream("CodeFlow.ApplicationIcon.ico"))
            Icon = new Icon(icon);
        bool leftOnly = Environment.GetEnvironmentVariable("CODE_FLOW_LEFT_MONITOR") == "1";
        if (leftOnly) {
            var left = Screen.AllScreens.OrderBy(display => display.Bounds.Left).First().WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(left.Left + 8, left.Top + 8, left.Width - 16, left.Height - 16);
            if (captureDirectory != null && !capturePresentedResize) Opacity = 0;
        }
        WindowState = captureDirectory == null ? FormWindowState.Maximized : FormWindowState.Normal;
        if (captureDirectory != null) {
            ShowInTaskbar = false;
            MaximumSize = new Size(4200, 2600);
            ClientSize = captureWideSidebar ? new Size(3840, 2160) : new Size(1920, 1009);
            if (capturePresentedResize) {
                var screen = leftOnly ? Screen.FromControl(this).WorkingArea : Screen.PrimaryScreen.WorkingArea;
                Location = new Point(screen.Left + 12, screen.Top + 12);
                ClientSize = new Size(Math.Min(1390, screen.Width - 48), Math.Min(810, screen.Height - 86));
                TopMost = true;
            }
        }
        MinimumSize = new Size(700, 460);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = ReviewStyle.Body;
        KeyPreview = true;
        BackColor = ReviewStyle.Canvas;
        Controls.Add(workspace);
        workspace.Controls.Add(side);
        SetupHeader();
        SetupRevisionNotice();
        codeSurface.DefinitionRequested += ShowDefinition;
        diff.MouseDown += TextDefinition;
        home.Visible = false;
        home.BackColor = ReviewStyle.Canvas;
        home.Tag = null;
        home.Padding = new Padding(18);
        overviewLayout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(18, 12, 12, 12), AutoScroll = true };
        homeTitle.Font = new Font(ReviewStyle.Body.FontFamily, 34, FontStyle.Bold);
        homeTitle.AutoSize = true;
        homeDetail.AutoSize = true;
        overviewLayout.Controls.Add(homeTitle);
        overviewLayout.Controls.Add(homeDetail);
        homeDetail.Font = ReviewStyle.Mono;
        homePurpose.AutoSize = true;
        homePurpose.Font = ReviewStyle.Body;
        homeDetail.Margin = new Padding(3, 10, 3, 12);
        homePurpose.Margin = new Padding(3, 6, 3, 13);
        overviewLayout.Controls.Add(homePurpose);
        overviewLayout.Controls.Add(homeActions);
        SetupPullRequestList();
        SetupGeneration();
        SetupOverviewGeneration();
        home.Controls.Add(overviewLayout);
        home.Controls.Add(pullRequestOverview);
        target.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenReview(); } };

        var body = reviewBody;
        side.SplitterMoved += (sender, e) => RepaintSidebarLayout();
        side.Panel1.Controls.Add(body);
        side.Panel1.Controls.Add(home);
        var mapBar = new TableLayoutPanel { Tag = "panel", Dock = DockStyle.Top, Height = 37, ColumnCount = 2,
            BackColor = ReviewStyle.Panel, Padding = new Padding(8, 4, 8, 4) };
        mapBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        mapBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var mapActions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        var mapMode = Button("List", () => { });
        mapMode.Click += (sender, e) => {
            if (!surface.Available) return;
            surface.Visible = !surface.Visible;
            map.Visible = !surface.Visible;
            mapMode.Text = surface.Visible ? "List" : "Map";
        };
        mapBar.Controls.Add(mapTitle);
        var zoom = Compact("100%", 42, surface.ResetZoom);
        zoom.AccessibleName = "Reset map zoom to 100 percent";
        surface.ZoomChanged += level => zoom.Text = level + "%";
        var previousBox = Compact("← Back", 56, () => MoveSelection(-1));
        var nextBox = Compact("Next →", 56, () => MoveSelection(1));
        mapActions.Controls.AddRange(new Control[] {
            previousBox, nextBox, Compact("−", 28, () => surface.Zoom(0.8f)),
            zoom, Compact("+", 28, () => surface.Zoom(1.25f)), Compact("Fit", 34, surface.Fit), mapMode });
        mapTitle.AutoEllipsis = true;
        mapBar.SizeChanged += (sender, e) => {
            var roomy = mapBar.ClientSize.Width >= 440;
            previousBox.Visible = nextBox.Visible = roomy;
            mapTitle.Visible = mapBar.ClientSize.Width >= 410;
            mapMode.Visible = surface.Available && mapBar.ClientSize.Width >= 300;
        };
        mapMode.Margin = new Padding(3, 0, 0, 0);
        hideSpecs = Compact("Hide specs", 83, ToggleSpecs);
        hideSpecs.Visible = false;
        mapActions.Controls.Add(hideSpecs);
        mapBar.Controls.Add(mapActions);
        body.Panel1.Controls.Add(mapBar);
        body.Panel1.Controls.Add(surface);
        body.Panel1.Controls.Add(map);
        surface.BringToFront();
        surface.Picked += PickMapItem;
        var reader = new TableLayoutPanel { Tag = "panel", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, BackColor = ReviewStyle.Panel };
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        reader.RowStyles.Add(searchHeight);
        reader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        reader.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        body.Panel2.Controls.Add(reader);
        var stepBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12, 4, 10, 0), Margin = Padding.Empty };
        stepBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stepBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        boxLabel.Dock = DockStyle.Fill;
        boxLabel.ForeColor = ReviewStyle.Accent;
        boxLabel.Font = ReviewStyle.Bold;
        boxLabel.TextAlign = ContentAlignment.MiddleLeft;
        stepBar.Controls.Add(boxLabel);
        stepActions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        stepPosition.Font = ReviewStyle.Mono;
        stepPosition.Width = 58;
        stepPosition.TextAlign = ContentAlignment.MiddleRight;
        stepActions.Controls.AddRange(new Control[] { stepPosition, Compact("↑", 32, () => MoveStep(-1)), Compact("↓", 32, () => MoveStep(1)) });
        stepBar.Controls.Add(stepActions);
        reader.Controls.Add(stepBar, 0, 0);
        heading.Font = new Font(ReviewStyle.Body.FontFamily, 18, FontStyle.Bold);
        heading.Margin = new Padding(13, 0, 10, 0);
        heading.AutoEllipsis = true;
        heading.TextAlign = ContentAlignment.MiddleLeft;
        reader.Controls.Add(heading, 0, 1);
        details.Dock = DockStyle.Fill;
        details.Margin = new Padding(13, 0, 10, 0);
        details.AutoEllipsis = true;
        reader.Controls.Add(details, 0, 2);
        var pathBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(9, 4, 9, 4), Margin = Padding.Empty };
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathBar.ColumnCount++;
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathBar.ColumnCount++;
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathBar.ColumnCount++;
        pathBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        path.Font = ReviewStyle.Mono;
        path.TextAlign = ContentAlignment.MiddleLeft;
        pathBar.Controls.Add(path);
        diffCounts.Font = ReviewStyle.Mono;
        diffCounts.AutoSize = true;
        pathBar.Controls.Add(diffCounts);
        copyFilePath = Compact("Copy path", 79, () => {
            if (path.Text.Length != 0) Clipboard.SetText(path.Text);
        });
        copyFilePath.Visible = false;
        pathBar.Controls.Add(copyFilePath);
        zedAction = Compact("Open in Zed", 94, OpenSelectedInZed);
        zedAction.AccessibleDescription = "Open this file in a new Zed window at the reviewed revision";
        zedAction.Enabled = false;
        pathBar.Controls.Add(zedAction);
        pathBar.Controls.Add(Compact("Find", 49, OpenDiffSearch));
        reader.Controls.Add(pathBar, 0, 3);
        SetupDiffSearch(reader);
        var codeView = new Panel { Dock = DockStyle.Fill, Margin = new Padding(8, 0, 8, 0) };
        codeView.Controls.Add(diff);
        codeView.Controls.Add(codeSurface);
        codeSurface.BringToFront();
        reader.Controls.Add(codeView, 0, 5);
        var nav = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(7, 4, 7, 2), Margin = Padding.Empty };
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        codePosition.Font = ReviewStyle.Mono;
        codePosition.Dock = DockStyle.Fill;
        codePosition.TextAlign = ContentAlignment.MiddleLeft;
        codePosition.Margin = Padding.Empty;
        nav.Controls.Add(codePosition);
        reader.Controls.Add(nav, 0, 6);
        var textView = Compact("Code", 57, ShowCodeOptions);
        textView.AccessibleName = "Code options";
        pathBar.Controls.Add(textView);
        var footerActions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        markFile = Compact("Mark file viewed", 115, MarkFile);
        approve.AutoSize = false;
        approve.Size = new Size(126, 28);
        approve.Primary = true;
        footerActions.Controls.AddRange(new Control[] { markFile, approve });
        nav.Controls.Add(footerActions);
        approve.Click += (sender, e) => Approve();

        SetupSidebar();
        map.AfterSelect += (sender, e) => { if (!painting && e.Node.Tag is int) SelectItem((int)e.Node.Tag); };
        steps.SelectedIndexChanged += (sender, e) => {
            if (!painting && steps.SelectedIndex >= 0)
                SendReview(Request("step", "index", steps.SelectedIndex));
        };
        approve.Enabled = false;
        steps.Enabled = false;
        heading.Text = "Open a pull request or branch";
        foreach (var panel in new Control[] {stepBar, pathBar, nav, heading, details, mapActions})
            panel.Tag = "panel";
        boxLabel.Tag = "overview-accent";
        ReviewStyle.Apply(this);
        StylePullRequestList();
        bool progressiveCapture = args.Contains("--capture-progressive-review");
        if ((captureDirectory == null && !args.Contains("--desktop-smoke")) || progressiveCapture) {
            Load += (sender, e) => {
                ShowHomeSurface(false);
                homeTitle.Text = "Your pull requests";
                ShowPullRequestList(false);
            };
        }
        Shown += (sender, e) => {
            if (progressiveCapture) {
                Directory.CreateDirectory(captureDirectory);
                CaptureWindow("inbox-first-frame");
            }
            body.Panel1MinSize = 230;
            body.Panel2MinSize = 200;
            body.SplitterDistance = Math.Max(230, Math.Min(body.Width - 204, (int)(body.Width * 0.48)));
            side.Panel1MinSize = 440;
            side.Panel2MinSize = 248;
            if (captureDirectory == null && !args.Contains("--desktop-smoke")) watchRevision.Start();
            // Creating the HWND initializes the GPU surface before the first response.
            var mapHandle = surface.Handle;
            surface.Visible = surface.Available;
            map.Visible = !surface.Available;
            mapMode.Visible = surface.Available && mapBar.ClientSize.Width >= 300;
            var diffHandle = codeSurface.Handle;
            codeSurface.Visible = codeSurface.Available;
            diff.Visible = !codeSurface.Available;
            side.SplitterDistance = Math.Max(side.Panel1MinSize, Math.Min(side.Width - side.Panel2MinSize - side.SplitterWidth, (int)(side.Width * 0.775)));
            if (args.Contains("--desktop-smoke") && !VerifyWindowIcon()) {
                Environment.ExitCode = 1;
                Close();
                return;
            }
            Send(Request("check-update"), result => {
                if (result == null) return;
                var version = Field(result, "version");
                update.Text = "Install Code Flow " + version;
                update.Visible = true;
                update.Click += (s, a) => Send(Request("install-update", "version", version), ignored => Close());
            }, false, () => {
                if (args.Contains("--desktop-smoke")) Send(Request("ping"), ignored => Close(), false);
                else if (captureDirectory != null && args.Contains("--capture-saved-review")) CaptureSavedReview();
                else if (captureDirectory != null && args.Contains("--capture-progressive-review")) CaptureProgressiveReview();
                else if (captureDirectory != null) CaptureFixture(args.Contains("--capture-pr-overview"), args.Contains("--capture-sidebar-resize") || capturePresentedResize);
                else SendReview(Request("resume"), () => LoadStartupPullRequests());
            });
        };
        FormClosed += (sender, e) => {
            watchRevision.Dispose();
            searchTimer.Dispose();
            if (backend == null) return;
            if (chatToken != null) StopChat();
            try { backend.StandardInput.Close(); } catch (IOException) { }
            if (captureDirectory != null && !backend.WaitForExit(5000)) {
                backend.Kill();
                backend.WaitForExit();
            }
        };
        KeyDown += (sender, e) => {
            if (home.Visible || searchEntry.ContainsFocus || target.ContainsFocus || baseRef.ContainsFocus || side.Panel2.ContainsFocus ||
                steps.ContainsFocus || mode.ContainsFocus || flowPicker.ContainsFocus)
                return;
            switch (e.KeyCode) {
                case Keys.Enter: case Keys.V: case Keys.Space:
                    if (e.Modifiers != Keys.None || codeSurface.ContainsFocus || diff.ContainsFocus || conversation.ContainsFocus) return;
                    Approve(); break;
                case Keys.Left: if (codeSurface.ContainsFocus || diff.ContainsFocus) return; Navigate(-1, e.Control ? "flow" : "box"); break;
                case Keys.Right: if (codeSurface.ContainsFocus || diff.ContainsFocus) return; Navigate(1, e.Control ? "flow" : "box"); break;
                case Keys.K: case Keys.Up: if (diff.ContainsFocus) return; MoveStep(-1); break;
                case Keys.J: case Keys.Down: if (diff.ContainsFocus) return; MoveStep(1); break;
                default: return;
            }
            e.SuppressKeyPress = true;
        };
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

    // A status read must not consume the next navigation key. Keep the request
    // and its matching response together on the single service pipe.
    readonly object servicePipe = new object();
    bool readingChat;

    async void Send(Dictionary<string, object> request, Action<Dictionary<string, object>> done,
        bool showStatus = true, Action finished = null)
    {
        bool poll = Field(request, "op") == "chat-status";
        if (busy || (poll && readingChat)) return;
        if (poll) readingChat = true;
        else busy = true;
        if (showStatus) status.Text = "Working…";
        try {
            var response = await Task.Run(() => {
                lock (servicePipe) return Call(request);
            });
            if (poll) readingChat = false; else busy = false;
            if (IsDisposed) return;
            if (showStatus) status.Text = "";
            done(response);
        }
        catch (Exception error) {
            if (poll) readingChat = false; else busy = false;
            if (!IsDisposed && showStatus) {
                status.Text = error.Message;
                if (captureDirectory == null && Field(request, "op") == "open") {
                    status.Text = "Couldn’t open review";
                    ShowReviewDialog(status.Text, error.Message, null);
                }
            }
            if (captureDirectory != null && Field(request, "op") == "resume") {
                Console.Error.WriteLine(error);
                Environment.ExitCode = 1;
                Close();
            }
        }
        if (Field(request, "op") == "open") openingInboxPr = false;
        if (!IsDisposed && finished != null) finished();
        if (!IsDisposed) DispatchInboxOpen();
        if (!IsDisposed && returningFromSearch && !busy) RestoreSearchOrigin();
        if (!IsDisposed && !busy && pendingDefinition != null) {
            var lookup = pendingDefinition;
            pendingDefinition = null;
            lookup();
        }
        DispatchPendingChat();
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

    void SendReview(Dictionary<string, object> request, Action afterRender = null)
    {
        if (Field(request, "op") == "open" && !busy) ClearProgressiveReview();
        request["flow_diff"] = true;
        if (folderKey != null && Field(request, "op") != "open" && Field(request, "op") != "resume")
            request["known_folder"] = folderKey;
        if (Field(request, "op") != "open" && Field(request, "op") != "resume") request["known_flow"] = codeKey;
        Send(request, data => {
            if (data != null) {
                string operation = Field(request, "op");
                if (operation == "resume" || operation == "open" || operation == "import-flow") {
                    ClearProgressiveReview();
                    reviewReport = Value(data, "report") as Dictionary<string, object>;
                    ResetThreads();
                    ShowAutomaticFindings();
                }
                Render(data);
                if (Equals(Value(data, "resuming"), true)) {
                    ShowOverview(false);
                    TrackGeneration("Resuming saved flows · Keeping completed diagrams and preparing the remaining paths.");
                }
                else if ((Field(request, "op") == "open" || Equals(Value(data, "generation_paused"), true)) &&
                    Field(data, "pr").Length != 0 &&
                    Value(data, "overview") != null) {
                    ShowOverview(false);
                    if (Equals(Value(data, "generation_paused"), true)) {
                        generateDiagrams.Text = "Resume generation";
                        generateDiagrams.Show();
                    }
                    else if (reviewReport == null && (captureDirectory == null || Environment.GetEnvironmentVariable("CODE_FLOW_NATIVE_PROGRESSIVE_FIXTURE") == "1"))
                        BeginFlowGeneration(false);
                }
            } else ShowOverview(true);
            if (afterRender != null) afterRender();
        });
    }

    void Navigate(int direction, string unit)
    {
        if (items.Count == 0) return;
        var request = Request("navigate", "direction", direction);
        request.Add("unit", unit);
        SendReview(request);
    }

    void MoveSelection(int offset) { Navigate(offset, "box"); }
    void MoveStep(int offset) { Navigate(offset, "step"); }

    void SelectItem(int selected)
    {
        if (selected >= 0 && selected < items.Count)
            SendReview(Request("select", "index", selected));
    }

    void Approve()
    {
        if (selectedEvidence.Count > 0) {
            SendEvidenceApproval(selectedEvidence.ToArray(), true);
            return;
        }
        if (focusedEvidence && evidenceItems.Contains(index)) {
            SendEvidenceApproval(new[] { index }, null);
            return;
        }
        if (index >= 0 && index < items.Count)
            SendReview(Request("approve", "value", !Equals(Value(items[index], "approved"), true)));
    }

    void Render(Dictionary<string, object> data)
    {
        painting = true;
        bool newComparison = visualState != null && new[] { "head", "merge", "pr", "branch" }
            .Any(key => Field(data, key) != Field(visualState, key));
        if (visualState == null) lightMode.Checked = !Equals(Value(data, "light_mode"), false);
        if (visualState != null && Field(visualState, "head") != Field(data, "head")) HideRevisionNotice();
        visualState = data;
        int codeSize;
        if (int.TryParse(Field(data, "code_font_size"), out codeSize)) ApplyCodeFont(codeSize);
        ShowBoard();
        items = ArrayField(data, "items").Cast<Dictionary<string, object>>().ToList();
        if (!target.Focused) {
            var pr = Field(data, "pr");
            mode.SelectedIndex = pr.Length == 0 ? 1 : 0;
            target.Text = pr.Length == 0 ? Field(data, "branch") : pr;
            baseRef.Text = Field(data, "base");
        }
        index = Convert.ToInt32(Value(data, "selected"));
        UpdateFindingFocus();
        RenderMap(data);
        status.Text = Field(data, "recent_warning");
        UpdateChrome(data);

        if (!side.Panel2Collapsed && displayedTab == "Files") ShowSidebar("Files");
        map.BeginUpdate();
        map.Nodes.Clear();
        TreeNode section = null;
        TreeNode active = null;
        string flow = null;
        var listOrder = showingFolderMap ? folderEntries.Select(entry => Convert.ToInt32(Value(entry, "index")))
            : Enumerable.Range(0, items.Count);
        var folderColumns = showingFolderMap ? folderEntries.ToDictionary(entry => Convert.ToInt32(Value(entry, "index")),
            entry => Field(entry, "column")) : null;
        foreach (int i in listOrder) {
            var item = items[i];
            string current = showingFolderMap ? folderColumns[i] : Field(item, "flow");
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
        heading.Text = steps.SelectedItem as string ?? (active != null ? Field(itemSelected, "title") :
            showingFolderMap ? "No files match this view" : "No changes in this review");
        previewLine = null;
        path.Text = Field(data, "path");
        editorTarget = Value(data, "editor_target") as Dictionary<string, object>;
        zedAction.Enabled = editorTarget != null;
        var counts = Value(data, "flow_stats") as Dictionary<string, object> ?? data;
        markFile.Enabled = true;
        diffCounts.Text = active != null ? "All changes" : path.Text.Length == 0 ? "" : "+" + Field(counts, "additions") + " / −" + Field(counts, "deletions");
        approve.Enabled = active != null;
        bool marked = active != null && Equals(Value(itemSelected, "approved"), true);
        if (focusedEvidence && visualState != null) {
            var selected = ArrayField(visualState, "evidence").Cast<Dictionary<string, object>>()
                .FirstOrDefault(item => Convert.ToInt32(Value(item, "index")) == index);
            if (selected != null) marked = Equals(Value(selected, "approved"), true);
        }
        bool fileSelected = active != null && Field(itemSelected, "kind") == "file";
        approve.Text = focusedEvidence ? (marked ? "✓ Approved" : "Approve changes")
            : fileSelected ? (marked ? "✓ Viewed" : "Mark viewed")
            : marked ? "✓ Box approved" : "Approve box";
        approve.Primary = !marked;
        boxLabel.Text = active != null ? Field(itemSelected, "title") : "";
        if (showingFolderMap) {
            int slash = path.Text.LastIndexOf('/');
            boxLabel.Text = slash >= 0 ? path.Text.Substring(0, slash) : "";
        }
        details.Text = active != null ? Field(itemSelected, "summary") : "";
        stepPosition.Text = steps.Items.Count > 0 ? (steps.SelectedIndex + 1) + " / " + steps.Items.Count : "";
        var focusedRow = Value(data, "row");
        codePosition.Text = focusedRow == null ? "" : "Line " + SourceLine(data, focusedRow) + " · Selected step";
        var tokens = ArrayField(data, "syntax");
        codeSurface.ShowSearchMatch(-1);
        {
            var flowDiff = Value(data, "flow_diff") as Dictionary<string, object>;
            var nextKey = flowDiff == null ? null : Field(flowDiff, "key");
            if (nextKey == null || nextKey != codeKey) {
                allChanges = null;
                allTokens = null;
            }
            codeKey = nextKey;
            var code = (flowDiff == null ? ArrayField(data, "code_rows") : ArrayField(flowDiff, "rows"))
                .Cast<Dictionary<string, object>>().Select(row =>
                new DiffSurface.Line { Number = Field(row, "number"), Sign = Field(row, "sign"),
                    Kind = Field(row, "kind"), Side = Field(row, "side"), Text = Field(row, "text"), File = Value(row, "file") as string }).ToList();
            if (flowDiff != null && flowDiff.ContainsKey("rows")) {
                allChanges = code;
                allTokens = ArrayField(flowDiff, "syntax");
            }
            var spans = (flowDiff == null ? tokens : allTokens ?? new object[0])
                .Cast<System.Collections.IEnumerable>().Select(span => {
                var values = span.Cast<object>().ToArray();
                return new DiffSurface.Token {
                    Kind = Convert.ToString(values[0]), Row = Convert.ToInt32(values[1]),
                    First = Convert.ToInt32(values[4]), Last = Convert.ToInt32(values[5])
                };
            });
            var selectedRow = flowDiff == null ? Value(data, "row") : Value(flowDiff, "row");
            var anchor = Value(data, "focused_line") as Dictionary<string, object>;
            if (flowDiff != null && anchor != null && (selectedRow == null || Equals(Value(flowDiff, "source_context"), true))) {
                var sideLabel = Field(anchor, "side") == "base" ? "Base" : "Head";
                codePosition.Text = sideLabel + " L" + Field(anchor, "line") +
                    (selectedRow == null ? " \u00b7 Source unavailable" : " \u00b7 Source context");
            }
            allFocus = selectedRow;
            if (codeSurface.Available) codeSurface.ShowDiff(codeKey ?? (Field(data, "head") + Field(data, "base") + "|" + path.Text),
                allChanges ?? code, spans, selectedRow == null ? -1 : Convert.ToInt32(selectedRow));
        }
        if (diff.Visible) RenderTextDiff(data);
        UpdateChatAttachment();
        painting = false;
        if (newComparison && chatToken != null) {
            StopChat();
            displayedChat = null;
            while (conversation.Controls.Count > 0) conversation.Controls[0].Dispose();
            chatText.Clear();
        }
        if (newComparison && (searchBar.Visible || returningFromSearch)) {
            searchRequested = false;
            CloseDiffSearch();
        }
        if (captureDirectory == null && (newComparison || displayedChat == null)) QueueChatHistory();
    }

    void RenderTextDiff(Dictionary<string, object> data)
    {
        if (allChanges == null) {
            RenderDiff(Field(data, "diff"), Value(data, "row"), ArrayField(data, "syntax"));
            return;
        }
        // Keep the text view aligned with the same numbered rows as the GPU pane.
        var content = string.Join("\n", allChanges.Select(line => (line.Kind == "deleted" ? "-" : line.Sign) + line.Text));
        RenderDiff(content, allFocus, allTokens);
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
            int start = DiffSurface.Utf16Index(lines[row], first);
            int end = DiffSurface.Utf16Index(lines[row], last);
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

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--desktop-launch")) {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "environment.json");
            var settings = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            foreach (var setting in settings)
                Environment.SetEnvironmentVariable(setting.Key, setting.Value);
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        int capture = Array.IndexOf(args, "--capture-review");
        if (capture < 0 || capture + 1 >= args.Length) {
            Application.Run(new ReviewWindow(args));
            return;
        }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try {
            Application.Run(new ReviewWindow(args));
        } catch (Exception error) {
            Directory.CreateDirectory(args[capture + 1]);
            File.WriteAllText(Path.Combine(args[capture + 1], "failure.txt"), error.ToString());
            Environment.ExitCode = 1;
        }
    }
}
