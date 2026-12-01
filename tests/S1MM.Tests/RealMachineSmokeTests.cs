using S1MM.Core;
using Xunit.Abstractions;

namespace S1MM.Tests;

/// <summary>Read-only checks against the real machine. Never writes anything into the game folder.</summary>
public class RealMachineSmokeTests
{
    private readonly ITestOutputHelper _out;
    public RealMachineSmokeTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void FindInstalls_and_scan_do_not_throw()
    {
        var installs = GameLocator.FindInstalls();
        _out.WriteLine($"Found {installs.Count} install(s)");
        if (installs.Count == 0)
        {
            const string known = @"C:\Program Files (x86)\Steam\steamapps\common\Schedule I";
            if (!GameLocator.IsGameRoot(known)) return; // nothing on this machine; skip
            installs = new[] { GameLocator.Inspect(known) };
        }

        foreach (var g in installs)
        {
            _out.WriteLine($"{g.RootPath} runtime={g.Runtime} ML={g.MelonLoaderInstalled} {g.MelonLoaderVersion} branch={g.SteamBranch}");
            var mods = ModScanner.Scan(g);
            var cfgs = ConfigService.Scan(g);
            ConfigService.LinkConfigsToMods(mods, cfgs);
            foreach (var m in mods)
                _out.WriteLine($"  mod [{m.Location}] {m.Name} {m.Version} enabled={m.Enabled} melon={m.IsMelonMod} rt={m.TargetRuntime} cfgs={m.RelatedConfigs.Count}");
            foreach (var c in cfgs)
            {
                _out.WriteLine($"  cfg {c.RelativePath} ({c.Format}) owner={c.OwnerModName}");
                if (c.Format is ConfigFormat.MelonPreferences or ConfigFormat.Ini)
                    KeyValueDocument.Load(File.ReadAllText(c.FilePath), c.Format);
                else if (c.Format == ConfigFormat.Json)
                    ConfigService.Validate(File.ReadAllText(c.FilePath), c.Format);
            }
        }
    }
}
