namespace Streamify.Util.Core
{
    /// <summary>
    /// The page inside the guest player: SoundCloud's and YouTube's own embedded players, one song at a time. Guests decides
    /// what plays. This page does it and reports back.
    /// </summary>
    internal static class GuestPage
    {
        public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="referrer" content="strict-origin-when-cross-origin">
<title>Guest player</title>
<style>
  html, body { margin: 0; height: 100%; background: #0f1724; overflow: hidden; }
  #box, #box iframe { position: absolute; inset: 0; width: 100%; height: 100%; border: 0; }
</style>
</head>
<body>
<div id="box"></div>
<script>
(function () {
  "use strict";
  var box = document.getElementById("box"), post = function (m) { try { window.chrome.webview.postMessage(m); } catch (e) { } };
  var now = null, volume = 60, libs = {};
  // each library loads the first time it's needed
  function lib(name, src, test) {
    return libs[name] || (libs[name] = new Promise(function (yes, no) {
      var s = document.createElement("script"); s.src = src; s.onerror = function () { libs[name] = null; no(); }; document.head.appendChild(s);
      var n = 0, t = setInterval(function () { if (test()) { clearInterval(t); yes(); } else if (n++ > 150) { clearInterval(t); libs[name] = null; no(); } }, 100);
    }));
  }
  function mine(g) { return now === g; }
  function bad(g, why) { if (mine(g) && !g.over) { g.over = true; post({ type: "bad", ref: g.ref, reason: why }); } }
  function end(g) { if (mine(g) && !g.over) { g.over = true; post({ type: "end", ref: g.ref }); } }
  function clear() { var g = now; now = null; if (g) { clearInterval(g.t); try { g.stop && g.stop(); } catch (e) { } } box.innerHTML = ""; }
  function every(g, read) { g.t = setInterval(function () { if (mine(g)) read(function (playing, at, all) { if (mine(g) && !g.over) post({ type: "state", ref: g.ref, playing: playing, position: Math.round(at || 0), duration: Math.round(all || 0) }); }); }, 250); }

  function soundcloud(g, url) {
    lib("sc", "https://w.soundcloud.com/player/api.js", function () { return window.SC && SC.Widget; }).then(function () {
      if (!mine(g)) return;
      var f = document.createElement("iframe"); f.allow = "autoplay; encrypted-media";
      f.src = "https://w.soundcloud.com/player/?url=" + encodeURIComponent(url) + "&auto_play=false&visual=true&color=%234da3ff&show_comments=false&show_reposts=false&show_teaser=false&hide_related=true&buying=false&sharing=false&download=false";
      box.appendChild(f);
      var w = SC.Widget(f), ev = SC.Widget.Events, all = 0;
      g.play = function () { w.play(); }; g.pause = function () { w.pause(); }; g.seek = function (ms) { w.seekTo(ms); }; g.volume = function (v) { w.setVolume(v); }; g.stop = function () { w.pause(); };
      w.bind(ev.READY, function () {
        w.getCurrentSound(function (s) {
          if (!mine(g)) return;
          if (!s) return bad(g, "missing"); if (s.policy === "BLOCK") return bad(g, "blocked"); if (s.policy === "SNIP") return bad(g, "preview");
          all = s.duration || 0; w.setVolume(volume); w.play();
          every(g, function (send) { w.isPaused(function (p) { w.getPosition(function (at) { send(!p, at, all); }); }); });
        });
      });
      w.bind(ev.FINISH, function () { end(g); }); w.bind(ev.ERROR, function () { bad(g, "error"); });
    }, function () { bad(g, "offline"); });
  }

  function youtube(g, id) {
    lib("yt", "https://www.youtube.com/iframe_api", function () { return window.YT && YT.Player; }).then(function () {
      if (!mine(g)) return;
      var d = document.createElement("div"); box.appendChild(d);
      var p = new YT.Player(d, { width: "100%", height: "100%", videoId: id, playerVars: { autoplay: 1, controls: 1, rel: 0, playsinline: 1, iv_load_policy: 3, origin: location.origin }, events: {
        onReady: function () {
          if (!mine(g)) return;
          p.setVolume(volume); p.playVideo();
          every(g, function (send) { send(p.getPlayerState() === 1, p.getCurrentTime() * 1000, p.getDuration() * 1000); });
        },
        onStateChange: function (e) { if (e.data === 0) end(g); },
        onError: function (e) { bad(g, e.data === 100 ? "missing" : e.data === 101 || e.data === 150 ? "noembed" : "error" + e.data); } } });
      g.play = function () { p.playVideo(); }; g.pause = function () { p.pauseVideo(); }; g.seek = function (ms) { p.seekTo(ms / 1000, true); }; g.volume = function (v) { p.setVolume(v); }; g.stop = function () { p.destroy(); };
    }, function () { bad(g, "offline"); });
  }

  window.gLoad = function (kind, what, ref) { clear(); var g = now = { ref: ref }; (kind === "YouTube" ? youtube : soundcloud)(g, what); };
  window.gStop = clear;
  ["play", "pause", "seek"].forEach(function (n) { window["g_" + n] = function (x) { if (now && now[n]) now[n](x); }; });
  window.gVolume = function (v) { volume = v; if (now && now.volume) now.volume(v); };
  post({ type: "page" });
})();
</script>
</body>
</html>
""";
    }
}
