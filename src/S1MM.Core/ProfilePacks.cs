namespace S1MM.Core;

/// <summary>Profiles and mod packs (<see cref="ModPack"/>): a pack of the active profile, and the profile a pack makes.</summary>
public static class ProfilePacks
{
    /// <summary>A pack of the active profile: the mods that are on, with their files and configs. Mods that are off stay out.</summary>
    public static ModPackManifest Build(GameInstall game, IReadOnlyList<InstallRecord> records)
    {
        var mods = ModScanner.Scan(game);
        // Linked over every mod, as the Mods tab does, so a config of a mod that's off doesn't go to one that's on.
        ConfigService.LinkConfigsToMods(mods, ConfigService.Scan(game));
        return ModPack.Build(game, records, mods.Where(m => m.Enabled));
    }

    /// <summary>
    /// The mods a pack turns on, as a profile lists them ("Mods\X.dll"): the installed mods whose .dll the pack holds.
    /// Call it once the pack is installed. A mod the pack holds as X.dll.disabled stays off, and so does every mod
    /// the pack doesn't hold.
    /// </summary>
    public static List<string> EnabledMods(GameInstall game, ModPackManifest pack)
    {
        var turnedOn = new HashSet<string>(
            pack.Mods.SelectMany(m => m.Files ?? [])
                .Where(f => f != null && f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Replace('/', Path.DirectorySeparatorChar)),
            StringComparer.OrdinalIgnoreCase);
        return ModScanner.Scan(game).Select(m => ProfileMods.KeyOf(game, m)).Where(turnedOn.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Once a pack is installed: makes a profile called <paramref name="name"/> (made unique) that turns the pack's mods on,
    /// then turns back on exactly the mods in <paramref name="onBefore"/>, so the profile you're on keeps the mods it had on.
    /// </summary>
    public static Profile MakeProfile(ProfileStore store, GameInstall game, IReadOnlyCollection<string> onBefore, ModPackManifest pack, string name)
    {
        var profile = store.Create(store.UniqueName(name), EnabledMods(game, pack));
        ProfileMods.Apply(game, onBefore);
        return profile;
    }
}
