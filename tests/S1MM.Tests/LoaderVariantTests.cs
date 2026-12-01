using S1MM.Core;

namespace S1MM.Tests;

public class LoaderVariantTests
{
    private static ModInfo Mod(string file, ModLocation loc, string? runtime = null) => new()
    {
        FilePath = Path.Combine(@"C:\Game", loc.ToString(), file),
        Location = loc,
        Enabled = !ModScanner.IsDisabledName(file),
        Name = file,
        TargetRuntime = runtime,
    };

    [Theory]
    [InlineData("S1API.Mono.MelonLoader.dll", "S1API")]
    [InlineData("S1API.Il2Cpp.MelonLoader.dll", "S1API")]
    [InlineData("S1API.Mono.MelonLoader.dll.disabled", "S1API")]
    [InlineData("Cool.Mod.IL2CPP.dll", "Cool.Mod")]
    [InlineData("WeedExpansion.dll", null)]
    [InlineData("Mono.Something.dll", null)]
    public void RuntimeVariantPrefix(string file, string? expected) =>
        Assert.Equal(expected, ModScanner.RuntimeVariantPrefix(file));

    [Fact]
    public void Mono_build_with_loader_and_il2cpp_sibling_is_not_flagged()
    {
        var mono = Mod("S1API.Mono.MelonLoader.dll", ModLocation.Mods, "Mono");
        var all = new List<ModInfo>
        {
            mono,
            Mod("S1API.Il2Cpp.MelonLoader.dll", ModLocation.Mods, "IL2CPP"),
            Mod("S1APILoader.MelonLoader.dll", ModLocation.Plugins),
        };
        Assert.True(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP));
        Assert.False(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP, all));
    }

    [Fact]
    public void Mono_build_without_loader_is_still_flagged()
    {
        var mono = Mod("S1API.Mono.MelonLoader.dll", ModLocation.Mods, "Mono");
        var all = new List<ModInfo> { mono, Mod("S1API.Il2Cpp.MelonLoader.dll", ModLocation.Mods, "IL2CPP") };
        Assert.True(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP, all));
    }

    [Fact]
    public void Mono_build_with_disabled_loader_is_still_flagged()
    {
        var mono = Mod("S1API.Mono.MelonLoader.dll", ModLocation.Mods, "Mono");
        var all = new List<ModInfo>
        {
            mono,
            Mod("S1API.Il2Cpp.MelonLoader.dll", ModLocation.Mods, "IL2CPP"),
            Mod("S1APILoader.MelonLoader.dll.disabled", ModLocation.Plugins),
        };
        Assert.True(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP, all));
    }

    [Fact]
    public void Mono_build_with_loader_but_no_il2cpp_build_is_still_flagged()
    {
        var mono = Mod("S1API.Mono.MelonLoader.dll", ModLocation.Mods, "Mono");
        var all = new List<ModInfo>
        {
            mono,
            Mod("S1API.Il2Cpp.MelonLoader.dll.disabled", ModLocation.Mods, "IL2CPP"),
            Mod("S1APILoader.MelonLoader.dll", ModLocation.Plugins),
        };
        Assert.True(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP, all));
    }

    [Fact]
    public void Unrelated_loader_does_not_excuse_mismatch()
    {
        var mono = Mod("Other.Mono.dll", ModLocation.Mods, "Mono");
        var all = new List<ModInfo>
        {
            mono,
            Mod("Other.Il2Cpp.dll", ModLocation.Mods, "IL2CPP"),
            Mod("S1APILoader.MelonLoader.dll", ModLocation.Plugins),
        };
        Assert.True(ModScanner.IsRuntimeMismatch(mono, GameRuntime.IL2CPP, all));
    }

    [Fact]
    public void Works_for_mono_game_too()
    {
        Assert.True(ModScanner.IsLoaderManagedVariant("S1API.Il2Cpp.MelonLoader.dll",
            new[] { "S1APILoader.MelonLoader.dll" }, new[] { "S1API.Mono.MelonLoader.dll" }, GameRuntime.Mono));
        Assert.False(ModScanner.IsLoaderManagedVariant("S1API.Il2Cpp.MelonLoader.dll",
            new[] { "S1APILoader.MelonLoader.dll" }, new[] { "S1API.Mono.MelonLoader.dll" }, GameRuntime.Unknown));
    }

    [Fact]
    public void Real_install_does_not_flag_s1api_when_loader_present()
    {
        var root = @"C:\Program Files (x86)\Steam\steamapps\common\Schedule I";
        if (!GameLocator.IsGameRoot(root)) return; // read-only check, skipped on other machines
        var game = GameLocator.Inspect(root);
        var mods = ModScanner.Scan(game);
        if (!mods.Any(m => m.Location == ModLocation.Plugins && m.Enabled && m.FileName.StartsWith("S1APILoader", StringComparison.OrdinalIgnoreCase)))
            return;
        foreach (var m in mods.Where(m => m.FileName.StartsWith("S1API.", StringComparison.OrdinalIgnoreCase)))
            Assert.False(ModScanner.IsRuntimeMismatch(m, game.Runtime, mods), m.FileName);
    }
}
