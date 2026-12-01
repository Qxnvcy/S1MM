using System.Diagnostics;
using Microsoft.Win32;

namespace S1MM.Core;

/// <summary>Minimal parser for Valve KeyValues (.vdf/.acf) text files.</summary>
public static class Vdf
{
    public sealed class Node
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Node> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? Get(string key) => Values.TryGetValue(key, out var v) ? v : null;
        public Node? Child(string key) => Children.TryGetValue(key, out var c) ? c : null;
    }

    public static Node Parse(string text)
    {
        var tokens = Tokenize(text).GetEnumerator();
        var root = new Node();
        ParseInto(root, tokens, topLevel: true);
        return root;
    }

    private static void ParseInto(Node node, IEnumerator<string> tokens, bool topLevel)
    {
        while (tokens.MoveNext())
        {
            var key = tokens.Current;
            if (key == "}") { if (!topLevel) return; continue; }
            if (key == "{") continue; // malformed; skip
            if (!tokens.MoveNext()) return;
            var next = tokens.Current;
            if (next == "{")
            {
                var child = new Node();
                ParseInto(child, tokens, topLevel: false);
                node.Children[key] = child;
            }
            else if (next == "}")
            {
                if (!topLevel) return;
            }
            else
            {
                node.Values[key] = next;
            }
        }
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                continue;
            }
            if (c == '{' || c == '}') { yield return c.ToString(); i++; continue; }
            if (c == '"')
            {
                i++;
                var sb = new System.Text.StringBuilder();
                while (i < text.Length && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        char n = text[i + 1];
                        sb.Append(n switch { 'n' => '\n', 't' => '\t', _ => n });
                        i += 2;
                        continue;
                    }
                    sb.Append(text[i]);
                    i++;
                }
                i++; // closing quote
                yield return sb.ToString();
                continue;
            }
            // unquoted token
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '{' && text[i] != '}' && text[i] != '"') i++;
            yield return text[start..i];
        }
    }
}

/// <summary>Finds Schedule I via Steam and inspects the install.</summary>
public static class GameLocator
{
    public static string? FindSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string p && Directory.Exists(p))
                return Path.GetFullPath(p);
        }
        catch { /* registry unavailable */ }
        foreach (var hive in new[] { @"SOFTWARE\WOW6432Node\Valve\Steam", @"SOFTWARE\Valve\Steam" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(hive);
                if (key?.GetValue("InstallPath") is string p && Directory.Exists(p))
                    return Path.GetFullPath(p);
            }
            catch { }
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : null;
    }

    public static IReadOnlyList<string> GetLibraryFolders(string steamPath)
    {
        var result = new List<string> { steamPath };
        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var root = Vdf.Parse(File.ReadAllText(vdfPath));
                var libs = root.Child("libraryfolders") ?? root;
                foreach (var (_, lib) in libs.Children)
                {
                    var p = lib.Get("path");
                    if (!string.IsNullOrWhiteSpace(p)) result.Add(p);
                }
                // very old format: "1" "D:\\SteamLibrary"
                foreach (var (k, v) in libs.Values)
                    if (int.TryParse(k, out _) && Directory.Exists(v)) result.Add(v);
            }
            catch { }
        }
        return result
            .Select(p => { try { return Path.GetFullPath(p); } catch { return p; } })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Returns every Schedule I install found across Steam libraries.</summary>
    public static IReadOnlyList<GameInstall> FindInstalls(string? steamPathOverride = null)
    {
        var found = new List<GameInstall>();
        var steam = steamPathOverride ?? FindSteamPath();
        if (steam == null) return found;

        foreach (var lib in GetLibraryFolders(steam))
        {
            var manifest = Path.Combine(lib, "steamapps", $"appmanifest_{GameConstants.SteamAppId}.acf");
            string installDir = "Schedule I";
            string? branch = null;
            if (File.Exists(manifest))
            {
                try
                {
                    var root = Vdf.Parse(File.ReadAllText(manifest));
                    var state = root.Child("AppState") ?? root;
                    installDir = state.Get("installdir") ?? installDir;
                    branch = state.Child("UserConfig")?.Get("BetaKey")
                             ?? state.Child("MountedConfig")?.Get("BetaKey");
                }
                catch { }
            }
            var path = Path.Combine(lib, "steamapps", "common", installDir);
            if (IsGameRoot(path))
            {
                var gi = Inspect(path) with { SteamBranch = string.IsNullOrEmpty(branch) ? null : branch };
                if (!found.Any(f => string.Equals(f.RootPath, gi.RootPath, StringComparison.OrdinalIgnoreCase)))
                    found.Add(gi);
            }
        }
        return found;
    }

    public static bool IsGameRoot(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, GameConstants.ExeName));

    public static GameRuntime DetectRuntime(string root)
    {
        if (File.Exists(Path.Combine(root, "GameAssembly.dll"))) return GameRuntime.IL2CPP;
        var dataDir = Path.Combine(root, "Schedule I_Data");
        if (File.Exists(Path.Combine(dataDir, "Managed", "Assembly-CSharp.dll"))) return GameRuntime.Mono;
        return GameRuntime.Unknown;
    }

    public static GameInstall Inspect(string root)
    {
        // Normalise (no trailing separator) so the same folder always maps to the same install registry.
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var runtime = DetectRuntime(root);
        var mlDir = GameFolders.Resolve(root, "MelonLoader");
        // MelonLoader's proxy is normally version.dll (winmm/dinput8 also work). winhttp.dll only
        // counts when BepInEx isn't present, because BepInEx's doorstop uses that name too.
        bool bepInEx = File.Exists(Path.Combine(root, "doorstop_config.ini")) ||
                       File.Exists(Path.Combine(GameFolders.Resolve(root, "BepInEx"), "core", "BepInEx.Core.dll")) ||
                       File.Exists(Path.Combine(GameFolders.Resolve(root, "BepInEx"), "core", "BepInEx.dll"));
        bool proxy = new[] { "version.dll", "winmm.dll", "dinput8.dll" }.Any(p => File.Exists(Path.Combine(root, p))) ||
                     (!bepInEx && File.Exists(Path.Combine(root, "winhttp.dll")));
        string? mlVersion = null;
        bool mlPresent = false;
        foreach (var candidate in new[]
                 {
                     Path.Combine(mlDir, "net6", "MelonLoader.dll"),
                     Path.Combine(mlDir, "net35", "MelonLoader.dll"),
                     Path.Combine(mlDir, "MelonLoader.dll"),
                 })
        {
            if (!File.Exists(candidate)) continue;
            mlPresent = true;
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(candidate);
                mlVersion = fvi.ProductVersion ?? fvi.FileVersion;
                if (mlVersion != null && mlVersion.Contains('+')) mlVersion = mlVersion[..mlVersion.IndexOf('+')];
            }
            catch { }
            break;
        }
        // MelonLoader is only "installed" (will actually load) when the proxy dll exists too.
        return new GameInstall(root, runtime, mlPresent && proxy, mlPresent ? mlVersion ?? "unknown" : null, null);
    }

    public static void LaunchViaSteam()
    {
        Process.Start(new ProcessStartInfo($"steam://rungameid/{GameConstants.SteamAppId}") { UseShellExecute = true });
    }
}
