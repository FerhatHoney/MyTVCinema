using System.Collections.Concurrent;

namespace MyTVCinema;

public static class AdBlocker
{
    private const string PrefKey = "AdBlockEnabled";
    private const int MaxCacheSize = 8000;

    private static readonly ConcurrentDictionary<string, bool> _cache = new(StringComparer.OrdinalIgnoreCase);

    // Varsayılan: KAPALI
    private static bool _isEnabled = Preferences.Get(PrefKey, false);

    public static bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            Preferences.Set(PrefKey, value);
            _cache.Clear();
        }
    }

    // 1. Kesin Yasaklı Reklam & İzleyici Domainleri
    private static readonly HashSet<string> BlockedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "doubleclick.net", "googleadservices.com", "googlesyndication.com",
        "adservice.google.com", "pagead2.googlesyndication.com", "2mdn.net",
        "connect.facebook.net", "analytics.twitter.com", "criteo.com",
        "taboola.com", "outbrain.com", "adnxs.com", "rubiconproject.com",
        "pubmatic.com", "openx.net", "smartadserver.com", "amazon-adsystem.com",
        "advertising.com", "gemius.pl", "hotjar.com", "mc.yandex.ru",
        "metrika.yandex.ru", "scorecardresearch.com", "onesignal.com",
        "popads.net", "popcash.net", "propellerads.com", "adsterra.com",
        "exoclick.com", "juicyads.com", "clickadu.com", "hilltopads.com",
        "monetag.com", "onclickads.net", "ad-maven.com", "galaksion.com",
        "tsyndicate.com", "histats.com", "pichive.online"
    };

    // 2. Kesin Güvenli Video / CDN / Altyapı Domainleri
    private static readonly HashSet<string> ExactSafeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "googlevideo.com", "ytimg.com", "vimeo.com", "dailymotion.com",
        "google.com", "googleapis.com", "gstatic.com", "cloudflare.com",
        "hcaptcha.com", "recaptcha.net", "jquery.com", "fontawesome.com",
        "jsdelivr.net", "unpkg.com", "w3.org", "akamaihd.net", "cloudfront.net"
    };

    // 3. Reklam dışı sunuculardan gelen medya ve stil uzantıları
    private static readonly string[] MediaExtensions =
    {
        ".mp4", ".m3u8", ".ts", ".m4s", ".webm", ".mkv", ".mpd", ".vtt", ".srt",
        ".jpg", ".jpeg", ".png", ".webp", ".svg", ".css", ".woff", ".woff2"
    };

    // 4. Kesin reklam path kalıpları (meşru URL'leri kırmaz)
    private static readonly string[] BlacklistPathPatterns =
    {
        "/ads/", "/adserver/", "/adsystem/", "/banner/", "/banners/",
        "/popunder", "/popup-ad", "doubleclick", "googlesyndication",
        "coin-hive", "monerominer", "crypto-loot", "pixel.gif"
    };

    public static bool IsAd(string? url)
    {
        if (!_isEnabled || string.IsNullOrWhiteSpace(url))
            return false;

        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return false;

        string host = uri.Host;
        string path = uri.AbsolutePath;
        string cacheKey = host + path;

        if (_cache.TryGetValue(cacheKey, out bool cached))
            return cached;

        if (MatchesDomainSet(host, BlockedHosts))
            return CacheAndReturn(cacheKey, true);

        if (MatchesDomainSet(host, ExactSafeHosts))
            return CacheAndReturn(cacheKey, false);

        for (int i = 0; i < MediaExtensions.Length; i++)
        {
            if (path.EndsWith(MediaExtensions[i], StringComparison.OrdinalIgnoreCase))
                return CacheAndReturn(cacheKey, false);
        }

        for (int i = 0; i < BlacklistPathPatterns.Length; i++)
        {
            if (path.Contains(BlacklistPathPatterns[i], StringComparison.OrdinalIgnoreCase))
                return CacheAndReturn(cacheKey, true);
        }

        return CacheAndReturn(cacheKey, false);
    }

    private static bool MatchesDomainSet(string host, HashSet<string> domainSet)
    {
        if (string.IsNullOrEmpty(host)) return false;
        if (domainSet.Contains(host)) return true;

        int dotIndex = host.IndexOf('.');
        while (dotIndex != -1 && dotIndex < host.Length - 1)
        {
            if (domainSet.Contains(host[(dotIndex + 1)..]))
                return true;

            dotIndex = host.IndexOf('.', dotIndex + 1);
        }

        return false;
    }

    private static bool CacheAndReturn(string key, bool isAd)
    {
        if (_cache.Count >= MaxCacheSize)
            _cache.Clear();

        _cache.TryAdd(key, isAd);
        return isAd;
    }

    public static void ClearCache() => _cache.Clear();
}