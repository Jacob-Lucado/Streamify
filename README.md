<div align="center">

<img src="docs/img/streamify-logo.png" width="128" height="128" alt="Streamify">

# Streamify

**Your music on stream.** Now playing, Twitch song requests and overlays, for Windows.

[![Download](https://img.shields.io/github/v/release/Jacob-Lucado/Streamify?label=Download&style=for-the-badge&color=4da3ff&logo=github)](https://github.com/Jacob-Lucado/Streamify/releases/latest)
[![Streamify page](https://img.shields.io/badge/Your-Streamify_page-7c6cff?style=for-the-badge)](https://steamvaluechecker.com/streamify)
[![Discord](https://img.shields.io/badge/Discord-Chat-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.gg/uCqSXgwSCQ)

[![Build](https://img.shields.io/github/actions/workflow/status/Jacob-Lucado/Streamify/build.yml?branch=main&label=build)](https://github.com/Jacob-Lucado/Streamify/actions/workflows/build.yml)
[![License](https://img.shields.io/badge/license-GPLv3-4da3ff)](LICENSE)

</div>

---

## What it does

Streamify sits next to your music player while you stream. It shows what's playing, lets your Twitch chat request songs, and feeds your overlays.

- **Now playing** from Spotify, SoundCloud, YouTube Music (Pear Desktop or YTM Desktop), anything that shows up in Windows' media controls, foobar2000, VLC and browser tabs.
- **Song requests** from Twitch chat (`!sr`) and channel point rewards, with a queue, vote skip, limits per user level and a blocklist.
- **Overlays** in [Overlay studio](https://steamvaluechecker.com/overlays) on Steam Value Checker: *Now playing* and *Song requests*, in the same themes as the rest of your overlays. Text and cover files for OBS still work too.
- **Your Streamify page** on [steamvaluechecker.com/streamify](https://steamvaluechecker.com/streamify): what's playing, the queue, your top songs and requesters, and a day-by-day recap of every stream.
- **Cloud sync** of your settings, so a second PC is set up in seconds.
- **A local API** (HTTP + WebSocket) for your own overlays and tools like Streamer.bot.

Everything is free. There's nothing to unlock.

## Getting started

1. Download `Streamify.zip` from the [latest release](https://github.com/Jacob-Lucado/Streamify/releases/latest), unzip it anywhere and run `Streamify.exe`.
2. The setup guide walks you through your music source and Twitch.
3. On [your Streamify page](https://steamvaluechecker.com/streamify), make a token and paste it into **Settings → Config → Streamify token**. Turn on **Upload song info** under **Settings → Output**.
4. Add the Streamify overlays in [Overlay studio](https://steamvaluechecker.com/overlays) and paste their links into OBS as Browser sources.

Moving over from Songify? Copy your `.yaml` settings files from Songify's folder into Streamify's folder before the first start. Your Spotify, Twitch, command and reward settings come with them.

More help is in the [docs](docs/wiki/Home.md).

## Building it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build Streamify.sln -c Release
```

Releases are built by the **Release** workflow: push a tag like `v2.2.0` and it publishes `Streamify.zip` and `update.xml` to a GitHub release. Streamify's built-in updater reads that through steamvaluechecker.com.

## Credits and license

Streamify is built on [Songify](https://github.com/songify-rocks/Songify) by Jan "Inzaniity" Blömacher and contributors, and keeps their credits in the app's About page. See [NOTICE.md](NOTICE.md) for what changed.

Streamify is free software under the [GNU General Public License v3.0](LICENSE), the same license as Songify.
