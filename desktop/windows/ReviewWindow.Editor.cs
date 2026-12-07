using System.Collections.Generic;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    Button zedAction;
    Dictionary<string, object> editorTarget;

    void OpenSelectedInZed()
    {
        if (editorTarget != null) OpenInZed(editorTarget);
    }

    void OpenInZed(Dictionary<string, object> location)
    {
        var request = Request("open-in-zed", "path", Field(location, "path"));
        request["line"] = Value(location, "line");
        request["column"] = Value(location, "column");
        Send(request, ignored => { });
    }
}
