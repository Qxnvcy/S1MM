using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace S1MM.Core;

/// <summary>Turns any text (a profile or modpack name) into something Windows accepts as a file name.</summary>
public static class FileNames
{
    public static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "untitled" : cleaned;
    }

    /// <summary>
    /// One file or folder name that Windows keeps exactly as written: not empty, not "." or "..", no invalid
    /// characters and no trailing dot or space (Windows would quietly drop those and write somewhere else).
    /// </summary>
    internal static bool IsPlain(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.') && !name.EndsWith(' ');
}

/// <summary>A zip made by <see cref="SaveFolders.Backup"/>: of the Saves folder before a profile switch, or of a deleted profile's saves.</summary>
public sealed record SaveBackup(string ZipPath, string ProfileName, DateTime TakenAt, bool OfDeletedProfile);

/// <summary>A save slot ("7656\SaveGame_2") inside a backup zip, and when its newest file was written.</summary>
public sealed record BackupSlot(string Slot, DateTime LastWritten);

/// <summary>
/// How many save slots the game's menu shows: 5, or with the Save Expansion mod (Nexus 2374) its "Save-slot capacity"
/// setting, which is 10 unless set to 15 or 20.
/// </summary>
public static class SaveSlots
{
    public const int Vanilla = 5;
    public const int Max = 20;
    public const int SaveExpansionNexusId = 2374;
    private const int SaveExpansionDefault = 10;
    // Save Expansion 1.0.1's MelonPreferences category and entry.
    private const string SaveExpansionCategory = "SaveExpansion";
    private const string SlotCapacityEntry = "SlotCapacity";

    public static int Count(GameInstall game)
    {
        if (!ModScanner.Scan(game).Any(m => m.Enabled && IsSaveExpansion(m))) return Vanilla;
        return ReadCapacity(Path.Combine(game.UserDataPath, "MelonPreferences.cfg")) ?? SaveExpansionDefault;
    }

    private static bool IsSaveExpansion(ModInfo mod) =>
        mod.NexusModId == SaveExpansionNexusId ||
        Letters(mod.Name).Contains("saveexpansion") ||
        Letters(Path.GetFileNameWithoutExtension(mod.BaseFileName)).Contains("saveexpansion");

    private static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>
    /// Save Expansion's capacity from MelonLoader's settings ("SlotCapacity = 15" under [SaveExpansion]), rounded up to
    /// 10, 15 or 20 the way the mod rounds it. Null when the setting isn't there or isn't a number.
    /// </summary>
    private static int? ReadCapacity(string cfgPath)
    {
        try
        {
            if (!File.Exists(cfgPath)) return null;
            string? section = null;
            foreach (var raw in File.ReadLines(cfgPath))
            {
                var line = raw.Trim();
                if (line.StartsWith('#')) continue;
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line[1..^1].Trim();
                    continue;
                }
                var eq = line.IndexOf('=');
                if (eq <= 0 || !string.Equals(section, SaveExpansionCategory, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(line[..eq].Trim().Trim('"'), SlotCapacityEntry, StringComparison.OrdinalIgnoreCase)) continue;
                var value = line[(eq + 1)..];
                var comment = value.IndexOf('#');
                if (comment >= 0) value = value[..comment];
                if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    return n <= 10 ? 10 : n <= 15 ? 15 : Max;
                return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the default will do */ }
        return null;
    }
}

/// <summary>
/// Schedule I's save folder (…\LocalLow\TVGS\Schedule I\Saves\&lt;SteamID64&gt;\SaveGame_N) and the file
/// operations that give each profile its own saves: moving them in and out, backups and copying one slot.
/// </summary>
public static class SaveFolders
{
    /// <summary>The game's Saves folder, or the S1MM_SAVES_DIR environment variable (handy for testing).</summary>
    public static string SavesDir { get; set; } =
        Environment.GetEnvironmentVariable("S1MM_SAVES_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(LocalLowPath(), "TVGS", "Schedule I", "Saves");

    /// <summary>Zip backups of the Saves folder, made before every profile switch.</summary>
    public static string BackupsDir => Path.Combine(AppPaths.DataDir, "save-backups");

    /// <summary>The subfolder of the backups folder that keeps the saves of deleted profiles (never thinned out).</summary>
    public const string DeletedProfilesFolder = "deleted-profiles";
    public static string DeletedProfilesDir => Path.Combine(BackupsDir, DeletedProfilesFolder);

    private static readonly Regex SlotName = new(@"^SaveGame_(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Backup zips are named "&lt;this&gt;-&lt;profile&gt;.zip", so name order is age order.</summary>
    private const string StampFormat = "yyyyMMdd-HHmmss-fff";

    /// <summary>
    /// Moves everything inside <paramref name="from"/> into <paramref name="to"/> (created if needed).
    /// Never overwrites: if any entry already exists in the target, throws <see cref="IOException"/> before moving anything.
    /// A missing or empty source does nothing.
    /// </summary>
    public static void MoveContents(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        var entries = Directory.EnumerateFileSystemEntries(from)
            .OrderBy(e => Path.GetFileName(e), StringComparer.Ordinal)
            .ToList();
        if (entries.Count == 0) return;

        foreach (var entry in entries)
        {
            var dest = Path.Combine(to, Path.GetFileName(entry));
            if (File.Exists(dest) || Directory.Exists(dest))
                throw new IOException($"'{dest}' already exists, so no saves were moved.");
        }

        Directory.CreateDirectory(to);
        bool sameVolume = SameVolume(from, to);
        foreach (var entry in entries)
        {
            var dest = Path.Combine(to, Path.GetFileName(entry));
            if (Directory.Exists(entry))
            {
                if (sameVolume) Directory.Move(entry, dest);
                else MoveDirectoryAcrossVolumes(entry, dest);
            }
            else
            {
                File.Move(entry, dest); // copies and deletes when the volumes differ
            }
        }
    }

    /// <summary>
    /// Zips the whole Saves folder into <paramref name="backupsDir"/> and keeps only the newest <paramref name="keep"/> zips there.
    /// Returns the zip's path, or null when there is nothing to back up. A failed backup leaves nothing behind.
    /// </summary>
    public static string? Backup(string savesDir, string backupsDir, string label, int keep = 20)
    {
        if (!Directory.Exists(savesDir)) return null;
        var files = Directory.EnumerateFiles(savesDir, "*", SearchOption.AllDirectories).ToList();
        if (files.Count == 0) return null;

        Directory.CreateDirectory(backupsDir);
        var stem = DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture) + "-" + FileNames.Safe(label);
        var path = Path.Combine(backupsDir, stem + ".zip");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(backupsDir, $"{stem}-{n}.zip");

        var tmp = path + ".tmp";
        try
        {
            using (var fs = File.Create(tmp))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                    zip.CreateEntryFromFile(file, Path.GetRelativePath(savesDir, file).Replace('\\', '/'), CompressionLevel.Optimal);
            }
            File.Move(tmp, path);
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* best effort */ }
            throw;
        }

        foreach (var old in Directory.GetFiles(backupsDir, "*.zip").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).Skip(keep))
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* try again next time */ }
        }
        return path;
    }

    /// <summary>The backup zips in <paramref name="backupsDir"/> and in its deleted-profiles folder, newest first.</summary>
    public static IReadOnlyList<SaveBackup> ListBackups(string backupsDir)
    {
        var backups = new List<SaveBackup>();
        foreach (var (dir, ofDeletedProfile) in new[] { (backupsDir, false), (Path.Combine(backupsDir, DeletedProfilesFolder), true) })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var zip in Directory.EnumerateFiles(dir, "*.zip"))
            {
                var stem = Path.GetFileNameWithoutExtension(zip);
                if (stem.Length > StampFormat.Length + 1 && stem[StampFormat.Length] == '-' &&
                    DateTime.TryParseExact(stem[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var takenAt))
                    backups.Add(new SaveBackup(zip, stem[(StampFormat.Length + 1)..], takenAt, ofDeletedProfile));
                else
                    backups.Add(new SaveBackup(zip, stem, File.GetLastWriteTime(zip), ofDeletedProfile));
            }
        }
        return backups.OrderByDescending(b => b.TakenAt).ToList();
    }

    /// <summary>Save slots ("7656\SaveGame_1") relative to <paramref name="savesDir"/>, by SteamID then slot number.</summary>
    public static IReadOnlyList<string> ListSlots(string savesDir)
    {
        if (!Directory.Exists(savesDir)) return Array.Empty<string>();
        var slots = new List<(string steamId, int number, string rel)>();
        foreach (var steamDir in Directory.EnumerateDirectories(savesDir))
        foreach (var slotDir in Directory.EnumerateDirectories(steamDir))
        {
            var match = SlotName.Match(Path.GetFileName(slotDir));
            if (!match.Success) continue;
            int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            slots.Add((Path.GetFileName(steamDir), number, Path.GetRelativePath(savesDir, slotDir)));
        }
        return slots
            .OrderBy(s => s.steamId, StringComparer.Ordinal)
            .ThenBy(s => s.number)
            .Select(s => s.rel)
            .ToList();
    }

    public static int CountSaves(string savesDir) => ListSlots(savesDir).Count;

    /// <summary>The save slots in a backup zip, by SteamID then slot number, like <see cref="ListSlots"/>.</summary>
    public static IReadOnlyList<BackupSlot> ListSlotsInBackup(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var slots = new Dictionary<string, (string steamId, int number, DateTime lastWritten)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.Replace('\\', '/').Split('/');
            if (parts.Length < 3 || !FileNames.IsPlain(parts[0])) continue;
            var match = SlotName.Match(parts[1]);
            if (!match.Success) continue;
            int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            var slot = Path.Combine(parts[0], parts[1]);
            var written = entry.LastWriteTime.LocalDateTime;
            if (!slots.TryGetValue(slot, out var seen) || written > seen.lastWritten) slots[slot] = (parts[0], number, written);
        }
        return slots
            .OrderBy(s => s.Value.steamId, StringComparer.Ordinal)
            .ThenBy(s => s.Value.number)
            .Select(s => new BackupSlot(s.Key, s.Value.lastWritten))
            .ToList();
    }

    /// <summary>
    /// Copies one save slot into the first free SaveGame_N (N = 1…<paramref name="maxSlots"/>) under the same SteamID
    /// folder of <paramref name="toSavesDir"/>. Returns the new slot's path, or null when every slot is taken.
    /// A copy that fails part way is removed.
    /// </summary>
    public static string? CopySlot(string fromSavesDir, string slotRelative, string toSavesDir, int maxSlots = SaveSlots.Vanilla)
    {
        var source = Path.Combine(fromSavesDir, slotRelative);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException($"Save not found: {source}");
        var steamId = Path.GetDirectoryName(slotRelative);
        if (string.IsNullOrEmpty(steamId)) throw new ArgumentException($"Not a save slot: {slotRelative}", nameof(slotRelative));

        var dest = FreeSlot(toSavesDir, steamId, maxSlots);
        if (dest != null) CopyDirectoryOrNothing(source, dest);
        return dest;
    }

    /// <summary>
    /// Like <see cref="CopySlot"/>, for a slot inside a backup zip. Throws <see cref="InvalidDataException"/>, before
    /// writing anything, when a name in the zip would land outside the new slot.
    /// </summary>
    public static string? CopySlotFromBackup(string zipPath, string slotRelative, string toSavesDir, int maxSlots = SaveSlots.Vanilla)
    {
        var parts = slotRelative.Split('\\', '/');
        if (parts.Length != 2 || !FileNames.IsPlain(parts[0]) || !SlotName.IsMatch(parts[1]))
            throw new ArgumentException($"Not a save slot: {slotRelative}", nameof(slotRelative));
        var prefix = parts[0] + "/" + parts[1] + "/";

        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count == 0) throw new DirectoryNotFoundException($"Save not found: {slotRelative} in {zipPath}");

        var dest = FreeSlot(toSavesDir, parts[0], maxSlots);
        if (dest == null) return null;
        var root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        var files = new List<(ZipArchiveEntry entry, string target)>();
        foreach (var entry in entries)
        {
            var rel = entry.FullName.Replace('\\', '/')[prefix.Length..];
            if (rel.Length == 0 || rel.EndsWith('/')) continue; // a folder: its files bring it along
            var target = Path.GetFullPath(Path.Combine(dest, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!rel.Split('/').All(FileNames.IsPlain) || !target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"This backup can't be unpacked safely: {entry.FullName}");
            files.Add((entry, target));
        }

        try
        {
            Directory.CreateDirectory(dest);
            foreach (var (entry, target) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }
        catch
        {
            try { Directory.Delete(dest, true); } catch { /* best effort */ }
            throw;
        }
        return dest;
    }

    private static string? FreeSlot(string savesDir, string steamId, int maxSlots)
    {
        for (int i = 1; i <= maxSlots; i++)
        {
            var dest = Path.Combine(savesDir, steamId, "SaveGame_" + i.ToString(CultureInfo.InvariantCulture));
            if (!Directory.Exists(dest) && !File.Exists(dest)) return dest;
        }
        return null;
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(source, file)));
    }

    /// <summary>Copies a folder to a new <paramref name="dest"/>; when a file fails, removes the half-made copy and rethrows.</summary>
    private static void CopyDirectoryOrNothing(string source, string dest)
    {
        try { CopyDirectory(source, dest); }
        catch
        {
            try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch { /* best effort */ }
            throw;
        }
    }

    /// <summary>Copy, check the copy, then delete the original (Directory.Move can't cross drives).</summary>
    internal static void MoveDirectoryAcrossVolumes(string source, string dest)
    {
        CopyDirectoryOrNothing(source, dest);
        static (int count, long bytes) Measure(string dir)
        {
            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
            return (files.Count, files.Sum(f => f.Length));
        }
        if (Measure(source) != Measure(dest))
        {
            try { Directory.Delete(dest, true); } catch { /* best effort */ }
            throw new IOException($"Copying '{source}' to '{dest}' didn't produce the same files, so it was left where it was.");
        }
        Directory.Delete(source, true);
    }

    private static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static readonly Guid LocalAppDataLow = new("A520A1A4-1780-4FF6-BD18-167343C5AF16");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    /// <summary>%USERPROFILE%\AppData\LocalLow (Unity games keep their saves there).</summary>
    internal static string LocalLowPath()
    {
        try
        {
            int hr = SHGetKnownFolderPath(LocalAppDataLow, 0, IntPtr.Zero, out var ptr);
            try
            {
                if (hr == 0 && Marshal.PtrToStringUni(ptr) is { Length: > 0 } path) return path;
            }
            finally
            {
                if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
    }
}
