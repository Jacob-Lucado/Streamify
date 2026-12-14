# Widget and OBS

Streamify can drive overlays through **Overlay studio** on Steam Value Checker, **text and image files**, or **your own HTML** using the local JSON API.

---

## Overlay studio (recommended)

1. Link Streamify to Steam Value Checker (see [Linking Steam Value Checker](Steam-Value-Checker-link)) and turn on **Upload song info** under **Settings → Output**.
2. Open [Overlay studio](https://steamvaluechecker.com/overlays) (or **Tools → Widget** in Streamify) and add **Now playing (Streamify)** or **Song requests (Streamify)**.
3. Style it (themes, colors, fonts, size), then copy its link into an OBS **Browser** source.

Both overlays can also go into a **Scene**, which rotates through several overlays on one link.

---

## OBS — Text and cover files

Output files are written to your **Output directory** (Settings → Output). Getting started can pick this folder for you.

- **Text:** Add a **Text (GDI+)** or similar source → enable **Read from file** → point to `Streamify.txt`, or `Artist.txt` / `Title.txt` if you use split output.
- **Cover:** Add an **Image** source → `cover.png` (when cover download is enabled and the source provides art).

---

## Custom visuals / JSON

The **local web server** (Settings → Web server) exposes JSON with current track data for your own HTML/CSS/JS. See [Web server and API](Web-server-and-API).

Example shape (fields may vary by version):

```json
{
  "Artists": "",
  "Title": "",
  "albums": [
    { "Url": "", "Width": 640, "Height": 640 }
  ],
  "SongID": "",
  "DurationMS": 0,
  "isPlaying": true,
  "url": "",
  "DurationPercentage": 0,
  "DurationTotal": 0,
  "Progress": 0
}
```
