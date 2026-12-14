# Notice

Streamify is a modified version of **Songify** (https://github.com/songify-rocks/Songify), copyright its authors,
licensed under the GNU General Public License v3.0. Streamify is released under the same license (see `LICENSE`).

The first commit in this repository is an unmodified copy of Songify at upstream commit
`200d83d0040aadc686a8e9095dbe6632fa78f7b4` (December 8, 2026). Every later commit is a Streamify change, so
`git log` and `git diff` against that commit show exactly what was modified and when.

## Main changes from Songify

- Renamed to Streamify throughout (project, namespaces, assembly, text in every language, file names, icons).
- The online side moved from songify.rocks to Steam Value Checker (steamvaluechecker.com): sign-in token, song and
  queue upload, cloud settings sync, status checks, the update feed and the manual Twitch login page.
- No Premium tier; all features are free.
- Usage telemetry is no longer sent.
- Twitch login uses Steam Value Checker's Twitch app, loaded at startup instead of built in.
- New default look matching Steam Value Checker (colors and accent), and a new logo and icons.
- SoundCloud added as a music source.
