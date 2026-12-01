using S1MM.Core;

namespace S1MM.Tests;

public class AdBlockerTests
{
    [Theory]
    // Ad / tracker hosts seen on nexusmods.com
    [InlineData("https://securepubads.g.doubleclick.net/tag/js/gpt.js")]
    [InlineData("https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js")]
    [InlineData("https://config.playwire.com/1025680/v2/websites/76844/banner.json")]
    [InlineData("https://cdn.intergient.com/pageos/pageos.js")]
    [InlineData("https://player.ex.co/player/abc")]
    [InlineData("https://cdn.btloader.com/script?v=1")]
    [InlineData("https://3.stg.html-load.cc/x.js")]
    [InlineData("https://aax.amazon-adsystem.com/e/dtb/bid")]
    [InlineData("https://static.hotjar.com/c/hotjar.js")]
    [InlineData("https://fundingchoicesmessages.google.com/i/pub")]
    [InlineData("https://connectid.analytics.yahoo.com/x")]
    [InlineData("https://alb.reddit.com/rp.gif")]
    [InlineData("https://ADS.PUBMATIC.COM/AdServer/js/pwt.js")]
    public void Blocks_ad_and_tracker_requests(string url) => Assert.True(AdBlocker.IsBlocked(url), url);

    [Theory]
    // The site, its images/CDN/API, and sign-in must keep working
    [InlineData("https://www.nexusmods.com/games/schedule1/mods")]
    [InlineData("https://next.nexusmods.com/_next/static/chunks/main.js")]
    [InlineData("https://images.nexusmods.com/images/games/v2/7381/tile.jpg")]
    [InlineData("https://staticdelivery.nexusmods.com/mods/7381/images/1002/1.png")]
    [InlineData("https://api.nexusmods.com/v1/users/validate.json")]
    [InlineData("https://users.nexusmods.com/oauth/authorize")]
    [InlineData("https://www.google.com/recaptcha/api.js")]
    [InlineData("https://www.gstatic.com/recaptcha/releases/x/recaptcha__en.js")]
    [InlineData("https://accounts.google.com/o/oauth2/auth")]
    [InlineData("https://raw.githubusercontent.com/x/y/main/z.json")]
    [InlineData("https://eu-us-apac.consentmanager.net/delivery/cmp.js")] // cookie choices stay available
    // Download CDNs: a blocked request here would break downloads
    [InlineData("https://cf-files.nexusmods.com/cdn/7381/1/Mod-1-1-0.zip")]
    [InlineData("https://premium-files.nexus-cdn.com/7381/1/Mod.zip")]
    [InlineData("https://supporter-files.nexus-cdn.com/7381/1/Mod.zip")]
    [InlineData("https://file-metadata.nexusmods.com/file/x.json")]
    // Bot checks and third-party sign-in used by users.nexusmods.com
    [InlineData("https://challenges.cloudflare.com/turnstile/v0/api.js")]
    [InlineData("https://www.recaptcha.net/recaptcha/api.js")]
    [InlineData("https://apis.google.com/js/platform.js")]
    [InlineData("https://discord.com/oauth2/authorize")]
    [InlineData("https://steamcommunity.com/openid/login")]
    [InlineData("https://appleid.apple.com/auth/authorize")]
    // Links followed inside the browser keep their own assets
    [InlineData("https://www.redditstatic.com/shreddit/en-US/app.js")]
    public void Allows_site_and_signin(string url) => Assert.False(AdBlocker.IsBlocked(url), url);

    [Theory]
    [InlineData("https://notdoubleclick.net/x")]       // suffix must match on a dot boundary
    [InlineData("https://doubleclick.net.example.com/x")]
    [InlineData("https://example.com/ex.co")]
    public void Does_not_overmatch(string url) => Assert.False(AdBlocker.IsBlocked(url), url);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("data:text/html,hi")]
    [InlineData("nxm://schedule1/mods/1/files/2")]
    public void Ignores_non_http(string? url) => Assert.False(AdBlocker.IsBlocked(url));

    [Fact]
    public void Injection_script_embeds_css_safely()
    {
        var s = AdBlocker.InjectionScript;
        Assert.Contains("s1mm-clean", s);
        Assert.Contains("data-testid", s);
        Assert.DoesNotContain("\n", s.Replace("\\n", "")); // CSS newlines are escaped inside the JS string literal
        // One rule: a single declaration block, no stray separator that would invalidate the whole selector list
        Assert.Equal(1, AdBlocker.HideCss.Count(c => c == '{'));
        Assert.Equal(1, AdBlocker.HideCss.Count(c => c == '}'));
        Assert.DoesNotContain(",\n{", AdBlocker.HideCss.Replace("\r", ""));
        Assert.DoesNotContain(",,", AdBlocker.HideCss.Replace(" ", "").Replace("\r", "").Replace("\n", ""));
        // Regression: Nexus puts some ad slots directly inside #mainContent, so a bare
        // div:has(> [data-testid^="ad-"]) hid the whole page. Wrappers may only be hidden when every child is an ad.
        Assert.DoesNotContain("div:has(> [data-testid^=\"ad-\"]),", AdBlocker.HideCss);
        Assert.Contains(":not(:has(> :not([data-testid^=\"ad-\"])))", AdBlocker.HideCss);
        Assert.Contains(":not(#mainContent)", AdBlocker.HideCss);
    }
}
