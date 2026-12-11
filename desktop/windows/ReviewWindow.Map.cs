using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    void RenderMap(Dictionary<string, object> data)
    {
        var folder = Value(data, "folder_map") as Dictionary<string, object>;
        UpdateFolderMap(folder);
        var activeFlow = Value(data, "active_flow");
        var key = Field(data, "head") + Field(data, "base") + "|" + Field(data, "view_id") + "|" + Convert.ToString(activeFlow);
        focusedEvidence = Equals(Value(data, "evidence_focus"), true);
        if (key != evidenceKey) {
            evidenceKey = key;
            selectedEvidence.Clear();
            evidencePivot = -1;
        }
        evidenceItems.Clear();
        if (!surface.Available || folder != null) return;
        var cards = new List<MapSurface.Card>();
        var findings = reviewReport == null ? new object[0] : ArrayField(reviewReport, "findings");
        key += "|" + reportRevision;
        for (int id = 0; id < items.Count; id++) {
            var item = items[id];
            if (Field(item, "kind") != "box" || !Equals(Value(item, "group"), activeFlow)) continue;
            var locations = ArrayField(item, "locations");
            string summary = Field(item, "summary");
            var labels = ArrayField(item, "steps").Select(Convert.ToString).ToArray();
            bool repeated = labels.Length == 1 && string.Equals(summary.TrimEnd('.'), labels[0].TrimEnd('.'), StringComparison.OrdinalIgnoreCase);
            if (summary.Length > 0) {
                for (int step = 0; step < Math.Min(locations.Length, labels.Length); ++step) {
                    var anchor = (Dictionary<string, object>)locations[step];
                    bool old = Field(anchor, "side") == "base";
                    string sign = Equals(Value(anchor, "changed"), true) ? (old ? "−" : "+") : old ? "Base L" : "L";
                    labels[step] = sign + Field(anchor, "line") + "  " + Field(anchor, "kind") + "   " + labels[step];
                }
            }
            var card = new MapSurface.Card {
                Id = id, Title = Field(item, "title"), Path = Field(item, "path").Split('/').Last(),
                Group = Convert.ToInt32(Value(item, "group")), Depth = Convert.ToInt32(Value(item, "depth")),
                Column = Convert.ToInt32(Value(item, "column")), Steps = labels, Summary = repeated ? "" : summary,
                Approved = Equals(Value(item, "approved"), true)
            };
            for (int i = 0; i < findings.Length; i++) {
                var finding = (Dictionary<string,object>)findings[i];
                var location = Value(finding, "target") as Dictionary<string,object>;
                if (location != null && Equals(Value(location, "flow"), activeFlow) &&
                    Value(item, "node") != null && Equals(Value(location, "node"), Value(item, "node")))
                    card.Findings.Add(i, Field(finding, "title") + " →");
            }
            cards.Add(card);
        }
        var entries = ArrayField(data, "evidence").Cast<Dictionary<string, object>>();
        int slot = 0;
        foreach (var entry in entries) {
            int id = Convert.ToInt32(Value(entry, "index"));
            if (activeFlow != null) evidenceItems.Add(id);
            cards.Add(new MapSurface.Card {
                Id = id, Title = Field(entry, "title"), Path = Field(entry, "path"), Depth = slot / 2, Column = slot % 2,
                Evidence = true, Selectable = activeFlow != null, Changed = Convert.ToInt32(Value(entry, "changed")),
                Steps = ArrayField(entry, "rows").Select(Convert.ToString).ToArray(),
                Approved = Equals(Value(entry, "approved"), true)
            });
            slot++;
        }
        var edges = ArrayField(data, "routes").OfType<Dictionary<string, object>>().Select(route => {
            string kind = Field(route, "kind");
            return new MapSurface.Route {
                From = Convert.ToInt32(Value(route, "from")), To = Convert.ToInt32(Value(route, "to")),
                Kind = kind == "return" ? 1 : kind == "handoff" ? 2 : kind == "response" ? 3 : kind == "sequence" ? 4 : 0,
                Anchor = Convert.ToInt32(Value(route, "anchor") ?? -1), Caption = Field(route, "label"),
            };
        });
        var stats = Value(data, "flow_stats") as Dictionary<string, object>;
        int covered = stats == null ? 0 : Convert.ToInt32(Value(stats, "covered"));
        surface.ShowReview(key, cards, edges, index, Convert.ToInt32(Value(data, "step")), selectedEvidence, covered);
    }

    void SendEvidenceApproval(int[] ids, bool? value)
    {
        var request = Request("evidence-approve", "indices", ids);
        if (value.HasValue) request.Add("value", value.Value);
        SendReview(request, () => {
            foreach (var id in ids) selectedEvidence.Remove(id);
            surface.MarkEvidence(selectedEvidence);
        });
    }

    void PickMapItem(MapSurface.Hit hit)
    {
        if (hit.Card == -2) {
            if (selectedEvidence.Count > 0) SendEvidenceApproval(selectedEvidence.ToArray(), true);
            return;
        }
        if (hit.Card < 0 || hit.Card >= items.Count) return;
        if (hit.Approval == 3) {
            if (reviewReport == null) return;
            if (side.Panel2Collapsed) ToggleChat();
            else ShowSidebar("Chat");
            OpenFinding(hit.Step);
            return;
        }
        bool evidence = evidenceItems.Contains(hit.Card);
        if (evidence && (hit.Approval == 2 || ModifierKeys == Keys.Control || ModifierKeys == Keys.Shift)) {
            int position = evidenceItems.IndexOf(hit.Card);
            if (ModifierKeys == Keys.Shift && evidencePivot >= 0) {
                for (int i = Math.Min(evidencePivot, position); i <= Math.Max(evidencePivot, position); i++)
                    selectedEvidence.Add(evidenceItems[i]);
            } else {
                if (!selectedEvidence.Add(hit.Card)) selectedEvidence.Remove(hit.Card);
                evidencePivot = position;
            }
            surface.MarkEvidence(selectedEvidence);
        } else if (evidence && hit.Approval == 1) {
            SendEvidenceApproval(new[] { hit.Card }, null);
        } else if (hit.Approval == 1) {
            var request = Request("approve", "index", hit.Card);
            request.Add("value", !Equals(Value(items[hit.Card], "approved"), true));
            SendReview(request);
        } else {
            var request = Request("select", "index", hit.Card);
            request.Add("step", Math.Max(0, hit.Step));
            if (evidence) request.Add("evidence", true);
            SendReview(request);
        }
    }
}
