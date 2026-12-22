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
        Util.Core.MusicPage.Changed += DrawPage; DrawPage();
        BoxAdd.PlaceholderText = Util.Core.QueueAdd.Hint;
        BoxAdd.IsEnabled = BtnAdd.IsEnabled = Util.Core.QueueAdd.Supported;
    }

    private void QueuePage_Unloaded(object sender, RoutedEventArgs e)
    {
        QueueWindow.DetachedChanged -= OnDetachedChanged;
        Util.Core.Approvals.Waiting.CollectionChanged -= OnWaiting;
        Util.Core.Approvals.Said -= OnApproveSaid;
        Util.Core.MusicPage.Changed -= DrawPage;
    }

    private void DrawPage() => BtnPage.Content = Util.Core.MusicPage.On switch { true => "Viewers' page: on", false => "Viewers' page: off", _ => "Viewers' page" };

    private void Page_Click(object sender, RoutedEventArgs e)
    {
        ContextMenu menu = new() { PlacementTarget = BtnPage, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, Wpf.Ui.Controls.SymbolRegular icon, Action go) { MenuItem i = new() { Header = text, Icon = new Wpf.Ui.Controls.SymbolIcon(icon) }; i.Click += (_, _) => go(); menu.Items.Add(i); }
        bool? on = Util.Core.MusicPage.On; string link = Util.Core.MusicPage.Link;
        if (on == null) Item("Sign in to get your page", Wpf.Ui.Controls.SymbolRegular.Person24, () => { if (Window.GetWindow(this) is ShellWindow shell) StudioPage.OpenAt(shell, "/streamify"); });
        else
        {
            Item(on == true ? "Turn the page off" : "Turn the page on", on == true ? Wpf.Ui.Controls.SymbolRegular.Stop24 : Wpf.Ui.Controls.SymbolRegular.Play24, async () => Say(!await Util.Core.MusicPage.OpenAsync(on != true) ? "Couldn't reach the site. Try again in a moment." : on == true ? "The page is off. Viewers can't send songs from it." : "The page is on. Share the link, or put its code on your stream."));
            if (link.Length > 0) { Item("Copy the link", Wpf.Ui.Controls.SymbolRegular.Copy24, () => { try { Clipboard.SetDataObject(link); Say("Copied."); } catch (System.Runtime.InteropServices.COMException) { Say("Windows is using the clipboard. Try again."); } }); Item("See it like a viewer", Wpf.Ui.Controls.SymbolRegular.Open24, () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })); }
            Item("Put its code on my stream", Wpf.Ui.Controls.SymbolRegular.QrCode24, () => { if (Window.GetWindow(this) is ShellWindow shell) StudioPage.OpenAt(shell, "/overlays?show=scan"); });
        }
        menu.IsOpen = true;
        void Say(string text) { TxtAdd.Text = text; TxtAdd.Visibility = Visibility.Visible; }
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

    // ----- dragging songs to another spot -----
    private Point _from; private Models.RequestObject _drag;
    private static Models.RequestObject SongAt(object source) { DependencyObject d = source as DependencyObject; while (d != null && d is not System.Windows.Controls.ListBoxItem) { if (d is System.Windows.Controls.Primitives.ButtonBase) return null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); } return (d as FrameworkElement)?.DataContext as Models.RequestObject; }
    private void Queue_Down(object sender, MouseButtonEventArgs e) { _from = e.GetPosition(this); _drag = SongAt(e.OriginalSource); }
    private void Queue_Move(object sender, MouseEventArgs e)
    {
        if (_drag == null || e.LeftButton != MouseButtonState.Pressed) return; Vector v = e.GetPosition(this) - _from; if (Math.Abs(v.X) < 8 && Math.Abs(v.Y) < 8) return;
        Models.RequestObject r = _drag; _drag = null; if (!Util.Core.QueueRules.CanMove(r)) { TxtAdd.Text = "That one can't be moved. Spotify keeps its own queue in order."; TxtAdd.Visibility = Visibility.Visible; return; }
        try { DragDrop.DoDragDrop(QueueListBox, r, DragDropEffects.Move); } catch (Exception ex) { Logger.Debug(LogSource.Core, $"Dragging a song: {ex.Message}"); }
    }
    private void Queue_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetData(typeof(Models.RequestObject)) is Models.RequestObject r && SongAt(e.OriginalSource) is { } to && to != r; e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
        double y = e.GetPosition(QueueScrollViewer).Y; if (y < 40) QueueScrollViewer.ScrollToVerticalOffset(QueueScrollViewer.VerticalOffset - 14); else if (y > QueueScrollViewer.ActualHeight - 40) QueueScrollViewer.ScrollToVerticalOffset(QueueScrollViewer.VerticalOffset + 14);
    }
    private async void Queue_Drop(object sender, DragEventArgs e) { e.Handled = true; if (e.Data.GetData(typeof(Models.RequestObject)) is Models.RequestObject r && SongAt(e.OriginalSource) is { } to) await Util.Core.QueueRules.MoveAsync(r, to); }
    private void Queue_Menu(object sender, MouseButtonEventArgs e)
    {
        if (SongAt(e.OriginalSource) is not { } r || !Util.Core.QueueRules.CanMove(r)) return; System.Windows.Controls.ContextMenu m = new();
        void Item(string t, Func<System.Threading.Tasks.Task> go) { System.Windows.Controls.MenuItem i = new() { Header = t }; i.Click += async (_, _) => await go(); m.Items.Add(i); }
        Item("Play next", () => Util.Core.QueueRules.MoveFirstAsync(r)); Item("Move up", () => Util.Core.QueueRules.MoveByAsync(r, -1)); Item("Move down", () => Util.Core.QueueRules.MoveByAsync(r, 1)); m.IsOpen = true; e.Handled = true;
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
