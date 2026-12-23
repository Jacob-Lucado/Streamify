using Streamify.Util.Core;
using Streamify.Util.Core.Twitch;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Streamify.Util.General
{
    /// <summary>For testing: plays the last radio station, lets a request cut in, and writes down what happens every second.</summary>
    internal static class RadioTour
    {
        public static async Task Run(string file, string request, Action done)
        {
            void Say(string s) => File.AppendAllText(file, s + "\n"); Say(await RadioPlayer.UseAsync());
            for (int i = 1; i <= 85; i++)
            {
                await Task.Delay(1000); var c = GlobalObjects.CurrentSong;
                Say($"{i,2} radio={RadioPlayer.IsPlaying} request={Guests.Playing?.Title ?? "-"} {(Guests.IsPlaying ? "plays" : "")} {Guests.Position / 1000}s | now: {c?.Artists} - {c?.Title} {c?.Progress / 1000}/{c?.DurationTotal / 1000}s {(c?.IsPlaying == true ? "on" : "off")} from {SongFetcher.SourceName(Guests.NowFrom)} | {RadioPlayer.Problem}{Guests.Problem}");
                if (i == 25) Say("asked: " + await TwitchHandler.AddSongFromWebsocket(request, "tester", Enums.PlayerType.SoundCloud));
                if (i == 50) Say($"skipped: {await Guests.SkipAsync()}");
                if (i == 58) Say($"next station: {RadioPlayer.Step(1)} {RadioPlayer.Station.Name}");
                if (i == 66) Say(await RadioPlayer.UseAsync("https://hls.somafm.com/hls/groovesalad/128k/program.m3u8")); // one in small files
            }
            done();
        }
    }
}
