using Streamify.Util.Core;
using Streamify.Util.Core.Actions;
using Streamify.Views.WPFUI;
using Streamify.Views.WPFUI.Pages;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Streamify.Util.General
{
    /// <summary>
    /// Things people may not have found yet, for the card on Home and the tour. When a feature gets its own page or switch, it
    /// goes in this list, so setup keeps up by itself. Guide is the help page on the site.
    /// </summary>
    internal static class Discover
    {
        public sealed record Tip(string Id, string Title, string Text, Type Page, string Guide, Func<bool> Used, bool InTour = false);

        public static readonly IReadOnlyList<Tip> All =
        [
            new("sources", "Songs from every source", "Viewers can send Spotify, YouTube Music and SoundCloud links, and they all play in one queue.", typeof(QueuePage), "every-source", () => Session.Get("sources.seen") == "1", true),
            new("find", "Find a song", "One search over your own music, YouTube Music and Spotify. Viewers can ask for your SoundCloud likes by name too.", typeof(QueuePage), "find-a-song", () => Session.Get("find.seen") == "1", true),
            new("radio", "Live radio", "Put on a station and let it run. Your overlays show the songs, and a request fades it out until it's done.", typeof(RadioPage), "radio", () => Session.Get("radio.seen") == "1", true),
            new("rules", "Queue rules", "Take turns, theme hours like 80s only, dedications, skipping the line with bits, and no repeats.", typeof(QueuePage), "queue-rules", () => Session.Get("rules.seen") == "1", true),
            new("videos", "Video requests", "Viewers send a YouTube video with !video, you say yes, and it goes up on your stream.", typeof(VideosPage), "videos", () => Videos.Data.On, true),
            new("soundboard", "Soundboard", "Sound effects on a click, a shortcut, your voice or chat. Search for sounds right in the app, or record your own.", typeof(SoundboardPage), "soundboard", () => Soundboard.Data.Pads.Count > 0, true),
            new("counters", "Counters and timers", "Count deaths or wins and run a \"Starting in 4:59\", right in OBS.", typeof(CountersPage), "counters", () => Counters.Data.Counters.Count + Counters.Data.Clocks.Count > 0, true),
            new("voice", "Do it by voice", "Say \"Streamify, skip this song\" and keep your hands on the game. It works offline and never records you.", typeof(CoHostPage), "co-host", () => CoHost.Current.Voice, true),
            new("dj", "A DJ that reads the room", "Give the co-host a list for calm, steady and hype, and it picks songs by how lively chat is.", typeof(CoHostPage), "co-host", () => CoHost.Current.Dj),
            new("follow", "Music that follows your game", "One list for boss fights, another for your starting screen. The co-host switches when a game opens or your OBS scene changes.", typeof(CoHostPage), "co-host", () => CoHost.Current.Rules.Count > 0),
            new("crowd", "Games with your viewers", "Name that tune with your own music, boss fights, song votes and walk-up sounds for your regulars.", typeof(CrowdPage), "crowd", () => Crowd.Data.Points.Count > 0 || Crowd.Data.BossWins > 0 || Crowd.Data.People.Count > 0, true),
            new("lights", "Lights that follow the music", "Your room takes on the colors of the album cover and pulses with the beat. WLED, Philips Hue and Govee.", typeof(LightsPage), "lights", () => Session.Get("lights.seen") == "1", true),
            new("aux", "Pass the aux", "One viewer picks the music until chat says pass.", typeof(CrowdPage), "crowd", () => Fans.Data.People.Values.Any(f => f.Aux > 0), true),
            new("themes", "Themes", "Turn Home into a stage, a set list on paper, a mixing desk or a spinning record. The colors can follow each song's cover.", typeof(ThemesPage), "themes", () => !AppThemes.Current.Classic || AppThemes.OwnLayout.Length > 0, true),
            new("webpage", "A page for your viewers", "They find a song on their phone, see their place in line and vote with buttons. Put its code on your stream so they can scan it.", typeof(QueuePage), "request-page", () => Util.Core.MusicPage.On == true, true),
            new("karaoke", "Karaoke night", "Big lyrics on stream, and your microphone earns you stars.", typeof(CrowdPage), "karaoke", () => Crowd.Data.Sang.Count > 0, true),
            new("plan", "Stream plan", "Starting soon, main show, be right back. One press changes the music, scene, timer and requests.", typeof(CoHostPage), "stream-plan", () => Session.Get("plan.seen") == "1", true),
            new("hitmiss", "Hit or miss", "Chat bets play coins on whether the room will love each song.", typeof(CrowdPage), "crowd", () => Crowd.Data.HitMiss || Fans.Data.People.Values.Any(f => f.Purse)),
            new("cup", "Song bracket", "Your songs go head to head until chat crowns one.", typeof(CrowdPage), "crowd", () => Crowd.Data.CupWins.Count > 0),
            new("recap", "Your year in music", "Top songs and artists of the year, as a picture to post.", typeof(HistoryPage), "recap", () => Session.Get("recap.seen") == "1"),
            new("bingo", "Stream bingo", "A board of things that could happen on your stream. Chat calls the squares, and some tick themselves.", typeof(CrowdPage), "crowd", () => Bingo.Data.Played > 0 || Bingo.On),
            new("favorites", "Favorites and lists", "Press the heart to keep a song, sort them into lists, and queue a whole list at once.", typeof(FavoritesPage), "player-and-library", () => Favorites.All.Count > 0),
            new("actions", "Actions", "Make things happen by themselves: a chat command, a raid, a shortcut or something you say can switch scenes, play sounds and more.", typeof(ActionsPage), "actions", () => ActionEngine.Data.Actions.Count > 0, true),
        ];

        public static string Url(string guide) => "https://steamvaluechecker.com/streamify/help/" + guide;

        /// <summary>The next few they haven't tried and didn't wave away.</summary>
        public static List<Tip> Next(int n) { string gone = "," + Session.Get("tips.gone") + ","; return All.Where(t => !gone.Contains("," + t.Id + ",") && !Safe(t.Used)).Take(n).ToList(); }
        public static void Dismiss(string id) => Session.Set("tips.gone", string.Join(",", (Session.Get("tips.gone") + "," + id).Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct()));
        private static bool Safe(Func<bool> f) { try { return f(); } catch { return true; } }
    }
}
