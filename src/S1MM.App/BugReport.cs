using System.IO;
using System.Text.RegularExpressions;

namespace S1MM.App;

/// <summary>
/// Builds a pre-filled GitHub issue. The app holds no GitHub token: the user's browser opens the new-issue
/// page and they press Submit themselves. Issues are public, so everything is scrubbed first.
/// </summary>
internal static class BugReport
{
    private const string NewIssueUrl = "https://github.com/Qxnvcy/Schedule-1-Mod-Manager/issues/new";
    private const int MaxUrlLength = 6000;

    /// <summary>Removes the Windows user and PC names, link queries (Nexus download keys), keys and emails.</summary>
    public static string Redact(string text)
    {
        text = Regex.Replace(text, @"((?:nxm|https?)://[^\s?""']+)\?[^\s""']*", "$1?<removed>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b(api[_-]?key|key|token|user_id|md5|expires)(\s*[=:]\s*)[^\s&""',]+", "$1$2<removed>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[\w.+-]+@[\w-]+\.[\w.-]+", "<email>");
        text = Regex.Replace(text, @"([\\/]Users[\\/])[^\\/\r\n""']+", "$1<user>", RegexOptions.IgnoreCase);
        // Nexus API keys and similar long random strings.
        text = Regex.Replace(text, @"(?<![\w+/=-])[A-Za-z0-9+=_-]{40,}(?![\w+/=-])", "<removed>");
        foreach (var (name, label) in new[] { (Environment.UserName, "<user>"), (Environment.MachineName, "<pc>") })
            if (name.Length > 2) text = Regex.Replace(text, $@"\b{Regex.Escape(name)}\b", label, RegexOptions.IgnoreCase);
        return text;
    }

    /// <summary>The last matching lines of a log, or none if it can't be read. Works while the game has it open.</summary>
    public static List<string> Tail(string path, int count, Func<string, bool>? match = null)
    {
        var lines = new Queue<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (match != null && !match(line)) continue;
                lines.Enqueue(line.Length > 300 ? line[..300] + "…" : line);
                if (lines.Count > count) lines.Dequeue();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return lines.ToList();
    }

    public static string Body(string description, string details, IReadOnlyList<string> log)
    {
        var body = $"## What happened\n{description.Trim()}\n\n## Details\n{details.Trim()}\n";
        if (log.Count > 0) body += "\n## Log\n```\n" + string.Join("\n", log) + "\n```\n";
        return Redact(body);
    }

    /// <summary>Drops the oldest log lines, then cuts the text, until the address is short enough to open.</summary>
    public static string Url(string title, string description, string details, List<string> log)
    {
        var lines = log.ToList();
        string Make(string body) => $"{NewIssueUrl}?title={Uri.EscapeDataString(Redact(title.Trim()))}&body={Uri.EscapeDataString(body)}";

        var body = Body(description, details, lines);
        while (Make(body).Length > MaxUrlLength && lines.Count > 0)
        {
            lines.RemoveAt(0);
            body = Body(description, details, lines);
        }
        while (Make(body).Length > MaxUrlLength && body.Length > 200) body = body[..(body.Length * 3 / 4)];
        return Make(body);
    }
}
