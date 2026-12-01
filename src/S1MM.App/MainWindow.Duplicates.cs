using System.IO;
using S1MM.Core;

namespace S1MM.App;

/// <summary>Spotting that a mod being installed is one the user already has.</summary>
public partial class MainWindow
{
    private async Task<bool> IsAlreadyInstalledAsync(DownloadItem item)
    {
        if (item.IsUpdate || _installer == null || item.FilePath == null) return false;
        try
        {
            var installer = _installer;
            var plan = await Task.Run(() => installer.Plan(item.FilePath));
            try { return !plan.IsMelonLoader && FindInstalled(plan, item.ModId) != null; }
            finally { ModInstaller.Cleanup(plan); }
        }
        catch (Exception ex)
        {
            Log.Error($"Couldn't read {item.FilePath}", ex);
            return false;
        }
    }

    /// <summary>The installed copy of the mod in <paramref name="plan"/>, or null if there isn't one.</summary>
    private (string Name, string? Version)? FindInstalled(InstallPlan plan, int? modId)
    {
        var root = _game!.RootPath;
        bool OnDisk(string rel) =>
            File.Exists(Path.Combine(root, rel)) || File.Exists(Path.Combine(root, rel) + GameConstants.DisabledSuffix);

        // A record whose files were deleted by hand doesn't count.
        var record = _installer!.Records.FirstOrDefault(r =>
            ((modId != null && r.NexusModId == modId) ||
             (string.Equals(r.Name, plan.SuggestedName, StringComparison.OrdinalIgnoreCase) &&
              (modId == null || r.NexusModId == null || r.NexusModId == modId)))
            && r.Files.Any(OnDisk));

        // Mods installed by hand or by another manager: match on the Nexus ID or the mod's own dll name.
        // Only Mods/ and Plugins/: libraries in UserLibs/ are shared between unrelated mods.
        var dlls = plan.Files
            .Where(f => f.TargetRelative.StartsWith("Mods", StringComparison.OrdinalIgnoreCase) ||
                        f.TargetRelative.StartsWith("Plugins", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileName(f.TargetRelative))
            .Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var row = _modRows.FirstOrDefault(r => (modId != null && r.Mod.NexusModId == modId) || dlls.Contains(r.Mod.BaseFileName));

        if (record != null) return (record.Name, row?.Mod.Version ?? record.Version);
        if (row != null) return (row.Name, row.Mod.Version);
        return null;
    }
}
