using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using S1MM.Core;

namespace S1MM.Tests;

/// <summary>A unique temp directory deleted on Dispose.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; }

    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "S1MM.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Combine(params string[] parts) => System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    /// <summary>Writes a file (creating folders) and returns its full path.</summary>
    public string File(string relative, string content = "x")
    {
        var p = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }

    public string File(string relative, byte[] content)
    {
        var p = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, content);
        return p;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(Path)) Directory.Delete(Path, true); } catch { /* best effort */ }
    }
}

public static class FakeGame
{
    /// <summary>Creates a minimal fake Schedule I folder (IL2CPP by default) inside <paramref name="dir"/>.</summary>
    public static string Create(TempDir dir, string sub = "Schedule I", GameRuntime runtime = GameRuntime.IL2CPP)
    {
        var root = dir.Combine(sub);
        Directory.CreateDirectory(root);
        System.IO.File.WriteAllText(Path.Combine(root, GameConstants.ExeName), "exe");
        if (runtime == GameRuntime.IL2CPP)
            System.IO.File.WriteAllText(Path.Combine(root, "GameAssembly.dll"), "native");
        else if (runtime == GameRuntime.Mono)
        {
            var managed = Path.Combine(root, "Schedule I_Data", "Managed");
            Directory.CreateDirectory(managed);
            System.IO.File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "managed");
        }
        return root;
    }

    public static byte[] RandomBytes(int n = 4096, int seed = 1)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }
}

public static class Zip
{
    public static string Create(string path, params (string entry, byte[] data)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = System.IO.File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (entry, data) in entries)
        {
            var e = zip.CreateEntry(entry);
            using var s = e.Open();
            s.Write(data);
        }
        return path;
    }

    public static byte[] Text(string s) => System.Text.Encoding.UTF8.GetBytes(s);
}

public enum MelonKind { None, Mod, Plugin }

/// <summary>
/// Emits real ECMA-335 assemblies with PersistedAssemblyBuilder. A stub "MelonLoader" assembly
/// defines MelonInfoAttribute / MelonPlatformDomainAttribute / MelonMod / MelonPlugin; mod
/// assemblies reference it exactly like real Melon mods do.
/// </summary>
public static class TestAssemblies
{
    private static readonly string StubDir = Path.Combine(Path.GetTempPath(), "S1MM.Tests", "stub-" + Guid.NewGuid().ToString("N"));
    private static readonly Lazy<Assembly> Stub = new(BuildStub, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly object EmitLock = new();

    private static Assembly BuildStub()
    {
        Directory.CreateDirectory(StubDir);
        var ab = new PersistedAssemblyBuilder(new AssemblyName("MelonLoader") { Version = new Version(0, 7, 0, 0) }, typeof(object).Assembly);
        var mb = ab.DefineDynamicModule("MelonLoader");

        var eb = mb.DefineEnum("MelonLoader.CompatibleDomains", TypeAttributes.Public, typeof(int));
        eb.DefineLiteral("UNIVERSAL", 0);
        eb.DefineLiteral("MONO", 1);
        eb.DefineLiteral("IL2CPP", 2);
        var enumType = eb.CreateType();

        DefineAttribute(mb, "MelonLoader.MelonInfoAttribute", typeof(Type), typeof(string), typeof(string), typeof(string), typeof(string));
        DefineAttribute(mb, "MelonLoader.MelonPlatformDomainAttribute", enumType);
        DefineAbstract(mb, "MelonLoader.MelonMod");
        DefineAbstract(mb, "MelonLoader.MelonPlugin");

        var path = Path.Combine(StubDir, "MelonLoader.dll");
        ab.Save(path);
        return Assembly.LoadFile(path);
    }

    private static void DefineAttribute(ModuleBuilder mb, string name, params Type[] ctorParams)
    {
        var tb = mb.DefineType(name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed, typeof(Attribute));
        var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, ctorParams);
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!);
        il.Emit(OpCodes.Ret);
        tb.CreateType();
    }

    private static void DefineAbstract(ModuleBuilder mb, string name)
    {
        var tb = mb.DefineType(name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract);
        tb.DefineDefaultConstructor(MethodAttributes.Family);
        tb.CreateType();
    }

    /// <summary>
    /// Emits an assembly to <paramref name="path"/>.
    /// </summary>
    /// <param name="melonName">MelonInfo name; null = no MelonInfo attribute.</param>
    /// <param name="domain">MelonPlatformDomain value (0 universal, 1 mono, 2 il2cpp); null = none.</param>
    public static string Emit(string path, string assemblyName, MelonKind kind = MelonKind.None, string? melonName = null,
        string version = "1.0.0", string author = "Tester", string? downloadLink = null, int? domain = null)
    {
        var stub = Stub.Value;
        lock (EmitLock)
        {
            var ab = new PersistedAssemblyBuilder(new AssemblyName(assemblyName) { Version = new Version(2, 3, 4, 5) }, typeof(object).Assembly);
            var mb = ab.DefineDynamicModule(assemblyName);

            Type baseType = kind switch
            {
                MelonKind.Mod => stub.GetType("MelonLoader.MelonMod", true)!,
                MelonKind.Plugin => stub.GetType("MelonLoader.MelonPlugin", true)!,
                _ => typeof(object),
            };
            var tb = mb.DefineType(assemblyName + ".Entry", TypeAttributes.Public | TypeAttributes.Class, baseType);
            var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes);
            var il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, baseType.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!);
            il.Emit(OpCodes.Ret);
            tb.CreateType();

            if (melonName != null)
            {
                var infoCtor = stub.GetType("MelonLoader.MelonInfoAttribute", true)!.GetConstructors().Single();
                // The Type argument: real mods pass typeof(TheirMod). Value is irrelevant to the reader
                // beyond being a System.Type, so use a well-known type.
                ab.SetCustomAttribute(new CustomAttributeBuilder(infoCtor,
                    new object?[] { typeof(object), melonName, version, author, downloadLink }));
            }
            if (domain != null)
            {
                var domType = stub.GetType("MelonLoader.CompatibleDomains", true)!;
                var domCtor = stub.GetType("MelonLoader.MelonPlatformDomainAttribute", true)!.GetConstructors().Single();
                ab.SetCustomAttribute(new CustomAttributeBuilder(domCtor, new object[] { Enum.ToObject(domType, domain.Value) }));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ab.Save(path);
        }
        return path;
    }

    public static string EmitMod(string path, string name, int? domain = null, string version = "1.0.0", string? link = null) =>
        Emit(path, Path.GetFileNameWithoutExtension(StripAll(path)), MelonKind.Mod, name, version, "Tester", link, domain);

    public static string EmitPlugin(string path, string name) =>
        Emit(path, Path.GetFileNameWithoutExtension(StripAll(path)), MelonKind.Plugin, name);

    public static string EmitPlain(string path) =>
        Emit(path, Path.GetFileNameWithoutExtension(StripAll(path)));

    public static byte[] Bytes(Func<string, string> emit)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "S1MM.Tests", "emit-" + Guid.NewGuid().ToString("N"), "a.dll");
        try
        {
            emit(tmp);
            return System.IO.File.ReadAllBytes(tmp);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(tmp)!, true); } catch { }
        }
    }

    private static string StripAll(string path) => ModScanner.StripDisabled(Path.GetFileName(path));
}
