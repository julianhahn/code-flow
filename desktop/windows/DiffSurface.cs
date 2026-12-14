using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

sealed class DiffSurface : Control
{
    const string Library = "code-flow-map.dll";
    const int VerticalScrollbar = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct Hit
    {
        public int Row, Column;
    }

    [DllImport(Library)] static extern bool cf_map_attach(IntPtr window);
    [DllImport(Library)] static extern void cf_map_theme(IntPtr window, bool dark);
    [DllImport(Library)] static extern void cf_map_commit(IntPtr window);
    [DllImport(Library)] static extern void cf_diff_begin(IntPtr window);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern void cf_diff_row(IntPtr window, string number, string sign, string text, int kind);
    [DllImport(Library)] static extern void cf_diff_token(IntPtr window, int row, int first, int last, int kind);
    [DllImport(Library)] static extern void cf_diff_set_font_size(IntPtr window, int pixels);
    [DllImport(Library)] static extern void cf_diff_focus(IntPtr window, int row);
    [DllImport(Library)] static extern void cf_diff_match(IntPtr window, int row, int first, int last);
    [DllImport(Library)] static extern void cf_diff_scroll(IntPtr window, float dx, float dy);
    [DllImport(Library)] static extern int cf_diff_scrollbar_at(IntPtr window, float x, float y);
    [DllImport(Library)] static extern void cf_diff_drag_scrollbar(IntPtr window, int axis, float coordinate, bool begin);
    [DllImport(Library)] static extern Hit cf_diff_hit(IntPtr window, float x, float y);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern void cf_diff_word(IntPtr window, string word);
    [DllImport(Library)] static extern void cf_diff_select(IntPtr window, int firstRow, int firstColumn, int lastRow, int lastColumn);

    public sealed class Line
    {
        public string Number, Sign, Text, Kind, File, Side;
    }

    public sealed class Token
    {
        public string Kind;
        public int Row, First, Last;
    }

    public bool Available { get; private set; }
    public event Action<string, int, int> DefinitionRequested;
    string revision;
    int previousFocus = -1;
    public event Action SelectionChanged;
    int fontSize = 13;
    IList<Line> lines = new List<Line>();
    Hit anchor = new Hit { Row = -1 }, end = new Hit { Row = -1 };
    Point mouse;
    int scrollbarDrag;
    readonly Timer selectionScroll = new Timer { Interval = 16 };

    public DiffSurface()
    {
        Dock = DockStyle.Fill;
        TabStop = true;
        Cursor = Cursors.IBeam;
        AccessibleName = "Code changes";
        AccessibleDescription = "Control-click a name to open its definition. Control+C copies selected code. Use Text view for keyboard access.";
        SetStyle(ControlStyles.Selectable | ControlStyles.Opaque, true);
        selectionScroll.Tick += (sender, args) => {
            if (!Capture || !Available) {
                selectionScroll.Stop();
                return;
            }
            float x = DragOffset(mouse.X, ClientSize.Width);
            float y = DragOffset(mouse.Y, ClientSize.Height);
            if (x != 0 || y != 0) {
                cf_diff_scroll(Handle, x, y);
                Extend(mouse);
            }
        };
        Disposed += (sender, args) => selectionScroll.Dispose();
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

    public void SetFontSize(int pixels)
    {
        if (fontSize == pixels) return;
        fontSize = pixels;
        if (Available && IsHandleCreated) cf_diff_set_font_size(Handle, pixels);
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        try { Available = cf_map_attach(Handle); }
        catch (DllNotFoundException) { Available = false; }
        catch (BadImageFormatException) { Available = false; }
        revision = null;
        if (Available) {
            cf_diff_begin(Handle);
            cf_diff_set_font_size(Handle, fontSize);
            cf_map_theme(Handle, SystemColors.Window.GetBrightness() < 0.45f);
        }
    }

    public void ShowDiff(string key, IList<Line> source, IEnumerable<Token> tokens, int focus)
    {
        if (!IsHandleCreated || !Available) return;
        if (previousFocus != focus || revision != key) {
            previousFocus = focus;
            anchor = end = new Hit { Row = -1 };
            cf_diff_select(Handle, -1, 0, -1, 0);
        }
        if (revision != key) {
            revision = key;
            lines = source;
            cf_diff_begin(Handle);
            foreach (var line in lines) {
                var kind = line.Kind == "inserted" ? 1 : line.Kind == "deleted" ? 2 :
                    line.Kind == "heading" ? 3 : line.Kind == "metadata" ? 4 : 0;
                cf_diff_row(Handle, line.Number, line.Sign, line.Text, kind);
            }
            foreach (var token in tokens) {
                if (token.Row < 0 || token.Row >= lines.Count) continue;
                int kind = SyntaxKind(token.Kind);
                if (kind < 0) continue;
                var text = lines[token.Row].Text;
                cf_diff_token(Handle, token.Row, Utf16Index(text, token.First), Utf16Index(text, token.Last), kind);
            }
        }
        cf_diff_focus(Handle, focus);
        cf_map_commit(Handle);
    }

    internal static int SyntaxKind(string kind)
    {
        switch (kind) {
            case "keyword": return 0;
            case "definition": case "call": return 1;
            case "string": return 2;
            case "constant": return 3;
            case "comment": return 4;
            case "type": return 5;
            default: return -1;
        }
    }

    public static int Utf16Index(string line, int count)
    {
        int position = 0;
        for (int i = 0; i < count && position < line.Length; i++)
            position += Char.IsHighSurrogate(line[position]) && position + 1 < line.Length ? 2 : 1;
        return position;
    }

    public void ClearCodeSelection()
    {
        anchor = end = new Hit { Row = -1 };
        if (Available && IsHandleCreated) cf_diff_select(Handle, -1, 0, -1, 0);
    }

    public void MatchText(int row, int first, int last)
    {
        if (!Available || !IsHandleCreated) return;
        cf_diff_focus(Handle, -1);
        cf_diff_match(Handle, row, first, last);
    }

    public void ShowSearchMatch(int row, int first = 0, int last = 0)
    {
        if (!IsHandleCreated || !Available) return;
        if (row < 0 || row >= lines.Count) cf_diff_match(Handle, -1, 0, 0);
        else cf_diff_match(Handle, row, Utf16Index(lines[row].Text, first), Utf16Index(lines[row].Text, last));
    }

    bool HasSelection {
        get { return anchor.Row >= 0 && end.Row >= 0 && anchor.Row < lines.Count && end.Row < lines.Count &&
            (anchor.Row != end.Row || anchor.Column != end.Column); }
    }

    Dictionary<string, object> Coordinate(int row)
    {
        int number;
        var line = lines[row];
        return new Dictionary<string, object> {
            { "row", row + 1 }, { "line", int.TryParse(line.Number, out number) ? (object)number : null },
            { "side", line.Kind == "deleted" || line.Side == "base" ? "base" : "head" }
        };
    }

    public Dictionary<string, object> SelectedRange {
        get {
            if (!HasSelection) return null;
            return new Dictionary<string, object> {
                { "first", Coordinate(Math.Min(anchor.Row, end.Row)) },
                { "last", Coordinate(Math.Max(anchor.Row, end.Row)) }
            };
        }
    }

    public string SelectedFile
    {
        get {
            if (!HasSelection) return null;
            var first = lines[anchor.Row].File;
            return first == lines[end.Row].File ? first : "";
        }
    }

    public string SelectedText
    {
        get {
            if (!HasSelection) return "";
            Hit first, last;
            SortedSelection(out first, out last);
            var text = new StringBuilder();
            for (int index = first.Row; index <= last.Row; index++) {
                string line = lines[index].Text;
                int begin = index == first.Row ? Math.Min(first.Column, line.Length) : 0;
                int finish = index == last.Row ? Math.Min(last.Column, line.Length) : line.Length;
                if (index != first.Row) text.AppendLine();
                text.Append(line, begin, Math.Max(0, finish - begin));
            }
            return text.ToString();
        }
    }

    void SortedSelection(out Hit first, out Hit last)
    {
        bool forward = anchor.Row < end.Row || (anchor.Row == end.Row && anchor.Column <= end.Column);
        first = forward ? anchor : end;
        last = forward ? end : anchor;
    }

    internal Point CaptureSymbol(string symbol)
    {
        for (int y = 6; y < Height; y += 8) {
            var hit = cf_diff_hit(Handle, 85, y);
            if (hit.Row < 0 || hit.Row >= lines.Count) continue;
            var line = lines[hit.Row];
            if (line.Number != "2" || line.Kind != "inserted") continue;
            int first = line.Text.IndexOf(symbol, StringComparison.Ordinal);
            if (first < 0) continue;
            for (int x = 70; x < Width; x += 2)
                if (cf_diff_hit(Handle, x, y).Column == first + 2) return new Point(x, y);
        }
        throw new InvalidOperationException("Method missing from the visible diff.");
    }

    internal void CaptureSelection(int row)
    {
        anchor = new Hit { Row = row, Column = 0 };
        end = new Hit { Row = row, Column = lines[row].Text.Length };
        cf_diff_select(Handle, row, 0, row, end.Column);
        if (SelectionChanged != null) SelectionChanged();
    }

    void Extend(Point point)
    {
        end = cf_diff_hit(Handle, point.X, point.Y);
        Hit first, last;
        SortedSelection(out first, out last);
        cf_diff_select(Handle, first.Row, first.Column, last.Row, last.Column);
        if (SelectionChanged != null) SelectionChanged();
    }

    static float DragOffset(int position, int extent)
    {
        if (position < 0) return Math.Max(-48, position);
        return position >= extent ? Math.Min(48, position - extent + 1) : 0;
    }

    void DragScrollbar(Point at, bool begin)
    {
        cf_diff_drag_scrollbar(Handle, scrollbarDrag, scrollbarDrag == VerticalScrollbar ? at.Y : at.X, begin);
    }

    internal static int SymbolColumn(string text, int column)
    {
        if (column < 0 || column > text.Length) return -1;
        // DirectWrite returns the caret after the glyph for its trailing half.
        if (column > 0 && (column == text.Length || text[column] == '(')) column--;
        if (column >= text.Length) return -1;
        char c = text[column];
        return Char.IsLetterOrDigit(c) || c == '_' || c == '$' ? column : -1;
    }

    static bool IdentifierChar(char c)
    {
        return Char.IsLetterOrDigit(c) || c == '_' || c == '$';
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Available || e.Button != MouseButtons.Left) return;
        Focus();
        scrollbarDrag = cf_diff_scrollbar_at(Handle, e.X, e.Y);
        if (scrollbarDrag != 0) {
            Capture = true;
            Cursor = Cursors.Default;
            DragScrollbar(e.Location, true);
            return;
        }
        var hit = cf_diff_hit(Handle, e.X, e.Y);
        if (ModifierKeys == Keys.Control && hit.Row >= 0 && hit.Row < lines.Count) {
            var line = lines[hit.Row];
            int number;
            int column = SymbolColumn(line.Text, hit.Column);
            if (line.Kind != "deleted" && line.Side != "base" && column >= 0 && int.TryParse(line.Number, out number)) {
                if (DefinitionRequested != null) DefinitionRequested(line.File, number, column + 1);
                return;
            }
        }
        if (e.Clicks == 2 && hit.Row >= 0 && hit.Row < lines.Count) {
            var text = lines[hit.Row].Text;
            int first = Math.Min(text.Length, Math.Max(0, hit.Column)), last = first;
            while (first > 0 && IdentifierChar(text[first - 1])) first--;
            while (last < text.Length && IdentifierChar(text[last])) last++;
            if (first < last) {
                Capture = false;
                anchor = new Hit { Row = hit.Row, Column = first };
                end = new Hit { Row = hit.Row, Column = last };
                cf_diff_select(Handle, hit.Row, first, hit.Row, last);
                cf_diff_word(Handle, text.Substring(first, last - first));
                if (SelectionChanged != null) SelectionChanged();
                return;
            }
        }
        Capture = true;
        selectionScroll.Start();
        mouse = e.Location;
        anchor = hit;
        Extend(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Available) return;
        mouse = e.Location;
        if (scrollbarDrag != 0) DragScrollbar(mouse, false);
        else if (Capture) Extend(mouse);
        else Cursor = cf_diff_scrollbar_at(Handle, e.X, e.Y) == 0 ? Cursors.IBeam : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Available || !Capture || e.Button != MouseButtons.Left) return;
        if (scrollbarDrag != 0) DragScrollbar(e.Location, false);
        else Extend(e.Location);
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture) return;
        scrollbarDrag = 0;
        selectionScroll.Stop();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Available) return;
        float offset = -e.Delta * 0.45f;
        bool horizontal = ModifierKeys == Keys.Shift;
        cf_diff_scroll(Handle, horizontal ? offset : 0, horizontal ? 0 : offset);
        if (Capture && scrollbarDrag == 0) Extend(mouse);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == (Keys.Control | Keys.C)) {
            var text = SelectedText;
            if (text.Length != 0) Clipboard.SetText(text);
            return true;
        }
        if (Available && (keys == Keys.PageUp || keys == Keys.PageDown)) {
            cf_diff_scroll(Handle, 0, (keys == Keys.PageDown ? 1 : -1) * ClientSize.Height * 0.9f);
            return true;
        }
        return base.ProcessCmdKey(ref message, keys);
    }
}
