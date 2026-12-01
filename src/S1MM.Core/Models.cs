namespace S1MM.Core;

public enum GameRuntime { Unknown, IL2CPP, Mono }

public enum ModLocation { Mods, Plugins, UserLibs }

/// <summary>A detected Schedule I installation.</summary>
public sealed record GameInstall(
    string RootPath,
    GameRuntime Runtime,
    bool MelonLoaderInstalled,
    string? MelonLoaderVersion,
    string? SteamBranch)
{
    public string ExePath => Path.Combine(RootPath, GameConstants.ExeName);
    public string ModsPath => GameFolders.Resolve(RootPath, "Mods");
    public string PluginsPath => GameFolders.Resolve(RootPath, "Plugins");
    public string UserLibsPath => GameFolders.Resolve(RootPath, "UserLibs");
    public string UserDataPath => GameFolders.Resolve(RootPath, "UserData");
    public string MelonLogPath => Path.Combine(GameFolders.Resolve(RootPath, "MelonLoader"), "Latest.log");

    public string PathFor(ModLocation loc) => loc switch
    {
        ModLocation.Mods => ModsPath,
        ModLocation.Plugins => PluginsPath,
        ModLocation.UserLibs => UserLibsPath,
        _ => ModsPath,
    };
}

/// <summary>A mod assembly found on disk.</summary>
public sealed class ModInfo
{
    public required string FilePath { get; set; }
    public required ModLocation Location { get; init; }
    public bool Enabled { get; set; }
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public string? Author { get; set; }
    public string? DownloadLink { get; set; }
    /// <summary>"IL2CPP", "Mono", "Both" or null when the mod doesn't say.</summary>
    public string? TargetRuntime { get; set; }
    public bool IsMelonMod { get; set; }
    public long SizeBytes { get; set; }
    public DateTime Modified { get; set; }
    public int? NexusModId { get; set; }
    public List<string> RelatedConfigs { get; } = new();

    /// <summary>File name without the ".disabled" suffix.</summary>
    public string BaseFileName => ModScanner.StripDisabled(Path.GetFileName(FilePath));
    public string FileName => Path.GetFileName(FilePath);
}

public enum ConfigFormat { MelonPreferences, Json, Ini, Text }

public sealed class ConfigFileInfo
{
    public required string FilePath { get; init; }
    public required string RelativePath { get; init; }
    public required ConfigFormat Format { get; init; }
    public long SizeBytes { get; init; }
    public DateTime Modified { get; init; }
    public string? OwnerModName { get; set; }
    public string DisplayName => RelativePath;
}

/// <summary>Files written by an install, so it can be cleanly removed later.</summary>
public sealed class InstallRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public int? NexusModId { get; set; }
    public int? NexusFileId { get; set; }
    public string? SourceArchive { get; set; }
    public DateTime InstalledAt { get; set; } = DateTime.UtcNow;
    /// <summary>Paths relative to the game root.</summary>
    public List<string> Files { get; set; } = new();
}

public static class GameConstants
{
    public const string SteamAppId = "3164500";
    public const string ExeName = "Schedule I.exe";
    public const string NexusDomain = "schedule1";
    public const string NexusGameUrl = "https://www.nexusmods.com/games/schedule1";
    public const string NexusModsUrl = "https://www.nexusmods.com/games/schedule1/mods";
    public const string DisabledSuffix = ".disabled";
}

/// <summary>Case-insensitive lookup of game sub-folders (installs use "Mods" or "mods").</summary>
public static class GameFolders
{
    public static string Resolve(string root, string name)
    {
        try
        {
            if (Directory.Exists(root))
            {
                foreach (var d in Directory.EnumerateDirectories(root))
                    if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                        return d;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Path.Combine(root, name);
    }
}
