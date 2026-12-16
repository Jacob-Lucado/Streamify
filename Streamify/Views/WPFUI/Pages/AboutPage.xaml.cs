using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Newtonsoft.Json;
using Streamify.Util.General;
using Streamify.Util.Core;

namespace Streamify.Views.WPFUI.Pages;

public partial class AboutPage : Page
{
    public AboutPage() => InitializeComponent();

    private void AboutPage_OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadBrand();
        LoadThirdPartyLibraries();
        PlayIntro();
        StreamifyPremiumService.StatusChanged -= OnPremiumStatusChanged;
        StreamifyPremiumService.StatusChanged += OnPremiumStatusChanged;
        UpdatePremiumStatus();
    }

    private void AboutPage_OnUnloaded(object sender, RoutedEventArgs e)
    {
        StreamifyPremiumService.StatusChanged -= OnPremiumStatusChanged;
    }

    private void LoadBrand()
    {
        string version = string.IsNullOrWhiteSpace(GlobalObjects.AppVersion)
            ? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?"
            : GlobalObjects.AppVersion;
        TxtVersion.Text = App.IsBeta ? $"v{version}  ·  BETA" : $"v{version}  ·  steamvaluechecker.com/streamify";

        try
        {
            string iconPath = App.IsBeta
                ? "pack://application:,,,/Resources/streamifyBeta.ico"
                : "pack://application:,,,/Resources/streamify.ico";
            // An .ico holds several sizes and BitmapImage takes the first (tiny) one, which looked blurry when scaled up.
            // Pick the biggest frame instead.
            var decoder = BitmapDecoder.Create(new Uri(iconPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapFrame best = decoder.Frames[0];
            foreach (BitmapFrame f in decoder.Frames)
                if (f.PixelWidth > best.PixelWidth) best = f;
            ImgLogo.Source = best;
        }
        catch
        {
            // logo is decorative
        }
    }

    private void PlayIntro()
    {
        if (Resources["IntroStoryboard"] is Storyboard sb)
            sb.Begin(this);
    }

    private void LoadThirdPartyLibraries()
    {
        const string resourceName = "Streamify.Resources.thirdparty.json";
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream == null) return;

        using StreamReader reader = new(stream, Encoding.UTF8);
        string json = reader.ReadToEnd();

        ThirdPartyLibrary[] items = JsonConvert.DeserializeObject<ThirdPartyLibrary[]>(json);
        if (items == null) return;

        ThirdPartyItems.Items.Clear();
        foreach (ThirdPartyLibrary item in items)
            ThirdPartyItems.Items.Add(item);
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void BtnDiscord_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://discord.gg/uCqSXgwSCQ");

    private void BtnWebsite_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://steamvaluechecker.com");

    // Opens X straight to the follow prompt.
    private void BtnFollowX_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://x.com/intent/follow?screen_name=twit_user69");

    // A tip toward the project (paid through Square on the tip page), not Premium.
    private void BtnSupport_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://steamvaluechecker.com/streamify/support");

    private void OnPremiumStatusChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(UpdatePremiumStatus);
            return;
        }

        UpdatePremiumStatus();
    }

    private void UpdatePremiumStatus()
    {
        bool isPremium = StreamifyPremiumService.IsActive;

        if (TxtAppName != null)
            TxtAppName.Text = isPremium
                ? TryFindResource("window_main_title_premium") as string ?? "Streamify Premium"
                : "Streamify";


        if (TxtPremiumStatus == null)
            return;

        if (StreamifyPremiumService.Current == StreamifyPremiumState.InvalidToken)
        {
            TxtPremiumStatus.Text = TryFindResource("window_about_premium_invalid") as string
                ?? "Streamify token is invalid";
            TxtPremiumStatus.Visibility = Visibility.Visible;
            return;
        }

        TxtPremiumStatus.Text = "";
        TxtPremiumStatus.Visibility = Visibility.Collapsed;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }
}
