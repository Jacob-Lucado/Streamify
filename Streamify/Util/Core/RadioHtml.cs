namespace Streamify.Util.Core
{
    /// <summary>The page the radio plays in.</summary>
    internal static class RadioHtml
    {
        public const string Page = """
<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><title>Radio</title></head>
<body>
<script>
(function () {
  "use strict";
  var post = function (m) { try { window.chrome.webview.postMessage(m); } catch (e) { } }, a = null, ref = "", vol = 0.7, last = 0, still = 0;
  function drop() { var old = a; a = null; ref = ""; if (old) { old.onerror = old.onended = null; try { old.pause(); old.removeAttribute("src"); old.load(); } catch (e) { } } }
  window.rStop = drop;
  window.rVolume = function (v) { vol = Math.max(0, Math.min(1, v / 100)); if (a) a.volume = vol; };
  window.rPlay = function (url, mine) {
    drop(); var me = a = new Audio(); ref = mine; last = -1; still = 0; me.volume = vol; me.preload = "auto";
    var bad = function () { if (a === me) { drop(); post({ type: "bad", ref: mine }); } };
    me.onerror = bad; me.onended = bad; me.src = url; me.play().catch(function (e) { if (e && e.name !== "AbortError") bad(); });
  };
  setInterval(function () {
    if (!a) return; var t = a.currentTime, moving = t > last + 0.01; last = t; still = moving ? 0 : still + 1;
    post({ type: "state", ref: ref, playing: !a.paused && still < 4 && t > 0, at: t });
    if (still === 60) { var r = ref; drop(); post({ type: "bad", ref: r }); } // no sound for 15 seconds
  }, 250);
  post({ type: "page" });
})();
</script>
</body>
</html>
""";
    }
}
