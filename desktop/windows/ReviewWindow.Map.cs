using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    void RenderMap(Dictionary<string, object> data)
    {
        if (!surface.Available) return;
        var activeFlow = Value(data, "active_flow");
        var key = Field(data, "head") + Field(data, "base") + "|" + Convert.ToString(activeFlow);
        focusedEvidence = Equals(Value(data, "evidence_focus"), true);
        if (key != evidenceKey) {
            evidenceKey = key;
            selectedEvidence.Clear();
            evidencePivot = -1;
        }
        evidenceItems.Clear();
        var cards = new List<MapSurface.Card>();
        for (int id = 0; id < items.Count; id++) {
            var item = items[id];
            if (Field(item, "kind") != "box" || !Equals(Value(item, "group"), activeFlow)) continue;
            cards.Add(new MapSurface.Card {
                Id = id, Title = Field(item, "title"), Path = Field(item, "path").Split('/').Last(),
                Group = Convert.ToInt32(Value(item, "group")), Depth = Convert.ToInt32(Value(item, "depth")),
                Column = Convert.ToInt32(Value(item, "column")), Steps = ArrayField(item, "steps").Select(Convert.ToString).ToArray(),
                Approved = Equals(Value(item, "approved"), true)
            });
        }
        var entries = ArrayField(data, "evidence").Cast<Dictionary<string, object>>();
        if (activeFlow == null) entries = items.Select((item, id) => new {item, id})
            .Where(pair => Field(pair.item, "kind") == "file")
            .Select(pair => new Dictionary<string, object>(pair.item) {{ "index", pair.id }});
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
        var edges = ArrayField(data, "connections").Cast<System.Collections.IEnumerable>()
            .Select(pair => pair.Cast<object>().Select(Convert.ToInt32).ToArray());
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
