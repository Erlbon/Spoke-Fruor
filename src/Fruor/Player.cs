// The list being played and libVLC's one player. Everything here runs on one thread of its own: libVLC's stop waits for
// its video output, which talks to the window's thread, so calling it from there can hang.
using System.Collections.Concurrent;
using System.Text.Json;

namespace Fruor;

internal sealed class Player
{
    private readonly BlockingCollection<Command> _commands = new();
    private readonly List<nint> _items = new();
    private readonly nint _window;
    private readonly Action<bool, bool> _video;
    private readonly Func<string?> _cropRatio;
    private readonly Action<int>? _channelChanged;
    private readonly Action<IReadOnlyList<string>, int>? _channelsLoaded;
    private readonly Action<bool>? _muteChanged;
    private readonly Action<bool>? _subsChanged;
    private readonly Action<bool, bool, string?, double, double, bool>? _playbackChanged;
    private readonly Action<bool, bool>? _favStateChanged;
    private readonly Action<int, bool, bool>? _tvPrefsLoaded;
    private readonly Action<IReadOnlyList<EpgItem>>? _epgLoaded;
    private readonly Action<string>? _osd;
    private readonly Action<string> _write;
    private string[] _displayNames = Array.Empty<string>();
    private nint _vlc, _player;
    private int _index;
    private bool _wanted;      // playing was asked for, so the end of one item starts the next
    private bool _raisePending;
    private bool _videoVisible;
    private long _startedAtMs;
    private double? _pendingStartAt;
    private bool _cropInitialized;
    private string? _appliedCrop;
    private float _brightness = 1f, _contrast = 1f, _saturation = 1f;
    private bool _adjustEnabled;
    private string _last = "";

    public Player(nint window, Action<bool, bool> video, Func<string?> cropRatio, Action<string> write,
        Action<int>? channelChanged = null, Action<IReadOnlyList<string>, int>? channelsLoaded = null,
        Action<string>? osd = null, Action<bool>? muteChanged = null, Action<bool>? subsChanged = null,
        Action<bool, bool, string?, double, double, bool>? playbackChanged = null,
        Action<bool, bool>? favStateChanged = null,
        Action<int, bool, bool>? tvPrefsLoaded = null,
        Action<IReadOnlyList<EpgItem>>? epgLoaded = null)
    {
        _window = window;
        _video = video;
        _cropRatio = cropRatio;
        _write = write;
        _channelChanged = channelChanged;
        _channelsLoaded = channelsLoaded;
        _osd = osd;
        _muteChanged = muteChanged;
        _subsChanged = subsChanged;
        _playbackChanged = playbackChanged;
        _favStateChanged = favStateChanged;
        _tvPrefsLoaded = tvPrefsLoaded;
        _epgLoaded = epgLoaded;
    }

    public void Send(Command command) => _commands.Add(command);

    public void Run()
    {
        _vlc = LibVlc.libvlc_new(0, 0);
        if (_vlc == 0) throw new InvalidOperationException("VLC's engine did not start.");
        _player = LibVlc.libvlc_media_player_new(_vlc);
        LibVlc.libvlc_media_player_set_hwnd(_player, _window);
        LibVlc.libvlc_video_set_mouse_input(_player, 0);
        LibVlc.libvlc_video_set_key_input(_player, 0);
        _write("{\"event\":\"ready\"}");

        while (true)
        {
            if (_commands.TryTake(out Command? command, 250))
            {
                if (command.Cmd == "quit") break;
                Do(command);
            }
            Tick();
        }

        LibVlc.libvlc_media_player_stop(_player);
        Clear();
        LibVlc.libvlc_media_player_release(_player);
        LibVlc.libvlc_release(_vlc);
    }

    private void Do(Command c)
    {
        switch (c.Cmd)
        {
            case "open" when c.Items is { Length: > 0 }:
                Clear();
                for (int i = 0; i < c.Items.Length; i++)
                {
                    string item = c.Items[i];
                    nint media = item.Contains("://") ? LibVlc.libvlc_media_new_location(_vlc, item) : LibVlc.libvlc_media_new_path(_vlc, item);
                    if (c.Options != null && i < c.Options.Length && c.Options[i] is { Length: > 0 } opts)
                    {
                        foreach (string rawOpt in opts)
                            if (TrySafeMediaOption(rawOpt, out string safeOpt))
                                LibVlc.libvlc_media_add_option(media, safeOpt);
                    }
                    _items.Add(media);
                }
                string[] displayNames = new string[c.Items.Length];
                for (int i = 0; i < c.Items.Length; i++)
                    displayNames[i] = c.Names != null && i < c.Names.Length && !string.IsNullOrWhiteSpace(c.Names[i])
                        ? c.Names[i]
                        : Path.GetFileNameWithoutExtension(c.Items[i]);
                _displayNames = displayNames;
                _channelsLoaded?.Invoke(displayNames, c.Index);
                _pendingStartAt = c.StartAt is > 0 ? c.StartAt : null;
                Start(c.Index);
                break;
            case "jump":
                Start(c.Index);
                break;
            case "disc" when c.Drive is { Length: > 0 }:
                OpenDisc(c.Drive, c.Index);
                break;
            case "play":
                if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Paused) LibVlc.libvlc_media_player_set_pause(_player, 0);
                else Start(_index);
                _wanted = true;
                _raisePending = true;
                break;
            case "playpause":
                if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Playing) LibVlc.libvlc_media_player_set_pause(_player, 1);
                else if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Paused) LibVlc.libvlc_media_player_set_pause(_player, 0);
                else Start(_index);
                break;
            case "pause":
                LibVlc.libvlc_media_player_set_pause(_player, 1);
                break;
            case "stop":
                _wanted = false;
                LibVlc.libvlc_media_player_stop(_player);
                break;
            case "next":
                Start(_index + 1);
                break;
            case "previous":
                // as a CD player: back to the start of this one first, to the one before only in its first 3 seconds
                if (LibVlc.libvlc_media_player_get_time(_player) > 3000 && LibVlc.libvlc_media_player_is_seekable(_player) != 0)
                    LibVlc.libvlc_media_player_set_time(_player, 0);
                else Start(_index - 1);
                break;
            case "seek":
                if (LibVlc.libvlc_media_player_is_seekable(_player) != 0)
                    LibVlc.libvlc_media_player_set_time(_player, (long)(Math.Max(0, c.Seconds) * 1000));
                break;
            case "seekdelta":
                if (LibVlc.libvlc_media_player_is_seekable(_player) != 0)
                {
                    long cur = Math.Max(0, LibVlc.libvlc_media_player_get_time(_player));
                    long len = Math.Max(0, LibVlc.libvlc_media_player_get_length(_player));
                    long target = cur + (long)(c.Seconds * 1000);
                    target = len > 0 ? Math.Clamp(target, 0, len) : Math.Max(0, target);
                    LibVlc.libvlc_media_player_set_time(_player, target);
                }
                break;
            case "tone":
                SetTone(c.Bass, c.Treble);
                break;
            case "picture":
                _brightness = Math.Clamp(c.Brightness ?? _brightness, 0.4f, 1.8f);
                _contrast = Math.Clamp(c.Contrast ?? _contrast, 0.4f, 1.8f);
                _saturation = Math.Clamp(c.Saturation ?? _saturation, 0f, 2f);
                ApplyPicture();
                break;
            case "volume" when c.Volume is int vol:
                vol = Math.Clamp(vol, 0, 100);
                LibVlc.libvlc_audio_set_mute(_player, vol == 0 ? 1 : 0);
                if (vol > 0) LibVlc.libvlc_audio_set_volume(_player, vol);
                _muteChanged?.Invoke(vol == 0);
                _osd?.Invoke(vol == 0 ? "MUTED" : $"VOL {vol}%");
                break;
            case "mute":
                int nextMute = LibVlc.libvlc_audio_get_mute(_player) == 0 ? 1 : 0;
                LibVlc.libvlc_audio_set_mute(_player, nextMute);
                _muteChanged?.Invoke(nextMute != 0);
                _osd?.Invoke(nextMute != 0 ? "MUTED" : "SOUND ON");
                break;
            case "subtitles":
                CycleSubtitles();
                break;
            case "favstate":
                _favStateChanged?.Invoke(c.FavMode == true, c.Starred == true);
                break;
            case "tvprefs":
                _tvPrefsLoaded?.Invoke(c.Glass ?? 70, c.Fill ?? true, c.Glow ?? true);
                break;
            case "epg":
                EpgItem[] epgList = c.Epg ?? Array.Empty<EpgItem>();
                _epgLoaded?.Invoke(epgList);
                if (epgList.Length > 0)
                {
                    EpgItem nowItem = epgList[0];
                    string span = !string.IsNullOrEmpty(nowItem.Start) && !string.IsNullOrEmpty(nowItem.End)
                        ? $" ({nowItem.Start}-{nowItem.End})" : "";
                    _osd?.Invoke($"NOW: {nowItem.Title}{span}");
                }
                break;
        }
    }

    private void ApplyPicture()
    {
        bool custom = MathF.Abs(_brightness - 1f) > 0.01f || MathF.Abs(_contrast - 1f) > 0.01f || MathF.Abs(_saturation - 1f) > 0.01f;
        if (custom || _adjustEnabled)
        {
            LibVlc.libvlc_video_set_adjust_int(_player, LibVlc.AdjustEnable, custom ? 1 : 0);
            _adjustEnabled = custom;
            if (custom)
            {
                LibVlc.libvlc_video_set_adjust_float(_player, LibVlc.AdjustBrightness, _brightness);
                LibVlc.libvlc_video_set_adjust_float(_player, LibVlc.AdjustContrast, _contrast);
                LibVlc.libvlc_video_set_adjust_float(_player, LibVlc.AdjustSaturation, _saturation);
            }
        }
    }

    private void CycleSubtitles()
    {
        var tracks = LibVlc.SubtitleTracks(_player);
        if (tracks.Count == 0) { _subsChanged?.Invoke(false); _osd?.Invoke("NO SUBS"); return; }
        int cur = LibVlc.libvlc_video_get_spu(_player);
        int pos = tracks.FindIndex(t => t.Id == cur);
        var next = tracks[(pos + 1) % tracks.Count];
        LibVlc.libvlc_video_set_spu(_player, next.Id);
        _subsChanged?.Invoke(next.Id >= 0);
        _osd?.Invoke(next.Id < 0 ? "SUBS OFF" : $"SUB: {next.Name}");
    }

    private void OpenDisc(string drive, int index)
    {
        Clear();
        nint disc = LibVlc.libvlc_media_new_location(_vlc, "cdda:///" + drive.TrimEnd('\\') + "/");
        LibVlc.libvlc_media_parse_with_options(disc, LibVlc.ParseNetwork, 15000);
        for (int waited = 0; waited < 15000 && LibVlc.libvlc_media_get_parsed_status(disc) == 0; waited += 100) Thread.Sleep(100);
        _items.AddRange(SubItems(disc));
        LibVlc.libvlc_media_release(disc);
        if (_items.Count == 0) _write(Json(new { @event = "error", text = "No audio tracks in drive " + drive + "." }));
        else Start(index);
    }

    private static List<nint> SubItems(nint media)
    {
        var found = new List<nint>();
        nint list = LibVlc.libvlc_media_subitems(media);
        if (list == 0) return found;
        LibVlc.libvlc_media_list_lock(list);
        for (int i = 0; i < LibVlc.libvlc_media_list_count(list); i++) found.Add(LibVlc.libvlc_media_list_item_at_index(list, i));
        LibVlc.libvlc_media_list_unlock(list);
        LibVlc.libvlc_media_list_release(list);
        return found;
    }

    private void Start(int index)
    {
        if (_items.Count == 0) return;
        _index = ((index % _items.Count) + _items.Count) % _items.Count;
        _wanted = true;
        _raisePending = true;
        _startedAtMs = Environment.TickCount64;
        _epgLoaded?.Invoke(Array.Empty<EpgItem>());
        _channelChanged?.Invoke(_index);
        LibVlc.libvlc_media_player_stop(_player);
        LibVlc.libvlc_media_player_set_media(_player, _items[_index]);
        LibVlc.libvlc_media_player_play(_player);
    }

    private void SetTone(float bass, float treble)
    {
        if (bass == 0 && treble == 0)
        {
            LibVlc.libvlc_media_player_set_equalizer(_player, 0);
            return;
        }
        nint flat = LibVlc.libvlc_audio_equalizer_new_from_preset(0);
        foreach ((uint band, float amp) in Tone.Bands(bass, treble))
            LibVlc.libvlc_audio_equalizer_set_amp_at_index(flat, amp, band);
        LibVlc.libvlc_media_player_set_equalizer(_player, flat);
        LibVlc.libvlc_audio_equalizer_release(flat);
    }

    private void Tick()
    {
        int state = LibVlc.libvlc_media_player_get_state(_player);
        if (_wanted && state is LibVlc.Ended or LibVlc.Error) Finished(state);

        state = LibVlc.libvlc_media_player_get_state(_player);
        bool video = state is LibVlc.Playing or LibVlc.Paused && LibVlc.libvlc_media_player_has_vout(_player) > 0;
        if (video)
        {
            string? crop = _cropRatio();
            if (!_cropInitialized || !string.Equals(crop, _appliedCrop, StringComparison.Ordinal))
            {
                LibVlc.libvlc_video_set_crop_geometry(_player, crop);
                _appliedCrop = crop;
                _cropInitialized = true;
                if (_adjustEnabled) ApplyPicture();
            }
        }
        else if (state is not (LibVlc.Opening or LibVlc.Buffering))
        {
            _cropInitialized = false;
            _appliedCrop = null;
        }
        // Keep the TV window steady while tuning/switching channels: right after stop()+play(), libVLC can
        // briefly report Stopped, NothingSpecial, Opening, Buffering, or Playing (has_vout == 0) before video opens.
        long sinceStart = Environment.TickCount64 - _startedAtMs;
        bool tuning = _wanted && (state is LibVlc.NothingSpecial or LibVlc.Opening or LibVlc.Buffering
            || (state is LibVlc.Stopped or LibVlc.Playing && !video && sinceStart < 5000));
        if (video)
        {
            _videoVisible = true;
            bool raise = _raisePending;
            if (raise) _raisePending = false;
            _video(true, raise);
        }
        else if (!tuning)
        {
            _videoVisible = false;
            _video(false, false);
        }
        else if (_videoVisible)
        {
            _video(true, false);
        }

        nint media = _items.Count > 0 ? _items[_index] : 0;
        bool playing = state is LibVlc.Playing or LibVlc.Opening or LibVlc.Buffering;
        bool paused = state == LibVlc.Paused;
        string? title = media == 0 ? null : LibVlc.Meta(media, LibVlc.MetaNowPlaying) ?? LibVlc.Meta(media, LibVlc.MetaTitle);
        string? displayTitle = _index >= 0 && _index < _displayNames.Length && !string.IsNullOrWhiteSpace(_displayNames[_index])
            ? _displayNames[_index] : title;
        double position = Math.Max(0, LibVlc.libvlc_media_player_get_time(_player) / 1000.0);
        double length = Math.Max(0, LibVlc.libvlc_media_player_get_length(_player) / 1000.0);
        bool seekable = LibVlc.libvlc_media_player_is_seekable(_player) != 0;
        if (_pendingStartAt is double targetSec && playing && seekable && length > targetSec + 10)
        {
            _pendingStartAt = null;
            LibVlc.libvlc_media_player_set_time(_player, (long)(targetSec * 1000));
            position = targetSec;
            _osd?.Invoke($"RESUMED {FormatTime(targetSec)}  (R: RESTART)");
        }
        else if (_pendingStartAt != null && sinceStart > 8000)
        {
            _pendingStartAt = null;
        }
        string now = Json(new
        {
            @event = "state",
            playing,
            paused,
            index = _index,
            count = _items.Count,
            title,
            artist = media == 0 ? null : LibVlc.Meta(media, LibVlc.MetaArtist),
            position = (long)position,
            length = (long)length,
            seekable,
            video,
        });
        if (now == _last) return;
        _last = now;
        _playbackChanged?.Invoke(playing, paused, displayTitle, position, length, seekable);
        _write(now);
    }

    /// <summary>An item ended or failed: a station's .pls or .m3u turns into what it names; otherwise the next one.</summary>
    private void Finished(int state)
    {
        List<nint> named = SubItems(_items[_index]);
        if (named.Count > 0)
        {
            LibVlc.libvlc_media_release(_items[_index]);
            _items.RemoveAt(_index);
            _items.InsertRange(_index, named);
            Start(_index);
            return;
        }
        // a dead address "ends" like a finished song does: stop cleanly on failure instead of cascading through dead streams
        if (state == LibVlc.Error || !LibVlc.Decoded(_items[_index]))
        {
            _write(Json(new { @event = "error", text = "This could not be played." }));
            _wanted = false;
            LibVlc.libvlc_media_player_stop(_player);
            return;
        }
        if (_index + 1 < _items.Count) Start(_index + 1);
        else
        {
            _wanted = false;
            LibVlc.libvlc_media_player_stop(_player);
        }
    }

    private void Clear()
    {
        _wanted = false;
        LibVlc.libvlc_media_player_stop(_player);
        foreach (nint item in _items) LibVlc.libvlc_media_release(item);
        _items.Clear();
        _displayNames = Array.Empty<string>();
        _index = 0;
    }

    private static bool TrySafeMediaOption(string? raw, out string option)
    {
        option = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string trimmed = raw.Trim().TrimStart(':');
        if (trimmed.IndexOfAny(['\r', '\n', '\0']) >= 0) return false;
        bool allowed = trimmed.StartsWith("http-user-agent=", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http-referrer=", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("http-reconnect", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http-reconnect=", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("rtsp-user=", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("rtsp-pwd=", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("network-caching=", StringComparison.OrdinalIgnoreCase);
        if (!allowed) return false;
        option = ":" + trimmed;
        return true;
    }

    private static string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>Bass and treble knobs, in decibels, on libVLC's ten equalizer bands (60 Hz to 16 kHz).</summary>
internal static class Tone
{
    public static IEnumerable<(uint Band, float Amp)> Bands(float bass, float treble)
    {
        yield return (0, bass);
        yield return (1, bass);
        yield return (2, bass / 2);
        yield return (6, treble / 2);
        yield return (7, treble);
        yield return (8, treble);
        yield return (9, treble);
    }
}
