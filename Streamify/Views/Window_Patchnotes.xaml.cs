using Microsoft.Web.WebView2.Core;
using Streamify.Util.General;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using Color = System.Drawing.Color;
using SelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;

namespace Streamify.Views
{
    /// <summary>
    /// Interaction logic for Window_Patchnotes.xaml
    /// </summary>

    public partial class WindowPatchnotes
    {
        private const string BetaNotesRawUrl =
            "https://steamvaluechecker.com/streamify/beta-notes.md";

        private const string BetaNotesPageUrl =
            "https://steamvaluechecker.com/streamify/notes";

        // One template for both release HTML and beta markdown
        private readonly string htmlTemplate = """
                                               <!DOCTYPE html>
                                               <html>
                                               <head>
                                                 <meta charset="utf-8" />
                                                 <title>Patch Notes</title>

                                                 <link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/github-markdown-css/github-markdown-dark.min.css">
                                                 <script src="https://cdn.jsdelivr.net/npm/marked/marked.min.js"></script>

                                                 <style>
                                                   body {
                                                     background-color: #0d1117 !important;
                                                     color: #c9d1d9 !important;
                                                     font-family: system-ui, sans-serif !important;
                                                     padding: 2rem !important;
                                                   }
                                                   .markdown-body {
                                                     max-width: 900px;
                                                     margin: 0 auto;
                                                   }
                                                   pre, code {
                                                     background-color: #1e1e1e;
                                                     color: #f5f5f5;
                                                   }
                                                   a { color: #58a6ff; }
                                                 </style>
                                               </head>
                                               <body>
                                                 <article class="markdown-body" id="content">Loading patch notes...</article>

                                                 <script id="payload" type="application/json">
                                                   {{PAYLOAD_JSON}}
                                                 </script>

                                                 <script>
                                                   const payload = JSON.parse(document.getElementById("payload").textContent);
                                                   const el = document.getElementById("content");

                                                   if (payload.isMarkdown) {
                                                     el.innerHTML = marked.parse(payload.content || "");
                                                   } else {
                                                     // The site already sends safe HTML
                                                     el.innerHTML = payload.content || "";
                                                   }
                                                 </script>
                                               </body>
                                               </html>
                                               """;

        public WindowPatchnotes()
        {
            InitializeComponent();
            ThemeHandler.ApplyTheme();
            // Set webview2 background color to #0d1117
            WebBrowser.DefaultBackgroundColor = Color.FromArgb(13, 17, 23);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                CbxVersions.Items.Clear();

                Task<List<ReleaseDto>> releasesTask = FetchReleasesAsync();
                Task<string> betaNotesTask = App.IsBeta
                    ? FetchBetaMarkdownAsync()
                    : Task.FromResult<string>(null);

                await Task.WhenAll(releasesTask, betaNotesTask);

                if (App.IsBeta && !string.IsNullOrWhiteSpace(betaNotesTask.Result))
                {
                    CbxVersions.Items.Add(new ReleaseObject
                    {
                        Version = "2.0.0 Beta",
                        Content = betaNotesTask.Result,
                        IsMarkdown = true,
                        Url = BetaNotesPageUrl
                    });
                }

                List<ReleaseDto> releases = releasesTask.Result;
                if (!App.IsBeta)
                    releases.RemoveAll(r => r.IsPrelease);

                foreach (ReleaseDto r in releases)
                {
                    CbxVersions.Items.Add(new ReleaseObject
                    {
                        Version = r.TagName,
                        Content = r.BodyHtml ?? "",
                        IsMarkdown = false,
                        Url = r.HtmlUrl ?? ""
                    });
                }

                if (CbxVersions.Items.Count > 0)
                    CbxVersions.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Core, "Patch notes: Error loading patch notes list", ex);
            }
        }

        private async void CbxVersions_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (CbxVersions.SelectedItem is not ReleaseObject ro)
                    return;

                var payload = new
                {
                    isMarkdown = ro.IsMarkdown,
                    content = ro.Content
                };

                string html = htmlTemplate.Replace("{{PAYLOAD_JSON}}", JsonSerializer.Serialize(payload));

                try
                {
                    await WebBrowser.EnsureCoreWebView2Async(null);
                    WebBrowser.NavigateToString(html);
                }
                catch (WebView2RuntimeNotFoundException)
                {
                    await AppDialog.ShowAsync(
                        "Missing WebView2",
                        "WebView2 Runtime is not installed. Opening patch notes in your browser instead.");

                    // Fallback: the Streamify page on the site
                    string url = "https://steamvaluechecker.com/streamify";

                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    Close();
                }
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Core, "Patch notes: Error displaying patch notes", ex);
            }
        }

        private class ReleaseObject
        {
            public string Version { get; set; }
            public string Content { get; set; } // HTML or Markdown depending on IsMarkdown
            public bool IsMarkdown { get; set; }
            public string Url { get; set; }

            public override string ToString() => Version; // makes ComboBox show Version by default
        }

        // One release, as the site lists them
        private sealed class ReleaseDto
        {
            [JsonPropertyName("tag_name")] public string TagName { get; set; }

            [JsonPropertyName("html_url")] public string HtmlUrl { get; set; }

            [JsonPropertyName("body_html")] public string BodyHtml { get; set; }

            [JsonPropertyName("prerelease")] public bool IsPrelease { get; set; }
        }

        // Fetch list of releases including body_html
        private static async Task<List<ReleaseDto>> FetchReleasesAsync()
        {
            using HttpClient client = new();
            client.Timeout = TimeSpan.FromSeconds(15);

            client.DefaultRequestHeaders.UserAgent.ParseAdd("StreamifyInfo");

            const string url = "https://steamvaluechecker.com/streamify/releases.json";
            string json = await client.GetStringAsync(url);

            List<ReleaseDto> releases = JsonSerializer.Deserialize<List<ReleaseDto>>(json) ??
                                              new List<ReleaseDto>();

            // Newest first
            return releases;
        }

        private static async Task<string> FetchBetaMarkdownAsync()
        {
            try
            {
                using HttpClient client = new();
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("StreamifyInfo");
                string markdown = await client.GetStringAsync(BetaNotesRawUrl);
                return string.IsNullOrWhiteSpace(markdown) ? null : markdown;
            }
            catch (Exception ex)
            {
                Logger.Error(LogSource.Core, "Patch notes: Error loading beta markdown", ex);
                return null;
            }
        }

        private void Hyperlink_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.OpenUrl("https://steamvaluechecker.com/streamify");
        }
    }
}