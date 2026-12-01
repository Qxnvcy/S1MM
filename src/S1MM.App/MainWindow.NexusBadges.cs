using S1MM.Core;

namespace S1MM.App;

/// <summary>Keeps the Nexus pages in the Browse tab in step with the Mods tab (see <see cref="NexusBadges"/>).</summary>
public partial class MainWindow
{
    private readonly SemaphoreSlim _badgeLock = new(1, 1);
    private string? _badgeScriptId;

    /// <summary>Tells the Browse tab which Nexus mods are installed, for pages loaded from now on and the one showing.</summary>
    private async Task UpdateNexusBadgesAsync()
    {
        if (Web?.CoreWebView2 is not { } core) return;
        await _badgeLock.WaitAsync();
        try
        {
            var script = NexusBadges.Script(_modRows.Select(r => r.Mod.NexusModId).OfType<int>());
            var previous = _badgeScriptId;
            _badgeScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (previous != null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
            await core.ExecuteScriptAsync(script);
        }
        catch (Exception ex) { Log.Error("Updating the Nexus badges failed", ex); }
        finally { _badgeLock.Release(); }
    }
}
