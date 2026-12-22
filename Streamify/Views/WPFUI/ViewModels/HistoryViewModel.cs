using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Streamify.Util.Configuration;
using Streamify.Util.General;
using Streamify.ViewModels;
using Streamify.Views;

namespace Streamify.Views.WPFUI.ViewModels;

public sealed class HistoryDateItem
{
    public string DateKey { get; init; }
    public DateTime Date { get; init; }
    public string YearLabel { get; init; }
    public string MonthLabel { get; init; }
    public string Day { get; init; }
    public string Month { get; init; }
    public string Weekday { get; init; }
    public int SongCount { get; init; }
    public string CountLabel => SongCount == 1 ? "1 song" : $"{SongCount} songs";
}

public sealed class HistorySongItem
{
    public string Time { get; init; }
    public string Title { get; init; }
    public string Artist { get; init; }
    public string FullName { get; init; }
    public string Url { get; init; }
    public string DateKey { get; init; }
    /// <summary>False for a line in the top lists, which stands for many plays.</summary>
    public bool IsPlay => DateKey != null;
    public bool IsSong { get; init; } = true;
    public long UnixTimeStamp { get; init; }
    public Song Source { get; init; }
}

public sealed class HistoryViewModel : INotifyPropertyChanged
{
    private readonly Dictionary<DateTime, HistoryDateItem> _byDate = new();
    private HistoryDateItem _selectedDate;
    private HistorySongItem _selectedSong;
    private DateTime? _calendarSelectedDate;
    private DateTime _displayDate = DateTime.Today;
    private DateTime? _displayDateStart;
    private DateTime? _displayDateEnd;
    private bool _saveHistory;
    private string _statusMessage = "";
    private bool _hasDates;

    public HistoryViewModel()
    {
        HistoryPath = HistoryStore.FilePath;
        Songs = new ObservableCollection<HistorySongItem>();

        RefreshCommand = new RelayCommand(Refresh);
        DeleteDateCommand = new RelayCommand(DeleteSelectedDate, () => SelectedDate != null);
        DeleteSongCommand = new RelayCommand(DeleteSelectedSong, () => SelectedSong?.IsPlay == true);
    }

    public string HistoryPath { get; }
    public ObservableCollection<HistorySongItem> Songs { get; }

    public bool HasDates
    {
        get => _hasDates;
        private set
        {
            if (_hasDates == value) return;
            _hasDates = value;
            OnPropertyChanged();
        }
    }

    public bool HasSongs => Songs.Count > 0;
    public bool HasNoSongs => (SelectedDate != null || _view != "day" || _search.Length > 0) && Songs.Count == 0;

    public string SelectedDateTitle => SelectedDate == null
        ? (Application.Current?.TryFindResource("window_history_select_day") as string ?? "Select a day")
        : SelectedDate.Date.ToString("D", CultureInfo.CurrentCulture);

    public DateTime DisplayDate
    {
        get => _displayDate;
        set
        {
            DateTime normalized = value.Date;
            if (_displayDate == normalized) return;
            bool monthChanged = _displayDate.Year != normalized.Year || _displayDate.Month != normalized.Month;
            _displayDate = normalized;
            OnPropertyChanged();
            if (monthChanged)
                DisplayMonthChanged?.Invoke(normalized);
        }
    }

    public DateTime? DisplayDateStart
    {
        get => _displayDateStart;
        private set
        {
            if (_displayDateStart == value) return;
            _displayDateStart = value;
            OnPropertyChanged();
        }
    }

    public DateTime? DisplayDateEnd
    {
        get => _displayDateEnd;
        private set
        {
            if (_displayDateEnd == value) return;
            _displayDateEnd = value;
            OnPropertyChanged();
        }
    }

    public DateTime? CalendarSelectedDate
    {
        get => _calendarSelectedDate;
        set
        {
            DateTime? normalized = value?.Date;
            if (_calendarSelectedDate == normalized) return;

            if (normalized is DateTime dt && !_byDate.ContainsKey(dt))
            {
                // Ignore clicks on days without history (blackouts should already prevent this).
                OnPropertyChanged();
                return;
            }

            _calendarSelectedDate = normalized;
            OnPropertyChanged();
            SelectedDate = normalized is DateTime selected && _byDate.TryGetValue(selected, out HistoryDateItem item)
                ? item
                : null;
        }
    }

    public HistoryDateItem SelectedDate
    {
        get => _selectedDate;
        private set
        {
            if (ReferenceEquals(_selectedDate, value)) return;
            _selectedDate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedDateTitle));
            OnPropertyChanged(nameof(HasNoSongs));
            CommandManager.InvalidateRequerySuggested();
            LoadSongsForSelectedDate();
        }
    }

    public HistorySongItem SelectedSong
    {
        get => _selectedSong;
        set
        {
            if (ReferenceEquals(_selectedSong, value)) return;
            _selectedSong = value;
            OnPropertyChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool SaveHistory
    {
        get => _saveHistory;
        set
        {
            if (_saveHistory == value) return;
            _saveHistory = value;
            Settings.SaveHistory = value;
            OnPropertyChanged();
            StatusMessage = value
                ? (Application.Current?.TryFindResource("window_history_saving_on") as string ?? "Saving history locally")
                : (Application.Current?.TryFindResource("window_history_saving_off") as string ?? "Local history saving is off");
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value ?? ""; OnPropertyChanged(); }
    }

    public ICommand RefreshCommand { get; }
    public ICommand DeleteDateCommand { get; }
    public ICommand DeleteSongCommand { get; }

    public event Action DatesLoaded;
    public event Action<DateTime> DisplayMonthChanged;

    public bool HasHistoryOn(DateTime date) => _byDate.ContainsKey(date.Date);

    public bool TryGetSongCount(DateTime date, out int count)
    {
        if (_byDate.TryGetValue(date.Date, out HistoryDateItem item))
        {
            count = item.SongCount;
            return true;
        }

        count = 0;
        return false;
    }

    public void LoadFromFile()
    {
        Application.Current?.Dispatcher.Invoke(() => LoadFile());
    }

    public void LoadFile()
    {
        try
        {
            HistoryStore.EnsureReady();

            string keepKey = _selectedDate?.DateKey;
            _byDate.Clear();
            Songs.Clear();
            _selectedDate = null; // so the list is filled again even when the same day comes back

            HistoryDateItem firstDay = null;
            HistoryDateItem restore = null;
            DateTime? min = null;
            DateTime? max = null;

            foreach ((string key, DateTime dt, int count) in HistoryStore.GetDateSummaries())
            {
                DateTime date = dt.Date;
                var item = new HistoryDateItem
                {
                    DateKey = key,
                    Date = date,
                    YearLabel = date.Year.ToString(CultureInfo.InvariantCulture),
                    MonthLabel = date.ToString("MMMM", CultureInfo.CurrentCulture),
                    Day = date.Day.ToString("00"),
                    Month = date.ToString("MMM", CultureInfo.CurrentCulture),
                    Weekday = date.ToString("ddd", CultureInfo.CurrentCulture),
                    SongCount = count
                };

                _byDate[date] = item;
                firstDay ??= item;
                if (keepKey != null && key == keepKey)
                    restore = item;

                if (min == null || date < min) min = date;
                if (max == null || date > max) max = date;
            }

            HasDates = _byDate.Count > 0;

            DateTime today = DateTime.Today;
            if (HasDates && min is DateTime earliest && max is DateTime latest)
            {
                // Show full months: leading/trailing empty days stay visible but blacked out.
                DisplayDateStart = new DateTime(earliest.Year, earliest.Month, 1);
                DateTime endMonth = latest > today ? latest : today;
                DisplayDateEnd = new DateTime(
                    endMonth.Year,
                    endMonth.Month,
                    DateTime.DaysInMonth(endMonth.Year, endMonth.Month));
            }
            else
            {
                DisplayDateStart = new DateTime(today.Year, today.Month, 1);
                DisplayDateEnd = new DateTime(
                    today.Year,
                    today.Month,
                    DateTime.DaysInMonth(today.Year, today.Month));
            }

            if (!HasDates)
            {
                _calendarSelectedDate = null;
                OnPropertyChanged(nameof(CalendarSelectedDate));
                SelectedDate = null;
                DisplayDate = DateTime.Today;
                DatesLoaded?.Invoke();
                return;
            }

            HistoryDateItem select = restore ?? firstDay;
            DisplayDate = select.Date;
            _calendarSelectedDate = select.Date;
            OnPropertyChanged(nameof(CalendarSelectedDate));
            SelectedDate = select;
            DatesLoaded?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
            StatusMessage = ex.Message;
        }
    }

    // ----- what the list shows: a day, a search over every day, or the most played songs or artists -----
    private string _view = "day", _search = "", _heading = "";
    private int _days = 30;

    /// <summary>"day", "songs" or "artists".</summary>
    public string View { get => _view; set { _view = value; LoadSongsForSelectedDate(); } }
    /// <summary>How far back the top lists look. 0 is everything.</summary>
    public int Days { get => _days; set { _days = value; LoadSongsForSelectedDate(); } }
    public string Search { get => _search; set { _search = (value ?? "").Trim(); LoadSongsForSelectedDate(); } }
    public string Heading { get => _heading; private set { _heading = value; OnPropertyChanged(); } }

    private static string Plays(int n) => n == 1 ? "1 play" : $"{n} plays";

    private void LoadSearch()
    {
        string[] words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<(string DateKey, HistorySongRecord Song)> hits = HistoryStore.GetAll().Where(x => words.All(w => x.Song.Song.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        const int max = 300;
        foreach ((string day, HistorySongRecord r) in hits.Take(max))
        {
            SplitTrackName(r.Song, out string title, out string artist);
            Songs.Add(new HistorySongItem { Time = UnixTimeStampToDateTime(r.Time).ToString("MMM d", CultureInfo.CurrentCulture), Title = title, Artist = artist, FullName = r.Song, Url = r.Url, DateKey = day, UnixTimeStamp = r.Time });
        }
        Heading = hits.Count > max ? $"Found {hits.Count} plays. These are the newest {max}." : hits.Count == 0 ? "" : $"Found {Plays(hits.Count)}, newest first.";
    }

    private void LoadTop()
    {
        List<(string DateKey, HistorySongRecord Song)> all = HistoryStore.GetAll(_days > 0 ? DateTime.Today.AddDays(1 - _days) : null);
        bool artists = _view == "artists";
        string ArtistOf(HistorySongRecord r) { SplitTrackName(r.Song, out _, out string a); return a; }
        var top = all.Where(x => !artists || ArtistOf(x.Song).Length > 0)
            .GroupBy(x => artists ? ArtistOf(x.Song) : x.Song.Song, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (Name: g.Key, Count: g.Count(), Different: artists ? g.Select(x => x.Song.Song).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() : 1, Url: g.Select(x => x.Song.Url).FirstOrDefault(u => !string.IsNullOrEmpty(u))))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Name).Take(100).ToList();
        foreach (var t in top)
        {
            string title = t.Name, under = t.Different == 1 ? "1 song" : $"{t.Different} songs";
            if (!artists) SplitTrackName(t.Name, out title, out under);
            Songs.Add(new HistorySongItem { Time = Plays(t.Count), Title = title, Artist = under, FullName = t.Name, Url = t.Url, IsSong = !artists });
        }
        string when = _days switch { 0 => "since you started keeping history", 1 => "today", _ => $"in the last {_days} days" };
        Heading = top.Count == 0 ? "" : $"{Plays(all.Count)} {when}, {all.Select(x => x.Song.Song).Distinct(StringComparer.CurrentCultureIgnoreCase).Count()} different songs.";
    }

    /// <summary>The whole history as a spreadsheet file.</summary>
    public static void Export(string path)
    {
        // a leading = + - @ would run as a formula in Excel
        static string Cell(string t) { t ??= ""; if (t.Length > 0 && "=+-@\t\r".Contains(t[0])) t = "'" + t; return "\"" + t.Replace("\"", "\"\"") + "\""; }
        List<string> rows = ["Date,Time,Artist,Title,Link"];
        foreach ((_, HistorySongRecord r) in HistoryStore.GetAll())
        {
            DateTime at = UnixTimeStampToDateTime(r.Time); SplitTrackName(r.Song, out string title, out string artist);
            rows.Add($"{at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)},{at.ToString("HH:mm:ss", CultureInfo.InvariantCulture)},{Cell(artist)},{Cell(title)},{Cell(r.Url)}");
        }
        System.IO.File.WriteAllLines(path, rows, new System.Text.UTF8Encoding(true));
    }

    private void LoadSongsForSelectedDate()
    {
        Songs.Clear();
        SelectedSong = null;
        Heading = "";
        if (_search.Length > 0 || _view != "day")
        {
            try { if (_search.Length > 0) LoadSearch(); else LoadTop(); }
            catch (Exception ex) { Logger.LogExc(ex); }
            OnPropertyChanged(nameof(HasSongs));
            OnPropertyChanged(nameof(HasNoSongs));
            return;
        }
        Heading = SelectedDate == null ? "" : $"{SelectedDateTitle}, {SelectedDate.CountLabel}";
        if (SelectedDate == null)
        {
            OnPropertyChanged(nameof(HasSongs));
            OnPropertyChanged(nameof(HasNoSongs));
            return;
        }

        foreach (HistorySongRecord record in HistoryStore.GetSongsForDate(SelectedDate.DateKey))
        {
            string dateKey = SelectedDate.DateKey;
            string fullName = record.Song ?? "";
            SplitTrackName(fullName, out string title, out string artist);

            var source = new Song
            {
                Time = UnixTimeStampToDateTime(record.Time).ToLongTimeString(),
                Name = fullName,
                UnixTimeStamp = record.Time
            };

            Songs.Add(new HistorySongItem
            {
                Time = source.Time,
                Title = title,
                Artist = artist,
                FullName = fullName,
                Url = record.Url,
                DateKey = dateKey,
                UnixTimeStamp = source.UnixTimeStamp,
                Source = source
            });
        }

        OnPropertyChanged(nameof(HasSongs));
        OnPropertyChanged(nameof(HasNoSongs));
    }

    private static void SplitTrackName(string fullName, out string title, out string artist)
    {
        title = fullName?.Trim() ?? "";
        artist = "";
        if (string.IsNullOrEmpty(title))
            return;

        int sep = title.IndexOf(" - ", StringComparison.Ordinal);
        if (sep <= 0)
            return;

        artist = title[..sep].Trim();
        title = title[(sep + 3)..].Trim();
        if (string.IsNullOrEmpty(title))
        {
            title = fullName.Trim();
            artist = "";
        }
    }

    private static DateTime UnixTimeStampToDateTime(double unixTimeStamp)
    {
        var dt = new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc);
        return dt.AddSeconds(unixTimeStamp).ToLocalTime();
    }

    private void Refresh() => LoadFile();

    private void DeleteSelectedDate()
    {
        if (SelectedDate == null) return;
        try
        {
            HistoryStore.DeleteDate(SelectedDate.DateKey);
            LoadFile();
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    private void DeleteSelectedSong()
    {
        if (SelectedSong?.IsPlay != true) return;
        try
        {
            HistoryStore.DeleteSong(SelectedSong.DateKey, SelectedSong.UnixTimeStamp);
            LoadFile();
        }
        catch (Exception ex)
        {
            Logger.LogExc(ex);
        }
    }

    public void ApplySettings()
    {
        _saveHistory = Settings.SaveHistory;
        OnPropertyChanged(nameof(SaveHistory));
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
