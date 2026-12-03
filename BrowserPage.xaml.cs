using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Handlers;
using MauiWebView = Microsoft.Maui.Controls.WebView;

#if ANDROID
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Content.PM;
using Microsoft.Maui.Platform;
using AndroidWebView = Android.Webkit.WebView;
using AndroidFrameLayout = Android.Widget.FrameLayout;
using AndroidBitmap = Android.Graphics.Bitmap;
#endif

namespace MyTVCinema;

public partial class BrowserPage : ContentPage
{
    private const string PrefSavedUrl = "SavedUrl";
    private const string PrefDesktopMode = "DesktopModeEnabled";
    private const string PrefCursorSpeedLevel = "CursorSpeedLevel";
    private const string PrefTextZoomIndex = "TextZoomIndex";
    private const string PrefBookmarks = "SavedBookmarksJson";

    private const double CursorSize = 24.0;
    private static readonly double[] SpeedLevels = { 12.0, 20.0, 32.0 };
    private static readonly string[] SpeedNames = { "Yavaş", "Normal", "Hızlı" };
    private static readonly int[] ZoomLevels = { 85, 100, 115, 130, 150 };

    private MauiWebView _browser;
    private string _targetUrl;
    private string _currentUrl;
    private string _pendingUrl;
    private string _webViewVersionText = "Bilinmiyor";
    private bool _initialNavigationDone;
    private bool _isRecoveringCrash;
    private bool _isMouseMode = true;
    private bool _isSettingsOpen;
    private bool _isInitializingSettings;
    private bool _longPressHandled;
    private bool _isDesktopMode;
    private int _cursorSpeedLevel;
    private int _zoomIndex;

    private int _recentCrashCount;
    private DateTime _lastCrashUtc = DateTime.MinValue;

    private double _cursorX;
    private double _cursorY;
    private double _screenWidth;
    private double _screenHeight;

    private DateTime _lastScrollUtc = DateTime.MinValue;
    private DateTime _lastBackPressUtc = DateTime.MinValue;
    private CancellationTokenSource? _hudTimerCts;
    private CancellationTokenSource? _toastCts;

    private List<string> _bookmarks = new();

#if ANDROID
    private FullScreenWebChromeClient? _chromeClient;
    private bool _androidWebViewConfigured;
#endif

    public BrowserPage(string url)
    {
        InitializeComponent();

        _browser = TvBrowser;
        _targetUrl = NormalizeUrl(url) ?? App.DefaultUrl;
        _currentUrl = _targetUrl;
        _pendingUrl = _targetUrl;

        _isDesktopMode = Preferences.Get(PrefDesktopMode, true);
        _cursorSpeedLevel = Math.Clamp(Preferences.Get(PrefCursorSpeedLevel, 1), 0, SpeedLevels.Length - 1);
        _zoomIndex = Math.Clamp(Preferences.Get(PrefTextZoomIndex, 1), 0, ZoomLevels.Length - 1);
        LoadBookmarks();

        SizeChanged += OnPageSizeChanged;
        _browser.HandlerChanged += OnWebViewHandlerChanged;

        ResetAutoHideTimer();
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;

        bool firstLayout = _screenWidth <= 0;
        _screenWidth = Width;
        _screenHeight = Height;

        if (firstLayout)
        {
            _cursorX = (_screenWidth - CursorSize) / 2;
            _cursorY = (_screenHeight - CursorSize) / 2;
            UpdateCursorUI();
        }
    }

    private void OnWebViewHandlerChanged(object? sender, EventArgs e)
    {
        EnsureWebViewReadyAndNavigate();
    }

    private void EnsureWebViewReadyAndNavigate()
    {
#if ANDROID
        ConfigureAndroidWebView();
#endif
        if (!_initialNavigationDone && _browser.Handler != null)
        {
            _initialNavigationDone = true;
            _browser.Source = _pendingUrl;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        MainActivity.OnDispatchKeyEvent += HandleGlobalKey;
        MainActivity.OnBackKey += HandleAndroidBack;
#endif
        EnsureWebViewReadyAndNavigate();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
#if ANDROID
        MainActivity.OnDispatchKeyEvent -= HandleGlobalKey;
        MainActivity.OnBackKey -= HandleAndroidBack;
        CookieManager.Instance?.Flush();
#endif
        _hudTimerCts?.Cancel();
        _toastCts?.Cancel();
    }

    // --- WEBVIEW OLAYLARI ---

    private void TvBrowser_Navigating(object? sender, WebNavigatingEventArgs e)
    {
        if (AdBlocker.IsEnabled && AdBlocker.IsAd(e.Url))
        {
            e.Cancel = true;
            return;
        }

        _currentUrl = e.Url;
        SetLoadingState(true, 15);
    }

    private void TvBrowser_Navigated(object? sender, WebNavigatedEventArgs e)
    {
        SetLoadingState(false, 100);

        if (!string.IsNullOrWhiteSpace(e.Url))
            _currentUrl = e.Url;

#if ANDROID
        CookieManager.Instance?.Flush();
#endif

        if (!AdBlocker.IsEnabled)
            return;

        InjectAdBlockScript();
    }

    private void InjectAdBlockScript()
    {
        const string script = @"
        (function() {
            if (window.__mytvAdBlockActive) return;
            window.__mytvAdBlockActive = true;

            if (!document.getElementById('mytv-adblock-css')) {
                const style = document.createElement('style');
                style.id = 'mytv-adblock-css';
                style.textContent = '.ad-banner, .ad-wrapper, .adsbox, .popunder, ins.adsbygoogle, iframe[src*=""doubleclick""], iframe[src*=""googlesyndication""], iframe[src*=""popads""] { display: none !important; pointer-events: none !important; }';
                (document.head || document.documentElement).appendChild(style);
            }

            window.open = function() { return null; };

            let pending = false;
            const selector = '.ad-banner, .popunder, ins.adsbygoogle, iframe[src*=""doubleclick""], iframe[src*=""googlesyndication""]';
            const cleanOnce = () => {
                pending = false;
                document.querySelectorAll(selector).forEach(el => el.remove());
            };

            cleanOnce();

            const observer = new MutationObserver(() => {
                if (!pending) {
                    pending = true;
                    setTimeout(cleanOnce, 900);
                }
            });

            if (document.body) {
                observer.observe(document.body, { childList: true, subtree: true });
            }
        })();";

        InjectJS(script);
    }

    // --- ANDROID WEBVIEW YAPILANDIRMASI VE ÇÖKME KURTARMA ---

#if ANDROID
    private void ConfigureAndroidWebView()
    {
        if (_androidWebViewConfigured) return;
        if (_browser.Handler is not WebViewHandler handler) return;

#if DEBUG
        AndroidWebView.SetWebContentsDebuggingEnabled(true);
#endif

        AndroidWebView androidWebView = handler.PlatformView;
        var settings = androidWebView.Settings;

        androidWebView.SetLayerType(LayerType.None, null);

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            androidWebView.SetRendererPriorityPolicy(RendererPriority.Important, true);
        }

        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
#pragma warning disable CS0618, CA1422
        settings.DatabaseEnabled = true;
#pragma warning restore CS0618, CA1422
        settings.LoadsImagesAutomatically = true;
        settings.BlockNetworkImage = false;
        settings.BlockNetworkLoads = false;
        settings.AllowContentAccess = true;
        settings.AllowFileAccess = true;
        settings.MediaPlaybackRequiresUserGesture = false;
        settings.SetSupportMultipleWindows(false);
        settings.JavaScriptCanOpenWindowsAutomatically = false;
        settings.MixedContentMode = MixedContentHandling.AlwaysAllow;
        settings.CacheMode = CacheModes.Default;
        settings.LoadWithOverviewMode = true;
        settings.UseWideViewPort = true;
        settings.BuiltInZoomControls = false;
        settings.DisplayZoomControls = false;
        settings.TextZoom = ZoomLevels[_zoomIndex];
        settings.UserAgentString = BuildUserAgent(androidWebView.Context, _isDesktopMode);

        var cookieManager = CookieManager.Instance;
        if (cookieManager != null)
        {
            cookieManager.SetAcceptCookie(true);
            cookieManager.SetAcceptThirdPartyCookies(androidWebView, true);
        }

        androidWebView.OverScrollMode = OverScrollMode.Never;
        androidWebView.VerticalScrollBarEnabled = false;
        androidWebView.HorizontalScrollBarEnabled = false;
        androidWebView.Focusable = true;
        androidWebView.FocusableInTouchMode = true;

        androidWebView.SetWebViewClient(new CustomWebViewClient(handler, OnWebViewRendererGone));

        var activity = Platform.CurrentActivity;
        if (activity != null)
        {
            _chromeClient = new FullScreenWebChromeClient(
                handler,
                activity,
                OnFullScreenChanged,
                OnPageProgressChanged);
            androidWebView.SetWebChromeClient(_chromeClient);
        }

        _androidWebViewConfigured = true;
        CheckWebViewVersion();
    }

    private void OnWebViewRendererGone(bool didCrash)
    {
        if (_isRecoveringCrash) return;
        _isRecoveringCrash = true;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                System.Diagnostics.Debug.WriteLine($"[MyTVCinema] WebView renderer yeniden başlatılıyor (didCrash={didCrash})");

                // Tam ekran video açıksa önce kapat
                if (_chromeClient?.IsFullScreen == true)
                    _chromeClient.ExitFullScreen();

                // Sonsuz çökme döngüsü koruması (20 sn içinde 3+ çökme olursa güvenli adrese dön)
                var now = DateTime.UtcNow;
                if ((now - _lastCrashUtc).TotalSeconds < 20)
                    _recentCrashCount++;
                else
                    _recentCrashCount = 1;
                _lastCrashUtc = now;

                if (_recentCrashCount >= 3)
                {
                    _pendingUrl = _targetUrl;
                    ShowToast("Sayfa motoru zorladı, ana sayfaya dönülüyor...");
                }
                else
                {
                    _pendingUrl = NormalizeUrl(_currentUrl) ?? _targetUrl;
                    ShowToast("Tarayıcı motoru yenilendi, sayfa tekrar yükleniyor...");
                }

                // Eski çökmüş WebView'i temizce ayır ve yok et
                var oldBrowser = _browser;
                AndroidWebView? oldNative = (oldBrowser.Handler as WebViewHandler)?.PlatformView;

                oldBrowser.Navigating -= TvBrowser_Navigating;
                oldBrowser.Navigated -= TvBrowser_Navigated;
                oldBrowser.HandlerChanged -= OnWebViewHandlerChanged;

                WebViewHost.Content = null;
                oldBrowser.Handler?.DisconnectHandler();

                if (oldNative != null)
                {
                    try
                    {
                        (oldNative.Parent as ViewGroup)?.RemoveView(oldNative);
                        oldNative.Destroy();
                    }
                    catch { }
                }

                // Sıfır, temiz bir WebView oluştur
                _androidWebViewConfigured = false;
                _chromeClient = null;
                _initialNavigationDone = false;

                var freshBrowser = new MauiWebView
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill
                };
                freshBrowser.Navigating += TvBrowser_Navigating;
                freshBrowser.Navigated += TvBrowser_Navigated;
                freshBrowser.HandlerChanged += OnWebViewHandlerChanged;

                _browser = freshBrowser;
                WebViewHost.Content = _browser;

                EnsureWebViewReadyAndNavigate();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MyTVCinema] Renderer kurtarma hatası: {ex.Message}");
            }
            finally
            {
                _isRecoveringCrash = false;
            }
        });
    }

    private string BuildUserAgent(Android.Content.Context? context, bool desktopMode)
    {
        string defaultUa = context != null
            ? (WebSettings.GetDefaultUserAgent(context) ?? string.Empty)
            : string.Empty;

        string chromeToken = "Chrome/126.0.0.0";
        int idx = defaultUa.IndexOf("Chrome/", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int end = defaultUa.IndexOf(' ', idx);
            chromeToken = end > idx ? defaultUa[idx..end] : defaultUa[idx..];
        }

        if (desktopMode)
        {
            return $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) {chromeToken} Safari/537.36";
        }

        return !string.IsNullOrWhiteSpace(defaultUa)
            ? defaultUa.Replace("; wv)", ")").Replace("; wv;", ";")
            : $"Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) {chromeToken} Mobile Safari/537.36";
    }

    private void CheckWebViewVersion()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;

        string? version = AndroidWebView.CurrentWebViewPackage?.VersionName;
        if (string.IsNullOrWhiteSpace(version)) return;

        _webViewVersionText = $"Chromium WebView v{version}";
        System.Diagnostics.Debug.WriteLine($"[MyTVCinema] {_webViewVersionText}");

        string majorPart = version.Split('.')[0];
        if (int.TryParse(majorPart, out int major) && major < 110)
        {
            _webViewVersionText += " (ESKİ - Güncelleyin)";
        }
    }

    private void ApplyUserAgent(bool desktopMode)
    {
        if (_browser.Handler is not WebViewHandler handler) return;
        handler.PlatformView.Settings.UserAgentString = BuildUserAgent(handler.PlatformView.Context, desktopMode);
        handler.PlatformView.Reload();
    }

    private void ApplyTextZoom()
    {
        if (_browser.Handler is not WebViewHandler handler) return;
        handler.PlatformView.Settings.TextZoom = ZoomLevels[_zoomIndex];
    }

    private void OnPageProgressChanged(int progress)
    {
        SetLoadingState(progress < 100, progress);
    }

    private void OnFullScreenChanged(bool isFullScreen)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            HudBar.IsVisible = !isFullScreen;
            PageProgressBar.IsVisible = false;
            if (isFullScreen)
            {
                MouseCursor.IsVisible = false;
            }
            else
            {
                ResetAutoHideTimer();
            }
        });
    }

    // --- GERİ TUŞU YÖNETİMİ ---

    private bool HandleAndroidBack()
    {
        if (_isSettingsOpen)
        {
            CloseSettings();
            return true;
        }

        if (_chromeClient?.IsFullScreen == true)
        {
            _chromeClient.ExitFullScreen();
            return true;
        }

        if (_browser.Handler is WebViewHandler handler && handler.PlatformView.CanGoBack())
        {
            handler.PlatformView.GoBack();
            return true;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastBackPressUtc).TotalSeconds > 2.5)
        {
            _lastBackPressUtc = now;
            ShowToast("Çıkmak için Geri tuşuna tekrar basın");
            return true;
        }

        return false;
    }

    // --- KUMANDA / KLAVYE YÖNETİMİ (BİREBİR KORUNDU) ---

    private bool HandleGlobalKey(KeyEvent e)
    {
        if (e.KeyCode is Keycode.Menu or Keycode.Settings or Keycode.Info or Keycode.Guide
            && e.Action == KeyEventActions.Up)
        {
            if (_isSettingsOpen) CloseSettings();
            else OpenSettings();
            return true;
        }

        if (_isSettingsOpen)
            return false;

        if (e.Action == KeyEventActions.Up && HandleMediaKey(e.KeyCode))
            return true;

        if (e.Action == KeyEventActions.Down)
        {
            if (e.KeyCode is Keycode.ChannelUp or Keycode.PageUp)
            {
                SmartScroll(-360, force: true);
                return true;
            }
            if (e.KeyCode is Keycode.ChannelDown or Keycode.PageDown)
            {
                SmartScroll(360, force: true);
                return true;
            }

            WakeOverlay();
        }

        if (e.KeyCode is Keycode.DpadCenter or Keycode.Enter or Keycode.NumpadEnter)
        {
            if (e.Action == KeyEventActions.Down)
            {
                if (e.RepeatCount >= 8 && !_longPressHandled)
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

        if (e.Action == KeyEventActions.Down)
        {
            double baseSpeed = SpeedLevels[_cursorSpeedLevel];
            double multiplier = e.RepeatCount switch
            {
                0 => 1.0,
                <= 3 => 1.4,
                <= 8 => 2.0,
                _ => 2.8
            };
            double step = baseSpeed * multiplier;

            switch (e.KeyCode)
            {
                case Keycode.DpadUp: MoveCursor(0, -step); return true;
                case Keycode.DpadDown: MoveCursor(0, step); return true;
                case Keycode.DpadLeft: MoveCursor(-step, 0); return true;
                case Keycode.DpadRight: MoveCursor(step, 0); return true;
            }
        }
        else if (e.Action == KeyEventActions.Up)
        {
            if (e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight)
                return true;
        }

        return false;
    }

    private bool HandleMediaKey(Keycode keyCode)
    {
        string? js = keyCode switch
        {
            Keycode.MediaPlayPause => "(() => { const v = document.querySelector('video'); if (v) { v.paused ? v.play() : v.pause(); } })()",
            Keycode.MediaPlay => "(() => { const v = document.querySelector('video'); if (v) v.play(); })()",
            Keycode.MediaPause => "(() => { const v = document.querySelector('video'); if (v) v.pause(); })()",
            Keycode.MediaFastForward => "(() => { const v = document.querySelector('video'); if (v) v.currentTime += 10; })()",
            Keycode.MediaRewind => "(() => { const v = document.querySelector('video'); if (v) v.currentTime = Math.max(0, v.currentTime - 10); })()",
            _ => null
        };

        if (js == null) return false;
        InjectJS(js);
        return true;
    }

    private void SimulateClickAtCursor()
    {
        var activity = Platform.CurrentActivity;
        if (activity == null) return;

        var density = DeviceDisplay.MainDisplayInfo.Density;
        float clickX = (float)((_cursorX + CursorSize / 2.0) * density);
        float clickY = (float)((_cursorY + CursorSize / 2.0) * density);

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                long downTime = SystemClock.UptimeMillis();
                using var downEvent = MotionEvent.Obtain(downTime, downTime, MotionEventActions.Down, clickX, clickY, 0);
                activity.DispatchTouchEvent(downEvent);

                await Task.Delay(35);

                long upTime = SystemClock.UptimeMillis();
                using var upEvent = MotionEvent.Obtain(downTime, upTime, MotionEventActions.Up, clickX, clickY, 0);
                activity.DispatchTouchEvent(upEvent);

                await MouseCursor.ScaleTo(0.72, 45);
                await MouseCursor.ScaleTo(1.0, 45);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SimulateClick error: {ex.Message}");
            }
        });
    }
#endif

    // --- SANAL FARE VE AKILLI KAYDIRMA (BİREBİR KORUNDU) ---

    private void MoveCursor(double dx, double dy)
    {
        if (_screenWidth <= 0 || _screenHeight <= 0) return;

        _cursorX = Math.Clamp(_cursorX + dx, 0, _screenWidth - CursorSize);
        _cursorY = Math.Clamp(_cursorY + dy, 0, _screenHeight - CursorSize);

        const double edgeThreshold = 28.0;
        if (_cursorY >= _screenHeight - CursorSize - edgeThreshold && dy > 0)
            SmartScroll(140);
        else if (_cursorY <= edgeThreshold && dy < 0)
            SmartScroll(-140);

        UpdateCursorUI();
    }

    private void SmartScroll(int deltaY, bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastScrollUtc).TotalMilliseconds < 70)
            return;

        _lastScrollUtc = now;

        double normX = Math.Clamp((_cursorX + CursorSize / 2.0) / Math.Max(1, _screenWidth), 0, 1);
        double normY = Math.Clamp((_cursorY + CursorSize / 2.0) / Math.Max(1, _screenHeight), 0, 1);

        string xStr = normX.ToString("F4", CultureInfo.InvariantCulture);
        string yStr = normY.ToString("F4", CultureInfo.InvariantCulture);

        string js = $@"
        (function() {{
            const dy = {deltaY};
            const canScroll = (el) => {{
                if (!el) return false;
                if (el.scrollHeight <= el.clientHeight + 2) return false;
                const style = window.getComputedStyle(el);
                const oy = style.overflowY;
                const isRoot = (el === document.scrollingElement || el === document.documentElement || el === document.body);
                if (!isRoot && oy !== 'auto' && oy !== 'scroll' && oy !== 'overlay') return false;
                return dy > 0
                    ? (el.scrollTop + el.clientHeight < el.scrollHeight - 2)
                    : (el.scrollTop > 2);
            }};

            const findUp = (node) => {{
                let cur = node;
                while (cur && cur !== document.documentElement) {{
                    if (canScroll(cur)) return cur;
                    cur = cur.parentElement;
                }}
                return null;
            }};

            const cx = Math.round({xStr} * window.innerWidth);
            const cy = Math.round({yStr} * window.innerHeight);
            let target = findUp(document.elementFromPoint(cx, cy));

            if (!target) {{
                target = findUp(document.elementFromPoint(window.innerWidth / 2, window.innerHeight / 2));
            }}

            if (!target && canScroll(document.scrollingElement)) {{
                window.scrollBy(0, dy);
                return;
            }}

            if (!target) {{
                let best = null;
                let bestDiff = 0;
                const nodes = document.querySelectorAll('main, section, article, div');
                for (let i = 0; i < nodes.length && i < 250; i++) {{
                    const el = nodes[i];
                    if (canScroll(el)) {{
                        const diff = el.scrollHeight - el.clientHeight;
                        if (diff > bestDiff && el.clientWidth > 150 && el.clientHeight > 150) {{
                            best = el;
                            bestDiff = diff;
                        }}
                    }}
                }}
                target = best;
            }}

            if (target) target.scrollTop += dy;
            else window.scrollBy(0, dy);
        }})();";

        InjectJS(js);
    }

    private void UpdateCursorUI()
    {
        if (MainThread.IsMainThread)
        {
            MouseCursor.TranslationX = _cursorX;
            MouseCursor.TranslationY = _cursorY;
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                MouseCursor.TranslationX = _cursorX;
                MouseCursor.TranslationY = _cursorY;
            });
        }
    }

    private void ToggleMouseMode()
    {
        _isMouseMode = !_isMouseMode;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            StatusLabel.Text = _isMouseMode
                ? "FARE MODU • Menü: Ayarlar • Ch +/-: Kaydır"
                : "D-PAD MODU • OK Uzun Bas: Fare";

            MouseCursor.IsVisible = _isMouseMode;
            ShowToast(_isMouseMode ? "Sanal Fare Açık" : "Doğal D-Pad Modu Açık");

            if (_isMouseMode && _screenWidth > 0)
            {
                _cursorX = (_screenWidth - CursorSize) / 2;
                _cursorY = (_screenHeight - CursorSize) / 2;
                UpdateCursorUI();
            }

            ResetAutoHideTimer();
        });
    }

    // --- OTOMATİK GİZLENEN HUD & İMLEÇ (BİREBİR KORUNDU) ---

    private void WakeOverlay()
    {
#if ANDROID
        bool isFullScreen = _chromeClient?.IsFullScreen == true;
#else
        bool isFullScreen = false;
#endif
        if (!_isSettingsOpen && !isFullScreen)
        {
            if (MainThread.IsMainThread)
            {
                if (!HudBar.IsVisible) HudBar.IsVisible = true;
                if (_isMouseMode && !MouseCursor.IsVisible) MouseCursor.IsVisible = true;
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    HudBar.IsVisible = true;
                    MouseCursor.IsVisible = _isMouseMode;
                });
            }
        }

        ResetAutoHideTimer();
    }

    private void ResetAutoHideTimer()
    {
        _hudTimerCts?.Cancel();
        _hudTimerCts = new CancellationTokenSource();
        var token = _hudTimerCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, token);
                if (token.IsCancellationRequested) return;

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_isSettingsOpen) return;
                    HudBar.IsVisible = false;
                    MouseCursor.IsVisible = false;
                });
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    // --- AYARLAR PANELİ ---

    private void OpenSettings_Clicked(object? sender, EventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        _isSettingsOpen = true;
        _hudTimerCts?.Cancel();

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _isInitializingSettings = true;
            UrlEntry.Text = _currentUrl;
            AdBlockSwitch.IsToggled = AdBlocker.IsEnabled;
            DesktopModeSwitch.IsToggled = _isDesktopMode;
            CursorSpeedBtn.Text = $"Hız: {SpeedNames[_cursorSpeedLevel]}";
            ZoomBtn.Text = $"Yazı: %{ZoomLevels[_zoomIndex]}";
            WebViewInfoLabel.Text = $"Motor: {_webViewVersionText}";
            _isInitializingSettings = false;

            RefreshBookmarksUI();

            MouseCursor.IsVisible = false;
            HudBar.IsVisible = false;
            SettingsOverlay.IsVisible = true;
            CloseSettingsBtn.Focus();
        });
    }

    private void CloseSettings_Clicked(object? sender, EventArgs e) => CloseSettings();

    private void CloseSettings()
    {
        _isSettingsOpen = false;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            SettingsOverlay.IsVisible = false;
            WakeOverlay();
#if ANDROID
            if (_browser.Handler is WebViewHandler handler)
                handler.PlatformView.RequestFocus();
#endif
        });
    }

    private void GoBack_Clicked(object? sender, EventArgs e)
    {
        CloseSettings();
#if ANDROID
        if (_browser.Handler is WebViewHandler handler && handler.PlatformView.CanGoBack())
            handler.PlatformView.GoBack();
        else
            ShowToast("Geri gidilecek sayfa yok");
#endif
    }

    private void GoForward_Clicked(object? sender, EventArgs e)
    {
        CloseSettings();
#if ANDROID
        if (_browser.Handler is WebViewHandler handler && handler.PlatformView.CanGoForward())
            handler.PlatformView.GoForward();
        else
            ShowToast("İleri gidilecek sayfa yok");
#endif
    }

    private void GoHome_Clicked(object? sender, EventArgs e)
    {
        CloseSettings();
        _currentUrl = _targetUrl;
        _pendingUrl = _targetUrl;
        _browser.Source = _targetUrl;
        ShowToast("Ana sayfaya dönülüyor...");
    }

    private void GoUrl_Clicked(object? sender, EventArgs e)
    {
        string? normalized = NormalizeUrl(UrlEntry.Text);
        if (normalized == null)
        {
            ShowToast("Geçersiz adres! Örn: https://google.com");
            return;
        }

        _targetUrl = normalized;
        _currentUrl = normalized;
        _pendingUrl = normalized;
        Preferences.Set(PrefSavedUrl, normalized);
        _browser.Source = normalized;

        CloseSettings();
        ShowToast("Yeni adres açılıyor...");
    }

    private void AdBlockSwitch_Toggled(object? sender, ToggledEventArgs e)
    {
        if (_isInitializingSettings) return;

        AdBlocker.IsEnabled = e.Value;
        ShowToast(e.Value ? "Reklam Engelleyici Açıldı" : "Reklam Engelleyici Kapatıldı");
        ReloadWebView();
    }

    private void DesktopModeSwitch_Toggled(object? sender, ToggledEventArgs e)
    {
        if (_isInitializingSettings) return;

        _isDesktopMode = e.Value;
        Preferences.Set(PrefDesktopMode, _isDesktopMode);
        ShowToast(_isDesktopMode ? "Masaüstü Görünümü Aktif" : "Mobil Görünüm Aktif");

#if ANDROID
        ApplyUserAgent(_isDesktopMode);
#endif
    }

    private void CycleCursorSpeed_Clicked(object? sender, EventArgs e)
    {
        _cursorSpeedLevel = (_cursorSpeedLevel + 1) % SpeedLevels.Length;
        Preferences.Set(PrefCursorSpeedLevel, _cursorSpeedLevel);
        CursorSpeedBtn.Text = $"Hız: {SpeedNames[_cursorSpeedLevel]}";
        ShowToast($"İmleç Hızı: {SpeedNames[_cursorSpeedLevel]}");
    }

    private void CycleZoom_Clicked(object? sender, EventArgs e)
    {
        _zoomIndex = (_zoomIndex + 1) % ZoomLevels.Length;
        Preferences.Set(PrefTextZoomIndex, _zoomIndex);
        ZoomBtn.Text = $"Yazı: %{ZoomLevels[_zoomIndex]}";
#if ANDROID
        ApplyTextZoom();
#endif
        ShowToast($"Sayfa Yakınlaştırma: %{ZoomLevels[_zoomIndex]}");
    }

    private void Reload_Clicked(object? sender, EventArgs e)
    {
        CloseSettings();
        ReloadWebView();
        ShowToast("Sayfa yenileniyor...");
    }

    private void ClearCache_Clicked(object? sender, EventArgs e)
    {
        AdBlocker.ClearCache();
#if ANDROID
        if (_browser.Handler is WebViewHandler handler)
        {
            handler.PlatformView.ClearCache(true);
            handler.PlatformView.ClearHistory();
        }
#endif
        ShowToast("Tarayıcı önbelleği temizlendi");
    }

    private void AddBookmark_Clicked(object? sender, EventArgs e)
    {
        string? url = NormalizeUrl(_currentUrl);
        if (url == null) return;

        if (!_bookmarks.Contains(url, StringComparer.OrdinalIgnoreCase))
        {
            _bookmarks.Insert(0, url);
            if (_bookmarks.Count > 8) _bookmarks.RemoveAt(_bookmarks.Count - 1);
            SaveBookmarks();
            RefreshBookmarksUI();
            ShowToast("Favorilere eklendi");
        }
        else
        {
            ShowToast("Bu site zaten favorilerde");
        }
    }

    private void LoadBookmarks()
    {
        try
        {
            string json = Preferences.Get(PrefBookmarks, "[]");
            _bookmarks = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
        }
        catch
        {
            _bookmarks = new List<string>();
        }
    }

    private void SaveBookmarks()
    {
        Preferences.Set(PrefBookmarks, JsonSerializer.Serialize(_bookmarks));
    }

    private void RefreshBookmarksUI()
    {
        BookmarksContainer.Children.Clear();

        if (_bookmarks.Count == 0)
        {
            BookmarksContainer.Children.Add(new Label
            {
                Text = "Henüz kayıtlı site yok. '★ Favori Ekle' ile ekleyebilirsiniz.",
                TextColor = Color.FromArgb("#71717A"),
                FontSize = 13
            });
            return;
        }

        foreach (string url in _bookmarks.ToList())
        {
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                ColumnSpacing = 8
            };

            var openBtn = new Button
            {
                Text = url,
                TextColor = Colors.White,
                BackgroundColor = Color.FromArgb("#27272A"),
                CornerRadius = 6,
                FontSize = 14,
                HeightRequest = 40,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            openBtn.Clicked += (_, _) =>
            {
                _targetUrl = url;
                _currentUrl = url;
                _pendingUrl = url;
                Preferences.Set(PrefSavedUrl, url);
                _browser.Source = url;
                CloseSettings();
            };

            var delBtn = new Button
            {
                Text = "Sil",
                TextColor = Colors.White,
                BackgroundColor = Color.FromArgb("#7F1D1D"),
                CornerRadius = 6,
                FontSize = 13,
                WidthRequest = 64,
                HeightRequest = 40
            };
            delBtn.Clicked += (_, _) =>
            {
                _bookmarks.Remove(url);
                SaveBookmarks();
                RefreshBookmarksUI();
            };

            row.Add(openBtn, 0, 0);
            row.Add(delBtn, 1, 0);
            BookmarksContainer.Children.Add(row);
        }
    }

    // --- YARDIMCI METOTLAR ---

    private void ReloadWebView()
    {
#if ANDROID
        if (_browser.Handler is WebViewHandler handler)
            handler.PlatformView.Reload();
        else
            _browser.Reload();
#else
        _browser.Reload();
#endif
    }

    private static string? NormalizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
               !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.AbsoluteUri
            : null;
    }

    private void SetLoadingState(bool isLoading, int progress)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PageProgressBar.IsVisible = isLoading && progress < 100;
            PageProgressBar.Progress = Math.Clamp(progress / 100.0, 0.05, 1.0);

            bool showSpinner = isLoading && progress < 40;
            LoadingSpinner.IsRunning = showSpinner;
            LoadingSpinner.IsVisible = showSpinner;
        });
    }

    private void ShowToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            ToastLabel.Text = message;
            ToastBorder.IsVisible = true;
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2200, token);
                if (!token.IsCancellationRequested)
                {
                    MainThread.BeginInvokeOnMainThread(() => ToastBorder.IsVisible = false);
                }
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    private void InjectJS(string script)
    {
        if (MainThread.IsMainThread)
            _ = _browser.EvaluateJavaScriptAsync(script);
        else
            MainThread.BeginInvokeOnMainThread(() => _ = _browser.EvaluateJavaScriptAsync(script));
    }

    // --- ANDROID ÖZEL WEBVIEW İSTEMCİLERİ ---

#if ANDROID
    private sealed class CustomWebViewClient : MauiWebViewClient
    {
        private readonly Action<bool> _onRendererGone;

        public CustomWebViewClient(WebViewHandler handler, Action<bool> onRendererGone)
            : base(handler)
        {
            _onRendererGone = onRendererGone;
        }

        // KRİTİK: Render süreci çöktüğünde (code 11 / OOM) uygulamanın kapanmasını engeller
        public override bool OnRenderProcessGone(AndroidWebView? view, RenderProcessGoneDetail? detail)
        {
            bool didCrash = true;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && detail != null)
            {
                didCrash = detail.DidCrash();
            }

            _onRendererGone(didCrash);
            return true;
        }

        public override bool ShouldOverrideUrlLoading(AndroidWebView? view, IWebResourceRequest? request)
        {
            string? url = request?.Url?.ToString();
            if (string.IsNullOrWhiteSpace(url))
                return true;

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (AdBlocker.IsEnabled && AdBlocker.IsAd(url))
                return true;

            return base.ShouldOverrideUrlLoading(view, request);
        }

        public override WebResourceResponse? ShouldInterceptRequest(AndroidWebView? view, IWebResourceRequest? request)
        {
            if (!AdBlocker.IsEnabled)
                return base.ShouldInterceptRequest(view, request);

            string? url = request?.Url?.ToString();
            if (AdBlocker.IsAd(url))
            {
                return new WebResourceResponse("text/plain", "utf-8", new MemoryStream());
            }

            return base.ShouldInterceptRequest(view, request);
        }
    }

    private sealed class FullScreenWebChromeClient : MauiWebChromeClient
    {
        private readonly Android.App.Activity _activity;
        private readonly Action<bool> _onFullScreenChanged;
        private readonly Action<int> _onProgressChanged;
        private Android.Views.View? _customView;
        private ICustomViewCallback? _customViewCallback;
        private AndroidBitmap? _emptyPoster;

        public bool IsFullScreen => _customView != null;

        public FullScreenWebChromeClient(
            IWebViewHandler handler,
            Android.App.Activity activity,
            Action<bool> onFullScreenChanged,
            Action<int> onProgressChanged) : base(handler)
        {
            _activity = activity;
            _onFullScreenChanged = onFullScreenChanged;
            _onProgressChanged = onProgressChanged;
        }

        public override AndroidBitmap? DefaultVideoPoster =>
            _emptyPoster ??= AndroidBitmap.CreateBitmap(1, 1, AndroidBitmap.Config.Argb8888!);

        public override void OnPermissionRequest(PermissionRequest? request)
        {
            if (request == null) return;

            var resources = request.GetResources();
            if (resources != null && resources.Contains(PermissionRequest.ResourceProtectedMediaId))
            {
                request.Grant(new[] { PermissionRequest.ResourceProtectedMediaId });
                return;
            }

            base.OnPermissionRequest(request);
        }

        public override void OnProgressChanged(AndroidWebView? view, int newProgress)
        {
            base.OnProgressChanged(view, newProgress);
            _onProgressChanged(newProgress);
        }

        public override void OnShowCustomView(Android.Views.View? view, ICustomViewCallback? callback)
        {
            if (_customView != null)
            {
                callback?.OnCustomViewHidden();
                return;
            }

            _customView = view;
            _customViewCallback = callback;

            var rootView = _activity.FindViewById<AndroidFrameLayout>(Android.Resource.Id.Content);
            rootView?.AddView(_customView, new AndroidFrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

            _activity.RequestedOrientation = ScreenOrientation.Landscape;
            if (_activity is MainActivity mainActivity)
                mainActivity.HideSystemBars();

            _onFullScreenChanged(true);
        }

        public override void OnHideCustomView()
        {
            if (_customView == null) return;

            var rootView = _activity.FindViewById<AndroidFrameLayout>(Android.Resource.Id.Content);
            rootView?.RemoveView(_customView);
            _customView = null;

            if (_activity is MainActivity mainActivity)
                mainActivity.HideSystemBars();

            _customViewCallback?.OnCustomViewHidden();
            _customViewCallback = null;

            _onFullScreenChanged(false);
        }

        public void ExitFullScreen() => OnHideCustomView();
    }
#endif
}