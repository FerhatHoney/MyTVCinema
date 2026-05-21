namespace MyTVCinema;

public partial class App : Application
{
    // Varsayılan Site
    //private const string DefaultUrl = "https://dizilla.to";
    //private const string DefaultUrl = "https://www.fullhdfilmizlesene.life";dizipal.im
    private const string DefaultUrl = "https://dizipal.im";

    public App()
    {
        InitializeComponent();

        // Hafızada kayıtlı URL var mı? Varsa onu al, yoksa varsayılanı kullan.
        string targetUrl = Preferences.Get("SavedUrl", DefaultUrl);

        // O URL ile sayfayı aç
        MainPage = new BrowserPage(targetUrl);

        //MainPage = new BrowserPage("https://dizilla.to");
        //MainPage = new BrowserPage("https://www.fullhdfilmizlesene.tv/film");
    }
}