namespace S1MM.Core;

/// <summary>
/// Rules for the built-in Nexus browser: which network requests to drop (ad networks, trackers,
/// ad-block detection) and which page elements to hide. Host list is based on what nexusmods.com
/// actually loads (Playwire/Intergient stack, Google Ad Manager, header-bidding partners, analytics).
/// </summary>
public static class AdBlocker
{
    /// <summary>Blocked when the request host equals one of these or is a sub-domain of it.</summary>
    public static readonly string[] BlockedHostSuffixes =
    {
        // Google ad stack + ad-block recovery messaging
        "doubleclick.net", "googlesyndication.com", "googletagservices.com", "googleadservices.com",
        "adservice.google.com", "fundingchoicesmessages.google.com", "imasdk.googleapis.com",
        "googletagmanager.com", "google-analytics.com",
        // Playwire / Intergient (Nexus' ad partner) and its video player
        "playwire.com", "intergient.com", "intergi.com", "ex.co",
        // Ad-block detection / recovery
        "btloader.com", "html-load.cc", "ad-delivery.net", "dns-finder.com",
        // Header bidding + SSPs/DSPs
        "amazon-adsystem.com", "adnxs.com", "adsrvr.org", "openx.net", "openxcdn.net", "criteo.com", "criteo.net",
        "pubmatic.com", "rubiconproject.com", "casalemedia.com", "indexww.com", "lijit.com", "sonobi.com",
        "sharethrough.com", "33across.com", "gumgum.com", "media.net", "yieldmo.com", "teads.tv", "triplelift.com",
        "taboola.com", "outbrain.com", "smartadserver.com", "adform.net", "creativecdn.com", "fastclick.net",
        "ad.gt", "durationmedia.net", "wknd.ai", "confiant-integrations.net", "ccgateway.net", "fourlevelsgame.com",
        // Identity sync / trackers / analytics
        "intentiq.com", "id5-sync.com", "id5-tech.io", "rlcdn.com", "crwdcntrl.net", "liadm.com", "eyeota.net",
        "agkn.com", "hadronid.net", "optable.co", "bounceexchange.com", "bouncex.net", "hotjar.com", "hotjar.io",
        "scorecardresearch.com", "quantserve.com", "quantcount.com", "analytics.yahoo.com",
        // (not redditstatic.com: it serves all of reddit.com's own JS/CSS, and links open in this browser)
        "alb.reddit.com", "pixel-config.reddit.com",
    };

    /// <summary>Never blocked, even if a suffix above would match (site itself, its CDNs, sign-in).</summary>
    private static readonly string[] AllowedHostSuffixes =
    {
        "nexusmods.com", "nexus-cdn.com", "accounts.google.com", "www.google.com", "www.gstatic.com",
        "githubusercontent.com",
    };

    public static bool IsBlockedHost(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        host = host.TrimEnd('.').ToLowerInvariant();
        foreach (var a in AllowedHostSuffixes)
            if (HostMatches(host, a)) return false;
        foreach (var b in BlockedHostSuffixes)
            if (HostMatches(host, b)) return true;
        return false;
    }

    public static bool IsBlocked(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && IsBlockedHost(u.Host);

    private static bool HostMatches(string host, string suffix) =>
        host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal);

    /// <summary>Elements hidden on every Nexus page: ad slots, ad rails, the floating video player.</summary>
    public const string HideCss = """
        [data-testid^="ad-"], div:has(> [data-testid^="ad-"]):not(:has(> :not([data-testid^="ad-"]))):not(#mainContent),
        .pw-tag, [id^="pw-oop"], [id^="pw-"][id$="_container"],
        [id^="google_ads_iframe"], iframe[src*="doubleclick.net"], iframe[src*="googlesyndication.com"],
        ins.adsbygoogle, [data-google-query-id],
        [class^="ad-vertical_sticky"], [class*=" ad-vertical_sticky"], [id^="vertical_sticky_"],
        .pbs__player, [class*="pbs__player"], [id^="exp_"][class*="pbs"],
        [id^="bx-campaign"], [id^="bx-creative"]
        { display: none !important; }
        """;

    /// <summary>Script injected before any page script runs: adds the hide CSS as soon as the DOM exists.</summary>
    public static string InjectionScript =>
        "(function(){try{" +
        "var css=" + System.Text.Json.JsonSerializer.Serialize(HideCss) + ";" +
        "function add(){if(document.getElementById('s1mm-clean'))return;var s=document.createElement('style');s.id='s1mm-clean';s.textContent=css;" +
        "(document.head||document.documentElement).appendChild(s);}" +
        "if(document.documentElement)add();document.addEventListener('DOMContentLoaded',add);" +
        "}catch(e){}})();";
}
