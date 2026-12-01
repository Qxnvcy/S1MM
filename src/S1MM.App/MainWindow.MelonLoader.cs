using System.Diagnostics;
using System.Windows;

namespace S1MM.App;

public partial class MainWindow
{
    /// <summary>The official MelonLoader installer.</summary>
    private const string MelonLoaderDownloadUrl = "https://github.com/LavaGang/MelonLoader.Installer/releases/latest";

    /// <summary>Warns when the game is there but MelonLoader isn't, and offers to open its download page.</summary>
    private void WarnIfMelonLoaderMissing()
    {
        if (_game == null || _game.MelonLoaderInstalled) return;

        var problem = _game.MelonLoaderVersion != null
            ? "MelonLoader looks incomplete (version.dll is missing), so mods won't load."
            : "MelonLoader wasn't found for Schedule I, so mods won't load.";
        var answer = MessageBox.Show(this,
            problem + "\n\n" +
            "Open the official MelonLoader download page in your browser?\n\n" +
            "After downloading: close the game, run the installer, choose Schedule I and install MelonLoader v0.7.3. " +
            "Start the game once, then press Refresh here.",
            "MelonLoader needed", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes) return;

        try { Process.Start(new ProcessStartInfo(MelonLoaderDownloadUrl) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            Log.Error("Couldn't open the MelonLoader download page", ex);
            MessageBox.Show(this, $"Couldn't open your browser. Go to:\n{MelonLoaderDownloadUrl}", Title);
        }
    }
}
