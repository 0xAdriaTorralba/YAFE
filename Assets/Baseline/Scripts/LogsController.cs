using System;

// The newest status message of the app (render started or finished, input errors, links, bookmarks). The UI Toolkit
// shell shows it as a toast (YAFE.UI.Toolkit.ToolkitShell). It used to write a log panel of the uGUI pages; that panel
// is removed with the uGUI interface ([43] task E).
public static class LogsController
{
    public static string LastMessage { get; private set; } = "";
    public static string LastColour { get; private set; } = "";
    public static int Count { get; private set; }
    public static event Action<string, string> Logged;

    // Only the first message counts (the callers send one).
    public static void UpdateLogs(string[] newLogs, string color){
        if (newLogs == null || newLogs.Length == 0 || newLogs[0] == null){
            return;
        }
        LastMessage = newLogs[0];
        LastColour = color ?? "";
        Count++;
        Logged?.Invoke(LastMessage, LastColour);
    }
}
