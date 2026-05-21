using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace MyTVCinema;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Landscape,
    HardwareAccelerated = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { Intent.CategoryLeanbackLauncher })]
public class MainActivity : MauiAppCompatActivity
{
    public static event Func<KeyEvent, bool>? OnDispatchKeyEvent;
    public static event Func<bool>? OnBackKey;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        Window?.AddFlags(WindowManagerFlags.HardwareAccelerated);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            Window?.SetDecorFitsSystemWindows(false);
            var c = Window.InsetsController;
            if (c != null)
            {
                c.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                c.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else
        {
#pragma warning disable CS0618
            Window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
                SystemUiFlags.Fullscreen |
                SystemUiFlags.HideNavigation |
                SystemUiFlags.ImmersiveSticky |
                SystemUiFlags.LayoutStable |
                SystemUiFlags.LayoutHideNavigation |
                SystemUiFlags.LayoutFullscreen);
#pragma warning restore CS0618
        }
    }

    // Tuşları Yakala
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        // Geri tuşu hariç diğerlerini sayfaya sor
        if (e != null && e.KeyCode != Keycode.Back && OnDispatchKeyEvent != null)
        {
            if (OnDispatchKeyEvent.Invoke(e)) return true;
        }
        return base.DispatchKeyEvent(e);
    }

    // Geri Tuşunu Yakala
    public override void OnBackPressed()
    {
        // Sayfa "Ben geri gidebilirim" derse çıkma
        if (OnBackKey != null && OnBackKey.Invoke()) return;

        base.OnBackPressed();
    }
}