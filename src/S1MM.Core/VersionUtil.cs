namespace S1MM.Core;

public static class VersionUtil
{
    /// <summary>True when <paramref name="remote"/> is a strictly newer version than <paramref name="local"/>.</summary>
    public static bool IsNewer(string? remote, string? local)
    {
        if (string.IsNullOrWhiteSpace(remote)) return false;
        if (string.IsNullOrWhiteSpace(local)) return false;
        if (TryParse(remote, out var r) && TryParse(local, out var l)) return r > l;
        return !string.Equals(remote.Trim().TrimStart('v', 'V'), local.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParse(string s, out Version v)
    {
        s = s.Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) s = s[..cut];
        if (!s.Contains('.')) s += ".0";
        if (!Version.TryParse(s, out var parsed)) { v = null!; return false; }
        // Normalise missing components to 0 so "1.0" == "1.0.0" == "1.0.0.0"
        // (System.Version treats an absent component as -1, which makes "1.0.0" > "1.0").
        v = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }
}
