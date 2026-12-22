using System.Windows;
using System.Windows.Controls;
using Streamify.Util.Configuration;
using Streamify.Util.Core;
using Streamify.Util.SoundCloud;
using Streamify.Util.General;
using static Streamify.Util.General.Enums;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>SoundCloud inside Streamify. The player itself lives on between visits (see SoundCloudPlayer); this page only borrows it.</summary>
public partial class SoundCloudPage : Page
{
    public SoundCloudPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => Sync();
        Loaded += (_, _) => { SoundCloudPlayer.PlaceChanged += Sync; Sync(); };
        Unloaded += (_, _) => { SoundCloudPlayer.PlaceChanged -= Sync; SoundCloudPlayer.Release(Host); };
    }

    private void Sync()
    {
        if (!IsVisible) { SoundCloudPlayer.Release(Host); return; }
        bool chosen = Settings.Player == PlayerType.SoundCloud, popped = SoundCloudPlayer.IsPoppedOut;
        Away.Visibility = chosen && !popped ? Visibility.Collapsed : Visibility.Visible;
        AwayText.Text = popped ? "The player is in its own window." : "SoundCloud isn't your music source right now.";
        BtnAway.Content = popped ? "Bring it back" : "Use SoundCloud";
        BtnPopOut.Visibility = chosen && !popped ? Visibility.Visible : Visibility.Collapsed;
        if (chosen && !popped) SoundCloudPlayer.Borrow(Host);
    }

    private void BtnPopOut_Click(object sender, RoutedEventArgs e) => SoundCloudPlayer.PopOut();

    private async void BtnAway_Click(object sender, RoutedEventArgs e)
    {
        if (SoundCloudPlayer.IsPoppedOut) { SoundCloudPlayer.PopIn(); return; }
        PlayerType was = Settings.Player;
        Settings.Player = PlayerType.SoundCloud;
        await AppFetchService.ApplyPlayerSourceAsync(was, PlayerType.SoundCloud);
        Sync();
    }
}
