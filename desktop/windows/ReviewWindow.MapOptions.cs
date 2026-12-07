using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    bool referenceMode, allConnections;
    Button mapOptions;
    readonly ToolTip referenceHelp = new ToolTip();

    void UpdateReferenceMode()
    {
        if (referenceMode) mapTitle.Text += " · References";
        mapTitle.AccessibleDescription = referenceMode ? Field(visualState, "reference_summary") : "";
        referenceHelp.SetToolTip(mapTitle, mapTitle.AccessibleDescription);
    }

    void ShowMapOptions()
    {
        using (var dialog = BuildMapOptions()) dialog.ShowDialog(this);
    }

    Form BuildMapOptions()
    {
        var dialog = new Form { Text = "Map options", Icon = Icon, ClientSize = new Size(480, 255),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = ReviewStyle.Panel, ForeColor = ReviewStyle.Ink, Font = ReviewStyle.Body };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(17), BackColor = ReviewStyle.Panel };
        foreach (int height in new[] { 40, 32, 32, 65, 50 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Map options", Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 18, FontStyle.Bold) }, 0, 0);
        var flow = Value(visualState, "active_flow");
        bool hasRoutes = flow != null && ArrayField(visualState, "routes").OfType<Dictionary<string, object>>()
            .Any(route => Equals(Value(items[Convert.ToInt32(Value(route, "from"))], "group"), flow));
        var connections = new CheckBox { Text = "Show all connections", Dock = DockStyle.Fill,
            Checked = allConnections, Enabled = hasRoutes && surface.Available };
        connections.CheckedChanged += (sender, e) => {
            allConnections = connections.Checked;
            surface.ShowAllConnections(allConnections);
        };
        layout.Controls.Add(connections, 0, 1);
        var references = new CheckBox { Text = "Reference mode", Dock = DockStyle.Fill, Checked = referenceMode };
        var referenceText = new Label { Dock = DockStyle.Fill, ForeColor = ReviewStyle.Muted };
        Action refreshReference = () => {
            string summary = Field(visualState, "reference_summary");
            referenceText.Text = referenceMode
                ? (summary.Length == 0 ? "Select a file to see its reference summary." : summary)
                : "";
        };
        refreshReference();
        references.CheckedChanged += (sender, e) => {
            referenceMode = references.Checked;
            var folder = Value(visualState, "folder_map") as Dictionary<string, object>;
            mapTitle.Text = folder == null ? "Flow map" : "Folder map · " + Field(folder, "viewed") + " / " + Field(folder, "visible") + " viewed";
            UpdateReferenceMode();
            refreshReference();
        };
        layout.Controls.Add(references, 0, 2);
        layout.Controls.Add(referenceText, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        var close = Compact("Close", 66, dialog.Close);
        close.Height = 33;
        actions.Controls.Add(close);
        var import = Compact("Import flow JSON", 137, () => {
            dialog.Close();
            ImportFlow();
        });
        import.Height = 33;
        actions.Controls.Add(import);
        layout.Controls.Add(actions, 0, 4);
        dialog.CancelButton = close;
        return dialog;
    }

    void ImportFlow()
    {
        if (visualState == null || busy) return;
        using (var dialog = new OpenFileDialog {
            Title = "Open Flowgen PR review", Filter = "Flowgen JSON (*.json)|*.json",
            CheckFileExists = true, RestoreDirectory = true,
        }) {
            if (dialog.ShowDialog(this) == DialogResult.OK)
                SendReview(Request("import-flow", "path", dialog.FileName));
        }
    }
}
