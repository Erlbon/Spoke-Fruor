# Spoke-Fruor

The player behind Roda's tape and CD deck: files, folders, audio CDs, internet radio and IPTV streams, with sound and
video, through VLC's engine (libVLC). Spoke-Fruor is a program of its own (`fruor.exe`); Roda loads none of its code.

## For Roda

    fruor.exe --vlc <folder holding libvlc.dll>

Commands are JSON lines on standard input; events are JSON lines on standard output, both UTF-8. It quits when its
input closes. Fields are only added.

| Command | Fields | What |
|---|---|---|
| `open` | `items` (paths or URLs), `index` | Plays the list from `index` |
| `disc` | `drive` (`D:`), `index` | Plays an audio CD |
| `play`, `pause`, `stop`, `next`, `previous` | | |
| `seek` | `seconds` | When the item can be wound |
| `tone` | `bass`, `treble` (decibels, -12 to 12) | |
| `quit` | | |

| Event | Fields |
|---|---|
| `ready` | |
| `state` | `playing`, `paused`, `index`, `count`, `title`, `artist`, `position`, `length` (seconds), `seekable`, `video` |
| `error` | `text` |

A film's picture shows in a window of its own, titled "Roda deck", on the screen of a drawn wooden television.
Closing the window stops the film.

## Licence

Apache 2.0. libVLC (LGPL 2.1 or later) is not part of this repository and is not shipped with it: see
`THIRD-PARTY-NOTICES.md`.
