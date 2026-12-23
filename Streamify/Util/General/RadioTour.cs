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
            string booster = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucadoBooster"), game = ""; System.Diagnostics.Process pad = null; Directory.CreateDirectory(booster);
            Core.Actions.ActionEngine.Data.Actions.Add(Core.Actions.ActionEngine.Template("newgame"));
            for (int i = 1; i <= 108; i++)
            {
                await Task.Delay(1000); var c = GlobalObjects.CurrentSong;
                Say($"{i,2} radio={RadioPlayer.IsPlaying} request={Guests.Playing?.Title ?? "-"} {(Guests.IsPlaying ? "plays" : "")} {Guests.Position / 1000}s | now: {c?.Artists} - {c?.Title} {c?.Progress / 1000}/{c?.DurationTotal / 1000}s {(c?.IsPlaying == true ? "on" : "off")} from {SongFetcher.SourceName(Guests.NowFrom)} | {RadioPlayer.Problem}{Guests.Problem}");
                if (i == 25) Say("asked: " + await TwitchHandler.AddSongFromWebsocket(request, "tester", Enums.PlayerType.SoundCloud));
                if (i == 50) Say($"skipped: {await Guests.SkipAsync()}");
                if (i == 58) Say($"next station: {RadioPlayer.Step(1)} {RadioPlayer.Station.Name}");
                // a game with its own station, seen the way Lucado Booster reports it
                if (i >= 76) File.WriteAllText(Path.Combine(booster, "now.json"), $"{{\"at\":{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},\"game\":\"{game}\",\"program\":\"{(game.Length > 0 ? "notepad" : "")}\",\"since\":{DateTimeOffset.UtcNow.AddMinutes(-90).ToUnixTimeMilliseconds()},\"fps\":144,\"low\":90,\"temp\":61,\"cpu\":\"Ryzen 7\",\"gpu\":\"RTX 4070\",\"ram\":32}}");
                if (i == 78) RadioPlayer.Data.Rules.Add(new MusicRule { Match = "notepad.exe", Name = "Test game", List = RadioPlayer.Data.Mine[0].Url });
                if (i == 80) { pad = System.Diagnostics.Process.Start("notepad.exe"); game = "Elden Ring"; }
                if (i >= 80) Say($"   station: {RadioPlayer.Station?.Name}, rule: {Follow.Station?.Name ?? "-"}, words: {Core.Actions.ActionEngine.Fill("%game% %fps% %playtime% %gpu% %cpu% %ram% %temp% %nope% | %specs% | %gamestats%", new())}");
                if (i == 94) { foreach (var p in System.Diagnostics.Process.GetProcessesByName("notepad")) p.Kill(); game = ""; }
                if (i == 66) Say(await RadioPlayer.UseAsync("https://hls.somafm.com/hls/groovesalad/128k/program.m3u8")); // one in small files
            }
            foreach (var f in Core.Actions.ActionEngine.Feed) Say($"feed: {f.Text} {f.Detail}");
            done();
        }
    }
}
