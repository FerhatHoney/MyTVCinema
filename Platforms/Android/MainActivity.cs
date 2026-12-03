using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Activity;
using AndroidX.Core.View;

namespace MyTVCinema;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    Exported = true,
    Icon = "@drawable/appicon2",
    Banner = "@drawable/appicon2",
    LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Landscape,
    HardwareAccelerated = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation |
                           ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density |
                           ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden |
                           ConfigChanges.Navigation)]
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[] { Intent.CategoryLeanbackLauncher, Intent.CategoryDefault })]
public class MainActivity : MauiAppCompatActivity
{
    public static event Func<KeyEvent, bool>? OnDispatchKeyEvent;
    public static event Func<bool>? OnBackKey;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        HideSystemBars();

        OnBackPressedDispatcher.AddCallback(this, new TvBackCallback(this));
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
            HideSystemBars();
    }

    public void HideSystemBars()
    {
        if (Window == null) return;

        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.Hide(WindowInsetsCompat.Type.SystemBars());
            controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        }
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null && e.KeyCode != Keycode.Back && OnDispatchKeyEvent != null)
        {
            if (OnDispatchKeyEvent.Invoke(e))
                return true;
        }
        return base.DispatchKeyEvent(e);
    }

    private sealed class TvBackCallback : OnBackPressedCallback
    {
        private readonly MainActivity _activity;

        public TvBackCallback(MainActivity activity) : base(true)
        {
            _activity = activity;
        }

        public override void HandleOnBackPressed()
        {
            if (OnBackKey != null && OnBackKey.Invoke())
                return;

            Enabled = false;
            _activity.OnBackPressedDispatcher.OnBackPressed();
            Enabled = true;
        }
    }
}