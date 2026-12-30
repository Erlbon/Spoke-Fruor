# Spoke-Fruor

A standalone 1968 walnut-and-chrome television and media Spoke for Roda, and the playback engine behind Roda's Media
room receiver deck: local files, folders, audio CDs, internet radio, M3U playlists, and Xtream Codes Live TV & Movies,
through VLC's engine (libVLC). Spoke-Fruor is a program of its own (`fruor.exe`); Roda loads none of its code.

## Standalone mode

    fruor.exe [file-or-url ...]

When launched without `--vlc` (for example from Roda's Spokes page or directly), `fruor.exe` locates `libvlc.dll`
automatically, opens the walnut TV window, shares saved Favourites, playlists, Xtream credentials, and TV preferences
with Roda's Media deck, and provides a built-in Library window (`O` key or the bottom-left folder tab).

## For Roda (pipe mode)

    fruor.exe --vlc <folder holding libvlc.dll> [--soundfont <file.sf2>] [--ytdlp <yt-dlp.exe>] [--no-loudness]

Commands are JSON lines on standard input; events are JSON lines on standard output, both UTF-8. It quits when its
input closes. Fields are only added.

| Command | Fields | What |
|---|---|---|
| `open` | `items` (paths or URLs), `names` (optional), `options` (optional per-item VLC options), `artUrls` (optional), `lyricsUrls` (optional), `index`, `startAt` (optional resume seconds) | Plays the list from `index` |
| `epg` | `epg` (array of `{ start, end, pct, title, desc }`) | Updates Now/Next & Full TV Guide (`E` key) on the channel flyout |
| `jump` | `index` | Tunes directly to an item in the loaded list |
| `disc` | `drive` (`D:`), `index` | Plays an audio CD |
| `play`, `pause`, `playpause`, `stop`, `next`, `previous` | | Transport controls |
| `seek`, `seekdelta` | `seconds` | Absolute or relative seek when seekable |
| `tone` | `bass`, `treble` (decibels, -12 to 12), `preset` (`flat`, `loudness`, `vinyl`, `latenight`) | Equalizer tone & vintage receiver EQ presets |
| `sleep` | `seconds` (`0` = off) | Bedside sleep timer (30 s fade-out → CRT power-off collapse) |
| `picture` | `brightness`, `contrast`, `saturation` | Live video colour adjustments |
| `volume`, `mute`, `subtitles` | `volume` (0–100) | Audio & subtitle track cycling |
| `favstate` | `favMode`, `starred` | Syncs channel flyout Favourites state |
| `tvprefs` | `glass` (0–100), `fill`, `glow`, `scanlines` (optional), `silent` (optional), `showMusic` (optional), `onlineLyrics` (optional) | Restores TV flyout, scanlines, CRT power sounds & music/lyrics preferences |
| `tracker` | `drive` (`amiga`, `mute`, `solo`), `index` (channel) | Controls `libopenmpt` Amiga 500 filter & per-channel mute/solo |
| `quit` | | Exits cleanly |

| Event | Fields |
|---|---|
| `ready` | |
| `state` | `playing`, `paused`, `index`, `count`, `title`, `artist`, `position`, `length` (seconds), `seekable`, `video` |
| `favtoggle` | User toggled favourite on the current channel from the TV flyout |
| `favmode` | User toggled `ALL` / `FAVS` from the TV flyout |
| `tvprefs` | `glass`, `fill`, `glow` |
| `error` | `text` |

## Packaging

    pwsh -File pack.ps1

Builds both the self-contained archive (`Spoke-Fruor-<ver>-win-x64.zip`) and the framework-dependent archive
(`Spoke-Fruor-<ver>-win-x64-net10.zip`) for Roda's shared .NET 10 runtime, plus `SHA256SUMS` under `release/`.

## Licence

Apache 2.0. libVLC (LGPL 2.1 or later) is not part of this repository and is not shipped with it: see
`THIRD-PARTY-NOTICES.md`.
