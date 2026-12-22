using Microsoft.Win32;
using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>The soundboard's pads, and where their sound goes.</summary>
public partial class SoundboardPage : Page
{
    private sealed record Place(string Id, string Name);
    private static readonly (string Name, string Hex)[] Colors = [("Blue", "#3B82F6"), ("Purple", "#8B5CF6"), ("Pink", "#EC4899"), ("Red", "#EF4444"), ("Orange", "#F97316"), ("Green", "#22A559"), ("Teal", "#0D9488"), ("Gray", "#64748B")];
    private bool _filling;
    /// <summary>The group on screen. New sounds land in it. Empty is All.</summary>
    internal static string Tab { get => _tab ??= Session.Get("soundboard.tab"); private set { _tab = value; Session.Set("soundboard.tab", value); } }
    private static string _tab;
    private SoundPad _held; private Point _heldAt;

    public SoundboardPage()
    {
        InitializeComponent();
        Session.Keep(BoxFind, "soundboard.find");
        Loaded += (_, _) => { Soundboard.Changed += OnChanged; Fill(); Draw(); Focus(); };
        Unloaded += (_, _) => Soundboard.Changed -= OnChanged;
    }

    private void OnChanged() => Dispatcher.BeginInvoke(() => { Draw(); if (Soundboard.LastError.Length > 0) Note(Soundboard.LastError); });
    private void Note(string text) { TxtNote.Text = text; TxtNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

    private void Fill()
    {
        _filling = true;
        SoundboardFile d = Soundboard.Data;
        List<Place> places = Soundboard.Devices().Select(x => new Place(x.Id, x.Name)).ToList();
        CbDevice.ItemsSource = places.Prepend(new Place("", "The one Windows uses")).ToList(); CbAlso.ItemsSource = places.Prepend(new Place("", "Nowhere else")).ToList();
        CbDevice.SelectedItem = CbDevice.Items.OfType<Place>().FirstOrDefault(p => p.Id == d.Device) ?? CbDevice.Items[0];
        CbAlso.SelectedItem = CbAlso.Items.OfType<Place>().FirstOrDefault(p => p.Id == d.Also) ?? CbAlso.Items[0];
        TglQuiet.IsChecked = d.QuietMusic; TglEven.IsChecked = d.Even; TglChat.IsChecked = d.Chat; BoxCommand.Text = d.ChatCommand;
        CbWho.SelectedItem = CbWho.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == d.ChatWho) ?? CbWho.Items[0];
        CbEvery.SelectedItem = CbEvery.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == d.ChatEvery.ToString()) ?? CbEvery.Items[1];
        ShowChat();
        _filling = false;
    }

    private void Draw()
    {
        List<SoundPad> all = Soundboard.Data.Pads;
        List<string> groups = all.Select(p => p.Group ?? "").Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!groups.Contains(Tab, StringComparer.OrdinalIgnoreCase)) Tab = "";
        Tabs.Children.Clear();
        if (groups.Count > 0)
            foreach (string g in groups.Prepend(""))
            {
                Wpf.Ui.Controls.Button t = new() { Content = g.Length == 0 ? "All" : g, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 5, 12, 5), Appearance = g.Equals(Tab, StringComparison.OrdinalIgnoreCase) ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent };
                AutomationProperties.SetName(t, "Group " + (g.Length == 0 ? "All" : g));
                t.Click += (_, _) => { Tab = g; Draw(); };
                Tabs.Children.Add(t);
            }
        BoxFind.Visibility = all.Count > 8 ? Visibility.Visible : Visibility.Collapsed;
        string find = all.Count > 8 ? BoxFind.Text.Trim() : "";
        Pads.Children.Clear();
        foreach (SoundPad p in all.Where(p => (Tab.Length == 0 || string.Equals(p.Group, Tab, StringComparison.OrdinalIgnoreCase)) && p.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase))) Pads.Children.Add(Pad(p));
        PnlEmpty.Visibility = Soundboard.Data.Pads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button Pad(SoundPad p)
    {
        bool on = Soundboard.IsPlaying(p.Id);
        Color c; try { c = (Color)ColorConverter.ConvertFromString(p.Color); } catch { c = System.Windows.Media.Colors.SteelBlue; }
        StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = p.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxHeight = 40, TextTrimming = TextTrimming.CharacterEllipsis });
        string under = on ? (p.Loop ? "Playing on repeat" : "Playing") : string.Join("  ", new[] { p.Key.Length > 0 ? KeyWindow.Nice(p.Key) : "", p.Loop ? "Loops" : "" }.Where(x => x.Length > 0));
        if (under.Length > 0) text.Children.Add(new TextBlock { Text = under, FontSize = 11, Foreground = Brushes.White, Opacity = .85, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 3, 0, 0) });
        // its own simple look, so the color stays the pad's when the mouse is over it
        FrameworkElementFactory box = new(typeof(Border), "Box"); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(12)); box.SetValue(Border.PaddingProperty, new Thickness(10)); box.SetValue(Border.BorderThicknessProperty, new Thickness(3));
        box.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(on ? (byte)255 : (byte)200, c.R, c.G, c.B))); box.SetValue(Border.BorderBrushProperty, on ? Brushes.White : Brushes.Transparent);
        box.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        ControlTemplate look = new(typeof(Button)) { VisualTree = box };
        Trigger over = new() { Property = IsMouseOverProperty, Value = true }; over.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(c), "Box")); look.Triggers.Add(over);
        Trigger down = new() { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true }; down.Setters.Add(new Setter(OpacityProperty, .75)); look.Triggers.Add(down);
        Button b = new() { Width = 150, Height = 92, Margin = new Thickness(0, 0, 10, 10), Content = text, Template = look, Cursor = System.Windows.Input.Cursors.Hand };
        AutomationProperties.SetName(b, "Pad " + p.Name);
        b.Click += (_, _) => { Note(""); Soundboard.Toggle(p); };
        b.ContextMenu = Menu(p);
        // drag a pad onto another to put it there
        b.PreviewMouseLeftButtonDown += (_, e) => { _held = p; _heldAt = e.GetPosition(this); };
        b.PreviewMouseMove += (_, e) =>
        {
            if (_held != p || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            Vector moved = e.GetPosition(this) - _heldAt;
            if (Math.Abs(moved.X) < 8 && Math.Abs(moved.Y) < 8) return;
            _held = null; DragDrop.DoDragDrop(b, new DataObject(typeof(SoundPad), p), DragDropEffects.Move);
        };
        b.AllowDrop = true;
        b.DragOver += (_, e) => { if (!e.Data.GetDataPresent(typeof(SoundPad))) return; e.Effects = DragDropEffects.Move; e.Handled = true; };
        b.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(SoundPad)) is not SoundPad from) return;
            e.Handled = true;
            if (from == p) return;
            List<SoundPad> list = Soundboard.Data.Pads; int to = list.IndexOf(p);
            list.Remove(from); list.Insert(Math.Min(to, list.Count), from); Soundboard.Save();
        };
        return b;
    }

    private ContextMenu Menu(SoundPad p)
    {
        ContextMenu m = new();
        MenuItem Item(ItemsControl to, string text, Action go, bool? check = null)
        {
            MenuItem i = new() { Header = text, IsCheckable = check != null, IsChecked = check == true };
            if (go != null) i.Click += (_, _) => go();
            to.Items.Add(i); return i;
        }
        Item(m, "Rename", async () => { string n = (await AppDialog.PromptAsync("Rename", $"A new name for {p.Name}:"))?.Trim(); if (!string.IsNullOrEmpty(n)) { p.Name = n.Length > 40 ? n[..40] : n; Soundboard.Save(); } });
        Item(m, p.Key.Length > 0 ? $"Shortcut: {KeyWindow.Nice(p.Key)}" : "Set a shortcut", () =>
        {
            string combo = KeyWindow.Ask(p.Name);
            if (combo == null) return;
            foreach (SoundPad other in Soundboard.Data.Pads.Where(o => o != p && o.Key == combo && combo.Length > 0)) other.Key = "";
            p.Key = combo; Soundboard.Save(keys: true);
            Note(combo.Length == 0 ? "" : Hotkeys.IsActive(combo) ? $"{p.Name} plays on {KeyWindow.Nice(combo)}." : $"Another program is already using {KeyWindow.Nice(combo)}. Pick a different one.");
        });
        Item(m, "Trim", () => new TrimWindow(p) { Owner = Window.GetWindow(this) }.ShowDialog());
        MenuItem volume = Item(m, "Volume", null);
        foreach (int v in new[] { 100, 80, 60, 40, 20 }) Item(volume, $"{v}%", () => { p.Volume = v; Soundboard.Save(); }, p.Volume == v);
        MenuItem color = Item(m, "Color", null);
        foreach ((string name, string hex) in Colors) Item(color, name, () => { p.Color = hex; Soundboard.Save(); }, p.Color == hex);
        Item(m, "Use a different sound", () =>
        {
            string file = Pick(false).FirstOrDefault(); if (file == null) return;
            try { p.File = Soundboard.CopyIn(file); p.Start = p.End = 0; p.Gain = null; Soundboard.Save(); Note(""); } catch (Exception ex) { Note(ex.Message); }
        });
        MenuItem group = Item(m, "Group", null);
        foreach (string g in Soundboard.Data.Pads.Select(x => x.Group ?? "").Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g)) Item(group, g, () => { p.Group = g; Soundboard.Save(); }, string.Equals(p.Group, g, StringComparison.OrdinalIgnoreCase));
        Item(group, "New group", async () => { string n = (await AppDialog.PromptAsync("New group", "What should it be called?"))?.Trim(); if (!string.IsNullOrEmpty(n)) { p.Group = n.Length > 24 ? n[..24] : n; Soundboard.Save(); } });
        if (!string.IsNullOrEmpty(p.Group)) Item(group, "No group", () => { p.Group = ""; Soundboard.Save(); });
        Item(m, "Loop until stopped", () => { p.Loop = !p.Loop; Soundboard.Stop(p.Id); Soundboard.Save(); }, p.Loop);
        Item(m, "Chat can play it", () => { p.Chat = !p.Chat; Soundboard.Save(); }, p.Chat);
        m.Items.Add(new Separator());
        Item(m, "Remove", () => Soundboard.Remove(p));
        return m;
    }

    private static string[] Pick(bool many)
    {
        OpenFileDialog d = new() { Filter = "Sounds|" + string.Join(";", Soundboard.Types.Select(t => "*" + t)), Multiselect = many };
        return d.ShowDialog() == true ? d.FileNames : [];
    }

    private void AddFiles(IEnumerable<string> files)
    {
        List<string> wrong = []; int n = Soundboard.Data.Pads.Count;
        foreach (string f in files.Take(60))
        {
            try
            {
                Soundboard.Add(f, System.IO.Path.GetFileNameWithoutExtension(f), Colors[n++ % Colors.Length].Hex);
            }
            catch (Exception ex) { wrong.Add(ex.Message); }
        }
        Soundboard.Save();
        Note(string.Join(Environment.NewLine, wrong));
    }

    /// <summary>The next pad's color, so a new board isn't all one shade.</summary>
    internal static string NextColor => Colors[Soundboard.Data.Pads.Count % Colors.Length].Hex;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        ContextMenu m = new() { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, Action go) { MenuItem i = new() { Header = text }; i.Click += (_, _) => go(); m.Items.Add(i); }
        Item("Upload from this PC", () => AddFiles(Pick(true)));
        Item("Find sounds online, or paste a link", () => FindSoundsWindow.Open());
        Item("Record one", () => new RecordWindow { Owner = Window.GetWindow(this) }.ShowDialog());
        m.IsOpen = true;
    }

    // Ctrl+V takes copied files, or a link
    private void Page_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.V || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        try
        {
            if (Clipboard.ContainsFileDropList()) { AddFiles(Clipboard.GetFileDropList().Cast<string>().Where(System.IO.File.Exists).ToList()); e.Handled = true; }
            else if (Clipboard.ContainsText() && SoundFinder.IsLink(Clipboard.GetText())) { FindSoundsWindow.Open(Clipboard.GetText().Trim()); e.Handled = true; }
        }
        catch (Exception ex) { Logger.Warning(LogSource.Core, $"Paste on the soundboard: {ex.Message}"); }
    }
    private void StopAll_Click(object sender, RoutedEventArgs e) => Soundboard.Stop();
    private void Page_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void Page_Drop(object sender, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files.Where(System.IO.File.Exists).ToList()); else if (e.Data.GetData(DataFormats.UnicodeText) is string link && SoundFinder.IsLink(link)) FindSoundsWindow.Open(link.Trim()); }
    private void Quiet_Click(object sender, RoutedEventArgs e) { Soundboard.Data.QuietMusic = TglQuiet.IsChecked == true; Soundboard.Data.Even = TglEven.IsChecked == true; Soundboard.Save(); }
    private void Find_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Draw(); }

    private void ShowChat()
    {
        SoundboardFile d = Soundboard.Data;
        PnlChat.Visibility = TxtChat.Visibility = d.Chat ? Visibility.Visible : Visibility.Collapsed;
        TxtChat.Text = $"Viewers type {d.ChatCommand} and a pad's name, or {d.ChatCommand}s for the list. Mods and you don't have to wait.";
    }

    private void Chat_Changed(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        SoundboardFile d = Soundboard.Data;
        d.Chat = TglChat.IsChecked == true;
        string c = BoxCommand.Text.Trim().Split(' ')[0]; if (c.Length > 0 && c[0] != '!') c = "!" + c;
        d.ChatCommand = c.Length > 1 ? c : "!sound"; BoxCommand.Text = d.ChatCommand;
        d.ChatWho = (string)(CbWho.SelectedItem as ComboBoxItem)?.Tag ?? "everyone";
        if (int.TryParse((string)(CbEvery.SelectedItem as ComboBoxItem)?.Tag, out int every)) d.ChatEvery = every;
        ShowChat(); Soundboard.Save();
    }

    private void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        Soundboard.Data.Device = (CbDevice.SelectedItem as Place)?.Id ?? ""; Soundboard.Data.Also = (CbAlso.SelectedItem as Place)?.Id ?? "";
        Soundboard.Save();
    }
}
