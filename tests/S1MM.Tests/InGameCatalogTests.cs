using S1MM.InGame;

namespace S1MM.Tests;

public sealed class InGameCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "S1MM-ingame-" + Guid.NewGuid().ToString("N"));
    private string Mods => Path.Combine(_root, "Mods");
    private string Plugins => Path.Combine(_root, "Plugins");
    private (string, string)[] Folders => new[] { ("Mods", Mods), ("Plugins", Plugins) };

    public InGameCatalogTests()
    {
        Directory.CreateDirectory(Mods);
        Directory.CreateDirectory(Plugins);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private void Touch(string dir, string name) => File.WriteAllBytes(Path.Combine(dir, name), new byte[] { 1, 2, 3 });

    private static readonly Dictionary<string, LoadedMelon> NoNames = new();

    private List<ModEntry> Scan(Dictionary<string, bool> startup, Dictionary<string, LoadedMelon>? loaded = null, string? self = null) =>
        ModCatalog.Scan(Folders, loaded ?? NoNames, startup, NoNames, self);

    private Dictionary<string, LoadedMelon> LoadedFor(params string[] modFiles) =>
        modFiles.ToDictionary(f => Path.GetFullPath(Path.Combine(Mods, f)).ToLowerInvariant(),
            f => new LoadedMelon(Path.GetFileNameWithoutExtension(f) + " Mod", "1.2.3", "Someone"));

    [Fact]
    public void Finds_icon_next_to_the_mod_or_in_its_folder()
    {
        Touch(Mods, "A.dll");
        Touch(Mods, "A.png");
        Touch(Mods, "B.dll.disabled");
        Directory.CreateDirectory(Path.Combine(Mods, "B"));
        Touch(Path.Combine(Mods, "B"), "icon.png");
        Touch(Mods, "C.dll");

        var byName = Scan(new()).ToDictionary(e => e.BaseFileName);
        Assert.Equal(Path.GetFullPath(Path.Combine(Mods, "A.png")), byName["A.dll"].IconPath);
        Assert.Equal(Path.GetFullPath(Path.Combine(Mods, "B", "icon.png")), byName["B.dll"].IconPath);
        Assert.Null(byName["C.dll"].IconPath);
    }

    [Theory]
    [InlineData("Banking App", "BA")]
    [InlineData("BankingApp", "BA")]
    [InlineData("simple_labels", "SL")]
    [InlineData("labels", "L")]
    [InlineData("S1MM", "S")]
    [InlineData("", "?")]
    [InlineData("  [x]", "?")]
    public void Initials_for_letter_badges(string name, string expected) =>
        Assert.Equal(expected, ModCatalog.Initials(name));

    [Fact]
    public void Badge_colour_is_stable_and_in_range()
    {
        int a = ModCatalog.ColorIndex("Colored Deals", 8);
        Assert.Equal(a, ModCatalog.ColorIndex("colored deals", 8));
        Assert.InRange(a, 0, 7);
    }

    [Fact]
    public void Lists_enabled_and_disabled_mods_and_plugins()
    {
        Touch(Mods, "A.dll");
        Touch(Mods, "B.dll.disabled");
        Touch(Mods, "notes.txt");
        Touch(Plugins, "P.dll");
        var startup = ModCatalog.Snapshot(Folders);
        var list = Scan(startup);
        Assert.Equal(new[] { "A.dll", "B.dll", "P.dll" }, list.Select(e => e.BaseFileName));
        Assert.True(list[0].EnabledOnDisk);
        Assert.False(list[1].EnabledOnDisk);
        Assert.Equal("Plugins", list[2].Folder);
    }

    [Fact]
    public void Loaded_mod_shows_melon_info_and_running()
    {
        Touch(Mods, "A.dll");
        var e = Assert.Single(Scan(ModCatalog.Snapshot(Folders), LoadedFor("A.dll")));
        Assert.Equal("A Mod", e.DisplayName);
        Assert.Equal("1.2.3", e.Version);
        Assert.Equal(ModStatus.Running, e.Status);
        Assert.False(e.PendingRestart);
    }

    [Fact]
    public void Disabling_a_running_mod_is_pending_until_restart()
    {
        Touch(Mods, "A.dll");
        var startup = ModCatalog.Snapshot(Folders);
        var e = Assert.Single(Scan(startup, LoadedFor("A.dll")));
        ModCatalog.SetEnabled(e, false);
        Assert.True(File.Exists(Path.Combine(Mods, "A.dll.disabled")));
        Assert.False(File.Exists(Path.Combine(Mods, "A.dll")));

        var again = Assert.Single(Scan(startup, LoadedFor("A.dll")));
        Assert.False(again.EnabledOnDisk);
        Assert.True(again.PendingRestart);
        Assert.Equal(ModStatus.OffAfterRestart, again.Status);
    }

    [Fact]
    public void Enabling_an_off_mod_is_pending_until_restart()
    {
        Touch(Mods, "B.dll.disabled");
        var startup = ModCatalog.Snapshot(Folders);
        var e = Assert.Single(Scan(startup));
        Assert.Equal(ModStatus.Off, e.Status);
        ModCatalog.SetEnabled(e, true);
        var again = Assert.Single(Scan(startup));
        Assert.True(again.EnabledOnDisk);
        Assert.Equal(ModStatus.OnAfterRestart, again.Status);

        // turning it back off returns to the original state, nothing pending
        ModCatalog.SetEnabled(again, false);
        Assert.False(Assert.Single(Scan(startup)).PendingRestart);
    }

    [Fact]
    public void Enabled_at_startup_but_not_loaded_is_reported_as_failed()
    {
        Touch(Mods, "Broken.dll");
        var e = Assert.Single(Scan(ModCatalog.Snapshot(Folders)));
        Assert.Equal(ModStatus.FailedToLoad, e.Status);
    }

    [Fact]
    public void Mod_added_while_running_is_on_after_restart()
    {
        var startup = ModCatalog.Snapshot(Folders);
        Touch(Mods, "New.dll");
        Assert.Equal(ModStatus.OnAfterRestart, Assert.Single(Scan(startup)).Status);
    }

    [Fact]
    public void Enabled_and_disabled_twins_show_once_as_enabled()
    {
        Touch(Mods, "A.dll");
        Touch(Mods, "A.dll.disabled");
        var e = Assert.Single(Scan(ModCatalog.Snapshot(Folders)));
        Assert.True(e.EnabledOnDisk);
        Assert.Throws<IOException>(() => ModCatalog.SetEnabled(e, false));
        Assert.True(File.Exists(Path.Combine(Mods, "A.dll"))); // nothing renamed
    }

    [Fact]
    public void Self_is_detected_by_path()
    {
        Touch(Mods, "S1MM.InGame.dll");
        Touch(Mods, "Other.dll");
        var list = Scan(ModCatalog.Snapshot(Folders), self: Path.Combine(Mods, "s1mm.ingame.dll"));
        Assert.True(list.Single(e => e.BaseFileName == "S1MM.InGame.dll").IsSelf);
        Assert.False(list.Single(e => e.BaseFileName == "Other.dll").IsSelf);
    }

    [Fact]
    public void Missing_folders_are_fine()
    {
        Directory.Delete(Plugins);
        Assert.Empty(ModCatalog.Scan(new[] { ("Mods", Mods), ("Plugins", Plugins) }, NoNames, new Dictionary<string, bool>(), NoNames, null));
    }

    [Fact]
    public void Non_assembly_files_fall_back_to_file_name()
    {
        Touch(Mods, "Garbage.dll");
        Assert.Equal("Garbage", Assert.Single(Scan(new Dictionary<string, bool>())).DisplayName);
    }
}
