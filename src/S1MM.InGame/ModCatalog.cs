using System.IO;
using System.Reflection;

namespace S1MM.InGame;

/// <summary>Metadata for a mod that MelonLoader loaded this session.</summary>
public sealed record LoadedMelon(string Name, string? Version, string? Author);

/// <summary>One mod file in Mods/ or Plugins/.</summary>
public sealed class ModEntry
{
    public string Folder { get; init; } = "";          // "Mods" or "Plugins"
    public string BaseFileName { get; init; } = "";    // "X.dll" (without .disabled)
    public string CurrentPath { get; set; } = "";
    public bool EnabledOnDisk { get; set; }
    /// <summary>Whether the file was enabled when the game started (what is actually running now).</summary>
    public bool EnabledAtStartup { get; init; }
    public bool Loaded { get; init; }
    public string DisplayName { get; init; } = "";
    public string? Version { get; init; }
    public string? Author { get; init; }
    public bool IsSelf { get; init; }
    /// <summary>A picture shipped with the mod (see <see cref="ModCatalog.FindIcon"/>), or null.</summary>
    public string? IconPath { get; init; }

    public string Key => ModCatalog.KeyFor(Folder, BaseFileName);
    public bool PendingRestart => EnabledOnDisk != EnabledAtStartup;

    public ModStatus Status =>
        EnabledOnDisk && Loaded ? ModStatus.Running   // loaded now and still on: nothing changes on restart
        : EnabledOnDisk && !Loaded ? (EnabledAtStartup ? ModStatus.FailedToLoad : ModStatus.OnAfterRestart)
        : PendingRestart ? ModStatus.OffAfterRestart
        : ModStatus.Off;
}

public enum ModStatus { Running, OnAfterRestart, OffAfterRestart, FailedToLoad, Off }

/// <summary>File-level logic (no Unity dependencies, so it can be unit tested).</summary>
public static class ModCatalog
{
    public const string DisabledSuffix = ".disabled";

    public static bool IsDisabledName(string fileName) =>
        fileName.EndsWith(".dll" + DisabledSuffix, StringComparison.OrdinalIgnoreCase);

    public static bool IsModFile(string fileName) =>
        fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || IsDisabledName(fileName);

    public static string StripDisabled(string fileName) =>
        IsDisabledName(fileName) ? fileName[..^DisabledSuffix.Length] : fileName;

    public static string KeyFor(string folder, string baseFileName) =>
        (folder + "/" + baseFileName).ToLowerInvariant();

    /// <summary>Enabled state of every mod file right now, keyed by <see cref="KeyFor"/>.</summary>
    public static Dictionary<string, bool> Snapshot(IEnumerable<(string folder, string dir)> folders)
    {
        var result = new Dictionary<string, bool>();
        foreach (var (folder, dir) in folders)
            foreach (var f in SafeFiles(dir))
            {
                var name = Path.GetFileName(f);
                if (!IsModFile(name)) continue;
                var key = KeyFor(folder, StripDisabled(name));
                // If both X.dll and X.dll.disabled exist, the enabled one is what MelonLoader loads.
                result[key] = (result.TryGetValue(key, out var prev) && prev) || !IsDisabledName(name);
            }
        return result;
    }

    public static List<ModEntry> Scan(
        IEnumerable<(string folder, string dir)> folders,
        IReadOnlyDictionary<string, LoadedMelon> loadedByPath,
        IReadOnlyDictionary<string, bool> startupState,
        IReadOnlyDictionary<string, LoadedMelon> knownNames,
        string? selfPath)
    {
        var list = new List<ModEntry>();
        foreach (var (folder, dir) in folders)
        {
            foreach (var f in SafeFiles(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(f);
                if (!IsModFile(fileName)) continue;
                var baseName = StripDisabled(fileName);
                var enabled = !IsDisabledName(fileName);
                var key = KeyFor(folder, baseName);
                // Skip the .disabled twin when the enabled file also exists (it isn't what's running).
                if (!enabled && list.Any(e => e.Key == key)) continue;
                if (enabled) list.RemoveAll(e => e.Key == key && !e.EnabledOnDisk);

                var fullBase = Path.GetFullPath(Path.Combine(dir, baseName));
                loadedByPath.TryGetValue(fullBase.ToLowerInvariant(), out var loaded);
                var info = loaded ?? (knownNames.TryGetValue(key, out var k) ? k : null) ?? ReadAssemblyName(f, baseName);

                list.Add(new ModEntry
                {
                    Folder = folder,
                    BaseFileName = baseName,
                    CurrentPath = Path.GetFullPath(f),
                    EnabledOnDisk = enabled,
                    EnabledAtStartup = startupState.TryGetValue(key, out var s) && s,
                    Loaded = loaded != null,
                    DisplayName = info.Name,
                    Version = StampedVersion(f) ?? info.Version,
                    Author = info.Author,
                    IsSelf = selfPath != null && string.Equals(fullBase, Path.GetFullPath(selfPath), StringComparison.OrdinalIgnoreCase),
                    IconPath = FindIcon(dir, baseName),
                });
            }
        }
        return list;
    }

    /// <summary>Renames X.dll &lt;-&gt; X.dll.disabled. Takes effect next time the game starts.</summary>
    public static void SetEnabled(ModEntry entry, bool enabled)
    {
        if (entry.EnabledOnDisk == enabled) return;
        var dir = Path.GetDirectoryName(entry.CurrentPath)!;
        var target = Path.Combine(dir, enabled ? entry.BaseFileName : entry.BaseFileName + DisabledSuffix);
        if (File.Exists(target))
            throw new IOException($"'{Path.GetFileName(target)}' already exists; remove one of the two copies first.");
        File.Move(entry.CurrentPath, target);
        entry.CurrentPath = target;
        entry.EnabledOnDisk = enabled;
    }

    /// <summary>One or two letters for a mod without a picture: "Banking App" / "BankingApp" → "BA", "labels" → "L".</summary>
    public static string Initials(string name)
    {
        var words = name.Split(new[] { ' ', '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(w => char.IsLetterOrDigit(w[0])).ToArray();
        if (words.Length == 0) return "?";
        if (words.Length >= 2) return (char.ToUpperInvariant(words[0][0]) + "" + char.ToUpperInvariant(words[1][0]));
        var w0 = words[0];
        for (int i = 1; i < w0.Length; i++)
            if (char.IsUpper(w0[i]) && char.IsLower(w0[i - 1])) return char.ToUpperInvariant(w0[0]) + "" + w0[i];
        return char.ToUpperInvariant(w0[0]).ToString();
    }

    /// <summary>Stable (per name, across sessions) index into a colour palette.</summary>
    public static int ColorIndex(string name, int paletteSize)
    {
        uint h = 2166136261;
        foreach (var c in name.ToLowerInvariant()) { h ^= c; h *= 16777619; }
        return (int)(h % (uint)paletteSize);
    }

    // ---- version stamps ---------------------------------------------------------------------------
    // Mod authors often forget to bump the version inside the dll, so the mod manager writes the version
    // that was actually downloaded to X.s1mm-version. It records the dll's size and time: a dll replaced
    // by hand no longer matches, and its own version is shown again.

    public static string StampPath(string dllPath) =>
        Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(dllPath)!, StripDisabled(Path.GetFileName(dllPath))), ".s1mm-version");

    public static void WriteStamp(string dllPath, string version)
    {
        var dll = new FileInfo(dllPath);
        File.WriteAllLines(StampPath(dllPath), new[]
        {
            version.ReplaceLineEndings(" ").Trim(), dll.Length.ToString(), dll.LastWriteTimeUtc.Ticks.ToString(),
        });
    }

    /// <summary>The downloaded version of this dll, or null when there's no stamp or the dll has changed since.</summary>
    public static string? StampedVersion(string dllPath)
    {
        try
        {
            var stamp = StampPath(dllPath);
            if (!File.Exists(stamp)) return null;
            var lines = File.ReadAllLines(stamp);
            var dll = new FileInfo(dllPath);
            if (lines.Length < 3 || !dll.Exists || lines[1] != dll.Length.ToString() ||
                lines[2] != dll.LastWriteTimeUtc.Ticks.ToString()) return null;
            var v = lines[0].Trim();
            // The lists add their own "v".
            if (v.Length > 1 && (v[0] == 'v' || v[0] == 'V') && char.IsDigit(v[1])) v = v[1..];
            return v.Length == 0 ? null : v;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static readonly string[] IconExtensions = { ".png", ".jpg", ".jpeg" };

    /// <summary>
    /// Finds a picture for "X.dll": X.png next to it, or icon.png / X.png inside an "X" folder beside it
    /// (where mods keep their assets). Returns null when there's none.
    /// </summary>
    public static string? FindIcon(string dir, string baseFileName)
    {
        var stem = Path.GetFileNameWithoutExtension(baseFileName);
        if (stem.Length == 0) return null;
        try
        {
            var sub = Path.Combine(dir, stem);
            foreach (var ext in IconExtensions)
            {
                foreach (var candidate in new[] { Path.Combine(dir, stem + ext), Path.Combine(sub, "icon" + ext), Path.Combine(sub, stem + ext) })
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }
        catch (ArgumentException) { }   // odd characters in a file name: no icon, not a crash
        return null;
    }

    private static LoadedMelon ReadAssemblyName(string path, string baseName)
    {
        try
        {
            var an = AssemblyName.GetAssemblyName(path);
            return new LoadedMelon(an.Name ?? Path.GetFileNameWithoutExtension(baseName), an.Version?.ToString(3), null);
        }
        catch
        {
            return new LoadedMelon(Path.GetFileNameWithoutExtension(baseName), null, null);
        }
    }

    private static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>(); }
        catch (IOException) { return Array.Empty<string>(); }
        catch (UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}

