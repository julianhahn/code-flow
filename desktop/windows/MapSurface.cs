using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class MapSurface : Control
{
    const float MiddleDragSpeed = 1.6f;
    const string Library = "code-flow-map.dll";

    [StructLayout(LayoutKind.Sequential)]
    public struct Hit { public int Card, Step, Approval; }

    [DllImport(Library)] static extern bool cf_map_attach(IntPtr window);
    [DllImport(Library)] static extern void cf_map_begin(IntPtr window);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern bool cf_map_add_card(IntPtr window,
        int id, float x, float y, string title, string path, string steps, int approved, int selected, int active);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern bool cf_map_add_evidence(
        IntPtr window, int id, string path, string preview, int approved);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern bool cf_map_add_folder(IntPtr window, int id, string name, int heading);
    [DllImport(Library)] static extern void cf_map_set_file_status(IntPtr window, int id, int status);
    [DllImport(Library)] static extern void cf_map_reset_camera(IntPtr window, float zoom);
    [DllImport(Library)] static extern void cf_map_select_evidence(IntPtr window, int id, int marked);
    [DllImport(Library)] static extern void cf_map_evidence_header(IntPtr window, float x, float y, int count, int lines, int covered);
    [DllImport(Library)] static extern float cf_map_space_columns(IntPtr window);
    [DllImport(Library)] static extern float cf_map_height(IntPtr window, int id);
    [DllImport(Library)] static extern void cf_map_place(IntPtr window, int id, float x, float y);
    [DllImport(Library)] static extern void cf_map_approve(IntPtr window, int id, int value);
    [DllImport(Library)] static extern void cf_map_connect(IntPtr window, int from, int to);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern void cf_map_route(IntPtr window, int from, int to, int kind, int anchor, string caption);
    [DllImport(Library)] static extern void cf_map_connection_detail(IntPtr window, int full);
    [DllImport(Library)] static extern void cf_map_commit(IntPtr window);
    [DllImport(Library)] static extern void cf_map_pan(IntPtr window, float dx, float dy);
    [DllImport(Library)] static extern void cf_map_zoom(IntPtr window, float x, float y, float amount);
    [DllImport(Library)] static extern int cf_map_zoom_percent(IntPtr window);
    [DllImport(Library)] static extern void cf_map_fit(IntPtr window);
    [DllImport(Library)] static extern void cf_map_center(IntPtr window, int card);
    [DllImport(Library)] static extern void cf_map_focus(IntPtr window, int card, int step);
    [DllImport(Library)] static extern Hit cf_map_hit(IntPtr window, float x, float y);
    [DllImport(Library)] static extern void cf_map_theme(IntPtr window, bool dark);

    [DllImport(Library, CharSet = CharSet.Unicode)]
    static extern void cf_map_annotate(IntPtr window, int id, int index, string text);

    public sealed class Card
    {
        public int Id, Group, Column, Depth;
        public string Title, Path, FolderColumn, Status, Summary;
        public readonly Dictionary<int, string> Findings = new Dictionary<int, string>();
        public string[] Steps;
        public bool Approved, Evidence, Selectable;
        public int Changed;
    }

    public sealed class Route
    {
        public int From, To, Kind, Anchor;
        public string Caption;
    }

    internal bool ClickFinding(int index)
    {
        for (int y = 0; y < Height; y += 4) {
            var hit = cf_map_hit(Handle, 60, y);
            if (hit.Approval == 3 && hit.Step == index) {
                Picked(hit);
                return true;
            }
        }
        return false;
    }

    public void ShowAllConnections(bool full)
    {
        if (Available) cf_map_connection_detail(Handle, full ? 1 : 0);
    }

    public event Action<Hit> Picked;
    public event Action<int> ZoomChanged;
    public bool Available { get; private set; }
    string revision;
    float evidenceStart;
    IList<Card> evidenceCards;
    Point lastMouse;
    Point origin;
    bool panning, dragged;
    bool leftGesture;

    public MapSurface()
    {
        Dock = DockStyle.Fill;
        TabStop = true;
        AccessibleName = "Flow map";
        AccessibleDescription = "Use arrow keys and approval shortcuts, or switch to the review list.";
        SetStyle(ControlStyles.Selectable | ControlStyles.Opaque, true);
    }

    [DllImport(Library, CharSet = CharSet.Unicode)] static extern bool cf_map_capture(IntPtr window, string path);

    public bool CaptureFrame(string path)
    {
        return Available && cf_map_capture(Handle, path);
    }

    public void SetDark(bool dark)
    {
        if (Available) cf_map_theme(Handle, dark);
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        try { Available = cf_map_attach(Handle); }
        catch (DllNotFoundException) { Available = false; }
        catch (BadImageFormatException) { Available = false; }
        revision = null;
        if (Available) {
            cf_map_theme(Handle, SystemColors.Window.GetBrightness() < 0.45f);
            cf_map_zoom(Handle, 0, 0, .85f);
            NotifyZoom();
        }
    }

    int coveredLines;
    bool showingFolders;

    public void ShowFolderMap(string key, IList<Card> files, int focus)
    {
        if (!Available) return;
        if (revision != key) {
            if (!showingFolders) {
                cf_map_reset_camera(Handle, .9f);
                NotifyZoom();
            }
            showingFolders = true;
            revision = key;
            cf_map_begin(Handle);
            int nextFolder = -3;
            float left = 30;
            foreach (var column in files.GroupBy(file => file.FolderColumn)) {
                cf_map_add_folder(Handle, nextFolder, column.Key.ToUpperInvariant(), 1);
                cf_map_place(Handle, nextFolder--, left, 25);
                float top = 74, right = left;
                var parents = new Dictionary<string, int>();
                foreach (var file in column) {
                    var parts = file.Path.Split('/');
                    int parent = -1;
                    string prefix = "";
                    for (int depth = 0; depth < parts.Length - 1; depth++) {
                        prefix += "/" + parts[depth];
                        int id;
                        if (!parents.TryGetValue(prefix, out id)) {
                            id = nextFolder--;
                            parents.Add(prefix, id);
                            cf_map_add_folder(Handle, id, parts[depth], 0);
                            cf_map_place(Handle, id, left + depth * 28, top);
                            if (parent != -1) cf_map_connect(Handle, parent, id);
                            top += 39;
                        }
                        parent = id;
                    }
                    string status = file.Status.Length == 0 ? "M" : file.Status;
                    cf_map_add_evidence(Handle, file.Id, status + "  " + file.Title,
                        string.Join("\n", file.Steps), file.Approved ? 1 : 0);
                    cf_map_set_file_status(Handle, file.Id, status[0]);
                    float x = left + (parts.Length - 1) * 28;
                    cf_map_place(Handle, file.Id, x, top);
                    if (parent != -1) cf_map_connect(Handle, parent, file.Id);
                    top += cf_map_height(Handle, file.Id) + 26;
                    right = Math.Max(right, x + 390);
                }
                left = right + 86;
            }
        }
        foreach (var file in files) cf_map_approve(Handle, file.Id, file.Approved ? 1 : 0);
        cf_map_focus(Handle, focus, -1);
        if (!panning) cf_map_center(Handle, focus);
        cf_map_commit(Handle);
    }

    public void ShowReview(string key, IList<Card> cards, IEnumerable<Route> edges, int focus, int step, ISet<int> marked, int covered)
    {
        if (!IsHandleCreated || !Available) return;
        if (revision != key) {
            if (showingFolders) {
                showingFolders = false;
                cf_map_reset_camera(Handle, .85f);
                NotifyZoom();
            }
            revision = key;
            cf_map_begin(Handle);
            foreach (var card in cards) {
                if (card.Evidence) cf_map_add_evidence(Handle, card.Id, card.Path,
                    string.Join("\n", card.Steps), card.Approved ? 1 : 0);
                else cf_map_add_card(Handle, card.Id, 0, 0, card.Title, card.Path,
                    string.Join("\n", card.Steps), card.Approved ? 1 : 0, 0, -1);
                if (!String.IsNullOrWhiteSpace(card.Summary))
                    cf_map_annotate(Handle, card.Id, -1, card.Summary);
                foreach (var finding in card.Findings)
                    cf_map_annotate(Handle, card.Id, finding.Key, finding.Value);
            }
            float left = 5;
            foreach (var group in cards.Where(card => !card.Evidence).GroupBy(card => card.Group)) {
                var columns = group.Select(card => card.Column).Distinct().OrderBy(column => column).ToList();
                var positions = columns.Select((column, index) => new { column, index })
                    .ToDictionary(pair => pair.column, pair => pair.index);
                float top = 30;
                foreach (var row in group.GroupBy(card => card.Depth).OrderBy(row => row.Key)) {
                    float height = 0;
                    foreach (var card in row) {
                        cf_map_place(Handle, card.Id, left + positions[card.Column] * 462, top);
                        height = Math.Max(height, cf_map_height(Handle, card.Id));
                    }
                    top += height + 88;
                }
                left += 462 * columns.Count - 32;
            }
            evidenceStart = left;
            evidenceCards = cards.Where(card => card.Evidence).ToList();
            float evidenceTop = evidenceCards.Any(card => card.Selectable) ? 104 : 30;
            foreach (var row in evidenceCards.GroupBy(card => card.Depth)) {
                float height = 0;
                foreach (var card in row) {
                    cf_map_place(Handle, card.Id, evidenceStart + card.Column * 402, evidenceTop);
                    height = Math.Max(height, cf_map_height(Handle, card.Id));
                }
                evidenceTop += height + 12;
            }
            foreach (var edge in edges) cf_map_route(Handle, edge.From, edge.To, edge.Kind, edge.Anchor, edge.Caption);
            evidenceStart += cf_map_space_columns(Handle);
        }
        foreach (var card in cards)
            cf_map_approve(Handle, card.Id, card.Approved ? 1 : 0);
        coveredLines = covered;
        MarkEvidence(marked);
        cf_map_focus(Handle, focus, step);
        if (!panning) cf_map_center(Handle, focus);
        cf_map_commit(Handle);
    }

    public void MarkEvidence(ISet<int> marked)
    {
        if (!Available || evidenceCards == null || !evidenceCards.Any(card => card.Selectable)) return;
        foreach (var card in evidenceCards)
            cf_map_select_evidence(Handle, card.Id, marked.Contains(card.Id) ? 1 : 0);
        cf_map_evidence_header(Handle, evidenceStart, 30, marked.Count, evidenceCards.Sum(card => card.Changed), coveredLines);
        cf_map_commit(Handle);
    }

    void NotifyZoom()
    {
        if (ZoomChanged != null) ZoomChanged(cf_map_zoom_percent(Handle));
    }

    public void Fit()
    {
        if (!Available) return;
        cf_map_fit(Handle);
        NotifyZoom();
    }

    public void ResetZoom()
    {
        if (Available) Zoom(100f / cf_map_zoom_percent(Handle));
    }

    public void Zoom(float amount)
    {
        if (Available) ZoomAt(ClientSize.Width / 2f, ClientSize.Height / 2f, amount);
    }

    void ZoomAt(float x, float y, float amount)
    {
        cf_map_zoom(Handle, x, y, amount);
        NotifyZoom();
    }

    protected override bool IsInputKey(Keys key)
    {
        switch (key & Keys.KeyCode) {
            case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                return true;
            default: return base.IsInputKey(key);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Available) return;
        Focus();
        if (e.Button != MouseButtons.Middle && e.Button != MouseButtons.Left) return;
        Capture = true;
        origin = lastMouse = e.Location;
        panning = e.Button == MouseButtons.Middle || cf_map_hit(Handle, e.X, e.Y).Card < 0;
        leftGesture = e.Button == MouseButtons.Left;
        dragged = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Available || !Capture) return;
        dragged |= Math.Abs(e.X - origin.X) > 4 || Math.Abs(e.Y - origin.Y) > 4;
        if (panning) PanDrag(e.X - lastMouse.X, e.Y - lastMouse.Y, !leftGesture);
        lastMouse = e.Location;
    }

    internal void PanDrag(int dx, int dy, bool middle)
    {
        float speed = middle ? MiddleDragSpeed : 1f;
        cf_map_pan(Handle, dx * speed, dy * speed);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Available || !Capture) return;
        Capture = false;
        panning = false;
        if (!leftGesture || dragged) return;
        var hit = cf_map_hit(Handle, e.X, e.Y);
        if (hit.Card != -1 && Picked != null) Picked(hit);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (Available && e.Button == MouseButtons.Left && cf_map_hit(Handle, e.X, e.Y).Card >= 0)
            ZoomAt(e.X, e.Y, 1.24f);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Available) return;
        if (ModifierKeys == Keys.Control)
            ZoomAt(e.X, e.Y, (float)Math.Pow(1.13, e.Delta / 120.0));
        else if (ModifierKeys == Keys.Shift)
            cf_map_pan(Handle, e.Delta / 2f, 0);
        else
            cf_map_pan(Handle, 0, e.Delta / 2f);
    }
}
