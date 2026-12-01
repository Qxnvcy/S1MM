using S1MM.Core;

namespace S1MM.App;

/// <summary>"Outdated mods" prompt and applying the updates the user ticked.</summary>
public partial class MainWindow
{
    // Mods waiting for the user to click a download button on Nexus, in order.
    private readonly List<(int ModId, string Url)> _manualUpdates = new();

    private async Task OfferUpdatesAsync(List<ModUpdate> updates)
    {
        var dlg = new UpdateDialog(updates) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        _manualUpdates.Clear();
        try
        {
            // Only Premium accounts may download through the API; everyone else has to click on the site.
            bool premium = (await _nexus.ValidateAsync()).IsPremium;
            foreach (var update in dlg.Chosen)
            {
                var file = PickFile(await _nexus.GetFilesAsync(update.ModId));
                if (file != null && premium) await DownloadModFileAsync(update.ModId, file.FileId, null, null, install: true);
                else
                {
                    // With a clear latest file, open that file's own download page.
                    var url = NexusLinks.FilesPage(update.ModId);
                    if (file != null) url += $"&file_id={file.FileId}";
                    _manualUpdates.Add((update.ModId, url));
                }
            }
            OpenNextManualUpdate();
        }
        catch (Exception ex)
        {
            Log.Error("Updating mods failed", ex);
            SetStatus($"Update failed: {ex.Message}");
        }
    }

    private static bool IsMainFile(NexusFile f) => string.Equals(f.Category, "MAIN", StringComparison.OrdinalIgnoreCase);

    /// <summary>The highest of the mod page's version and its main files' versions.</summary>
    private static string? LatestVersion(string? pageVersion, List<NexusFile> files)
    {
        var latest = pageVersion;
        foreach (var f in files.Where(IsMainFile))
            if (string.IsNullOrWhiteSpace(latest) || VersionUtil.IsNewer(f.Version, latest)) latest = f.Version;
        return latest;
    }

    /// <summary>
    /// The newest main file (never an in-between version), or null when several share the newest version:
    /// then the user chooses on the Nexus page rather than us guessing the variant.
    /// </summary>
    private NexusFile? PickFile(List<NexusFile> files)
    {
        var main = files.Where(IsMainFile).ToList();
        // Drop files built for the other game runtime.
        var other = _game?.Runtime.ToString().Equals("Mono", StringComparison.OrdinalIgnoreCase) == true ? "il2cpp" : "mono";
        main.RemoveAll(f => $"{f.Name} {f.FileName}".Contains(other, StringComparison.OrdinalIgnoreCase));
        var newest = main.Where(f => !main.Any(o => VersionUtil.IsNewer(o.Version, f.Version))).ToList();
        return newest.Count == 1 ? newest[0] : null;
    }

    private void OpenNextManualUpdate()
    {
        if (_manualUpdates.Count == 0) return;
        NavigateWeb(_manualUpdates[0].Url);
        SetStatus($"Click a download button on this page to update ({_manualUpdates.Count} left).");
    }

    /// <summary>Called after a successful install: clear its "update" mark and move on to the next page.</summary>
    private void OnModInstalled(int modId)
    {
        foreach (var r in _modRows.Where(r => r.Mod.NexusModId == modId)) r.UpdateStatus = null;
        if (_manualUpdates.RemoveAll(u => u.ModId == modId) > 0) OpenNextManualUpdate();
    }
}
