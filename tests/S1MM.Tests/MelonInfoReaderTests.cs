using S1MM.Core;

namespace S1MM.Tests;

public class MelonInfoReaderTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Reads_MelonInfo_of_a_mod()
    {
        var p = TestAssemblies.Emit(_tmp.Combine("MoreGuns.dll"), "MoreGuns", MelonKind.Mod, "More Guns", "1.2.3", "Alice",
            "https://www.nexusmods.com/schedule1/mods/42", domain: 2);

        var m = MelonInfoReader.Read(p);

        Assert.True(m.IsDotNetAssembly);
        Assert.True(m.IsMelon);
        Assert.Equal("MoreGuns", m.AssemblyName);
        Assert.Equal("2.3.4.5", m.AssemblyVersion);
        Assert.Equal("More Guns", m.Name);
        Assert.Equal("1.2.3", m.Version);
        Assert.Equal("Alice", m.Author);
        Assert.Equal("https://www.nexusmods.com/schedule1/mods/42", m.DownloadLink);
        Assert.Equal("IL2CPP", m.TargetRuntime);
        Assert.False(m.IsPlugin);
        Assert.Contains("MelonLoader", m.References);
    }

    [Theory]
    [InlineData(0, "Both")]
    [InlineData(1, "Mono")]
    [InlineData(2, "IL2CPP")]
    public void Reads_platform_domain(int domain, string expected)
    {
        var p = TestAssemblies.Emit(_tmp.Combine($"D{domain}.dll"), $"D{domain}", MelonKind.Mod, "X", domain: domain);
        Assert.Equal(expected, MelonInfoReader.Read(p).TargetRuntime);
    }

    [Fact]
    public void No_platform_domain_and_no_game_refs_gives_null_runtime()
    {
        var p = TestAssemblies.Emit(_tmp.Combine("NoDom.dll"), "NoDom", MelonKind.Mod, "X");
        Assert.Null(MelonInfoReader.Read(p).TargetRuntime);
    }

    [Fact]
    public void Null_download_link_is_null()
    {
        var p = TestAssemblies.Emit(_tmp.Combine("NoLink.dll"), "NoLink", MelonKind.Mod, "X", downloadLink: null);
        var m = MelonInfoReader.Read(p);
        Assert.True(m.IsMelon);
        Assert.Null(m.DownloadLink);
    }

    [Fact]
    public void Plugin_is_detected()
    {
        var p = TestAssemblies.Emit(_tmp.Combine("Plug.dll"), "Plug", MelonKind.Plugin, "My Plugin");
        var m = MelonInfoReader.Read(p);
        Assert.True(m.IsMelon);
        Assert.True(m.IsPlugin);
        Assert.Equal("My Plugin", m.Name);
    }

    [Fact]
    public void Plain_dotnet_assembly_is_not_melon()
    {
        var p = TestAssemblies.EmitPlain(_tmp.Combine("Helper.dll"));
        var m = MelonInfoReader.Read(p);
        Assert.True(m.IsDotNetAssembly);
        Assert.False(m.IsMelon);
        Assert.False(m.IsPlugin);
        Assert.Equal("Helper", m.AssemblyName);
        Assert.Null(m.Name);
    }

    [Fact]
    public void Random_bytes_are_not_dotnet_and_do_not_throw()
    {
        var p = _tmp.File("junk.dll", FakeGame.RandomBytes());
        var m = MelonInfoReader.Read(p);
        Assert.False(m.IsDotNetAssembly);
        Assert.False(m.IsMelon);
        Assert.Empty(m.References);
    }

    [Fact]
    public void Empty_file_is_not_dotnet()
    {
        var p = _tmp.File("empty.dll", Array.Empty<byte>());
        Assert.False(MelonInfoReader.Read(p).IsDotNetAssembly);
    }

    [Fact]
    public void Missing_file_returns_empty()
    {
        Assert.False(MelonInfoReader.Read(_tmp.Combine("nope.dll")).IsDotNetAssembly);
    }

    [Fact]
    public void Native_pe_is_not_dotnet()
    {
        var native = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        if (!File.Exists(native)) return;
        var copy = _tmp.Combine("native.dll");
        File.Copy(native, copy);
        var m = MelonInfoReader.Read(copy);
        Assert.False(m.IsDotNetAssembly);
        Assert.False(m.IsMelon);
    }

    [Fact]
    public void Reading_does_not_lock_the_file()
    {
        var p = TestAssemblies.Emit(_tmp.Combine("Lock.dll"), "Lock", MelonKind.Mod, "X");
        MelonInfoReader.Read(p);
        File.Move(p, p + ".disabled");
        Assert.True(File.Exists(p + ".disabled"));
    }
}
