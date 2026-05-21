using Microsoft.Maui.Handlers;

#if ANDROID
using Android.Views;
using Android.Webkit;
using Android.Net.Http;
using Android.Content.PM;
using Android.Views.InputMethods;
using Android.Content;
using Android.OS;
using Android.Widget;
using AndroidX.Core.View;
#endif

namespace MyTVCinema;

public partial class BrowserPage : ContentPage
{
    private string _targetUrl;

    // --- MOUSE AYARLARI ---
    private bool _isMouseMode = true;
    private double _cursorX = 0;
    private double _cursorY = 0;
    private const double MouseSpeed = 19.05;

    private bool _longPressHandled = false;

    // Ekran Boyutları
    private double _screenWidth = 0;
    private double _screenHeight = 0;

    public BrowserPage(string url)
    {
        InitializeComponent();
        _targetUrl = url;
        TvBrowser.Source = _targetUrl;

        // Spinner kapatıcı
        Task.Delay(5000).ContinueWith(t => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (LoadingSpinner != null) { LoadingSpinner.IsRunning = false; LoadingSpinner.IsVisible = false; }
        }));

        this.SizeChanged += (s, e) =>
        {
            if (this.Width > 0 && this.Height > 0)
            {
                _screenWidth = this.Width;
                _screenHeight = this.Height;
                _cursorX = _screenWidth / 2;
                _cursorY = _screenHeight / 2;
                UpdateCursorUI();
            }
        };

        ModifyWebView();
    }

    private void TvBrowser_Navigated(object? sender, WebNavigatedEventArgs e)
    {
        if (LoadingSpinner != null) { LoadingSpinner.IsRunning = false; LoadingSpinner.IsVisible = false; }

        InjectJS(@"
        // 1. Reklam Temizleyici Fonksiyonu Tanımla
        function cleanAds() {
            // Görünür olanları gizle
            var style = document.createElement('style');
            style.innerHTML = '.ad-banner, .popup, iframe[src*=""bet""], iframe[src*=""casino""], a[target=""_blank""] > img { display: none !important; }';
            document.head.appendChild(style);

            // Dinamik gelenleri hemen kaldır
            document.querySelectorAll('.ad-banner, .popup, iframe[src*=""bet""], iframe[src*=""casino""]').forEach(el => el.remove());
            
            // Tıklama yönlendirmelerini öldür
            window.open = function() { return null; };
        }

        // 2. İlk çalıştırma
        cleanAds();

        // 3. Kalıcı koruma: Her 2 saniyede bir tekrarla (SAYFA DEĞİŞSE BİLE SİLMEYE DEVAM EDER)
        setInterval(cleanAds, 2000);

        // 4. Click Listener (Tıklama anında yakala)
        document.addEventListener('click', function(e) {
            var target = e.target.closest('a');
            if(target && (target.href.includes('bet') || target.href.includes('casino') || target.href.includes('ad'))) {
                e.preventDefault();
                e.stopPropagation();
                console.log('Reklam tıklaması engellendi.');
            }
        }, true);
    ");
    }

    // --- EVENT BAĞLANTILARI ---
    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        MainActivity.OnDispatchKeyEvent += HandleGlobalKey;
        MainActivity.OnBackKey += HandleAndroidBack;
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
#if ANDROID
        MainActivity.OnDispatchKeyEvent -= HandleGlobalKey;
        MainActivity.OnBackKey -= HandleAndroidBack;
#endif
    }

#if ANDROID
    // --- GERİ TUŞU YÖNETİMİ (ChatGPT + Senin Kodun) ---
    private bool HandleAndroidBack()
    {
        // Önce tam ekrandan çıkmayı dene
        InjectJS("if(document.fullscreenElement) document.exitFullscreen();");

        // Native olarak geri gitmeyi dene
        if (NativeCanGoBack())
        {
            NativeGoBack();
            return true; // Uygulama kapanmasın
        }
        return false; // Geçmiş yoksa uygulama kapansın
    }

    private bool NativeCanGoBack()
    {
        var handler = TvBrowser.Handler as WebViewHandler;
        var web = handler?.PlatformView;
        return web?.CanGoBack() ?? false;
    }

    private void NativeGoBack()
    {
        var handler = TvBrowser.Handler as WebViewHandler;
        var web = handler?.PlatformView;
        web?.GoBack();
    }
#endif

    // MAUI Geri Tuşu (Yedek)
    protected override bool OnBackButtonPressed()
    {
        InjectJS("if(document.fullscreenElement) document.exitFullscreen();");
        if (TvBrowser.CanGoBack)
        {
            TvBrowser.GoBack();
            return true;
        }
        return base.OnBackButtonPressed();
    }

#if ANDROID
    // --- KLAVYE / KUMANDA ---
    private bool HandleGlobalKey(KeyEvent e)
    {
        // 1. MOUSE AÇMA/KAPAMA (OK Uzun Basma)
        if (e.KeyCode == Keycode.DpadCenter || e.KeyCode == Keycode.Enter || e.KeyCode == Keycode.NumpadEnter)
        {
            if (e.Action == KeyEventActions.Down)
            {
                if (e.RepeatCount > 10 && !_longPressHandled)
                {
                    _longPressHandled = true;
                    ToggleMouseMode();
                    return true;
                }
            }
            else if (e.Action == KeyEventActions.Up)
            {
                if (!_longPressHandled && _isMouseMode)
                {
                    SimulateClickAtCursor();
                }
                _longPressHandled = false;
                if (_isMouseMode) return true;
            }
            if (_isMouseMode) return true;
        }

        if (!_isMouseMode) return false;

        // 2. MOUSE HAREKETİ
        if (e.Action == KeyEventActions.Down)
        {
            double speed = MouseSpeed;
            if (e.RepeatCount > 0) speed *= 2.5;

            switch (e.KeyCode)
            {
                case Keycode.DpadUp: MoveCursor(0, -speed); return true;
                case Keycode.DpadDown: MoveCursor(0, speed); return true;
                case Keycode.DpadLeft: MoveCursor(-speed, 0); return true;
                case Keycode.DpadRight: MoveCursor(speed, 0); return true;
            }
        }
        else if (e.Action == KeyEventActions.Up)
        {
            // Tuş bırakılmalarını yut (titreme olmasın)
            if (e.KeyCode == Keycode.DpadUp || e.KeyCode == Keycode.DpadDown || 
                e.KeyCode == Keycode.DpadLeft || e.KeyCode == Keycode.DpadRight) return true;
        }

        return false;
    }
#endif

    public void MoveCursor(double dx, double dy)
    {
        double newX = _cursorX + dx;
        double newY = _cursorY + dy;
        double size = 20;

        // Ekran sınırları
        if (newX < 0) newX = 0;
        if (newY < 0) newY = 0;
        if (newX > _screenWidth - size) newX = _screenWidth - size;
        if (newY > _screenHeight - size) newY = _screenHeight - size;

        _cursorX = newX;
        _cursorY = newY;

        // Auto Scroll
        if (_cursorY >= _screenHeight - size - 10 && dy > 0) InjectJS("window.scrollBy(0, 100);");
        else if (_cursorY <= 10 && dy < 0) InjectJS("window.scrollBy(0, -100);");

        UpdateCursorUI();
    }

    private void UpdateCursorUI()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            MouseCursor.TranslationX = _cursorX;
            MouseCursor.TranslationY = _cursorY;
        });
    }

    private void ToggleMouseMode()
    {
        _isMouseMode = !_isMouseMode;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            MouseCursor.IsVisible = _isMouseMode;
            StatusLabel.IsVisible = _isMouseMode;
            if (_isMouseMode)
            {
                if (_screenWidth > 0) { _cursorX = _screenWidth / 2; _cursorY = _screenHeight / 2; UpdateCursorUI(); }
            }
        });
    }

    private async void ChangeSite_Clicked(object sender, EventArgs e)
    {
        // Kullanıcıya kutucuk açıp yeni siteyi sor
        string result = await DisplayPromptAsync("Site Değiştir", "Yeni site adresini girin (örn: dizipal555.com):", initialValue: _targetUrl);

        // Eğer boş değilse ve iptal edilmediyse
        if (!string.IsNullOrWhiteSpace(result))
        {
            // "https://" yoksa başına ekle
            if (!result.StartsWith("http")) result = "https://" + result;

            // 1. Yeni adresi hafızaya kaydet (Uygulama kapatılıp açılsa bile hatırlar)
            Preferences.Set("SavedUrl", result);
            _targetUrl = result;

            // 2. Tarayıcıyı o adrese yönlendir
            TvBrowser.Source = result;

            // 3. Kullanıcıya bilgi ver
            await DisplayAlert("Başarılı", "Yeni site kaydedildi ve açılıyor.", "Tamam");
        }
    }

#if ANDROID
    private void SimulateClickAtCursor()
    {
        try
        {
            // Tıklamayı WebView'e değil, tüm ekrana (Activity) gönderiyoruz
            var activity = Platform.CurrentActivity;

            if (activity != null)
            {
                long downTime = SystemClock.UptimeMillis();
                long eventTime = SystemClock.UptimeMillis() + 100;

                var density = DeviceDisplay.MainDisplayInfo.Density;

                // Cursor'ın tam ortasını hesapla (+10 değil, Width/2 kadar ekle)
                // BoxView 20x20 olduğu için +10*density ekliyoruz.
                float clickX = (float)((_cursorX + 10) * density);
                float clickY = (float)((_cursorY + 10) * density);

                // Dokunma (Bas)
                var downEvent = MotionEvent.Obtain(downTime, eventTime, MotionEventActions.Down, clickX, clickY, 0);
                activity.DispatchTouchEvent(downEvent);

                // Dokunma (Çek)
                var upEvent = MotionEvent.Obtain(downTime, eventTime + 50, MotionEventActions.Up, clickX, clickY, 0);
                activity.DispatchTouchEvent(upEvent);

                downEvent?.Recycle();
                upEvent?.Recycle();

                // Görsel Efekt
                MainThread.BeginInvokeOnMainThread(async () => {
                    await MouseCursor.ScaleTo(0.7, 50);
                    await MouseCursor.ScaleTo(1.0, 50);
                });
            }
        }
        catch { }
    }
#endif


    void ModifyWebView()
    {
        WebViewHandler.Mapper.AppendToMapping("MyCustomSettings", (handler, view) =>
        {
#if ANDROID
            var androidWebView = handler.PlatformView;
            var settings = androidWebView.Settings;

            if(settings != null)
            {
                // DONANIM HIZLANDIRMA (En yüksek performans için)
                androidWebView.SetLayerType(LayerType.Hardware, null);
                
                settings.JavaScriptEnabled = true;
                settings.DomStorageEnabled = true;
                settings.MediaPlaybackRequiresUserGesture = false; // Videoların otomatik başlaması için kritik
                settings.SetSupportMultipleWindows(false); // Reklam popup'larını engellemek için
                settings.JavaScriptCanOpenWindowsAutomatically = false;
                
                // PERFORMANS VE GÖRÜNÜM AYARLARI
                settings.CacheMode = CacheModes.Default; 
                settings.LoadWithOverviewMode = true;
                settings.UseWideViewPort = true;
                settings.BuiltInZoomControls = false;
                settings.DisplayZoomControls = false;
                
                // TV'lerde masaüstü sitesi daha iyi çalışır
                // ModifyWebView metodunun içinde:
                settings.UserAgentString = "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36";                
                settings.BlockNetworkImage = false;
            }

            androidWebView.OverScrollMode = OverScrollMode.Never;
            androidWebView.VerticalScrollBarEnabled = false;
            androidWebView.HorizontalScrollBarEnabled = false;
            
            // Fokus ayarları (D-Pad ile gezinebilmek için)
            androidWebView.Focusable = true;
            androidWebView.FocusableInTouchMode = true;
            androidWebView.RequestFocus();
            
            androidWebView.SetWebViewClient(new CustomWebViewClient());
            androidWebView.SetWebChromeClient(new FullScreenWebChromeClient(Platform.CurrentActivity!));
#endif
        });
    }

    public void InjectJS(string script)
    {
        // Zaten MainThread'deysek boşuna kuyruğa sokma, direkt çalıştır
        if (MainThread.IsMainThread)
        {
            TvBrowser.EvaluateJavaScriptAsync(script);
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(() => TvBrowser.EvaluateJavaScriptAsync(script));
        }
    }

#if ANDROID
    // --- VAZGEÇİLMEZ TAM EKRAN YÖNETİCİSİ ---
    private class FullScreenWebChromeClient : WebChromeClient
    {
        private Android.App.Activity _activity;
        private Android.Views.View? _customView;
        private WebChromeClient.ICustomViewCallback? _customViewCallback;
        
        public FullScreenWebChromeClient(Android.App.Activity activity) => _activity = activity;

        public override void OnShowCustomView(Android.Views.View? view, ICustomViewCallback? callback)
        {
            if (_customView != null) { callback?.OnCustomViewHidden(); return; }
            _customView = view;
            _customViewCallback = callback;
            
            WindowCompat.SetDecorFitsSystemWindows(_activity.Window, false);
            var controller = WindowCompat.GetInsetsController(_activity.Window, _activity.Window.DecorView);
            controller?.Hide(WindowInsetsCompat.Type.SystemBars());
            controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;

            var rootView = _activity.FindViewById<FrameLayout>(Android.Resource.Id.Content);
            rootView?.AddView(_customView, new FrameLayout.LayoutParams(-1, -1));
            _activity.RequestedOrientation = ScreenOrientation.Landscape;
        }

        public override void OnHideCustomView()
        {
            var rootView = _activity.FindViewById<FrameLayout>(Android.Resource.Id.Content);
            rootView?.RemoveView(_customView);
            _customView = null;
            
            WindowCompat.SetDecorFitsSystemWindows(_activity.Window, true);
            var controller = WindowCompat.GetInsetsController(_activity.Window, _activity.Window.DecorView);
            controller?.Show(WindowInsetsCompat.Type.SystemBars());

            _customViewCallback?.OnCustomViewHidden();
            _customViewCallback = null;
        }
    }

    public class CustomWebViewClient : WebViewClient
{
    public override WebResourceResponse? ShouldInterceptRequest(Android.Webkit.WebView? view, IWebResourceRequest? request)
    {
        string url = request?.Url?.ToString() ?? "";
        
        // 1. KENDİ REKLAM ENGELLEYİCİNİ ÇALIŞTIR
        if (AdBlocker.IsAd(url))
        {
            // Reklamı boş bir veri ile döndür (Sayfa yüklemeyi durdurur)
            return new WebResourceResponse("text/plain", "utf-8", new System.IO.MemoryStream());
        }

        // 2. KRİTİK: Reklam Domainlerini Kökten Kes
        // "four.pichive.online" gibi domainleri gördüğün an engelleyebilirsin.
        if (url.Contains("pichive") || url.Contains("dplayer") || url.Contains("ad") || url.Contains("bet"))
        {
             return new WebResourceResponse("text/plain", "utf-8", new System.IO.MemoryStream());
        }

        return base.ShouldInterceptRequest(view, request);
    }
}
#endif
}