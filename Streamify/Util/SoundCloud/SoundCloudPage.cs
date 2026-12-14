namespace Streamify.Util.SoundCloud
{
    /// <summary>
    /// The page inside the SoundCloud player window. It embeds SoundCloud's official player and reports what it's playing
    /// to Streamify once a second (and right away on play, pause, finish and errors) through chrome.webview.postMessage.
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
  #wrap { position: absolute; inset: 0; }
  iframe { border: 0; width: 100%; height: 100%; display: block; }
  #empty { position: absolute; inset: 0; display: grid; place-items: center; text-align: center; padding: 32px; }
  #empty b { color: #cdd9e8; font-size: 16px; display: block; margin-bottom: 6px; }
</style>
<script src="https://w.soundcloud.com/player/api.js"></script>
</head>
<body>
<div id="empty"><div><b>Nothing loaded yet</b>Paste a SoundCloud playlist, your likes or a track above and press Play.</div></div>
<div id="wrap"></div>
<script>
(function () {
  "use strict";
  var post = function (m) { try { window.chrome.webview.postMessage(m); } catch (e) { } };
  var w = null, frame = null;
  var EV = function () { return SC.Widget.Events; };

  function report() {
    if (!w) return;
    w.getCurrentSound(function (s) {
      w.getPosition(function (p) {
        w.isPaused(function (paused) {
          w.getCurrentSoundIndex(function (i) {
            post({ type: "state", playing: !paused, position: Math.round(p || 0), index: i || 0,
              sound: s ? { id: s.id, title: s.title || "", user: (s.user && s.user.username) || "", artwork: s.artwork_url || (s.user && s.user.avatar_url) || null,
                           url: s.permalink_url || null, duration: s.duration || 0 } : null });
          });
        });
      });
    });
  }

  function bind() {
    var ev = EV();
    [ev.READY, ev.PLAY, ev.PAUSE, ev.FINISH, ev.ERROR].forEach(function (e) { try { w.unbind(e); } catch (x) { } });
    w.bind(ev.READY, function () { post({ type: "ready" }); report(); });
    w.bind(ev.PLAY, report);
    w.bind(ev.PAUSE, report);
    w.bind(ev.FINISH, function () { report(); post({ type: "finish" }); });
    w.bind(ev.ERROR, function () { post({ type: "error", message: "SoundCloud couldn't play that (it may be private, removed or blocked in your country)." }); });
  }

  function src(url, autoPlay) {
    return "https://w.soundcloud.com/player/?url=" + encodeURIComponent(url) + "&auto_play=" + (autoPlay ? "true" : "false") +
      "&visual=true&color=%234da3ff&show_comments=false&show_reposts=false&show_teaser=false&hide_related=true&buying=false&sharing=false&download=false";
  }

  window.scLoad = function (url, autoPlay, skipTo) {
    document.getElementById("empty").style.display = "none";
    if (!w) {
      frame = document.createElement("iframe");
      frame.allow = "autoplay; encrypted-media";
      frame.src = src(url, autoPlay);
      document.getElementById("wrap").appendChild(frame);
      w = SC.Widget(frame);
      bind();
      if (skipTo > 0) w.bind(EV().READY, function once() { w.skip(skipTo); if (autoPlay) w.play(); });
      return;
    }
    w.load(url, { auto_play: !!autoPlay, visual: true, color: "#4da3ff", show_comments: false, show_teaser: false, hide_related: true,
      callback: function () { bind(); if (skipTo > 0) w.skip(skipTo); if (autoPlay) w.play(); post({ type: "ready" }); report(); } });
  };
  window.scPlay = function () { if (w) w.play(); };
  window.scPause = function () { if (w) w.pause(); };
  window.scNext = function () { if (w) w.next(); };
  window.scVolume = function (v) { if (w) w.setVolume(v); };

  setInterval(report, 1000);
  post({ type: "page" });
})();
</script>
</body>
</html>
""";
    }
}
