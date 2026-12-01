using S1MM.Core;

namespace S1MM.Tests;

public class ModScannerTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private GameInstall MakeGame(string mods = "Mods")
    {
        var root = FakeGame.Create(_tmp);
        Directory.CreateDirectory(Path.Combine(root, mods));
        return GameLocator.Inspect(root);
    }

    [Fact]
    public void Scan_finds_mods_plugins_userlibs_and_disabled()
    {
        var g = MakeGame();
        TestAssemblies.Emit(Path.Combine(g.RootPath, "Mods", "Alpha.dll"), "Alpha", MelonKind.Mod, "Alpha Mod", "1.0.0", "A",
            "https://www.nexusmods.com/schedule1/mods/42", 2);
        TestAssemblies.Emit(Path.Combine(g.RootPath, "Mods", "Beta.dll.disabled"), "Beta", MelonKind.Mod, "Beta Mod", "2.0.0");
        File.WriteAllText(Path.Combine(g.RootPath, "Mods", "readme.txt"), "hi");
        File.WriteAllText(Path.Combine(g.RootPath, "Mods", "Alpha.pdb"), "pdb");
        TestAssemblies.EmitPlain(Path.Combine(g.RootPath, "Mods", "Sub", "Helper.dll"));
        TestAssemblies.Emit(Path.Combine(g.RootPath, "Mods", "Sub", "Nested.dll"), "Nested", MelonKind.Mod, "Nested Mod");
        TestAssemblies.EmitPlugin(Path.Combine(g.RootPath, "Plugins", "Plug.dll"), "Plug In");
        TestAssemblies.EmitPlain(Path.Combine(g.RootPath, "UserLibs", "Lib.dll"));
        File.WriteAllBytes(Path.Combine(g.RootPath, "UserLibs", "native.dll"), FakeGame.RandomBytes());

        var mods = ModScanner.Scan(g);

        var names = mods.Select(m => m.Name).ToList();
        Assert.Equal(new[] { "Alpha Mod", "Beta Mod", "Nested Mod", "Plug In", "Lib", "native" }, names);

        var alpha = mods.Single(m => m.Name == "Alpha Mod");
        Assert.True(alpha.Enabled);
        Assert.True(alpha.IsMelonMod);
        Assert.Equal(ModLocation.Mods, alpha.Location);
        Assert.Equal("1.0.0", alpha.Version);
        Assert.Equal("IL2CPP", alpha.TargetRuntime);
        Assert.Equal(42, alpha.NexusModId);
        Assert.True(alpha.SizeBytes > 0);

        var beta = mods.Single(m => m.Name == "Beta Mod");
        Assert.False(beta.Enabled);
        Assert.Equal("Beta.dll", beta.BaseFileName);
        Assert.Equal("Beta.dll.disabled", beta.FileName);

        Assert.Equal(ModLocation.Plugins, mods.Single(m => m.Name == "Plug In").Location);
        var lib = mods.Single(m => m.Name == "Lib");
        Assert.Equal(ModLocation.UserLibs, lib.Location);
        Assert.False(lib.IsMelonMod);
        Assert.Equal("2.3.4.5", lib.Version);
        Assert.DoesNotContain(mods, m => m.Name == "Helper");
    }

    [Fact]
    public void Scan_uses_lowercase_mods_folder()
    {
        var g = MakeGame("mods");
        TestAssemblies.Emit(Path.Combine(g.RootPath, "mods", "Alpha.dll"), "Alpha", MelonKind.Mod, "Alpha Mod");
        var m = Assert.Single(ModScanner.Scan(g));
        Assert.Equal("mods", Path.GetFileName(Path.GetDirectoryName(m.FilePath)));
    }

    [Fact]
    public void Scan_with_no_folders_is_empty()
    {
        var g = GameLocator.Inspect(FakeGame.Create(_tmp));
        Assert.Empty(ModScanner.Scan(g));
    }

    [Fact]
    public void SetEnabled_renames_both_ways()
    {
        var g = MakeGame();
        var path = TestAssemblies.Emit(Path.Combine(g.RootPath, "Mods", "Alpha.dll"), "Alpha", MelonKind.Mod, "Alpha Mod");
        var mod = Assert.Single(ModScanner.Scan(g));

        var disabledPath = ModScanner.SetEnabled(mod, false);
        Assert.Equal(path + ".disabled", disabledPath);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(disabledPath));
        Assert.Equal(disabledPath, mod.FilePath);
        Assert.False(mod.Enabled);

        // Same state again is a no-op.
        Assert.Equal(disabledPath, ModScanner.SetEnabled(mod, false));

        var enabledPath = ModScanner.SetEnabled(mod, true);
        Assert.Equal(path, enabledPath);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(disabledPath));
        Assert.Equal(path, mod.FilePath);
        Assert.True(mod.Enabled);

        var rescanned = Assert.Single(ModScanner.Scan(g));
        Assert.True(rescanned.Enabled);
    }

    [Fact]
    public void SetEnabled_conflict_throws_and_leaves_files()
    {
        var g = MakeGame();
        var path = TestAssemblies.Emit(Path.Combine(g.RootPath, "Mods", "Alpha.dll"), "Alpha", MelonKind.Mod, "Alpha Mod");
        File.Copy(path, path + ".disabled");
        var mods = ModScanner.Scan(g);
        Assert.Equal(2, mods.Count);

        var enabled = mods.Single(m => m.Enabled);
        Assert.Throws<IOException>(() => ModScanner.SetEnabled(enabled, false));
        var disabled = mods.Single(m => !m.Enabled);
        Assert.Throws<IOException>(() => ModScanner.SetEnabled(disabled, true));

        Assert.True(File.Exists(path));
        Assert.True(File.Exists(path + ".disabled"));
        Assert.True(enabled.Enabled);
        Assert.Equal(path, enabled.FilePath);
    }

    [Theory]
    [InlineData("Foo.dll.disabled", true)]
    [InlineData("Foo.DLL.DISABLED", true)]
    [InlineData("Foo.dll", false)]
    [InlineData("Foo.disabled", false)]
    [InlineData("Foo.txt.disabled", false)]
    public void IsDisabledName(string name, bool expected) => Assert.Equal(expected, ModScanner.IsDisabledName(name));

    [Theory]
    [InlineData("Foo.dll.disabled", "Foo.dll")]
    [InlineData("Foo.dll", "Foo.dll")]
    [InlineData("Foo.disabled", "Foo.disabled")]
    [InlineData("Foo.Dll.Disabled", "Foo.Dll")]
    public void StripDisabled(string name, string expected) => Assert.Equal(expected, ModScanner.StripDisabled(name));

    [Theory]
    [InlineData("Foo.dll", true)]
    [InlineData("Foo.dll.disabled", true)]
    [InlineData("Foo.pdb", false)]
    [InlineData("Foo.dll.bak", false)]
    public void IsModFileName(string name, bool expected) => Assert.Equal(expected, ModScanner.IsModFileName(name));

    [Theory]
    [InlineData("Mono", GameRuntime.IL2CPP, true)]
    [InlineData("IL2CPP", GameRuntime.Mono, true)]
    [InlineData("IL2CPP", GameRuntime.IL2CPP, false)]
    [InlineData("Mono", GameRuntime.Mono, false)]
    [InlineData("Both", GameRuntime.IL2CPP, false)]
    [InlineData(null, GameRuntime.IL2CPP, false)]
    [InlineData("Mono", GameRuntime.Unknown, false)]
    public void IsRuntimeMismatch(string? target, GameRuntime game, bool expected)
    {
        var mod = new ModInfo { FilePath = @"C:\x\Mods\A.dll", Location = ModLocation.Mods, TargetRuntime = target };
        Assert.Equal(expected, ModScanner.IsRuntimeMismatch(mod, game));
    }
}
