using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.Views.WPFUI.ViewModels;

namespace Streamify.Views.WPFUI.Pages;

public partial class QueuePage : Page
{
    private QueueWindowViewModel _viewModel;
    private bool _syncingAlwaysOnTop;

    public QueuePage()
    {
        InitializeComponent();
        Util.Core.Session.Keep(BoxAdd, "queue.add");
        _viewModel = new QueueWindowViewModel();
        DataContext = _viewModel;
        Loaded += QueuePage_Loaded;
        Unloaded += QueuePage_Unloaded;
    }

    private bool IsFloatingHost => Window.GetWindow(this) is QueueWindow;

    private void QueueScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        e.Handled = true;
        var scrollViewer = (ScrollViewer)sender;
        const double scrollAmount = 24; // pixels per wheel notch
        double newOffset = scrollViewer.VerticalOffset - (Math.Sign(e.Delta) * scrollAmount);
        newOffset = Math.Max(0, Math.Min(newOffset, scrollViewer.ScrollableHeight));
        scrollViewer.ScrollToVerticalOffset(newOffset);
    }

    private void QueuePage_Loaded(object sender, RoutedEventArgs e)
    {
        QueueWindow.DetachedChanged += OnDetachedChanged;
        ApplyHostLayout();
        UpdateDetachedUi();
        GlobalObjects.QueueUpdateQueueWindow();
        _viewModel.RefreshPlayPauseState();
        TglApprove.IsChecked = Util.Core.MusicTools.Current.ApproveFirst; ChkTrust.IsChecked = Util.Core.MusicTools.Current.ApproveTrustMods;
        ListWaiting.ItemsSource = Util.Core.Approvals.Waiting;
        Util.Core.Approvals.Waiting.CollectionChanged += OnWaiting; OnWaiting(null, null);
        Util.Core.Approvals.Said += OnApproveSaid; OnApproveSaid("");
        BoxAdd.PlaceholderText = Util.Core.QueueAdd.Hint;
        BoxAdd.IsEnabled = BtnAdd.IsEnabled = Util.Core.QueueAdd.Supported;
    }

    private void QueuePage_Unloaded(object sender, RoutedEventArgs e)
    {
        QueueWindow.DetachedChanged -= OnDetachedChanged;
        Util.Core.Approvals.Waiting.CollectionChanged -= OnWaiting;
        Util.Core.Approvals.Said -= OnApproveSaid;
    }

    private void OnDetachedChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(UpdateDetachedUi);
            return;
        }

        UpdateDetachedUi();
    }

    private void ApplyHostLayout()
    {
        bool floating = IsFloatingHost;
        if (RootGrid != null)
            RootGrid.Margin = floating ? new Thickness(8) : new Thickness(24);
        if (HeaderGrid != null)
            HeaderGrid.Margin = floating ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 0, 16);
        if (TxtQueueTitle != null)
            TxtQueueTitle.Visibility = floating ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateDetachedUi()
    {
        bool floating = IsFloatingHost;
        bool detached = !floating && (QueueWindow.IsOpen || GlobalObjects.DetachQueue);

        if (NowPlayingBorder != null)
            NowPlayingBorder.Visibility = detached ? Visibility.Collapsed : Visibility.Visible;
        if (QueueScrollViewer != null)
            QueueScrollViewer.Visibility = detached ? Visibility.Collapsed : Visibility.Visible;
        if (CardDetached != null)
            CardDetached.Visibility = detached ? Visibility.Visible : Visibility.Collapsed;
        if (BtnDetachQueue != null)
            BtnDetachQueue.Visibility = (detached || floating) ? Visibility.Collapsed : Visibility.Visible;

        if (TglAlwaysOnTop != null)
        {
            TglAlwaysOnTop.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
            if (floating)
            {
                _syncingAlwaysOnTop = true;
                TglAlwaysOnTop.IsChecked = Settings.QueueWindowAlwaysOnTop;
                _syncingAlwaysOnTop = false;
            }
        }
    }

    private void TglAlwaysOnTop_OnToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingAlwaysOnTop || !IsLoaded || !IsFloatingHost)
            return;

        bool on = TglAlwaysOnTop.IsChecked == true;
        Settings.QueueWindowAlwaysOnTop = on;
        if (Window.GetWindow(this) is QueueWindow queueWindow)
            queueWindow.Topmost = on;
    }

    private void Find_Click(object sender, RoutedEventArgs e) => FindSongWindow.Open(BoxAdd.Text.Contains("://") ? "" : BoxAdd.Text.Trim());
    private void Rules_Click(object sender, RoutedEventArgs e) => new QueueRulesWindow { Owner = Window.GetWindow(this) }.ShowDialog();

    private void Sources_Click(object sender, RoutedEventArgs e)
    {
        new SourcesWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        BoxAdd.PlaceholderText = Util.Core.QueueAdd.Hint; BoxAdd.IsEnabled = BtnAdd.IsEnabled = Util.Core.QueueAdd.Supported;
    }

    // ----- requests waiting for a yes -----
    private void OnWaiting(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        int n = Util.Core.Approvals.Waiting.Count;
        PnlWaiting.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        TxtWaiting.Text = n == 1 ? "1 request is waiting for you" : $"{n} requests are waiting for you";
        ChkTrust.Visibility = Util.Core.MusicTools.Current.ApproveFirst ? Visibility.Visible : Visibility.Collapsed;
    }

    // Twitch only lets an app return points for rewards that app made
    private void OnApproveSaid(string text)
    {
        if (string.IsNullOrEmpty(text) && Util.Core.MusicTools.Current.ApproveFirst)
            text = "Declining gives channel points back when the reward was made in Streamify (Settings, Channel point rewards). Twitch doesn't let apps return points for other rewards, or Bits.";
        TxtApproveNote.Text = text; TxtApproveNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Approve_Toggled(object sender, RoutedEventArgs e)
    {
        Util.Core.MusicTools.Current.ApproveFirst = TglApprove.IsChecked == true; Util.Core.MusicTools.Current.ApproveTrustMods = ChkTrust.IsChecked == true;
        Util.Core.MusicTools.Save(); OnWaiting(null, null); OnApproveSaid("");
    }

    private void Approve_Click(object sender, RoutedEventArgs e) => _ = Util.Core.Approvals.ApproveAsync((sender as FrameworkElement)?.Tag as Util.Core.WaitingRequest);
    private void Decline_Click(object sender, RoutedEventArgs e) => _ = Util.Core.Approvals.DeclineAsync((sender as FrameworkElement)?.Tag as Util.Core.WaitingRequest);
    private void ApproveAll_Click(object sender, RoutedEventArgs e) => _ = Util.Core.Approvals.ApproveAllAsync();
    private void DeclineAll_Click(object sender, RoutedEventArgs e) => _ = Util.Core.Approvals.DeclineAllAsync();

    private void BoxAdd_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && BtnAdd.IsEnabled) BtnAdd_Click(sender, e); }

    private async void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        string text = BoxAdd.Text.Trim();
        if (text.Length == 0) return;
        BtnAdd.IsEnabled = false; TxtAdd.Text = "Looking for it…"; TxtAdd.Visibility = Visibility.Visible;
        int before = GlobalObjects.ReqList.Count;
        try { TxtAdd.Text = await Util.Core.QueueAdd.AddAsync(text); }
        finally { BtnAdd.IsEnabled = Util.Core.QueueAdd.Supported; }
        if (GlobalObjects.ReqList.Count > before) BoxAdd.Text = ""; // keep what they typed when it didn't work
    }

    private void BtnDetachQueue_Click(object sender, RoutedEventArgs e)
    {
        QueueWindow.ShowOrActivate();
    }

    private void BtnShowQueueWindow_Click(object sender, RoutedEventArgs e)
    {
        QueueWindow.ShowOrActivate();
    }
}
