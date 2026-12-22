using Streamify.Util.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Streamify.Views.WPFUI.Pages;

/// <summary>The songs kept with the heart button: search them, queue them again or open them.</summary>
public partial class FavoritesPage : Page
{
    public FavoritesPage()
    {
        InitializeComponent();
        Session.Keep(Box, "favorites.find");
        Loaded += (_, _) => { Favorites.Changed += Fill; BtnShuffle.IsEnabled = QueueAdd.Supported; Fill(); };
        Unloaded += (_, _) => Favorites.Changed -= Fill;
    }

    private List<SavedSong> Shown()
    {
        string[] words = Box.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Favorites.All.Where(s => words.All(w => s.Text.Contains(w, StringComparison.OrdinalIgnoreCase) || s.Source.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void Fill()
    {
        List<SavedSong> show = Shown(); int all = Favorites.All.Count;
        List.ItemsSource = show;
        TxtCount.Text = all == 0 ? "Songs you want to keep, from any source." : all == 1 ? "1 song you kept." : $"{all} songs you kept, newest first.";
        PnlEmpty.Visibility = show.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtEmpty.Text = all == 0 ? "Nothing here yet. Press the heart on Home or in the mini player while a song you like is on." : "None of your favorites match that.";
    }

    private void Note(string text) { TxtNote.Text = text; TxtNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

    private void Box_TextChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Fill(); }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Util.General.GlobalObjects.CurrentSong?.Title)) { Note("Nothing's playing right now."); return; }
        if (Favorites.HasCurrent) Note("That one's already in your favorites."); else { Favorites.ToggleCurrent(); Note(""); }
    }

    private async void Queue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedSong s } b) return;
        b.IsEnabled = false;
        try { Note(await QueueAdd.AddAsync(s)); } finally { b.IsEnabled = true; }
    }

    private async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        BtnShuffle.IsEnabled = false;
        try
        {
            List<SavedSong> pick = Shown().Where(QueueAdd.CanAdd).OrderBy(_ => Random.Shared.Next()).Take(5).ToList();
            if (pick.Count == 0) { Note(Shown().Count == 0 ? "Keep a few songs first." : "None of these can play on SoundCloud. Keep some SoundCloud songs first."); return; }
            List<string> said = [];
            foreach (SavedSong s in pick) { Note($"Adding {s.Title}…"); said.Add(await QueueAdd.AddAsync(s)); }
            // one line when they all say the same, otherwise every answer
            Note(said.Distinct().Count() == 1 ? said[0] : string.Join(Environment.NewLine, said));
        }
        finally { BtnShuffle.IsEnabled = true; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedSong s }) return;
        // api.soundcloud.com is an address for apps, not a page
        string url = s.Url.Contains("api.soundcloud.com", StringComparison.OrdinalIgnoreCase) ? "https://soundcloud.com/search?q=" + Uri.EscapeDataString(s.Text)
            : s.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? s.Url : "https://www.google.com/search?q=" + Uri.EscapeDataString(s.Text);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { Note("Your browser didn't open."); }
    }

    private void Remove_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: SavedSong s }) Favorites.Remove(s.Title, s.Artist); }
}
