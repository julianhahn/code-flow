using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    readonly Label mapTitle = new Label { Text = "Flow map", Font = ReviewStyle.Bold,
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    bool showingFolderMap;
    Button folderAction, hideSpecs, copyFilePath, flowDetailsAction;
    FlowLayoutPanel stepActions;
    string folderKey, flowReturnHead;
    int flowReturnIndex, flowReturnStep;
    List<Dictionary<string, object>> folderEntries = new List<Dictionary<string, object>>();

    void OpenFolders(Action done = null)
    {
        if (visualState == null) return;
        RememberFlowPosition();
        SendReview(Request("folders"), done);
    }

    void RememberFlowPosition()
    {
        if (!showingFolderMap && index >= 0 && index < items.Count && Field(items[index], "kind") == "box") {
            flowReturnHead = Field(visualState, "head");
            flowReturnIndex = index;
            flowReturnStep = Convert.ToInt32(Value(visualState, "step"));
        }
    }

    void ShowFolders()
    {
        if (searchBar.Visible && showingFolderMap && searchOrigin != null && Value(searchOrigin, "active_flow") != null) {
            CloseDiffSearch();
            return;
        }
        if (!showingFolderMap) {
            OpenFolders();
        } else if (flowReturnHead == Field(visualState, "head") &&
            flowReturnIndex < items.Count && Field(items[flowReturnIndex], "kind") == "box") {
            var request = Request("select", "index", flowReturnIndex);
            request["step"] = flowReturnStep;
            SendReview(request);
        } else {
            OpenFlowReview();
        }
    }

    void ToggleSpecs()
    {
        var folder = Value(visualState, "folder_map") as Dictionary<string, object>;
        if (folder != null)
            SendReview(Request("folders", "hide_specs", !Equals(Value(folder, "hide_specs"), true)), ScheduleDiffSearch);
    }

    void UpdateFolderMap(Dictionary<string, object> folder)
    {
        showingFolderMap = folder != null;
        hideSpecs.Visible = copyFilePath.Visible = showingFolderMap;
        markFile.Visible = !showingFolderMap;
        flowDetailsAction.Visible = stepActions.Visible = !showingFolderMap;
        surface.AccessibleName = showingFolderMap ? "Folder map" : "Flow map";
        if (!showingFolderMap) {
            mapTitle.Text = "Flow map";
            return;
        }
        mapTitle.Text = "Folder map · " + Field(folder, "viewed") + " / " + Field(folder, "visible") + " viewed";
        hideSpecs.Text = Equals(Value(folder, "hide_specs"), true) ? "Show specs" : "Hide specs";
        copyFilePath.Enabled = index >= 0 && index < items.Count;
        if (folder.ContainsKey("files")) {
            folderKey = Field(folder, "key");
            folderEntries = ArrayField(folder, "files").Cast<Dictionary<string, object>>().ToList();
        }
        var cards = folderEntries.Select(entry => {
            int position = Convert.ToInt32(Value(entry, "index"));
            var item = items[position];
            return new MapSurface.Card {
                Id = position, Title = Field(item, "title"), Path = Field(item, "path"),
                Approved = Equals(Value(item, "approved"), true), Status = Field(entry, "status"),
                FolderColumn = Field(entry, "column"), Steps = ArrayField(entry, "rows").Select(Convert.ToString).ToArray()
            };
        }).ToList();
        surface.ShowFolderMap(folderKey, cards, index);
    }
}
