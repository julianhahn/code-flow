using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly Timer watchRevision = new Timer { Interval = 50000 };
    readonly ReviewEntry revisionNotice = new ReviewEntry();
    Label noticeTitle;
    Button refreshNow;
    string noticeKey;
    string dismissedRevision;
    bool checkingRevision;

    void SetupRevisionNotice()
    {
        revisionNotice.Size = new Size(515, 69);
        revisionNotice.Padding = new Padding(12, 8, 8, 7);
        var notice = Row(0, 62, 108);
        noticeTitle = new Label { Text = "New changes are ready\nYou’re reviewing an earlier commit.",
            Font = ReviewStyle.Body, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = ReviewStyle.Panel };
        notice.Controls.Add(noticeTitle, 0, 0);
        Fill(notice, Button("Later", () => { dismissedRevision = noticeKey; HideRevisionNotice(); }), 1, 38);
        refreshNow = Button("Refresh now", RefreshPinnedReview);
        ((ReviewButton)refreshNow).Primary = true;
        Fill(notice, refreshNow, 2, 38);
        revisionNotice.Controls.Add(notice);
        Controls.Add(revisionNotice);
        revisionNotice.Hide();
        Resize += (sender, e) => PlaceRevisionNotice();
        watchRevision.Tick += async (sender, e) => await PollRevision();
    }

    void PlaceRevisionNotice()
    {
        revisionNotice.Location = new Point(Math.Max(10, (ClientSize.Width - revisionNotice.Width) / 2), 9);
        if (revisionNotice.Visible) revisionNotice.BringToFront();
    }

    void ShowRevisionNotice(string key)
    {
        noticeKey = key;
        if (dismissedRevision == key) return;
        PlaceRevisionNotice();
        revisionNotice.Show();
        revisionNotice.BringToFront();
    }

    void HideRevisionNotice()
    {
        revisionNotice.Hide();
        noticeKey = null;
    }

    void RefreshPinnedReview()
    {
        if (visualState == null || busy) return;
        ulong pr;
        if (!ulong.TryParse(Field(visualState, "pr"), out pr)) return;
        HideRevisionNotice();
        SendReview(Request("open", "pr", pr));
    }

    async Task PollRevision()
    {
        if (visualState == null || checkingRevision || IsDisposed) return;
        ulong pr;
        if (!ulong.TryParse(Field(visualState, "pr"), out pr)) return;
        var source = Field(visualState, "head");
        var baseOid = Field(visualState, "base_oid");
        if (baseOid.Length == 0) return;
        var request = Request("revision", "pr", pr);
        request.Add("head", source);
        request.Add("base", baseOid);
        checkingRevision = true;
        try {
            var data = await Task.Run(() => Probe(request));
            if (IsDisposed || visualState == null || Field(visualState, "head") != source ||
                Field(visualState, "base_oid") != baseOid || Field(visualState, "pr") != pr.ToString()) return;
            if (data != null && Equals(Value(data, "changed"), true))
                ShowRevisionNotice(Field(data, "head") + ":" + Field(data, "base"));
        } catch (IOException) {
            // A disconnected GitHub session leaves the current review available.
        } catch (System.ComponentModel.Win32Exception) {
        } finally {
            checkingRevision = false;
        }
    }

    Dictionary<string, object> Probe(Dictionary<string, object> request)
    {
        var info = BackendInfo("--desktop-service");
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        var format = new JavaScriptSerializer();
        using (var probe = Process.Start(info)) {
            var bytes = Encoding.UTF8.GetBytes(format.Serialize(request) + "\n");
            probe.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            probe.StandardInput.Close();
            var response = probe.StandardOutput.ReadLineAsync();
            if (!probe.WaitForExit(15000)) {
                probe.Kill();
                return null;
            }
            string text = response.GetAwaiter().GetResult();
            if (string.IsNullOrEmpty(text)) return null;
            var envelope = format.Deserialize<Dictionary<string, object>>(text);
            if (envelope.ContainsKey("error")) throw new IOException(Convert.ToString(envelope["error"]));
            return Value(envelope, "ok") as Dictionary<string, object>;
        }
    }
}
