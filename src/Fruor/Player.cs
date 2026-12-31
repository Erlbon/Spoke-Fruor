// The list being played and libVLC's one player. Everything here runs on one thread of its own: libVLC's stop waits for
// its video output, which talks to the window's thread, so calling it from there can hang.
using System.Collections.Concurrent;
using System.Text.Json;

namespace Fruor;

internal sealed class Player
{
    private readonly BlockingCollection<Command> _commands = new();
    private readonly List<nint> _items = new();
    private readonly List<string> _sources = new();
    private readonly OpenMptEngine _tracker = new();
    private readonly nint _window;
    private readonly string? _soundFont;
    private readonly string? _ytDlpPath;
    private readonly Action<bool, bool> _video;
    private readonly Func<string?> _cropRatio;
    private readonly Action<int>? _channelChanged;
    private readonly Action<IReadOnlyList<string>, int>? _channelsLoaded;
    private readonly Action<bool>? _muteChanged;
    private readonly Action<bool>? _subsChanged;
    private readonly Action<bool, bool, string?, double, double, bool>? _playbackChanged;
    private readonly Action<bool, bool>? _favStateChanged;
    private readonly Action<int, bool, bool, bool?, bool?>? _tvPrefsLoaded;
    private readonly Action<IReadOnlyList<EpgItem>>? _epgLoaded;
    private readonly Action<MusicStageState?>? _musicChanged;
    private readonly Action<TrackerSnapshot?>? _trackerChanged;
    private readonly Action<string?, string?>? _liveCaptionChanged;
    private readonly Action<string>? _osd;
    private readonly Action<string> _write;
    private readonly bool _loudnessNorm;
    private string[] _displayNames = Array.Empty<string>();
    private string?[] _artUrls = Array.Empty<string?>();
    private string?[] _lyricsUrls = Array.Empty<string?>();
    private nint _resolvedMedia;
    private nint _vlc, _player;
    private int _index;
    private bool _wanted;      // playing was asked for, so the end of one item starts the next
    private bool _raisePending;
    private bool _videoVisible;
    private bool _usingTracker;
    private bool _showMusicCrt;
    private bool _onlineLyrics = true;
    private long _startedAtMs;
    private long _sleepAtMs;
    private int _sleepBaseVol = 85;
    private bool _sleepFading;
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
        Action<int, bool, bool, bool?, bool?>? tvPrefsLoaded = null,
        Action<IReadOnlyList<EpgItem>>? epgLoaded = null,
        Action<MusicStageState?>? musicChanged = null,
        Action<TrackerSnapshot?>? trackerChanged = null,
        Action<string?, string?>? liveCaptionChanged = null,
        string? soundFontPath = null,
        bool showMusicCrt = false,
        bool loudnessNorm = true,
        string? ytDlpPath = null)
    {
        _window = window;
        _soundFont = soundFontPath;
        _ytDlpPath = ytDlpPath;
        _showMusicCrt = showMusicCrt;
        _loudnessNorm = loudnessNorm;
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
        _musicChanged = musicChanged;
        _trackerChanged = trackerChanged;
        _liveCaptionChanged = liveCaptionChanged;
    }

    public void Send(Command command) => _commands.Add(command);

    public void Run()
    {
        _vlc = LibVlc.CreateInstance(_soundFont, _loudnessNorm);
        if (_vlc == 0) throw new InvalidOperationException("VLC's engine did not start.");
        _player = LibVlc.libvlc_media_player_new(_vlc);
        LibVlc.libvlc_media_player_set_hwnd(_player, _window);
        LibVlc.libvlc_video_set_mouse_input(_player, 0);
        LibVlc.libvlc_video_set_key_input(_player, 0);
        _write("{\"event\":\"ready\"}");

        while (true)
        {
            int waitMs = _usingTracker ? 32 : 250;
            if (_commands.TryTake(out Command? command, waitMs))
            {
                if (command.Cmd == "quit") break;
                Do(command);
            }
            Tick();
        }

        _tracker.Dispose();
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
                    _sources.Add(item);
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
                _artUrls = c.ArtUrls ?? Array.Empty<string?>();
                _lyricsUrls = c.LyricsUrls ?? Array.Empty<string?>();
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
                if (_usingTracker) { _tracker.SetPause(false); _wanted = true; _raisePending = true; break; }
                if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Paused) LibVlc.libvlc_media_player_set_pause(_player, 0);
                else Start(_index);
                _wanted = true;
                _raisePending = true;
                break;
            case "playpause":
                if (_usingTracker)
                {
                    if (_tracker.Playing) _tracker.SetPause(true);
                    else if (_tracker.Paused) _tracker.SetPause(false);
                    else Start(_index);
                    break;
                }
                if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Playing) LibVlc.libvlc_media_player_set_pause(_player, 1);
                else if (LibVlc.libvlc_media_player_get_state(_player) == LibVlc.Paused) LibVlc.libvlc_media_player_set_pause(_player, 0);
                else Start(_index);
                break;
            case "pause":
                if (_usingTracker) _tracker.SetPause(true);
                else LibVlc.libvlc_media_player_set_pause(_player, 1);
                break;
            case "stop":
                _wanted = false;
                if (_usingTracker) { _tracker.Stop(); _usingTracker = false; _trackerChanged?.Invoke(null); }
                _musicChanged?.Invoke(null);
                LibVlc.libvlc_media_player_stop(_player);
                break;
            case "next":
                Start(_index + 1);
                break;
            case "previous":
                if (_usingTracker)
                {
                    if (_tracker.Position > 3.0) _tracker.Seek(0);
                    else Start(_index - 1);
                    break;
                }
                // as a CD player: back to the start of this one first, to the one before only in its first 3 seconds
                if (LibVlc.libvlc_media_player_get_time(_player) > 3000 && LibVlc.libvlc_media_player_is_seekable(_player) != 0)
                    LibVlc.libvlc_media_player_set_time(_player, 0);
                else Start(_index - 1);
                break;
            case "seek":
                if (_usingTracker) { _tracker.Seek(c.Seconds); break; }
                if (LibVlc.libvlc_media_player_is_seekable(_player) != 0)
                    LibVlc.libvlc_media_player_set_time(_player, (long)(Math.Max(0, c.Seconds) * 1000));
                break;
            case "seekdelta":
                if (_usingTracker) { _tracker.Seek(_tracker.Position + c.Seconds); break; }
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
                SetTone(c.Bass, c.Treble, c.Preset);
                break;
            case "sleep":
                if (c.Seconds <= 0)
                {
                    _sleepAtMs = 0;
                    if (_sleepFading)
                    {
                        _sleepFading = false;
                        _tracker.SetVolume(_sleepBaseVol);
                        LibVlc.libvlc_audio_set_volume(_player, _sleepBaseVol);
                    }
                    _osd?.Invoke("SLEEP TIMER OFF");
                }
                else
                {
                    _sleepAtMs = Environment.TickCount64 + (long)(c.Seconds * 1000);
                    _sleepFading = false;
                    int mins = Math.Max(1, (int)Math.Round(c.Seconds / 60.0));
                    _osd?.Invoke($"SLEEP TIMER: {mins} MIN");
                }
                break;
            case "picture":
                _brightness = Math.Clamp(c.Brightness ?? _brightness, 0.4f, 1.8f);
                _contrast = Math.Clamp(c.Contrast ?? _contrast, 0.4f, 1.8f);
                _saturation = Math.Clamp(c.Saturation ?? _saturation, 0f, 2f);
                ApplyPicture();
                break;
            case "volume" when c.Volume is int vol:
                vol = Math.Clamp(vol, 0, 100);
                _tracker.SetVolume(vol);
                LibVlc.libvlc_audio_set_mute(_player, vol == 0 ? 1 : 0);
                if (vol > 0) LibVlc.libvlc_audio_set_volume(_player, vol);
                _muteChanged?.Invoke(vol == 0);
                _osd?.Invoke(vol == 0 ? "MUTED" : $"VOL {vol}%");
                break;
            case "mute":
                int nextMute = LibVlc.libvlc_audio_get_mute(_player) == 0 ? 1 : 0;
                _tracker.SetMuted(nextMute != 0);
                LibVlc.libvlc_audio_set_mute(_player, nextMute);
                _muteChanged?.Invoke(nextMute != 0);
                _osd?.Invoke(nextMute != 0 ? "MUTED" : "SOUND ON");
                break;
            case "subtitles":
                CycleSubtitles();
                break;
            case "livecaption":
                _liveCaptionChanged?.Invoke(c.Drive, c.Preset);
                break;
            case "addsub" when !string.IsNullOrWhiteSpace(c.Drive):
                if (LibVlc.AddSubtitleFile(_player, c.Drive))
                {
                    _subsChanged?.Invoke(true);
                    _osd?.Invoke($"SUB: {Path.GetFileName(c.Drive)}");
                }
                else
                {
                    _osd?.Invoke("COULD NOT LOAD SUB");
                }
                break;
            case "osd" when !string.IsNullOrWhiteSpace(c.Drive):
                _osd?.Invoke(c.Drive);
                break;
            case "favstate":
                _favStateChanged?.Invoke(c.FavMode == true, c.Starred == true);
                break;
            case "tvprefs":
                if (c.ShowMusic.HasValue) _showMusicCrt = c.ShowMusic.Value;
                if (c.OnlineLyrics.HasValue) _onlineLyrics = c.OnlineLyrics.Value;
                _tvPrefsLoaded?.Invoke(c.Glass ?? 70, c.Fill ?? true, c.Glow ?? true, c.Scanlines, c.Silent);
                break;
            case "tracker":
                if (_usingTracker)
                {
                    if (c.Drive == "amiga")
                    {
                        bool on = _tracker.ToggleAmigaFilter();
                        _osd?.Invoke(on ? "AMIGA 500 LPF: ON" : "AMIGA 500 LPF: OFF");
                    }
                    else if (c.Drive == "mute") _tracker.ToggleChannelMute(c.Index);
                    else if (c.Drive == "solo") _tracker.SoloChannel(c.Index);
                }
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
        _tracker.Stop();
        _usingTracker = false;
        _trackerChanged?.Invoke(null);
        _musicChanged?.Invoke(null);
        LibVlc.libvlc_media_player_stop(_player);

        string? src = _index < _sources.Count ? _sources[_index] : null;
        string? name = _index < _displayNames.Length ? _displayNames[_index] : null;
        if (OpenMptEngine.IsAvailable && OpenMptEngine.IsTrackerSource(src) && src != null && _tracker.Load(src, name))
        {
            _usingTracker = true;
            if (_pendingStartAt is double startSec && startSec > 0) { _tracker.Seek(startSec); _pendingStartAt = null; }
            _trackerChanged?.Invoke(_tracker.LatestSnapshot);
            return;
        }

        if (_resolvedMedia != 0) { LibVlc.libvlc_media_release(_resolvedMedia); _resolvedMedia = 0; }
        nint playMedia = _items[_index];
        if (src != null && WebChannelClient.IsWebChannelUrl(src))
        {
            _osd?.Invoke("TUNING WEB CHANNEL...");
            var (videoUrl, audioUrl, resolvedTitle) = WebChannelClient.ResolveDirectStream(_ytDlpPath, src);
            if (!string.IsNullOrEmpty(videoUrl))
            {
                _resolvedMedia = LibVlc.libvlc_media_new_location(_vlc, videoUrl);
                if (!string.IsNullOrEmpty(audioUrl))
                    LibVlc.libvlc_media_add_option(_resolvedMedia, ":input-slave=" + audioUrl);
                playMedia = _resolvedMedia;
                if (!string.IsNullOrWhiteSpace(resolvedTitle) && _index < _displayNames.Length)
                    _displayNames[_index] = resolvedTitle;
            }
            else
            {
                _write(Json(new { @event = "error", text = "Could not tune web channel (is yt-dlp installed?)." }));
                _osd?.Invoke("YT-DLP NEEDED FOR WEB CHANNEL");
                return;
            }
        }

        LibVlc.libvlc_media_player_set_media(_player, playMedia);
        LibVlc.libvlc_media_player_play(_player);
    }

    private void SetTone(float bass, float treble, string? preset = null)
    {
        float[]? curve = Tone.PresetBands(preset);
        if (curve != null)
        {
            nint eq = LibVlc.libvlc_audio_equalizer_new_from_preset(0);
            for (uint i = 0; i < curve.Length; i++)
                LibVlc.libvlc_audio_equalizer_set_amp_at_index(eq, curve[i], i);
            LibVlc.libvlc_media_player_set_equalizer(_player, eq);
            LibVlc.libvlc_audio_equalizer_release(eq);
            return;
        }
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

    private void TickSleepTimer()
    {
        if (_sleepAtMs <= 0) return;
        long remainMs = _sleepAtMs - Environment.TickCount64;
        if (remainMs <= 0)
        {
            _sleepAtMs = 0;
            _sleepFading = false;
            _wanted = false;
            if (_usingTracker) { _tracker.Stop(); _usingTracker = false; _trackerChanged?.Invoke(null); }
            _musicChanged?.Invoke(null);
            LibVlc.libvlc_media_player_stop(_player);
            _tracker.SetVolume(_sleepBaseVol);
            LibVlc.libvlc_audio_set_volume(_player, _sleepBaseVol);
            _osd?.Invoke("GOOD NIGHT");
            _videoVisible = false;
            _video(false, false);
            return;
        }
        if (remainMs <= 30_000)
        {
            if (!_sleepFading)
            {
                _sleepFading = true;
                int v = LibVlc.libvlc_audio_get_volume(_player);
                _sleepBaseVol = v is > 0 and <= 100 ? v : 85;
            }
            int scaled = Math.Clamp((int)Math.Round(_sleepBaseVol * (remainMs / 30_000.0)), 0, 100);
            _tracker.SetVolume(scaled);
            LibVlc.libvlc_audio_set_volume(_player, scaled);
        }
    }

    private void Tick()
    {
        TickSleepTimer();
        if (_usingTracker)
        {
            if (_wanted && _tracker.Ended)
            {
                if (_index + 1 < _items.Count) { Start(_index + 1); return; }
                _wanted = false;
                _tracker.Stop();
                _usingTracker = false;
                _trackerChanged?.Invoke(null);
            }
            else
            {
                TrackerSnapshot? snap = _tracker.LatestSnapshot;
                _trackerChanged?.Invoke(snap);
                bool show = _showMusicCrt && _tracker.Active;
                if (show)
                {
                    _videoVisible = true;
                    bool raise = _raisePending;
                    if (raise) _raisePending = false;
                    _video(true, raise);
                }
                else if (_videoVisible)
                {
                    _videoVisible = false;
                    _video(false, false);
                }
                double tPos = _tracker.Position;
                double tLen = _tracker.Length;
                string tTitle = !string.IsNullOrWhiteSpace(_tracker.Title) ? _tracker.Title
                    : (_index < _displayNames.Length ? _displayNames[_index] : "Module");
                string tNow = Json(new
                {
                    @event = "state",
                    playing = _tracker.Playing,
                    paused = _tracker.Paused,
                    index = _index,
                    count = _items.Count,
                    title = tTitle,
                    artist = _tracker.TrackerType,
                    position = (long)tPos,
                    length = (long)tLen,
                    seekable = true,
                    video = show,
                });
                if (tNow != _last)
                {
                    _last = tNow;
                    _playbackChanged?.Invoke(_tracker.Playing, _tracker.Paused, tTitle, tPos, tLen, true);
                    _write(tNow);
                }
                return;
            }
        }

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
        bool activeAudio = !video && state is LibVlc.Playing or LibVlc.Paused;
        bool wantMusicWindow = activeAudio && _showMusicCrt;
        if (video || wantMusicWindow)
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
        string? artist = media == 0 ? null : LibVlc.Meta(media, LibVlc.MetaArtist);
        string? album = media == 0 ? null : LibVlc.Meta(media, LibVlc.MetaAlbum);
        string? artUrl = media == 0 ? null : LibVlc.Meta(media, LibVlc.MetaArtworkUrl);
        string? displayTitle = _index >= 0 && _index < _displayNames.Length && !string.IsNullOrWhiteSpace(_displayNames[_index])
            ? _displayNames[_index] : title;
        double position = Math.Max(0, LibVlc.libvlc_media_player_get_time(_player) / 1000.0);
        double length = Math.Max(0, LibVlc.libvlc_media_player_get_length(_player) / 1000.0);
        bool seekable = LibVlc.libvlc_media_player_is_seekable(_player) != 0;
        if (activeAudio && media != 0)
        {
            string src = _index < _sources.Count ? _sources[_index] : "";
            string? explicitArt = _index < _artUrls.Length ? _artUrls[_index] : null;
            string? explicitLyrics = _index < _lyricsUrls.Length ? _lyricsUrls[_index] : null;
            _musicChanged?.Invoke(new MusicStageState(src, title ?? displayTitle ?? "Audio", artist, album, explicitArt ?? artUrl, position, length, playing, _onlineLyrics, explicitLyrics));
        }
        else
        {
            _musicChanged?.Invoke(null);
        }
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
            artist,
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
        _tracker.Stop();
        _usingTracker = false;
        _trackerChanged?.Invoke(null);
        _musicChanged?.Invoke(null);
        LibVlc.libvlc_media_player_stop(_player);
        if (_resolvedMedia != 0) { LibVlc.libvlc_media_release(_resolvedMedia); _resolvedMedia = 0; }
        foreach (nint item in _items) LibVlc.libvlc_media_release(item);
        _items.Clear();
        _sources.Clear();
        _displayNames = Array.Empty<string>();
        _artUrls = Array.Empty<string?>();
        _lyricsUrls = Array.Empty<string?>();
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
    public static float[]? PresetBands(string? preset) => (preset ?? "").Trim().ToLowerInvariant() switch
    {
        "loudness" => [4.5f, 3.5f, 1.5f, 0f, -0.5f, 0f, 1.0f, 2.0f, 3.0f, 3.5f],
        "vinyl"    => [3.5f, 3.0f, 1.5f, 0.5f, 0f, -0.5f, -1.0f, -1.8f, -2.5f, -3.0f],
        "latenight"=> [-4.0f, -2.5f, 0f, 1.5f, 2.5f, 2.5f, 1.5f, 0f, -1.5f, -2.0f],
        _ => null,
    };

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
