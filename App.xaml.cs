namespace MyTVCinema;

public partial class App : Application
{
    // Varsayılan Site
    //private const string DefaultUrl = "https://dizilla.to";
    //private const string DefaultUrl = "https://www.fullhdfilmizlesene.life";dizipal.im
    public const string DefaultUrl = "https://dizipal.im";
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        string targetUrl = Preferences.Get("SavedUrl", DefaultUrl);
        return new Window(new BrowserPage(targetUrl));
    }
}