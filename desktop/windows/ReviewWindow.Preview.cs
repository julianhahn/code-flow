using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button previewAction;

    void ShowFlowPreview()
    {
        Send(Request("preview-route"), data => {
            if (data == null) return;
            using (var dialog = new Form { Text = "Flow preview", ClientSize = new Size(720, 580),
                StartPosition = FormStartPosition.CenterParent, Icon = Icon }) {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16),
                    ColumnCount = 1, RowCount = 4 };
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                dialog.Controls.Add(layout);
                var page = new TextBox { Dock = DockStyle.Top, AccessibleName = "Preview page path",
                    Text = Field(data, "route") };
                var note = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8),
                    Text = "Preview page path, starting with /app/. Use a preview test account." };
                var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
                var transcript = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, AccessibleName = "Preview setup" };
                var evidence = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
                    AccessibleName = "Captured preview evidence", Visible = false };
                var output = new Panel { Dock = DockStyle.Fill };
                output.Controls.Add(transcript);
                output.Controls.Add(evidence);
                layout.Controls.Add(note);
                layout.Controls.Add(page);
                layout.Controls.Add(actions);
                layout.Controls.Add(output);
                bool pending = false;
                using (var poll = new Timer { Interval = 500 }) {
                    poll.Tick += (sender, e) => {
                        if (busy) return;
                        Send(Request("preview-status"), reply => {
                            if (reply == null || Equals(Value(reply, "running"), true)) return;
                            poll.Stop();
                            pending = false;
                            actions.Enabled = true;
                            page.ReadOnly = false;
                            var image = Field(reply, "image");
                            if (image.Length != 0 && File.Exists(image)) {
                                var old = evidence.Image;
                                using (var file = Image.FromFile(image)) evidence.Image = new Bitmap(file);
                                if (old != null) old.Dispose();
                                evidence.Show();
                                evidence.BringToFront();
                                note.Text = "Preview evidence · " + page.Text.Trim();
                            } else {
                                evidence.Hide();
                                transcript.Text = Field(reply, "setup") + Field(reply, "error");
                            }
                        }, false);
                    };
                    Action<string> start = action => {
                        if (action != "setup" && !page.Text.Trim().StartsWith("/app/", StringComparison.Ordinal)) {
                            transcript.Text = "Enter a preview page path beginning with /app/.";
                            return;
                        }
                        evidence.Hide();
                        transcript.Text = action == "setup" ? "Checking preview prerequisites…" :
                            action == "sign-in" ? "Sign in in the preview browser, then return to Code Flow." : "Capturing the preview page…";
                        var request = Request("preview-start", "action", action);
                        request["route"] = page.Text.Trim();
                        page.ReadOnly = true;
                        Send(request, reply => {
                            if (reply == null) return;
                            pending = true;
                            actions.Enabled = false;
                            poll.Start();
                        }, false, () => { if (!pending) page.ReadOnly = false; });
                    };
                    actions.Controls.Add(Button("Find preview setup", () => start("setup")));
                    actions.Controls.Add(Button("Sign in and capture", () => start("sign-in")));
                    actions.Controls.Add(Button("Capture preview", () => start("capture")));
                    dialog.FormClosing += (sender, e) => { if (pending) e.Cancel = true; };
                    ReviewStyle.Apply(dialog);
                    dialog.ShowDialog(this);
                }
                if (evidence.Image != null) evidence.Image.Dispose();
            }
        }, false);
    }
}
