# MyTVCinema — Android TV Web Tarayıcısı

**.NET 9 MAUI** ile geliştirilmiş, Android TV ve TV Box cihazlarında kumanda (D-Pad) ile rahat web gezintisi ve kesintisiz video oynatımı sunan hafif tam ekran web tarayıcısı.

---

## ✨ Özellikler

- **Sanal Fare & Doğal D-Pad Geçişi:** Yön tuşlarıyla kademeli ivmelenen sanal imleç ve tek tıkla doğal D-Pad odağına geçiş.
- **Akıllı Kaydırma (Smart Scroll):** Standart sayfaların yanı sıra ortalanmış/mobil benzeri iç kaydırmalı kapsayıcıları otomatik algılar.
- **TV Odaklı Ayarlar Paneli:** Kumandayla kilitlenmeden yönetilen adres çubuğu, Geri/İleri/Yenile/Ana Sayfa, favori siteler ve önbellek temizleme.
- **İsteğe Bağlı Reklam Engelleyici:** Varsayılan olarak kapalıdır; Ayarlar'dan açılıp kapatılabilir ve tercihi cihazda saklar.
- **Kesintisiz Video Oynatımı:** Tam ekran HTML5 video desteği, DRM izinleri, hareketsizlikte otomatik gizlenen arayüz ve gömülü videolarda akıcı GPU kompozisyonu.
- **Çökme Koruması:** Chromium render süreci OOM veya hata nedeniyle durduğunda uygulamayı kapatmadan WebView'i otomatik yeniler.
- **Özelleştirme:** Masaüstü/Mobil görünüm, dinamik Chromium User-Agent, **%85 – %150** sayfa yakınlaştırma ve 3 kademeli imleç hızı.

---

## 🎮 Kumanda Kısayolları

| Tuş | İşlev |
| :--- | :--- |
| **Yön Tuşları (D-Pad)** | Sanal imleci hareket ettirir (alt/üst kenarda sayfayı akıllı kaydırır) |
| **OK / Enter (Kısa Basma)** | İmlecin bulunduğu noktaya tıklar |
| **OK / Enter (Uzun Basma)** | Sanal Fare modu ↔ Doğal D-Pad modu arasında geçiş yapar |
| **Menü / Ayarlar / Info / Guide** | Ayarlar panelini açar / kapatır |
| **Kanal (+/-) veya PageUp/Down** | Sayfayı hızlıca yukarı / aşağı kaydırır |
| **Oynat / Duraklat / İleri / Geri** | Aktif `<video>` oynatıcısını kontrol eder (±10 sn sarma) |
| **Geri (Back)** | Sırasıyla: Ayarları kapatır → Tam ekrandan çıkar → Önceki sayfaya döner → Çift basımda uygulamadan çıkar |

---

## 🛠️ Gereksinimler ve Derleme

### Gereksinimler
- **.NET 9 SDK** (`net9.0-android` iş yükü ile)
- **Visual Studio 2022 (17.12+)** veya .NET CLI
- **Android API 24+** (Android 7.0 ve üzeri Android TV / Google TV / TV Box)
- Modern web siteleri için cihazda **Android System WebView v110+** önerilir

### Komut Satırından Derleme
```bash
# Projeyi geri yükle ve Debug derle
dotnet build -f net9.0-android

# Tüm mimariler (arm, arm64, x86, x64) için Release APK üret
dotnet publish -f net9.0-android -c Release
```

Oluşturulan APK dosyası `bin/Release/net9.0-android/` klasörü altında yer alır.

---

## 📁 Proje Yapısı

```text
├── App.xaml / App.xaml.cs          # Uygulama başlangıcı ve kayıtlı URL yükleme
├── BrowserPage.xaml / .xaml.cs     # WebView, sanal imleç, SmartScroll, Ayarlar paneli ve kurtarma
├── AdBlocker.cs                    # İsteğe bağlı domain/path tabanlı reklam filtresi
├── MauiProgram.cs                  # .NET MAUI uygulama yapılandırması
└── Platforms/Android/
    ├── AndroidManifest.xml         # Android TV Leanback izinleri ve banner tanımı
    ├── MainActivity.cs             # Tam ekran (Immersive), tuş yakalama ve Android 13+ geri yönetimi
    └── MainApplication.cs          # Android uygulama giriş noktası
``
