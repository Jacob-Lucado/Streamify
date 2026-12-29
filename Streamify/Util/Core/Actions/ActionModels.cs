using System;
using System.Collections.Generic;

namespace Streamify.Util.Core.Actions
{
    /// <summary>One automation: when any of its triggers fires, its steps run in order.</summary>
    public sealed class StreamAction
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New action";
        public string Group { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public int CooldownSeconds { get; set; }
        public int UserCooldownSeconds { get; set; }
        /// <summary>Wait for the previous run of this action to finish instead of running two at once (alerts that shouldn't overlap).</summary>
        public bool OneAtATime { get; set; } = true;
        public List<ActionTrigger> Triggers { get; set; } = new();
        public List<ActionStep> Steps { get; set; } = new();
        public int Runs { get; set; }
        public DateTime LastRun { get; set; }
    }

    public sealed class ActionTrigger
    {
        public string Kind { get; set; } = "command";
        /// <summary>The command word, reward name, keyword, minimum bits or viewers, minutes or hotkey, depending on the kind.</summary>
        public string Value { get; set; } = "";
        /// <summary>everyone, subs, vips, mods, broadcaster</summary>
        public string Who { get; set; } = "everyone";
    }

    public sealed class ActionStep
    {
        public string Kind { get; set; } = "chat";
        public string A { get; set; } = "";
        public string B { get; set; } = "";
        public string C { get; set; } = "";
        public bool Enabled { get; set; } = true;
    }

    public sealed class ActionsFile
    {
        public int Version { get; set; } = 1;
        public List<StreamAction> Actions { get; set; } = new();
        public Dictionary<string, string> Globals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string ObsHost { get; set; } = "127.0.0.1";
        public int ObsPort { get; set; } = 4455;
        public string ObsPassword { get; set; } = "";
        public bool ObsAutoConnect { get; set; }
    }

    /// <summary>What happened, for the event feed.</summary>
    public sealed class FeedItem
    {
        public DateTime At { get; set; } = DateTime.Now;
        public string Icon { get; set; } = "•";
        public string Text { get; set; } = "";
        public string Detail { get; set; } = "";
        public string Time => At.ToString("h:mm:ss tt");
    }

    /// <summary>The menus in the editor: what each trigger and step is called and what its fields mean.</summary>
    public static class Catalog
    {
        public sealed record Kind(string Id, string Name, string Group, string ValueHint = "", string BHint = "", string CHint = "");

        public static readonly Kind[] Triggers =
        {
            new("command", "Chat command", "Chat", "The command, like !hug (aliases with a comma: !hug, !cuddle)"),
            new("keyword", "Chat message contains", "Chat", "Word or phrase to look for"),
            new("firstchat", "First message of the stream", "Chat", "(nothing needed) fires once per viewer per stream"),
            new("anychat", "Any chat message", "Chat", "(nothing needed)"),
            new("reward", "Channel point reward", "Twitch", "The reward's name, exactly as on Twitch"),
            new("follow", "New follower", "Twitch"),
            new("sub", "New sub", "Twitch"),
            new("resub", "Resub with a message", "Twitch", "Minimum months (blank for any)"),
            new("giftsub", "Gift subs", "Twitch", "Minimum number gifted (blank for any)"),
            new("cheer", "Cheer", "Twitch", "Minimum bits (blank for any)"),
            new("raid", "Incoming raid", "Twitch", "Minimum viewers (blank for any)"),
            new("online", "Stream goes live", "Twitch"),
            new("offline", "Stream ends", "Twitch"),
            new("song", "Song changes", "Music"),
            new("request", "Song request added", "Music"),
            new("timer", "Every few minutes", "Schedule", "Minutes between runs"),
            new("timerlive", "Every few minutes while live", "Schedule", "Minutes between runs"),
            new("mood", "The room's mood changes", "Chat", "calm, steady or hype (blank for any)"),
            new("streak", "A viewer's streak grows", "Chat"),
            new("bingo", "Chat gets a bingo", "Chat"),
            new("bosswon", "Chat beats a boss", "Chat"),
            new("cupwon", "A song wins the bracket", "Music"),
            new("sang", "I finish a karaoke song", "Music"),
            new("planpart", "A part of the stream plan starts", "Streamify", "The part's name (blank for any)"),
            new("timerdone", "A countdown ends", "Schedule", "The timer's name on the Counters page (blank for any)"),
            new("voice", "I say something", "Input", "What you say after the wake word, like: let's go live, start the show (turn on voice on the Co-host page)"),
            new("hotkey", "Keyboard shortcut", "Input", "Like Ctrl+Shift+F9 (works even while a game has focus)"),
            new("gameopen", "A game or program opens", "Input", "The program, like eldenring.exe (blank for any game, with Lucado Booster open)"),
            new("gameclose", "A game or program closes", "Input", "The program, like eldenring.exe (blank for any game, with Lucado Booster open)"),
            new("obsscene", "OBS switched scene", "OBS", "Scene name (blank for any)"),
            new("townstart", "I drop into a storm run", "Hometown"),
            new("townend", "My storm run ends without a win", "Hometown"),
            new("townwin", "I win a storm run", "Hometown"),
            new("townlevel", "I climb ten levels", "Hometown"),
            new("towngold", "I win gold in a race", "Hometown"),
            new("townboss", "I bring down a giant or beat a planet's boss", "Hometown"),
            new("townplanet", "I finish a planet", "Hometown"),
            new("start", "Streamify starts", "Streamify"),
            new("websocket", "Called from a Stream Deck or the local API", "Streamify", "(nothing needed) call run_action with this action's name"),
        };

        public static readonly Kind[] Steps =
        {
            new("chat", "Send a chat message", "Chat", "Message (use %user%, %song%, %input% and more)"),
            new("chatrandom", "Send one of several messages", "Chat", "Messages, separated by |"),
            new("reply", "Reply to the viewer", "Chat", "Message"),
            new("announce", "Announcement in chat", "Chat", "Message"),
            new("shoutout", "Shoutout a channel", "Chat", "Channel (blank = %user%, or %raider% for raids)"),
            new("timeout", "Time a viewer out", "Moderation", "Viewer (blank = %user%)", "Seconds", "Reason"),
            new("sound", "Play a sound", "Media", "Sound file (mp3, wav)", "Volume 0-100"),
            new("pad", "Play a soundboard pad", "Media", "The pad's name"),
            new("video", "Show a YouTube video", "Media", "A link (%input% for what the viewer typed)"),
            new("tts", "Read text out loud", "Media", "Text to speak", "Volume 0-100"),
            new("skip", "Skip the song", "Music"),
            new("playpause", "Play or pause the music", "Music"),
            new("volume", "Set music volume", "Music", "Volume 0-100"),
            new("queue", "Request a song", "Music", "Song name or link (%input% for what the viewer typed)"),
            new("favorite", "Queue one of your favorites at random", "Music", "From this list (blank for all of them)"),
            new("radio", "Play a radio station", "Music", "The station's name (blank for the last one)"),
            new("fade", "Fade the music out, or back in", "Music"),
            new("requests", "Open or close song requests", "Music", "open, close or toggle"),
            new("vote", "Let chat pick the next song", "Music"),
            new("front", "Move a viewer's song to the front", "Music", "Viewer (blank = %user%)"),
            new("karaoke", "Start or end karaoke", "Music"),
            new("hitmiss", "Turn hit or miss on or off", "Music", "on, off (blank switches it)"),
            new("plan", "Go to a part of the stream plan", "Streamify", "A part's name, next or stop (blank is next)"),
            new("aux", "Pass the aux", "Music", "Blank starts it, stop ends it"),
            new("cup", "Start a song bracket", "Music"),
            new("light", "Make my lights glow", "Media", "Color, like #FF3C8C", "Seconds"),
            new("bingo", "Start bingo, or tick a square", "Chat", "A square's number or text (blank starts a new board)"),
            new("boss", "Start a boss fight", "Chat"),
            new("tune", "Start or end name that tune", "Music"),
            new("moment", "Mark this moment", "Counters", "What to call it"),
            new("counter", "Change a counter", "Counters", "The counter's name", "+1, -1, a number, or reset"),
            new("clock", "Start or stop a timer", "Counters", "The timer's name", "start, pause, reset, or minutes to count down"),
            new("stopsounds", "Stop all soundboard sounds", "Media"),
            new("popup", "Pop-up on my screen", "System", "Title", "Text"),
            new("obsscene", "OBS: switch scene", "OBS", "Scene name"),
            new("obssource", "OBS: show or hide a source", "OBS", "Scene name", "Source name", "show, hide or toggle"),
            new("obstext", "OBS: change a text source", "OBS", "Text source name", "Text"),
            new("obsrecord", "OBS: recording", "OBS", "start, stop or toggle"),
            new("obsreplay", "OBS: save the replay buffer", "OBS"),
            new("obsmute", "OBS: mute or unmute an audio source", "OBS", "Audio source name", "mute, unmute or toggle"),
            new("obsfilter", "OBS: turn a filter on or off", "OBS", "Source name", "Filter name", "on, off or toggle"),
            new("wait", "Wait", "Logic", "Milliseconds"),
            new("setglobal", "Set a variable", "Logic", "Variable name", "Value (use +1 or -1 to count)"),
            new("ifglobal", "Only continue if a variable…", "Logic", "Variable name", "equals, above or below", "Value"),
            new("chance", "Only continue some of the time", "Logic", "Chance in percent"),
            new("runaction", "Run another action", "Logic", "Action name"),
            new("webhook", "Post to a Discord webhook", "Web", "Webhook URL", "Message"),
            new("http", "Call a web address", "Web", "URL", "GET or POST", "Body (for POST)"),
            new("program", "Open a program or file", "System", "Path", "Arguments"),
            new("vrnotify", "Pop-up in VR (XSOverlay)", "System", "Title", "Text"),
            new("toast", "Windows notification", "System", "Title", "Text"),
        };

        public static string Name(Kind[] list, string id) => Array.Find(list, k => k.Id == id)?.Name ?? id;
        public static Kind Find(Kind[] list, string id) => Array.Find(list, k => k.Id == id);
    }
}
