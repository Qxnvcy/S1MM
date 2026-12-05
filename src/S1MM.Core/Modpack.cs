using System.IO.Compression;
using System.Text.Json;

namespace S1MM.Core;

/// <summary>modpack.json inside a .s1pack: what the pack holds and which files are on.</summary>
public sealed class ModpackManifest
{
    public int Format { get; set; } = 1;
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedWith { get; set; }
    public string? GameRuntime { get; set; }
    public string? MelonLoaderVersion { get; set; }
    public List<ModpackMod> Mods { get; set; } = new();
    /// <summary>Pack paths ("Mods/X.dll") of the mod files that are on in the exported profile.</summary>
    public List<string> EnabledFiles { get; set; } = new();
}

/// <summary>One mod in a pack, with every file it brings (pack paths) and where to find it on Nexus.</summary>
public sealed class ModpackMod
{
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public string? Author { get; set; }
    public int? NexusModId { get; set; }
    public string? NexusUrl { get; set; }
    public string MainFile { get; set; } = "";
    public List<string> Files { get; set; } = new();
}

/// <summary>
/// The .s1pack format: a zip holding modpack.json plus the mods' files, laid out like the game folder
/// ("Mods/X.dll", "UserData/X.cfg") with forward slashes.
/// </summary>
public static class ModpackFile
{
    public const string Extension = ".s1pack";
    public const string ManifestName = "modpack.json";
    /// <summary>The only game folders a pack may write to.</summary>
    public static readonly string[] AllowedRoots = { "Mods", "Plugins", "UserLibs", "UserData" };

    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static bool IsModpack(string path) => string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);
    public static string ToPackPath(string gameRelative) => gameRelative.Replace('\\', '/');
    public static string ToGameRelative(string packPath) => packPath.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>The file in the game folder for a game-relative path, or its ".disabled" copy; null when neither exists.</summary>
    internal static string? SourceOf(GameInstall game, string gameRelative)
    {
        var path = Path.Combine(game.RootPath, gameRelative);
        if (File.Exists(path)) return path;
        return File.Exists(path + GameConstants.DisabledSuffix) ? path + GameConstants.DisabledSuffix : null;
    }
}

/// <summary>Builds a modpack from a profile's enabled mods and writes it as a .s1pack.</summary>
public static class ModpackExporter
{
    private static readonly string[] ModRoots = { "Mods", "Plugins", "UserLibs" };

    public static ModpackManifest BuildManifest(GameInstall game, ModInstaller installer, IReadOnlyCollection<string> enabledMods,
        string packName, string appVersion)
    {
        var manifest = new ModpackManifest
        {
            Name = packName,
            CreatedWith = $"S1MM {appVersion}",
            GameRuntime = game.Runtime == GameRuntime.Unknown ? null : game.Runtime.ToString(),
            MelonLoaderVersion = game.MelonLoaderVersion,
        };

        var mods = ModScanner.Scan(game);
        ConfigService.LinkConfigsToMods(mods, ConfigService.Scan(game));
        // Keyed like a profile's list: game-relative, without ".disabled". When both copies exist, the one that's on wins.
        var byKey = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            var key = KeyOf(game, mod);
            if (!byKey.TryGetValue(key, out var seen) || (!seen.Enabled && mod.Enabled)) byKey[key] = mod;
        }

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in enabledMods.OrderBy(RootOrder))
        {
            if (!byKey.TryGetValue(entry, out var mod)) continue; // not installed, so nothing to pack
            var main = KeyOf(game, mod);
            manifest.EnabledFiles.Add(ModpackFile.ToPackPath(main));
            if (taken.Contains(main)) continue; // an earlier mod in the pack already brings this file

            var record = installer.FindOwner(mod.FilePath);
            var files = new List<string> { main };
            if (record != null) files.AddRange(record.Files);
            files.AddRange(mod.RelatedConfigs.Select(c => Path.GetRelativePath(game.RootPath, c)));

            int? nexusId = record?.NexusModId ?? mod.NexusModId;
            manifest.Mods.Add(new ModpackMod
            {
                Name = record?.Name is { Length: > 0 } recordName ? recordName
                    : mod.Name.Length > 0 ? mod.Name : Path.GetFileNameWithoutExtension(mod.BaseFileName),
                Version = record?.Version ?? mod.Version,
                Author = mod.Author,
                NexusModId = nexusId,
                NexusUrl = nexusId is int id ? NexusLinks.ModPage(id) : null,
                MainFile = ModpackFile.ToPackPath(main),
                Files = files.Where(f => Exportable(game, f) && taken.Add(f)).Select(ModpackFile.ToPackPath).ToList(),
            });
        }
        return manifest;
    }

    /// <summary>Size of every file the pack will hold, before compression.</summary>
    public static long TotalBytes(GameInstall game, ModpackManifest m) =>
        PackFiles(m).Sum(f => ModpackFile.SourceOf(game, ModpackFile.ToGameRelative(f)) is { } path ? new FileInfo(path).Length : 0);

    /// <summary>Writes the pack to a temporary file first, so a failed export never leaves a half-written pack behind.</summary>
    public static void Write(GameInstall game, ModpackManifest m, string outputPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var tmp = outputPath + ".tmp";
        try
        {
            using (var fs = File.Create(tmp))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                using (var manifest = zip.CreateEntry(ModpackFile.ManifestName, CompressionLevel.Optimal).Open())
                    JsonSerializer.Serialize(manifest, m, ModpackFile.JsonOptions);
                foreach (var file in PackFiles(m))
                {
                    var source = ModpackFile.SourceOf(game, ModpackFile.ToGameRelative(file))
                                 ?? throw new FileNotFoundException($"'{file}' isn't in the game folder any more.", file);
                    zip.CreateEntryFromFile(source, file, CompressionLevel.Optimal);
                }
            }
            File.Move(tmp, outputPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* best effort */ }
            throw;
        }
    }

    private static IEnumerable<string> PackFiles(ModpackManifest m) =>
        m.Mods.SelectMany(x => x.Files).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Only real files under Mods/Plugins/UserLibs/UserData; never version stamps, .bak files or MelonLoader's own configs.</summary>
    private static bool Exportable(GameInstall game, string gameRelative)
    {
        var parts = gameRelative.Split('\\', '/');
        if (parts.Length < 2 || !ModpackFile.AllowedRoots.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return false;
        if (parts.Any(p => p is "" or "." or "..")) return false;
        var name = parts[^1];
        if (name.EndsWith(".s1mm-version", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            return false;
        if (parts[0].Equals("UserData", StringComparison.OrdinalIgnoreCase) && ConfigService.IsLoaderConfig(string.Join('\\', parts.Skip(1))))
            return false;
        return ModpackFile.SourceOf(game, gameRelative) != null;
    }

    private static int RootOrder(string gameRelative)
    {
        var root = gameRelative.Split('\\', '/')[0];
        var i = Array.FindIndex(ModRoots, r => r.Equals(root, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? ModRoots.Length : i;
    }

    private static string KeyOf(GameInstall game, ModInfo mod) =>
        Path.GetRelativePath(game.RootPath, Path.Combine(Path.GetDirectoryName(mod.FilePath)!, mod.BaseFileName));
}
