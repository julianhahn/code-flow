using System;
using System.IO;

sealed partial class ReviewWindow
{
    string diagramToken;
    const string GenerateDiagramsLabel = "Generate diagrams";
    const string StopDiagramsLabel = "Stop generation";

    void GenerateOrStopDiagrams()
    {
        if (diagramToken != null) {
            if (RequestCancellation(diagramToken)) generateDiagrams.Enabled = false;
            return;
        }
        if (visualState == null || busy) return;
        diagramToken = Guid.NewGuid().ToString("N");
        string marker = CancelMarker(diagramToken);
        var request = Request("generate-diagrams", "cancel_token", diagramToken);
        request["flow_diff"] = true;
        generateDiagrams.Text = StopDiagramsLabel;
        Send(request, Render, true, () => {
            try { File.Delete(marker); } catch (IOException) { }
            diagramToken = null;
            generateDiagrams.Text = GenerateDiagramsLabel;
            generateDiagrams.Enabled = true;
        });
        status.Text = "Generating diagrams…";
    }
}
