using System.IO;
using System.Windows;
using S1MM.Core;

namespace S1MM.App;

public partial class MainWindow
{
    /// <summary>Versions and enabled mods, for the top of a bug or crash report.</summary>
    private string BuildReportDetails()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        var details = $"- Mod manager: {version}\n- Windows: {Environment.OSVersion.Version}\n";
        if (_game != null)
        {
            details += $"- Game build: {_game.Runtime}{(_game.SteamBranch != null ? $" ({_game.SteamBranch})" : "")}\n" +
                       $"- MelonLoader: {_game.MelonLoaderVersion ?? "not installed"}\n";
            var mods = _modRows.Where(r => r.Enabled).Take(40).Select(r => $"{r.Name} {r.Version}".Trim()).ToList();
            details += $"- Enabled mods: {(mods.Count == 0 ? "none" : string.Join(", ", mods))}\n";
        }
        return details;
    }

    private void ReportBug_Click(object sender, RoutedEventArgs e)
    {
        var details = BuildReportDetails();

        var log = BugReport.Tail(AppPaths.LogFile, 25);
        // The in-game mod menu writes to MelonLoader's log.
        if (_game != null)
            log.AddRange(BugReport.Tail(Path.Combine(_game.RootPath, "MelonLoader", "Latest.log"), 10,
                line => line.Contains("S1MM", StringComparison.OrdinalIgnoreCase)));

        new BugReportWindow(details, log) { Owner = this }.ShowDialog();
    }
}
