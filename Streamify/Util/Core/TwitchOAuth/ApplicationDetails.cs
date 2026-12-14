using System.Collections.Generic;
using Streamify.Util.Configuration;

namespace Streamify.Util.Core.TwitchOAuth
{
    public static class ApplicationDetails
    {
        // Steam Value Checker's Twitch app. Loaded at startup by StreamifyConfigService (and cached), so it isn't baked in here.
        public static string TwitchClientId = "";

        public static readonly List<int> RedirectPorts = [4003, 49180, 54321, 57689, 64567, 65100];
        public static readonly List<int> FetchPorts = [4004, 49181, 54322, 57690, 64568, 65101];

        // The URI you entered when registering your application in the twitch console.
        // Read from settings so port changes in the UI take effect immediately.
        public static string RedirectUri => $"http://localhost:{Settings.TwitchRedirectPort}/";

        // Any URI you want to fetch results on.
        public static string FetchUri => $"http://localhost:{Settings.TwitchFetchPort}/";
    }
}
