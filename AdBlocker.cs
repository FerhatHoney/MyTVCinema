using System.Collections.Concurrent;
using System.Globalization;

namespace MyTVCinema;

public static class AdBlocker
{
    // --- PERFORMANS AYARLARI ---
    // Aynı URL tekrar sorulursa işlem yapmadan cevabı yapıştırır.
    private static readonly ConcurrentDictionary<string, bool> _cache = new();
    private const int MaxCacheSize = 10000;

    // --- 1. DİNAMİK MARKALAR (Sürekli domain değiştirenler) ---
    // Sadece bu kelimeyle BAŞLAYAN veya bu kelimeyle BİTEN domainlere izin verir.
    // Örn: "dizilla" -> dizilla.tv (OK), www.dizilla.me (OK), fake-dizilla.com (YASAK)
    private static readonly string[] DynamicBrands = new[]
    {
        "dizilla", "dizipal", "hdfilmcehennemi", "fullhdfilmizlesene",
        "vidmoly", "fembed", "waaw", "dood", "voe", "upstreams",
        "mixdrop", "gounlimited", "jawcloud", "userload", "vev",
        "vidoza", "videobin", "uptostream", "rapidvid", "720pizle",
        "filmmodu", "jetfilmizle", "puhutv"
    };

    // --- 2. SABİT GÜVENLİ LİSTE (Asla engellenmeyecek devler) ---
    private static readonly HashSet<string> ExactSafeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "googlevideo.com", "vimeo.com", "dailymotion.com",
        "netflix.com", "blutv.com", "exxen.com", "gain.tv", "primevideo.com", "amazon.com",
        "disneyplus.com", "apple.com", "spotify.com", "twitch.tv",
        "google.com", "googleapis.com", "gstatic.com", "cloudflare.com",
        "hcaptcha.com", "recaptcha.net", "jquery.com", "fontawesome.com",
        "jsdelivr.net", "unpkg.com", "w3.org", "akamaihd.net"
    };

    // --- 3. KESİN YASAKLI DOMAINLER (Reklam Sunucuları) ---
    private static readonly HashSet<string> BlockedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "doubleclick.net", "googleadservices.com", "googlesyndication.com",
        "adservice.google.com", "pagead2.googlesyndication.com", "2mdn.net",
        "facebook.net", "connect.facebook.net", "analytics.twitter.com",
        "criteo.com", "taboola.com", "outbrain.com", "adnxs.com",
        "rubiconproject.com", "pubmatic.com", "openx.net", "smartadserver.com",
        "amazon-adsystem.com", "advertising.com", "gemius.pl", "hotjar.com",
        "yandex.metrika", "scorecardresearch.com", "onesignal.com", "546slotbar.com", "pichive.online", "dplayer82.site",
        
        // Agresif Reklam Ağları
        "popads.net", "popcash.net", "propellerads.com", "adsterra.com",
        "exoclick.com", "juicyads.com", "clickadu.com", "hilltopads.com",
        "monetag.com", "onclickads.net", "ad-maven.com", "galaksion.com",
        "tsyndicate.com", "bet365.com", "1xbet.com", "histats.com"
    };

    // --- 4. YASAKLI KELİMELER (URL içinde geçerse engeller) ---
    private static readonly string[] BlacklistKeywords = new[]
    {
        "meritking", "grandpashabet", "tempobet", "bets10", "trbet",
        "mobilbahis", "casinomaxi", "betroad", "rexbet", "intobet",
        "holiganbet", "marsbahis", "jojobet", "matbet", "imajbet", "betboo",
        "superbahis", "youwin", "betwinner", "royalbet", "sahabet",
        "tipobet", "mariobet", "aviator-oyna", "sweetbonanza", "gatesofolympus",
        
        // Teknik Reklam Terimleri
        "/ads/", "/ad/", "/banner/", "/banners/",
        "popunder", "popup", "adsystem", "adserver",
        "coin-hive", "monerominer", "crypto-loot",
        "pixel.gif", "tracking", "analytics"
    };

    // --- 5. MEDYA UZANTILARI (Bunlar asla engellenmemeli) ---
    private static readonly string[] MediaExtensions = new[]
    {
        ".mp4", ".m3u8", ".ts", ".webm", ".mkv", ".avi", ".mov", ".jpg", ".png", ".svg", ".css", ".woff2"
    };

    public static bool IsAd(string? url)
    {
        // A. Hızlı Kontroller
        if (string.IsNullOrWhiteSpace(url)) return false;

        // Base64 ve Blob verilerine dokunma (Player çökmesin)
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return false;

        // B. Cache Kontrolü (Hız)
        if (_cache.TryGetValue(url, out bool isCachedAd)) return isCachedAd;

        // C. URL Analizi
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;

        string host = uri.Host; // Örn: www.dizilla.tv
        string path = uri.AbsolutePath; // Örn: /video.mp4

        // --- D. GÜVENLİ MEDYA KONTROLÜ ---
        // Eğer URL bir video veya resim dosyası ise engelleme
        foreach (var ext in MediaExtensions)
        {
            if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                AddToCache(url, false);
                return false;
            }
        }

        // --- E. YASAKLI DOMAIN KONTROLÜ (ÖNCELİKLİ) ---
        // Eğer domain yasaklı listedeyse, ne olursa olsun engelle.
        if (IsHostBlocked(host))
        {
            AddToCache(url, true);
            return true; // ENGELLE
        }

        // --- F. KESİN GÜVENLİ LİSTE KONTROLÜ ---
        // Youtube, Google vb. ise hemen izin ver.
        if (IsExactSafe(host))
        {
            AddToCache(url, false);
            return false; // GEÇ
        }

        // --- G. AKILLI MARKA KONTROLÜ (HİBRİT KISIM) ---
        // Domain değişse bile markayı tanır ama sahte siteleri engeller.
        if (IsDynamicBrandSafe(host))
        {
            AddToCache(url, false);
            return false; // GEÇ
        }

        // --- H. İÇERİK KONTROLÜ (SON ÇARE) ---
        // URL içinde "bahis", "casino" vb. geçiyor mu?
        string fullUrlLower = url.ToLower(CultureInfo.InvariantCulture);
        foreach (var keyword in BlacklistKeywords)
        {
            if (fullUrlLower.Contains(keyword))
            {
                AddToCache(url, true);
                return true; // ENGELLE
            }
        }

        // Temiz
        AddToCache(url, false);
        return false;
    }

    // --- YARDIMCI METODLAR ---

    private static bool IsExactSafe(string host)
    {
        foreach (var safe in ExactSafeHosts)
        {
            if (host.Equals(safe, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + safe, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsHostBlocked(string host)
    {
        foreach (var blocked in BlockedHosts)
        {
            if (host.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + blocked, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsDynamicBrandSafe(string host)
    {
        // Örn: host = "www.55dizilla-izle.com", brand = "dizilla"

        foreach (var brand in DynamicBrands)
        {
            // 1. Markayı bul
            int index = host.IndexOf(brand, StringComparison.OrdinalIgnoreCase);
            if (index == -1) continue;

            // 2. Markadan ÖNCEKİ kısmı kontrol et (Geriye doğru git)
            // İzin verilenler: Başlangıç, Nokta (.), Rakamlar, Tire (-)
            bool beforeSafe = true;
            for (int i = index - 1; i >= 0; i--)
            {
                char c = host[i];
                if (c == '.') break; // Noktaya geldik, buraya kadar temiz -> TAMAM

                // Rakam değilse VE Tire değilse -> HATA (Örn: "kotu-dizilla")
                if (!char.IsDigit(c) && c != '-')
                {
                    beforeSafe = false;
                    break;
                }
            }

            // 3. Markadan SONRAKİ kısmı kontrol et (İleriye doğru git)
            // İzin verilenler: Bitiş, Nokta (.), Rakamlar, Tire (-)
            bool afterSafe = true;
            for (int i = index + brand.Length; i < host.Length; i++)
            {
                char c = host[i];
                if (c == '.') break; // Noktaya geldik (uzantı başladı) -> TAMAM

                // Rakam değilse VE Tire değilse -> HATA (Örn: "dizillahaber")
                if (!char.IsDigit(c) && c != '-')
                {
                    afterSafe = false;
                    break;
                }
            }

            // Hem önü hem arkası temizse, bu bizim markadır.
            if (beforeSafe && afterSafe) return true;
        }
        return false;
    }

    private static void AddToCache(string url, bool isAd)
    {
        if (_cache.Count >= MaxCacheSize) _cache.Clear();
        _cache.TryAdd(url, isAd);
    }
}