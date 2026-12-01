using System.Diagnostics;
using S1MM.Core;

namespace S1MM.Tests;

public class VdfTests
{
    private const string LibraryFolders = """
        "libraryfolders"
        {
        	"0"
        	{
        		"path"		"C:\\Program Files (x86)\\Steam"
        		"label"		""
        		"contentid"		"7421337"
        		"totalsize"		"0"
        		"update_clean_bytes_tally"		"123"
        		"time_last_update_verified"		"1700000000"
        		"apps"
        		{
        			"228980"		"1048576"
        			"3164500"		"4096000"
        		}
        	}
        	"1"
        	{
        		"path"		"D:\\SteamLibrary"
        		"label"		"Games"
        		"apps"
        		{
        			"440"		"1"
        		}
        	}
        }
        """;

    [Fact]
    public void Parses_modern_libraryfolders()
    {
        var root = Vdf.Parse(LibraryFolders);
        var libs = root.Child("libraryfolders");
        Assert.NotNull(libs);
        Assert.Equal(2, libs!.Children.Count);
        Assert.Equal(@"C:\Program Files (x86)\Steam", libs.Child("0")!.Get("path"));
        Assert.Equal("", libs.Child("0")!.Get("label"));
        Assert.Equal(@"D:\SteamLibrary", libs.Child("1")!.Get("path"));
        Assert.Equal("Games", libs.Child("1")!.Get("label"));
        var apps = libs.Child("0")!.Child("apps");
        Assert.NotNull(apps);
        Assert.Equal("4096000", apps!.Get("3164500"));
        Assert.Equal("1048576", apps.Get("228980"));
        Assert.Equal("1", libs.Child("1")!.Child("apps")!.Get("440"));
    }

    [Fact]
    public void Parses_appmanifest()
    {
        const string acf = """
            "AppState"
            {
            	"appid"		"3164500"
            	"Universe"		"1"
            	"name"		"Schedule I"
            	"installdir"		"Schedule I"
            	"InstalledDepots"
            	{
            		"3164501"
            		{
            			"manifest"		"123"
            			"size"		"456"
            		}
            	}
            	"UserConfig"
            	{
            		"language"		"english"
            		"BetaKey"		"alternate"
            	}
            	"MountedConfig"
            	{
            		"language"		"english"
            		"BetaKey"		"alternate-beta"
            	}
            }
            """;
        var state = Vdf.Parse(acf).Child("AppState")!;
        Assert.Equal("3164500", state.Get("appid"));
        Assert.Equal("Schedule I", state.Get("installdir"));
        Assert.Equal("alternate", state.Child("UserConfig")!.Get("BetaKey"));
        Assert.Equal("alternate-beta", state.Child("MountedConfig")!.Get("BetaKey"));
        Assert.Equal("456", state.Child("InstalledDepots")!.Child("3164501")!.Get("size"));
    }

    [Fact]
    public void Lookups_are_case_insensitive()
    {
        var root = Vdf.Parse("\"AppState\" { \"InstallDir\" \"X\" }");
        Assert.Equal("X", root.Child("appstate")!.Get("installdir"));
    }

    [Fact]
    public void Handles_escapes_and_comments()
    {
        const string text = """
            // leading comment
            "root" // trailing comment after key
            {
            	"path"	"E:\\Games\\Steam Library"  // comment after value
            	// "commented"	"out"
            	"quote"	"say \"hi\""
            	"newline"	"a\nb"
            	unquoted	value
            }
            """;
        var r = Vdf.Parse(text).Child("root")!;
        Assert.Equal(@"E:\Games\Steam Library", r.Get("path"));
        Assert.Null(r.Get("commented"));
        Assert.Equal("say \"hi\"", r.Get("quote"));
        Assert.Equal("a\nb", r.Get("newline"));
        Assert.Equal("value", r.Get("unquoted"));
    }

    [Fact]
    public void Malformed_input_does_not_throw()
    {
        var r = Vdf.Parse("\"a\" { \"b\" \"c\" ");
        Assert.Equal("c", r.Child("a")!.Get("b"));
        Vdf.Parse("}}}{{\"x\"");
        Vdf.Parse("\"unterminated");
        Vdf.Parse("");
    }
}

public class GameLocatorTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void IsGameRoot_requires_exe()
    {
        var root = FakeGame.Create(_tmp);
        Assert.True(GameLocator.IsGameRoot(root));
        Assert.False(GameLocator.IsGameRoot(_tmp.Path));
        Assert.False(GameLocator.IsGameRoot(null));
        Assert.False(GameLocator.IsGameRoot(""));
        Assert.False(GameLocator.IsGameRoot("   "));
        Assert.False(GameLocator.IsGameRoot(_tmp.Combine("does-not-exist")));
    }

    [Fact]
    public void DetectRuntime_il2cpp()
    {
        var root = FakeGame.Create(_tmp, runtime: GameRuntime.IL2CPP);
        Assert.Equal(GameRuntime.IL2CPP, GameLocator.DetectRuntime(root));
    }

    [Fact]
    public void DetectRuntime_mono()
    {
        var root = FakeGame.Create(_tmp, runtime: GameRuntime.Mono);
        Assert.Equal(GameRuntime.Mono, GameLocator.DetectRuntime(root));
    }

    [Fact]
    public void DetectRuntime_unknown()
    {
        var root = FakeGame.Create(_tmp, runtime: GameRuntime.Unknown);
        Assert.Equal(GameRuntime.Unknown, GameLocator.DetectRuntime(root));
    }

    private static string CoreLibCopy(string dest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(typeof(object).Assembly.Location, dest);
        return dest;
    }

    private static string ExpectedVersion(string file)
    {
        var fvi = FileVersionInfo.GetVersionInfo(file);
        var v = fvi.ProductVersion ?? fvi.FileVersion!;
        return v.Contains('+') ? v[..v.IndexOf('+')] : v;
    }

    [Fact]
    public void Inspect_with_melonloader_and_proxy()
    {
        var root = FakeGame.Create(_tmp);
        var ml = CoreLibCopy(Path.Combine(root, "MelonLoader", "net6", "MelonLoader.dll"));
        File.WriteAllText(Path.Combine(root, "version.dll"), "proxy");

        var gi = GameLocator.Inspect(root);

        Assert.Equal(Path.GetFullPath(root), gi.RootPath);
        Assert.Equal(GameRuntime.IL2CPP, gi.Runtime);
        Assert.True(gi.MelonLoaderInstalled);
        Assert.Equal(ExpectedVersion(ml), gi.MelonLoaderVersion);
        Assert.DoesNotContain("+", gi.MelonLoaderVersion);
        Assert.Null(gi.SteamBranch);
    }

    [Fact]
    public void Inspect_with_melonloader_but_no_proxy_is_not_installed()
    {
        var root = FakeGame.Create(_tmp);
        CoreLibCopy(Path.Combine(root, "MelonLoader", "net6", "MelonLoader.dll"));

        var gi = GameLocator.Inspect(root);

        Assert.False(gi.MelonLoaderInstalled);
        Assert.NotNull(gi.MelonLoaderVersion);
    }

    [Fact]
    public void Inspect_with_winhttp_proxy_counts()
    {
        var root = FakeGame.Create(_tmp);
        CoreLibCopy(Path.Combine(root, "MelonLoader", "net35", "MelonLoader.dll"));
        File.WriteAllText(Path.Combine(root, "winhttp.dll"), "proxy");
        Assert.True(GameLocator.Inspect(root).MelonLoaderInstalled);
    }

    [Fact]
    public void Inspect_melonloader_dll_without_version_info_reports_unknown()
    {
        var root = FakeGame.Create(_tmp);
        _tmp.File(Path.Combine("Schedule I", "MelonLoader", "MelonLoader.dll"), "not a pe");
        File.WriteAllText(Path.Combine(root, "version.dll"), "proxy");
        var gi = GameLocator.Inspect(root);
        Assert.True(gi.MelonLoaderInstalled);
        Assert.Equal("unknown", gi.MelonLoaderVersion);
    }

    [Fact]
    public void Inspect_without_melonloader()
    {
        var root = FakeGame.Create(_tmp, runtime: GameRuntime.Mono);
        File.WriteAllText(Path.Combine(root, "version.dll"), "some other proxy");
        var gi = GameLocator.Inspect(root);
        Assert.Equal(GameRuntime.Mono, gi.Runtime);
        Assert.False(gi.MelonLoaderInstalled);
        Assert.Null(gi.MelonLoaderVersion);
    }

    [Fact]
    public void Lowercase_folders_resolve_to_existing_dirs()
    {
        var root = FakeGame.Create(_tmp);
        Directory.CreateDirectory(Path.Combine(root, "mods"));
        Directory.CreateDirectory(Path.Combine(root, "userdata"));
        Directory.CreateDirectory(Path.Combine(root, "melonloader"));
        var gi = GameLocator.Inspect(root);

        Assert.Equal("mods", Path.GetFileName(gi.ModsPath));
        Assert.Equal("userdata", Path.GetFileName(gi.UserDataPath));
        Assert.Equal(Path.Combine(root, "melonloader", "Latest.log"), gi.MelonLogPath);
        // Missing folders fall back to the canonical name.
        Assert.Equal(Path.Combine(gi.RootPath, "Plugins"), gi.PluginsPath);
        Assert.Equal(gi.ModsPath, gi.PathFor(ModLocation.Mods));
        Assert.Equal(gi.UserLibsPath, gi.PathFor(ModLocation.UserLibs));
    }

    [Fact]
    public void GameFolders_resolve_missing_root_does_not_throw()
    {
        var r = GameFolders.Resolve(_tmp.Combine("missing"), "Mods");
        Assert.Equal(Path.Combine(_tmp.Combine("missing"), "Mods"), r);
    }

    private static string Esc(string p) => p.Replace("\\", "\\\\");

    [Fact]
    public void FindInstalls_with_fake_steam_and_second_library()
    {
        var steam = _tmp.Combine("Steam");
        var lib2 = _tmp.Combine("Lib2");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
            	"0" { "path" "{{Esc(steam)}}" "apps" { "1" "2" } }
            	"1" { "path" "{{Esc(lib2)}}" "apps" { "3164500" "2" } }
            	"2" { "path" "{{Esc(_tmp.Combine("does-not-exist"))}}" }
            }
            """);
        Directory.CreateDirectory(Path.Combine(lib2, "steamapps"));
        File.WriteAllText(Path.Combine(lib2, "steamapps", "appmanifest_3164500.acf"), """
            "AppState"
            {
            	"appid"		"3164500"
            	"installdir"		"Sched Custom"
            	"UserConfig" { "BetaKey" "alternate" }
            }
            """);
        var gameRoot = FakeGame.Create(_tmp, Path.Combine("Lib2", "steamapps", "common", "Sched Custom"));

        var libs = GameLocator.GetLibraryFolders(steam);
        Assert.Contains(libs, l => string.Equals(l, Path.GetFullPath(lib2), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(libs.Count, libs.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var installs = GameLocator.FindInstalls(steam);
        var gi = Assert.Single(installs);
        Assert.Equal(Path.GetFullPath(gameRoot), gi.RootPath, ignoreCase: true);
        Assert.Equal("alternate", gi.SteamBranch);
        Assert.Equal(GameRuntime.IL2CPP, gi.Runtime);
    }

    [Fact]
    public void FindInstalls_default_installdir_without_manifest()
    {
        var steam = _tmp.Combine("Steam");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        FakeGame.Create(_tmp, Path.Combine("Steam", "steamapps", "common", "Schedule I"), GameRuntime.Mono);
        var gi = Assert.Single(GameLocator.FindInstalls(steam));
        Assert.Equal(GameRuntime.Mono, gi.Runtime);
        Assert.Null(gi.SteamBranch);
    }

    [Fact]
    public void FindInstalls_empty_steam_returns_empty()
    {
        Assert.Empty(GameLocator.FindInstalls(_tmp.Path));
    }

    [Fact]
    public void GetLibraryFolders_old_format()
    {
        var steam = _tmp.Combine("Steam");
        var lib = _tmp.Combine("OldLib");
        Directory.CreateDirectory(lib);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"LibraryFolders\"\n{{\n\t\"TimeNextStatsReport\"\t\"123\"\n\t\"1\"\t\"{Esc(lib)}\"\n}}\n");
        var libs = GameLocator.GetLibraryFolders(steam);
        Assert.Contains(libs, l => string.Equals(l, Path.GetFullPath(lib), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(libs, l => l.Contains("123"));
    }
}
