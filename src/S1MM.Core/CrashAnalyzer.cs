using System.Text.RegularExpressions;

namespace S1MM.Core;

/// <summary>What was left behind by a crash: where it was found, when, and the log lines that tell the story.</summary>
public sealed class CrashEvidence
{
    public required DateTime TimeUtc { get; init; }
    public required string Source { get; init; }
    public List<string> PlayerLog { get; init; } = new();
    public List<string> MelonLog { get; init; } = new();
    public List<string> CrashFolderLog { get; init; } = new();
    public IEnumerable<string> AllLines => PlayerLog.Concat(MelonLog).Concat(CrashFolderLog);
}

public sealed class CrashDiagnosis
{
    public string Title { get; set; } = "Schedule I crashed";
    public string Summary { get; set; } = "";
    /// <summary>Plain steps, most likely fix first.</summary>
    public List<string> Fixes { get; } = new();
    public List<string> SuspectMods { get; } = new();
    /// <summary>The few log lines that point at the cause.</summary>
    public List<string> Evidence { get; } = new();
}

/// <summary>Finds crashes Unity wrote down: its crash folders and the crash lines in Player.log.</summary>
public static class CrashFinder
{
    private static readonly string[] Signatures =
    {
        "crash!!!", "native crash", "caught fatal signal", "exception_access_violation", "exception_stack_overflow",
        "fatal error in", "has crashed", "unity crash handler",
    };

    public static string UnityTempDir => Path.Combine(Path.GetTempPath(), "TVGS", "Schedule I");

    public static string PlayerLogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "TVGS", "Schedule I");

    /// <summary>The newest crash that happened after <paramref name="afterUtc"/>, or null. Call only while the game isn't running.</summary>
    public static CrashEvidence? Find(GameInstall game, DateTime afterUtc) =>
        Find(game, afterUtc, UnityTempDir, PlayerLogDir);

    public static CrashEvidence? Find(GameInstall game, DateTime afterUtc, string unityTempDir, string playerLogDir)
    {
        CrashEvidence? best = null;
        void Consider(CrashEvidence? e)
        {
            if (e != null && (best == null || e.TimeUtc > best.TimeUtc)) best = e;
        }

        // 1. Unity's own crash folders: Crashes/Crash_<time>/error.log + crash.dmp
        var crashes = Path.Combine(unityTempDir, "Crashes");
        try
        {
            if (Directory.Exists(crashes))
                foreach (var dir in Directory.EnumerateDirectories(crashes, "Crash_*"))
                {
                    var t = Directory.GetLastWriteTimeUtc(dir);
                    if (t <= afterUtc) continue;
                    var ev = new CrashEvidence { TimeUtc = t, Source = "Unity crash report" };
                    var err = Path.Combine(dir, "error.log");
                    if (File.Exists(err)) ev.CrashFolderLog.AddRange(Tail(err, 80, out _));
                    ev.PlayerLog.AddRange(Tail(Path.Combine(playerLogDir, "Player.log"), 100, out _));
                    ev.MelonLog.AddRange(Tail(game.MelonLogPath, 60, out _));
                    Consider(ev);
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        // 2. Crash lines in the Player log (this run's, or the one before it that a newer run has replaced)
        foreach (var name in new[] { "Player.log", "Player-prev.log" })
        {
            var path = Path.Combine(playerLogDir, name);
            try
            {
                if (!File.Exists(path)) continue;
                var t = File.GetLastWriteTimeUtc(path);
                if (t <= afterUtc) continue;
                var lines = Tail(path, 150, out bool crashed);
                if (!crashed) continue;
                var ev = new CrashEvidence { TimeUtc = t, Source = name };
                ev.PlayerLog.AddRange(lines);
                // Latest.log belongs to the newest run, so it only matches Player.log
                if (name == "Player.log") ev.MelonLog.AddRange(Tail(game.MelonLogPath, 60, out _));
                Consider(ev);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return best;
    }

    /// <summary>The last lines of a log (readable while the game has it open) and whether any line is a crash line.</summary>
    internal static List<string> Tail(string path, int count, out bool sawCrash)
    {
        sawCrash = false;
        var q = new Queue<string>();
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(s);
            while (r.ReadLine() is { } line)
            {
                if (!sawCrash && IsCrashLine(line)) sawCrash = true;
                q.Enqueue(line.Length > 300 ? line[..300] + "…" : line);
                if (q.Count > count) q.Dequeue();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return q.ToList();
    }

    internal static bool IsCrashLine(string line)
    {
        foreach (var sig in Signatures)
            if (line.Contains(sig, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>Turns crash evidence into a likely cause and what to do about it. Rules only: no guessing beyond what the logs say.</summary>
public static class CrashAnalyzer
{
    private static readonly Regex ErrorLine = new(@"exception|fatal|crash|stack ?trace|\bat \S+\.\S+\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static CrashDiagnosis Analyze(CrashEvidence ev, GameInstall game, IReadOnlyList<ModInfo> mods)
    {
        var d = new CrashDiagnosis();
        var lines = ev.AllLines.ToList();
        var text = string.Join("\n", lines).ToLowerInvariant();
        var enabled = mods.Where(m => m.Enabled).ToList();
        var causes = new List<string>();

        // --- setup problems ---
        if (!game.MelonLoaderInstalled)
        {
            causes.Add("MelonLoader isn't installed correctly");
            d.Fixes.Add("Reinstall MelonLoader (the mod manager offers its download page). Without its version.dll the game starts unmodded or fails to start.");
        }

        var mismatched = enabled.Where(m => ModScanner.IsRuntimeMismatch(m, game.Runtime, mods)).ToList();
        if (mismatched.Count > 0)
        {
            causes.Add($"{string.Join(", ", mismatched.Select(m => m.Name))} {(mismatched.Count == 1 ? "was" : "were")} built for the other game version ({(game.Runtime == GameRuntime.IL2CPP ? "Mono" : "IL2CPP")}, yours is {game.Runtime})");
            d.Fixes.Add($"Disable {string.Join(", ", mismatched.Select(m => m.Name))} (untick it on the Mods tab), or download the {game.Runtime} build of it from Nexus.");
            d.SuspectMods.AddRange(mismatched.Select(m => m.Name));
        }

        // --- what the logs say ---
        if (Has(text, "outofmemory", "out of memory", "could not allocate", "failed to allocate"))
        {
            causes.Add("the game ran out of memory");
            d.Fixes.Add("Close other programs, then disable the heaviest mods (ones that add lots of items or spawn objects) and try again. A bigger Windows page file helps too.");
        }
        if (Has(text, "missingmethodexception", "missingfieldexception", "typeloadexception", "method not found", "could not load type", "could not load file or assembly", "typeinitializationexception"))
        {
            causes.Add("a mod expects code that the game (or another mod) doesn't have, which usually means the game updated and the mod didn't");
            d.Fixes.Add("Click \"Check for updates\" on the Mods tab and update the mods. If a mod has no newer version yet, disable it until its author updates it.");
        }
        if (Has(text, "stackoverflow", "stack overflow", "exception_stack_overflow"))
        {
            causes.Add("a mod called itself endlessly (a stack overflow)");
            d.Fixes.Add("Disable the mod named below and report it to its author with this log.");
        }
        if (Has(text, "device_removed", "dxgi_error", "device removed", "d3d11 swapchain", "gpu crashed", "vkqueuesubmit"))
        {
            causes.Add("the graphics driver stopped responding");
            d.Fixes.Add("Update your graphics driver, and turn off overclocks. If it keeps happening, lower the in-game graphics quality.");
        }
        if (Has(text, "nullreferenceexception"))
        {
            causes.Add("a mod hit an empty value it didn't expect (NullReferenceException)");
            d.Fixes.Add("Update or disable the mod named below.");
        }
        if (Has(text, "exception_access_violation", "access violation", "native crash", "crash!!!") && causes.Count == 0)
        {
            causes.Add("the game crashed in native code, which for a modded IL2CPP game usually means a mod patched something it shouldn't have");
        }

        // --- who is to blame: mods named in error lines ---
        var errorLines = lines.Where(l => ErrorLine.IsMatch(l)).ToList();
        var scores = new List<(ModInfo Mod, int Score)>();
        foreach (var m in enabled)
        {
            var keys = new[] { Norm(m.Name), Norm(Path.GetFileNameWithoutExtension(m.BaseFileName)) }
                .Where(k => k.Length >= 4).Distinct().ToList();
            if (keys.Count == 0) continue;
            int score = errorLines.Count(l => { var n = Norm(l); return keys.Any(n.Contains); });
            if (score > 0) scores.Add((m, score));
        }
        foreach (var (m, _) in scores.OrderByDescending(s => s.Score).Take(3))
            if (!d.SuspectMods.Contains(m.Name)) d.SuspectMods.Add(m.Name);
        if (scores.Count > 0)
        {
            var top = scores.OrderByDescending(s => s.Score).First().Mod;
            causes.Insert(0, $"errors in the log come from {top.Name}");
            d.Fixes.Insert(0,
                $"Disable {top.Name} on the Mods tab and start the game. If it no longer crashes, check Nexus for a newer version of {top.Name} or tell its author.");
        }

        // --- the game changed under the mods ---
        var gameBuild = GameBuildTime(game);
        if (gameBuild != null)
        {
            var old = enabled.Where(m => m.IsMelonMod && m.Modified != default && m.Modified.ToUniversalTime() < gameBuild.Value).ToList();
            if (old.Count > 0 && causes.Count <= 1)
                d.Fixes.Add($"The game was updated {gameBuild.Value.ToLocalTime():d} and {old.Count} mod(s) are older than that. Run \"Check for updates\" and update them.");
        }

        // --- always: how to find it by elimination ---
        d.Fixes.Add("Still crashing? Disable every mod, start the game, then turn mods back on a few at a time until it crashes again. The last ones you turned on are the cause.");
        d.Fixes.Add("As a last resort, verify the game files in Steam (right-click Schedule I > Properties > Installed Files).");

        if (causes.Count == 0) causes.Add("the logs don't point at one cause");
        d.Title = "Game crash: " + Short(causes[0]);
        d.Summary = $"Schedule I crashed ({ev.Source}, {ev.TimeUtc.ToLocalTime():g}). Most likely: {string.Join("; ", causes.Take(3))}.";

        // a handful of the lines that mention the cause, newest last
        d.Evidence.AddRange(errorLines.Where(l => d.SuspectMods.Count == 0 || d.SuspectMods.Any(s => Norm(l).Contains(Norm(s))) || CrashFinder.IsCrashLine(l))
            .TakeLast(15));
        if (d.Evidence.Count == 0) d.Evidence.AddRange(lines.TakeLast(15));
        return d;
    }

    private static bool Has(string text, params string[] needles) => needles.Any(text.Contains);

    private static string Short(string s) => s.Length <= 70 ? s : s[..67] + "…";

    private static DateTime? GameBuildTime(GameInstall game)
    {
        foreach (var f in new[] { Path.Combine(game.RootPath, "GameAssembly.dll"), game.ExePath })
            try { if (File.Exists(f)) return File.GetLastWriteTimeUtc(f); } catch (IOException) { }
        return null;
    }
}
