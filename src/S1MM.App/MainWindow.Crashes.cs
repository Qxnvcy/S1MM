using System.Windows;
using S1MM.Core;

namespace S1MM.App;

/// <summary>
/// Notices that Schedule I crashed, works out why from its logs, and offers a pre-filled GitHub report with the fix.
/// The manager usually closes when the game starts, so this runs when the manager opens as well as when the game exits.
/// </summary>
public partial class MainWindow
{
    private bool _crashChecking;

    private async Task CheckForCrashAsync(bool gameJustExited)
    {
        if (_crashChecking || _game == null || !_settings.CheckForCrashes) return;
        _crashChecking = true;
        try
        {
            // Unity's crash handler is still writing its report for a few seconds after the game is gone.
            if (gameJustExited) await Task.Delay(TimeSpan.FromSeconds(6));
            if (await Task.Run(IsGameRunning)) return;

            // The first check only starts the clock, so an old crash from before this feature isn't reported now.
            if (_settings.LastCrashHandledUtc is not DateTime since)
            {
                _settings.LastCrashHandledUtc = DateTime.UtcNow;
                SaveSettings();
                return;
            }

            var game = _game;
            var mods = _modRows.Select(r => r.Mod).ToList();
            var evidence = await Task.Run(() => CrashFinder.Find(game, since));
            if (evidence == null) return;

            var diagnosis = CrashAnalyzer.Analyze(evidence, game, mods);
            // Remember it first, so it is shown once even if the dialog is closed with the X.
            _settings.LastCrashHandledUtc = evidence.TimeUtc;
            SaveSettings();
            Log.Info($"Crash found ({evidence.Source}): {diagnosis.Title}");

            var dlg = new CrashDialog(diagnosis, BuildReportDetails()) { Owner = this };
            dlg.ShowDialog();
            if (dlg.StopChecking)
            {
                _settings.CheckForCrashes = false;
                CheckForCrashesBox.IsChecked = false;
                SaveSettings();
            }
        }
        catch (Exception ex) { Log.Error("Checking for a game crash failed", ex); }
        finally { _crashChecking = false; }
    }
}
