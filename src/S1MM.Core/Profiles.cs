using System.Text.Json;

namespace S1MM.Core;

/// <summary>A named mod setup: which mods are on, plus its own saves (kept aside while another profile is active).</summary>
public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Game-relative paths of the mod files that are on in this profile ("Mods\X.dll", never ".disabled").</summary>
    public List<string> EnabledMods { get; set; } = new();
}

/// <summary>
/// This Windows user's profiles, kept in &lt;Dir&gt;\profiles.json. The active profile's saves are the game's own
/// Saves folder; every other profile's saves wait in &lt;Dir&gt;\&lt;id&gt;\Saves. Changes are saved straight away.
/// </summary>
public sealed class ProfileStore
{
    private sealed class FileModel
    {
        public string? ActiveId { get; set; }
        public List<Profile> Profiles { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly List<Profile> _profiles = new();
    private string? _activeId;

    public ProfileStore(string dir)
    {
        Dir = dir;
        Load();
    }

    public static ProfileStore ForCurrentUser() => new(Path.Combine(AppPaths.DataDir, "profiles"));

    public string Dir { get; }
    public string FilePath => Path.Combine(Dir, "profiles.json");
    public IReadOnlyList<Profile> Profiles => _profiles;
    public Profile? Active => _profiles.FirstOrDefault(p => p.Id == _activeId);

    /// <summary>Where this profile's saves are kept while it isn't active.</summary>
    public string SavesDirFor(Profile p) => Path.Combine(Dir, p.Id, "Saves");

    /// <summary>The active profile; the first time, a "Default" profile made from the mods that are on right now.</summary>
    public Profile EnsureDefault(GameInstall game)
    {
        if (Active is { } active) return active;
        if (_profiles.Count > 0)
        {
            SetActive(_profiles[0]);
            return _profiles[0];
        }
        var profile = new Profile { Name = "Default", EnabledMods = ProfileMods.ReadEnabled(game) };
        _profiles.Add(profile);
        _activeId = profile.Id;
        Save();
        return profile;
    }

    public Profile Create(string name, IEnumerable<string> enabledMods)
    {
        var profile = new Profile { Name = CheckName(name), EnabledMods = enabledMods.ToList() };
        _profiles.Add(profile);
        Save();
        return profile;
    }

    public void Rename(Profile p, string name)
    {
        Own(p).Name = CheckName(name);
        Save();
    }

    /// <summary>Forgets a profile. Its stored saves are the caller's to back up or delete.</summary>
    public void Remove(Profile p)
    {
        Own(p);
        if (p.Id == _activeId)
            throw new InvalidOperationException("The active profile can't be deleted. Switch to another profile first.");
        _profiles.Remove(p);
        Save();
    }

    public void SetActive(Profile p)
    {
        _activeId = Own(p).Id;
        Save();
    }

    /// <summary>"Name", or "Name (2)", "Name (3)"… when that is taken.</summary>
    public string UniqueName(string wanted)
    {
        wanted = wanted.Trim();
        bool Taken(string n) => _profiles.Any(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(wanted)) return wanted;
        for (int i = 2; ; i++)
        {
            var candidate = $"{wanted} ({i})";
            if (!Taken(candidate)) return candidate;
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel { ActiveId = _activeId, Profiles = _profiles }, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(FilePath));
            if (model == null) return;
            _profiles.AddRange(model.Profiles.Where(p => !string.IsNullOrWhiteSpace(p.Id)));
            _activeId = model.ActiveId;
        }
        catch (JsonException)
        {
            // Keep the damaged file for whoever wants to repair it; a fresh list is saved over the original.
            try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Profile Own(Profile p) =>
        _profiles.Contains(p) ? p : throw new ArgumentException("That profile isn't in this list.", nameof(p));

    private static string CheckName(string name) =>
        string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A profile needs a name.", nameof(name)) : name.Trim();
}

/// <summary>Reads and applies which mods are on, by game-relative path.</summary>
public static class ProfileMods
{
    public sealed record ApplyResult(int TurnedOn, int TurnedOff, IReadOnlyList<string> Missing);

    /// <summary>Game-relative paths ("Mods\X.dll") of every mod file that is on.</summary>
    public static List<string> ReadEnabled(GameInstall game) =>
        ModScanner.Scan(game).Where(m => m.Enabled).Select(m => Path.GetRelativePath(game.RootPath, m.FilePath)).ToList();

    /// <summary>
    /// Turns on exactly the listed mods and turns every other mod off. Listed mods that aren't installed
    /// are returned in <see cref="ApplyResult.Missing"/>.
    /// </summary>
    public static ApplyResult Apply(GameInstall game, IReadOnlyCollection<string> enabledMods)
    {
        var wanted = new HashSet<string>(enabledMods, StringComparer.OrdinalIgnoreCase);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int on = 0, off = 0;
        // X.dll and a leftover X.dll.disabled share a key; when the mod should be on and a copy already is, leave the rest.
        foreach (var copies in ModScanner.Scan(game).GroupBy(m => KeyOf(game, m), StringComparer.OrdinalIgnoreCase))
        {
            found.Add(copies.Key);
            if (wanted.Contains(copies.Key))
            {
                if (copies.Any(m => m.Enabled)) continue;
                ModScanner.SetEnabled(copies.First(), true);
                on++;
            }
            else
            {
                foreach (var mod in copies.Where(m => m.Enabled))
                {
                    ModScanner.SetEnabled(mod, false);
                    off++;
                }
            }
        }
        var missing = enabledMods.Where(e => !found.Contains(e)).ToList();
        return new ApplyResult(on, off, missing);
    }

    private static string KeyOf(GameInstall game, ModInfo mod) =>
        Path.GetRelativePath(game.RootPath, Path.Combine(Path.GetDirectoryName(mod.FilePath)!, mod.BaseFileName));
}
