using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    protected override bool ShowWithoutActivation
    {
        get { return captureDirectory != null; }
    }

    void CaptureFixture()
    {
        var request = Request("resume");
        request["flow_diff"] = true;
        Send(request, data => {
            if (data == null) {
                Environment.ExitCode = 1;
                Close();
                return;
            }
            Render(data);
            Directory.CreateDirectory(captureDirectory);
            CaptureWindow("review");
            ToggleChat();
            CaptureWindow("sidebar");
            lightMode.Checked = false;
            CaptureWindow("dark");
            lightMode.Checked = true;
            ShowOverview(false);
            CaptureWindow("overview");
            ShowOverview(true);
            CaptureWindow("dashboard");
            ShowFolders();
            CaptureWindow("folders");
            Close();
        });
    }

    void CaptureWindow(string name)
    {
        PerformLayout();
        var output = Path.Combine(captureDirectory, "native-" + name + ".png");
        using (var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height)) {
            using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(BackColor);
            foreach (Control child in Controls.Cast<Control>().Reverse())
                if (child.Visible && child.Width > 0 && child.Height > 0)
                    child.DrawToBitmap(bitmap, child.Bounds);
            if (side.Visible) {
                CompositeScene(bitmap, surface, surface.CaptureFrame, "map");
                CompositeScene(bitmap, codeSurface, codeSurface.CaptureFrame, "diff");
            }
            bitmap.Save(output);
        }
    }

    void CompositeScene(Bitmap window, Control view, Func<string, bool> capture, string name)
    {
        if (!view.Visible) return;
        var path = Path.Combine(captureDirectory, "surface-" + name + ".bmp");
        if (!capture(path)) throw new InvalidOperationException("Failed to capture the " + name + " surface.");
        using (var frame = Image.FromFile(path))
        using (var graphics = Graphics.FromImage(window))
            graphics.DrawImageUnscaled(frame, PointToClient(view.PointToScreen(Point.Empty)));
        File.Delete(path);
    }
}
