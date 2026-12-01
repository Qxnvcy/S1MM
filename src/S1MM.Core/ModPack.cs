using System.IO.Compression;
using System.Text.Json;

namespace S1MM.Core;

/// <summary>One mod inside a pack: what it was called, which Nexus page it came from, and the files that belong to it.</summary>
public sealed class ModPackEntry
{
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public int? NexusModId { get; set; }
    public int? NexusFileId { get; set; }
    /// <summary>Paths relative to the game folder, with '/' separators.</summary>
    public List<string> Files { get; set; } = new();
}

public sealed class ModPackManifest
{
    public int Format { get; set; } = 1;
    public string? Runtime { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<ModPackEntry> Mods { get; set; } = new();
}

/// <summary>
/// Exports the installed mods (and their configs) to one .zip, and reads such a zip back.
/// The zip mirrors the game folder (Mods/, Plugins/, UserLibs/, UserData/) plus a manifest that keeps
/// each mod's name, version and Nexus ids, so importing gives the same per-mod installs and update checks.
/// </summary>
public static class ModPack
{
    public const string ManifestName = "s1mm-modpack.json";
    private static readonly string[] PackFolders = { "Mods", "Plugins", "UserLibs", "UserData" };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    /// <summary>Builds the manifest for these mods without writing anything.</summary>
    public static ModPackManifest Build(GameInstall game, IReadOnlyList<InstallRecord> records, IEnumerable<ModInfo> mods)
    {
        var manifest = new ModPackManifest { Runtime = game.Runtime.ToString() };
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byRecord = new Dictionary<string, ModPackEntry>();

        foreach (var mod in mods)
        {
            var baseRel = Path.GetRelativePath(game.RootPath, ModScanner.IsDisabledName(mod.FilePath)
                ? mod.FilePath[..^GameConstants.DisabledSuffix.Length] : mod.FilePath);
            var owner = records.FirstOrDefault(r => r.Files.Any(f => string.Equals(f, baseRel, StringComparison.OrdinalIgnoreCase)));

            ModPackEntry entry;
            if (owner != null)
            {
                if (byRecord.TryGetValue(owner.Id, out var existing)) entry = existing;
                else
                {
                    entry = new ModPackEntry
                    {
                        Name = owner.Name, Version = owner.Version, NexusModId = owner.NexusModId, NexusFileId = owner.NexusFileId,
                    };
                    byRecord[owner.Id] = entry;
                    manifest.Mods.Add(entry);
                    foreach (var rel in owner.Files) AddFile(game, entry, claimed, rel);
                }
            }
            else
            {
                // placed by hand: no record, so the mod's own file and its stamp are all there is
                entry = new ModPackEntry { Name = mod.Name, Version = mod.Version, NexusModId = mod.NexusModId };
                manifest.Mods.Add(entry);
                AddFile(game, entry, claimed, baseRel);
                AddFile(game, entry, claimed, Path.GetRelativePath(game.RootPath, InGameStampPath(mod.FilePath)));
            }
            AddFile(game, entry, claimed, baseRel);
            foreach (var cfg in mod.RelatedConfigs)
                AddFile(game, entry, claimed, Path.GetRelativePath(game.RootPath, cfg));
        }
        manifest.Mods.RemoveAll(m => m.Files.Count == 0);
        return manifest;
    }

    // The stamp sits next to the dll as X.s1mm-version (see ModCatalog.StampPath in the in-game project).
    private static string InGameStampPath(string dllPath) =>
        Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(dllPath)!, ModScanner.StripDisabled(Path.GetFileName(dllPath))), ".s1mm-version");

    /// <summary>Adds a file when it exists (as is or disabled), is in a pack folder, and no other mod claimed it.</summary>
    private static void AddFile(GameInstall game, ModPackEntry entry, HashSet<string> claimed, string rel)
    {
        var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length < 2 || parts.Contains("..") || !PackFolders.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return;
        var full = Path.Combine(game.RootPath, rel);
        // a disabled mod only exists as X.dll.disabled; keep the file as it is on disk
        var onDisk = File.Exists(full) ? rel : File.Exists(full + GameConstants.DisabledSuffix) ? rel + GameConstants.DisabledSuffix : null;
        if (onDisk == null) return;
        var norm = onDisk.Replace('\\', '/');
        if (claimed.Add(norm)) entry.Files.Add(norm);
    }

    /// <summary>Writes the zip. Returns how many mods and files went in.</summary>
    public static (int Mods, int Files) Export(GameInstall game, ModPackManifest manifest, string zipPath)
    {
        var tmp = zipPath + ".tmp";
        int files = 0;
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry(ManifestName);
                using (var s = entry.Open()) JsonSerializer.Serialize(s, manifest, Json);
                foreach (var rel in manifest.Mods.SelectMany(m => m.Files))
                {
                    var src = Path.Combine(game.RootPath, rel.Replace('/', Path.DirectorySeparatorChar));
                    // a running game keeps its files open for reading only; share so they can still be copied
                    using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var e = zip.CreateEntry(rel, CompressionLevel.Optimal);
                    using var output = e.Open();
                    input.CopyTo(output);
                    files++;
                }
            }
            File.Move(tmp, zipPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
        }
        return (manifest.Mods.Count, files);
    }

    /// <summary>Reads the manifest of a zip, or null when it isn't a mod pack made by this program.</summary>
    public static ModPackManifest? ReadManifest(string zipPath)
    {
        try
        {
            if (!string.Equals(Path.GetExtension(zipPath), ".zip", StringComparison.OrdinalIgnoreCase)) return null;
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(ManifestName);
            if (entry == null) return null;
            using var s = entry.Open();
            var m = JsonSerializer.Deserialize<ModPackManifest>(s, Json);
            return m is { Format: 1 } && m.Mods != null ? m : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Unpacks a pack into a fresh staging folder (zip-slip safe).</summary>
    public static string Extract(string zipPath)
    {
        var dir = Path.Combine(Path.GetTempPath(), "S1MM", "staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { ModInstaller.ExtractArchive(zipPath, dir); }
        catch { try { Directory.Delete(dir, true); } catch { } throw; }
        return dir;
    }
}
