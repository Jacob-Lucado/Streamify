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
- **Overlays** in [Overlay studio](https://steamvaluechecker.com/overlays) on Steam Value Checker: a now-playing card in 23 looks, synced lyrics, a full-screen visualizer and a camera frame that move to the music you actually hear, your Twitch chat as little dancing characters, a hype meter, song votes, request alerts, an up next countdown and end-of-stream credits. 13 theme packs style them all to match. Text and cover files for OBS still work too.
- **Studio** inside the app: your Streamify page and every overlay, with **Add to OBS** dropping any of them straight into your live scene.
- **Actions**, Streamer.bot style: triggers (follows, subs, raids, cheers, redemptions, chat, song changes, hotkeys, timers) that run steps like OBS scene and source changes, chat messages and sounds.
- **Discord presence** that shows what you're listening to.
- **Your Streamify page** on [steamvaluechecker.com/streamify](https://steamvaluechecker.com/streamify): what's playing, the queue, your top songs and requesters, and a day-by-day recap of every stream.
- **Cloud sync** of your settings, so a second PC is set up in seconds.
- **A local API** (HTTP + WebSocket) for your own overlays and tools like Streamer.bot.

Everything in the app is free. A supporter pass on Steam Value Checker adds a few extra overlay looks.

## On a Mac

There's a Mac version too (macOS 12 or newer, Apple Silicon and Intel). It reads the song from the Spotify app, Apple Music, and YouTube, YouTube Music or SoundCloud in Chrome, Brave, Edge, Arc, Vivaldi or Safari. It keeps your overlays in sync, takes Twitch chat and web song requests through Spotify (`!sr`, `!song`, `!lyrics`, `!queue`, `!wrongsong`, `!skip`) and gives you every overlay link. It has play, pause and skip buttons, keeps running from the menu bar when you close the window, and can open when you log in. Download it from your Streamify page and drag it into Applications. The first time, macOS will stop it: open System Settings, then Privacy & Security, scroll down and click Open Anyway. You only do that once.

## Getting started

1. Download `Streamify.zip` from the [latest release](https://github.com/Jacob-Lucado/Streamify/releases/latest), unzip it anywhere and run `Streamify.exe`.
2. The setup guide walks you through your music source and Twitch.
3. Click **Sign in** (Settings → Config). Streamify shows a code and opens steamvaluechecker.com; check it matches and click **Link this PC**. Turn on **Upload song info** under **Settings → Output**.
4. Open **Studio** in the app, pick a theme pack, and use **Add to OBS** on the overlays you want (or copy their links into OBS as Browser sources).

Moving over from Songify? Copy your `.yaml` settings files from Songify's folder into Streamify's folder before the first start. Your Spotify, Twitch, command and reward settings come with them.

More help is in the [docs](docs/wiki/Home.md).

## Building it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build Streamify.sln -c Release
```

Releases are built by the **Release** workflow: run it with a tag like `v1.0.26` and it publishes `Streamify.exe`, `Streamify.zip` and `update.xml` to a GitHub release. Streamify's built-in updater reads that through steamvaluechecker.com.

## Credits and license

Streamify is free software under the [GNU General Public License v3.0](LICENSE)
