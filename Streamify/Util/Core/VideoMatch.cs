using Streamify.Models.Pear;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Streamify.Util.Core
{
    /// <summary>Picks the right video for a song out of a search: the same song by the same artist, and not a cover, a reaction or another version.</summary>
    internal static class VideoMatch
    {
        private static readonly string[] Versions = ["live", "remix", "acoustic", "instrumental", "karaoke", "cover", "reaction", "sped up", "slowed", "nightcore", "8d", "tutorial", "lesson", "behind the scenes", "teaser", "trailer", "interview", "parody", "1 hour", "loop", "making of"];

        internal static string Plain(string s)
        {
            StringBuilder b = new(); foreach (char c in (s ?? "").Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not ('\'' or '’' or '.')) b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            return Regex.Replace(b.ToString(), " +", " ").Trim();
        }
        private static bool Has(string text, string words) => (" " + text + " ").Contains(" " + words + " ");
        private static string Bare(string title) => Plain(Regex.Replace(Regex.Replace(title ?? "", @"[\(\[][^\)\]]*[\)\]]", " "), @"\s(feat|ft)\.?\s.*$", "", RegexOptions.IgnoreCase));
        private static int Seconds(string d) { int n = 0; foreach (string p in (d ?? "").Split(':')) { if (!int.TryParse(p, out int v)) return 0; n = n * 60 + v; } return n; }

        /// <summary>The ones that fit, best first. seconds is how long the song is, or 0. One as long as the song runs in step with it, so it goes first unless best is asked for.</summary>
        public static List<PearSearch> Pick(List<PearSearch> all, string artists, string title, int seconds, bool best = false)
        {
            string song = Bare(title), full = Plain(title); int dash = (title ?? "").IndexOf(" - ", StringComparison.Ordinal); if (dash > 0) { string rest = Bare(title[(dash + 3)..]); if (rest.Length > 1) song = rest; }
            string[] by = Regex.Split(artists ?? "", @"\s*(?:,|&|\band\b|\bfeat\.?|\bft\.?|\bx\b)\s*", RegexOptions.IgnoreCase).Append(artists).Append(dash > 0 ? title[..dash] : "").Select(Plain).Where(x => x.Length > 1).Distinct().ToArray();
            if (song.Length == 0 || by.Length == 0) return [];
            List<(PearSearch V, double Score)> fit = [];
            foreach (PearSearch v in all.Where(x => x.VideoId is { Length: 11 }).DistinctBy(x => x.VideoId))
            {
                string t = Plain(v.Title), who = Plain(string.Join(" ", v.Artists)); bool official = v.Kind == "OMV", says = Has(t, "official") && (t.Contains("video") || t.Contains("visuali"));
                if (v.Kind == "ATV" || !official && !says || !Has(t, song) || !by.Any(a => Has(t, a) || Has(who, a) || who.Replace(" ", "").Contains(a.Replace(" ", "")))) continue;
                if (Versions.Any(x => Has(t, x) != Has(full, x))) continue; // a live video for a live song only
                int len = Seconds(v.Duration), off = len > 0 && seconds > 0 ? Math.Abs(len - seconds) : 20; if (off > 150) continue;
                fit.Add((v, (official ? 40 : 0) + (says ? 15 : 0) - (Has(t, "lyric") || Has(t, "lyrics") ? 25 : 0) - (t.Contains("visuali") ? 5 : 0) - off * 0.35 + (!best && len > 0 && seconds > 0 && off <= 3 ? 45 : 0)));
            }
            return fit.OrderByDescending(x => x.Score).Select(x => x.V).ToList();
        }
    }
}
