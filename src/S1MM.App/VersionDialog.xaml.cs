using System.Windows;
using S1MM.Core;

namespace S1MM.App;

/// <summary>Installed vs. new version, side by side. Closing the window picks neither.</summary>
public partial class VersionDialog : Window
{
    /// <summary>True = keep the new one, false = keep the installed one, null = window closed.</summary>
    public bool? KeepNew { get; private set; }

    public VersionDialog(string modName, string? installed, string? incoming, string fileName, bool freshDownload)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        HeadingText.Text = $"You already have \"{modName}\"";
        OldVersionText.Text = Show(installed);
        NewVersionText.Text = Show(incoming);
        OldNameText.Text = modName;
        NewNameText.Text = fileName;
        NewLabelText.Text = freshDownload ? "Just downloaded" : "New file";
        CompareText.Text =
            string.IsNullOrWhiteSpace(installed) || string.IsNullOrWhiteSpace(incoming) ? "Pick the version you want to keep."
            : VersionUtil.IsNewer(incoming, installed) ? "The new one is a newer version."
            : VersionUtil.IsNewer(installed, incoming) ? "The new one is an OLDER version than what you have."
            : "Both are the same version.";
        NoteText.Text = freshDownload
            ? "Keep Installed deletes the new download. Keep New replaces the installed mod."
            : "Keep New replaces the installed mod.";
    }

    private static string Show(string? version) => string.IsNullOrWhiteSpace(version) ? "Unknown" : "v" + version.Trim().TrimStart('v', 'V');

    private void KeepOld_Click(object sender, RoutedEventArgs e) { KeepNew = false; Close(); }

    private void KeepNew_Click(object sender, RoutedEventArgs e) { KeepNew = true; Close(); }
}
