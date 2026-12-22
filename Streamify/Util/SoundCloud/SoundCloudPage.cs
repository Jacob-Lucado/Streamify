namespace Streamify.Util.SoundCloud
{
    /// <summary>
    /// The page inside the SoundCloud player window. It runs three of SoundCloud's official embedded players side by side:
    /// one keeps the streamer's own music (a playlist, their likes or a track) loaded the whole time, and the other two take
    /// turns holding the next song request, loaded and paused ahead of time. Switching between them is just pause one, play
    /// the other (optionally with a crossfade), so the streamer's music never reloads, always resumes on the right song, and
    /// requests start without a gap. Streamify (SoundCloudPlayer) decides what plays next; this page reports what each player
    /// is doing through chrome.webview.postMessage and does what it's told.
    /// </summary>
    internal static class SoundCloudPage
    {
        public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>SoundCloud</title>
<style>
  html, body { margin: 0; height: 100%; background: #0f1724; color: #8396ad; font: 14px/1.5 "Segoe UI", system-ui, sans-serif; overflow: hidden; }
  .slot { position: absolute; inset: 0; opacity: 0; pointer-events: none; transition: opacity .35s ease; }
  .slot.on { opacity: 1; pointer-events: auto; }
  iframe { border: 0; width: 100%; height: 100%; display: block; }
  #empty { position: absolute; inset: 0; display: grid; place-items: center; text-align: center; padding: 32px; }
  #empty b { color: #cdd9e8; font-size: 16px; display: block; margin-bottom: 6px; }
</style>
<script src="https://w.soundcloud.com/player/api.js"></script>
</head>
<body>
<div id="empty"><div><b>Nothing loaded yet</b>Paste a SoundCloud playlist, your likes or a track above and press Play, or add tracks to the queue.</div></div>
<script>
(function () {
  "use strict";
  var post = function (m) { try { window.chrome.webview.postMessage(m); } catch (e) { } };
  var EV = function () { return SC.Widget.Events; };
  // single_active=false: otherwise SoundCloud pauses the song on air whenever another of these players makes a move
  var OPTS = "&single_active=false&visual=true&color=%234da3ff&show_comments=false&show_reposts=false&show_teaser=false&hide_related=true&buying=false&sharing=false&download=false&show_artwork=true";
  var slots = {}, active = null, volume = 80, fadeMs = 0, shuffle = false, baseNeedsAdvance = false, fading = null, ending = {};

  function slot(name) {
    if (slots[name]) return slots[name];
    var div = document.createElement("div"); div.className = "slot"; document.body.appendChild(div);
    return (slots[name] = { name: name, div: div, frame: null, w: null, ref: "", loadSeq: 0, ready: false });
  }
  function show(name) {
    document.getElementById("empty").style.display = "none";
    for (var k in slots) slots[k].div.classList.toggle("on", k === name);
  }
  function soundInfo(s) {
    return s ? { id: s.id, title: s.title || "", user: (s.user && s.user.username) || "", artwork: s.artwork_url || (s.user && s.user.avatar_url) || null,
                 url: s.permalink_url || null, duration: s.duration || 0, policy: s.policy || "" } : null;
  }
  // Tells the app which songs are in the streamer's music, so they can be asked for by name. Each one once, and again when it gets a title.
  var told = {};
  function tell(list) {
    var out = [];
    (list || []).forEach(function (s) { if (!s || !s.id) return; var k = s.title ? 2 : 1; if ((told[s.id] || 0) >= k) return; told[s.id] = k; out.push(s.title ? soundInfo(s) : { id: s.id }); });
    if (out.length) post({ type: "library", sounds: out });
  }
  function bind(S) {
    var ev = EV(), w = S.w;
    [ev.PLAY, ev.PAUSE, ev.FINISH, ev.ERROR].forEach(function (e) { try { w.unbind(e); } catch (x) { } });
    w.bind(ev.PLAY, function () { if (!active && !fading) { active = S.name; w.setVolume(volume); return; } if (active !== S.name && !fading) { try { w.pause(); } catch (x) { } } });  // only the active player may make sound
    w.bind(ev.FINISH, function () {
      var at = S.loadSeq;
      if (S.list) {
        w.getCurrentSound(function (s) {
          if (at !== S.loadSeq) return;
          var last = S.listIdx >= S.list.length - 1;
          post({ type: "finish", slot: S.name, ref: S.ref, id: String(s ? s.id : ""), index: S.listIdx, count: S.list.length, active: active === S.name });
          // Streamify starts a request here if one is waiting; otherwise carry on with the next liked song.
          if (!last) setTimeout(function () { if (at === S.loadSeq) nextInList(active === "base"); }, 700);
        });
        return;
      }
      w.getCurrentSound(function (s) { w.getCurrentSoundIndex(function (i) { w.getSounds(function (list) {
        if (at !== S.loadSeq) return;
        post({ type: "finish", slot: S.name, ref: S.ref, id: String(s ? s.id : ""), index: i || 0, count: (list && list.length) || 0, active: active === S.name });
      }); }); });
    });
    w.bind(ev.ERROR, function () { post({ type: "error", slot: S.name, ref: S.ref, message: "SoundCloud couldn't play that (it may be private, removed or blocked in your country)." }); });
  }

  // Likes lists: SoundCloud's player can't move from one liked song to the next on its own (it breaks with "not a valid
  // SoundCloud URL"), so for likes the page keeps the list of songs itself and plays them one at a time, in order.
  var isLikes = function (url) { return /\/(favorites|likes)(\?|$)/i.test(String(url || "")); };
  function loadTrack(idx, play) {
    var B = slots.base; if (!B || !B.list || !B.list.length) return;
    B.listIdx = ((idx % B.list.length) + B.list.length) % B.list.length;
    load("base", "https://api.soundcloud.com/tracks/" + B.list[B.listIdx], "", play, 0, true);
  }
  // SoundCloud's player only hands over the first batch of likes. A hidden, muted player walks to the end of the list a
  // batch at a time (each jump to the last song makes it load the next batch) and adds every song it finds, while the
  // real player keeps playing. It stops when the list stops growing.
  var likesGen = 0;
  function scanLikes(url, gen) {
    var B = slots.base, C = slots.scan;
    if (!C) { C = slots.scan = { name: "scan", div: document.createElement("div") }; C.div.className = "slot"; document.body.appendChild(C.div); }
    C.div.innerHTML = "";
    var f = document.createElement("iframe"); f.allow = "autoplay; encrypted-media";
    f.src = "https://w.soundcloud.com/player/?url=" + encodeURIComponent(url) + "&auto_play=false" + OPTS;
    C.div.appendChild(f);
    var w = SC.Widget(f), prev = 0, rounds = 0, stale = 0;
    var stop = function () { try { w.pause(); } catch (x) { } C.div.innerHTML = ""; };
    w.bind(EV().READY, function () {
      try { w.setVolume(0); } catch (x) { }
      var step = function () {
        if (B.listGen !== gen || !B.list) return stop();
        w.getSounds(function (list) {
          var ids = (list || []).map(function (x) { return x && x.id; }).filter(Boolean);
          tell(list);
          if (ids.length > B.list.length) {
            var cur = B.list[B.listIdx], seen = {}, merged = [];
            ids.concat(B.list).forEach(function (id) { if (!seen[id]) { seen[id] = 1; merged.push(id); } });
            B.list = merged; var at = merged.indexOf(cur); if (at >= 0) B.listIdx = at;
          }
          stale = ids.length > prev ? 0 : stale + 1;
          prev = Math.max(prev, ids.length);
          if (stale < 3 && rounds++ < 120 && ids.length < 5000) {
            w.skip(Math.max(0, ids.length - 1));
            setTimeout(function () { try { w.setVolume(0); w.pause(); } catch (x) { } step(); }, 1600);
          } else stop();
        });
      };
      step();
    });
  }
  function nextInList(play) {
    var B = slots.base, n = B.list.length;
    var to = shuffle && n > 1 ? Math.floor(Math.random() * (n - 1)) : B.listIdx + 1;
    if (shuffle && n > 1 && to >= B.listIdx) to++;
    loadTrack(to, play);
  }

  // Load a link into a player. When it's ready, report what it holds (so a request that's only a 30-second preview, or blocked,
  // is caught before its turn). Autoplay only for the streamer's music when asked.
  function load(name, url, ref, autoPlay, skipTo, keepList) {
    var S = slot(name), n = ++S.loadSeq; S.ref = ref || ""; S.ready = false; ending[name] = "";
    if (name === "base" && !keepList) { S.list = null; S.listIdx = 0; S.listGen = 0; }
    var done = function () {
      if (n !== S.loadSeq) return;
      if (name === "base" && !keepList && isLikes(url)) {
        // Read the whole likes list once, then play the right song from it on its own.
        S.w.getSounds(function (list) {
          if (n !== S.loadSeq) return;
          var ids = (list || []).map(function (x) { return x && x.id; }).filter(Boolean);
          if (ids.length < 1) { S.list = null; bind(S); if (autoPlay) S.w.play(); S.w.getCurrentSound(function (s) { S.ready = true; post({ type: "loaded", slot: name, ref: S.ref, ok: !!s, reason: s ? "" : "missing", sound: soundInfo(s) }); }); return; }
          tell(list); S.list = ids; S.listGen = ++likesGen; loadTrack(Math.max(0, skipTo || 0), autoPlay);
          scanLikes(url, S.listGen);
        });
        return;
      }
      bind(S);
      var finish = function () {
        S.w.setVolume(name === active || autoPlay ? volume : 0);
        S.w.getCurrentSound(function (s) {
          if (n !== S.loadSeq) return;
          S.ready = true;
          if (!active && name === "base" && s) show("base");  // your music, paused and ready, instead of an empty box
          var info = soundInfo(s), bad = !s ? "missing" : (s.policy === "BLOCK" ? "blocked" : (s.policy === "SNIP" && name !== "base" ? "preview" : ""));
          post({ type: "loaded", slot: name, ref: S.ref, ok: !bad, reason: bad, sound: info });
          if (name === "base" && !keepList) S.w.getSounds(tell);
        });
      };
      if (skipTo > 0) { S.w.skip(skipTo); if (!autoPlay) setTimeout(function () { S.w.pause(); S.w.seekTo(0); finish(); }, 400); else finish(); }
      else { if (autoPlay) S.w.play(); finish(); }
    };
    if (!S.w) {
      S.frame = document.createElement("iframe"); S.frame.allow = "autoplay; encrypted-media";
      S.frame.src = "https://w.soundcloud.com/player/?url=" + encodeURIComponent(url) + "&auto_play=" + (autoPlay && !skipTo ? "true" : "false") + OPTS;
      S.div.appendChild(S.frame);
      S.w = SC.Widget(S.frame);
      S.w.bind(EV().READY, function once() { try { S.w.unbind(EV().READY); } catch (x) { } done(); });
    } else {
      S.w.load(url, { auto_play: !!(autoPlay && !skipTo), single_active: false, visual: true, color: "#4da3ff", show_comments: false, show_teaser: false, hide_related: true, callback: done });
    }
    if (autoPlay) { active = name; show(name); }
  }

  // Hand the speakers to another player, with an optional crossfade. advanceBase: the streamer's music was cut at (or near)
  // the end of a song, so when it comes back it should move on to the next one instead of finishing the old one.
  function switchTo(name, advanceBase) {
    var to = slots[name]; if (!to || !to.w) return;
    var from = active && active !== name ? slots[active] : null;
    if (from && from.name === "base" && advanceBase) baseNeedsAdvance = true;
    if (fading) { clearInterval(fading.t); fading.done(); }
    active = name; show(name); ending[name] = "";
    var start = function () {
      if (name === "base" && baseNeedsAdvance) { baseNeedsAdvance = false; nextInBase(true); } else to.w.play();
    };
    if (!from || fadeMs <= 0) {
      to.w.setVolume(volume); start();
      if (from) { from.w.pause(); from.w.setVolume(volume); }
      return;
    }
    var steps = Math.max(1, Math.round(fadeMs / 100)), k = 0;
    to.w.setVolume(0); start();
    var finishFade = function () { from.w.pause(); from.w.setVolume(volume); to.w.setVolume(volume); fading = null; };
    fading = { done: finishFade, t: setInterval(function () {
      k++; var f = Math.min(1, k / steps);
      to.w.setVolume(Math.round(volume * f)); from.w.setVolume(Math.round(volume * (1 - f)));
      if (f >= 1) { clearInterval(fading.t); finishFade(); }
    }, 100) };
  }

  // The next song in the streamer's music: the next one in order (wrapping round at the end), or a random one with shuffle.
  function nextInBase(play) {
    var B = slots.base; if (!B || !B.w) return;
    if (B.list) { nextInList(play); return; }
    B.w.getCurrentSoundIndex(function (i) { B.w.getSounds(function (list) {
      var n = (list && list.length) || 0; ending.base = "";
      if (n <= 1) { B.w.seekTo(0); if (play) B.w.play(); return; }
      var to = shuffle ? Math.floor(Math.random() * (n - 1)) : (i + 1) % n; if (shuffle && to >= i) to++;
      B.w.skip(to); if (!play) setTimeout(function () { B.w.pause(); }, 300);
    }); });
  }

  // Reports the active player four times a second, and says once per song when it's about to end, so the next song can start on time.
  function report() {
    var S = active && slots[active]; if (!S || !S.w) return;
    var w = S.w, at = S.loadSeq, name = S.name;
    w.getCurrentSound(function (s) { w.getPosition(function (p) { w.isPaused(function (paused) {
      var send = function (i, n) {
        if (at !== S.loadSeq || name !== active) return;
        post({ type: "state", slot: name, ref: S.ref, playing: !paused, position: Math.round(p || 0), index: i, count: n, sound: soundInfo(s) });
        var lead = Math.max(fadeMs, 700), key = at + ":" + (s ? s.id : "");
        if (s && s.duration > 0 && !paused && p >= s.duration - lead && ending[name] !== key) { ending[name] = key; post({ type: "ending", slot: name, ref: S.ref, id: String(s.id), index: i, count: n }); }
      };
      if (name === "base" && S.list) send(S.listIdx, S.list.length);
      else if (name === "base") w.getCurrentSoundIndex(function (i) { w.getSounds(function (list) { send(i || 0, (list && list.length) || 0); }); });
      else send(0, 1);
    }); }); });
  }

  window.scBase = function (url, autoPlay, skipTo) { baseNeedsAdvance = false; load("base", url, "", !!autoPlay, skipTo || 0); };
  window.scPreload = function (name, url, ref) { load(name, url, ref, false, 0); };
  window.scLoadAndPlay = function (name, url, ref) { var from = active && active !== name ? slots[active] : null; if (from) { if (from.name === "base") baseNeedsAdvance = true; from.w.pause(); } load(name, url, ref, true, 0); };
  window.scSwitch = function (name, advanceBase) { switchTo(name, !!advanceBase); };
  window.scBaseNext = function () { if (active !== "base") { switchTo("base", false); } nextInBase(true); };
  window.scBasePrev = function () { var B = slots.base; if (!B || !B.w) return; if (active !== "base") switchTo("base", false); B.w.getPosition(function (p) { if (p > 4000) B.w.seekTo(0); else if (B.list) loadTrack(B.listIdx - 1, true); else B.w.prev(); }); };
  window.scBaseLoop = function () { var B = slots.base; if (B && B.list) { loadTrack(0, active === "base"); return; } if (B && B.w) { B.w.skip(0); } };
  window.scPlay = function () { var S = active ? slots[active] : slots.base; if (S && S.w) { if (!active) { active = S.name; show(S.name); } S.w.setVolume(volume); S.w.play(); } };
  window.scPause = function () { for (var k in slots) if (slots[k].w) slots[k].w.pause(); };
  window.scSeek = function (ms) { var S = active && slots[active]; if (S && S.w) S.w.seekTo(Math.max(0, ms)); };
  window.scVolume = function (v) { volume = v; for (var k in slots) if (slots[k].w && (k === active)) slots[k].w.setVolume(v); };
  window.scFade = function (ms) { fadeMs = Math.max(0, Math.min(12000, ms || 0)); };
  window.scShuffle = function (on) { shuffle = !!on; };
  window.scActive = function () { return active || ""; };

  setInterval(report, 250);
  post({ type: "page" });
})();
</script>
</body>
</html>
""";
    }
}
