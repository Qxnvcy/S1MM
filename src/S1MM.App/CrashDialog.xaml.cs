using System.Diagnostics;
using System.Windows;
using S1MM.Core;

namespace S1MM.App;

/// <summary>Shows what the logs say about a crash and how to fix it, and opens a pre-filled GitHub issue (the user presses Submit).</summary>
public partial class CrashDialog : Window
{
    private readonly CrashDiagnosis _diagnosis;
    private readonly string _description;
    private readonly string _details;

    public CrashDialog(CrashDiagnosis diagnosis, string details)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        _diagnosis = diagnosis;
        _details = details;
        _description = Description(diagnosis);
        SummaryText.Text = diagnosis.Summary;
        FixText.Text = string.Join("\n", diagnosis.Fixes.Select((f, i) => $"{i + 1}. {f}"));
        PreviewBox.Text = BugReport.Body(_description, _details, diagnosis.Evidence);
    }

    /// <summary>True when the user asked to stop checking for crashes.</summary>
    public bool StopChecking => StopCheckingBox.IsChecked == true;

    private static string Description(CrashDiagnosis d)
    {
        var text = d.Summary + "\n";
        if (d.SuspectMods.Count > 0) text += $"\n**Mods named in the log:** {string.Join(", ", d.SuspectMods)}\n";
        text += "\n**Suggested fixes:**\n" + string.Join("\n", d.Fixes.Select((f, i) => $"{i + 1}. {f}"));
        return text;
    }

    private void Send_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = BugReport.Url(_diagnosis.Title, _description, _details, _diagnosis.Evidence);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            Close();
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't open the crash report page", ex);
            MessageBox.Show(this, $"Couldn't open your browser: {ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
