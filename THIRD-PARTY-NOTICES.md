# Third-party notices

## libVLC

Spoke-Fruor plays audio, video, MIDI, and chiptunes through libVLC, the engine of VLC media player, by the VideoLAN
team, under the GNU Lesser General Public License 2.1 or later. No VLC file is in this repository or its releases:
VideoLAN's own build is downloaded from VideoLAN when the user asks for it, and loaded at run time.
Source: https://www.videolan.org/vlc/
The function declarations in `src/Fruor/LibVlc.cs` follow libVLC's headers.

## libopenmpt

Spoke-Fruor carries `libopenmpt.dll` (v0.8.11) by the OpenMPT Project Developers and Contributors for bit-accurate
tracker module playback (`.mod`, `.s3m`, `.xm`, `.it`, `.mptm`, `.mo3`, `.med`, etc.), licensed under the BSD 3-Clause
License. Source: https://lib.openmpt.org/
