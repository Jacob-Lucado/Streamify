# Linking Steam Value Checker

Streamify's online side lives on [Steam Value Checker](https://steamvaluechecker.com/streamify). Linking it is free and
turns on:

- **Overlays** in [Overlay studio](https://steamvaluechecker.com/overlays): *Now playing (Streamify)* and *Song requests (Streamify)*.
- **Your Streamify page**: the current song, the request queue, top songs and requesters, and a day-by-day stream recap.
- **Cloud sync** of your settings (Settings → Config), so another PC is set up in seconds.

The app, song requests, Twitch commands, local history, text files and the local web server all work without linking.

## Link it

1. Sign in on [steamvaluechecker.com/streamify](https://steamvaluechecker.com/streamify) with Discord.
2. Press **Create my token** and copy it. It's shown only once.
3. In Streamify, paste it under **Settings → Config → Streamify token**.
4. Turn on **Upload song info** under **Settings → Output**.

## Your token

Treat it like a password: anyone with it can post songs to your overlays. If it leaks, press **Make a new token** on your
Streamify page; the old one stops working at once. **Unlink** removes the link but keeps your history, which you can
delete from the same page.

## What's stored

The songs Streamify reports (title, artist, cover, who requested it and when) for about a year, your open request queue,
and the last 10 copies of your synced settings. Your Spotify and Twitch logins are never uploaded: cloud sync leaves them out.
