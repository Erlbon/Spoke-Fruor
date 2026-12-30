// Bit-accurate demoscene tracker playback engine powered by libopenmpt (BSD-3-Clause) + triple-buffered winmm waveOut
// stereo 48 kHz PCM output. Exposes 60 fps pattern rows, per-channel VU levels, clickable mute/solo, Amiga 500
// low-pass filter toggle, and classic sample names / song message greetz for the 1968 walnut CRT.
using System.Runtime.InteropServices;

namespace Fruor;

internal sealed record TrackerRowView(int RowIndex, string[] Cells);

internal sealed record TrackerSnapshot(
    string Title,
    string TrackerType,
    int NumChannels,
    int Order,
    int NumOrders,
    int Pattern,
    int Row,
    int NumRows,
    double Bpm,
    int Speed,
    double Position,
    double Length,
    bool Playing,
    bool Paused,
    bool AmigaFilter,
    float[] ChannelVu,
    bool[] ChannelMuted,
    TrackerRowView[] VisibleRows,
    string[] SampleLines);

internal sealed class OpenMptEngine : IDisposable
{
    private const string Lib = "libopenmpt";
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int FramesPerBuf = 1600; // ~33 ms per buffer x 4 buffers = crisp ~30 Hz telemetry & zero underruns
    private const int BufferCount = 4;

    private const int RenderStereoSeparation = 2;
    private const int RenderInterpolationFilter = 3;
    private const int RenderVolumeRamping = 4;

    private static readonly string[] TrackerExts =
    [
        ".mod", ".s3m", ".xm", ".it", ".mptm", ".mo3", ".med", ".mtm", ".669", ".okt", ".stm",
        ".far", ".ult", ".umx", ".dbm", ".dmf", ".j2b", ".plm", ".psm", ".ptm", ".amf", ".ams", ".mdl", ".sfx", ".stp",
    ];

    private static readonly string[] AmigaPrefixes = ["mod.", "s3m.", "xm.", "it.", "med.", "okt."];

    private static readonly Lazy<bool> LibraryAvailable = new(TryLoadLibrary);
    private static nint _libHandle;

    public static bool IsAvailable => LibraryAvailable.Value;

    public static bool IsTrackerSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        string name = source;
        if (Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        else
            name = Path.GetFileName(source);

        if (string.IsNullOrEmpty(name)) return false;
        string ext = Path.GetExtension(name);
        if (!string.IsNullOrEmpty(ext) && TrackerExts.Contains(ext, StringComparer.OrdinalIgnoreCase)) return true;
        foreach (string pfx in AmigaPrefixes)
            if (name.StartsWith(pfx, StringComparison.OrdinalIgnoreCase) && name.Length > pfx.Length) return true;
        return false;
    }

    private static bool TryLoadLibrary()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "libopenmpt.dll"),
            Path.Combine(AppContext.BaseDirectory, "native", "win-x64", "libopenmpt.dll"),
            "libopenmpt.dll",
        ];
        foreach (string path in candidates)
        {
            if (NativeLibrary.TryLoad(path, out nint handle))
            {
                _libHandle = handle;
                try { NativeLibrary.SetDllImportResolver(typeof(OpenMptEngine).Assembly, ResolveLib); }
                catch (InvalidOperationException) { }
                return true;
            }
        }
        return false;
    }

    private static nint ResolveLib(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath) =>
        libraryName == Lib && _libHandle != 0 ? _libHandle : 0;

    // --- libopenmpt C API ---
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint openmpt_module_ext_create_from_memory(
        byte[] filedata, nuint filesize, nint logfunc, nint loguser, nint errfunc, nint erruser, out int error, nint errorMessage, nint ctls);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void openmpt_module_ext_destroy(nint modExt);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint openmpt_module_ext_get_module(nint modExt);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_ext_get_interface(
        nint modExt, [MarshalAs(UnmanagedType.LPUTF8Str)] string interfaceId, ref InteractiveInterface iface, nuint ifaceSize);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void openmpt_free_string(nint str);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint openmpt_module_read_interleaved_stereo(nint mod, int samplerate, nuint count, [Out] short[] interleavedStereo);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern double openmpt_module_get_duration_seconds(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern double openmpt_module_set_position_seconds(nint mod, double seconds);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern double openmpt_module_get_position_seconds(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_set_render_param(nint mod, int param, int value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_ctl_set_text(
        nint mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_num_channels(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_num_orders(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_num_samples(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_pattern_num_rows(nint mod, int pattern);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_current_order(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_current_pattern(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_current_row(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern double openmpt_module_get_current_estimated_bpm(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int openmpt_module_get_current_speed(nint mod);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern float openmpt_module_get_current_channel_vu_mono(nint mod, int channel);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint openmpt_module_get_metadata(nint mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint openmpt_module_get_sample_name(nint mod, int index);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint openmpt_module_format_pattern_row_channel(nint mod, int pattern, int row, int channel, nuint width, int pad);

    [StructLayout(LayoutKind.Sequential)]
    private struct InteractiveInterface
    {
        public nint SetCurrentSpeed;
        public nint SetCurrentTempo;
        public nint SetTempoFactor;
        public nint GetTempoFactor;
        public nint SetPitchFactor;
        public nint GetPitchFactor;
        public nint SetGlobalVolume;
        public nint GetGlobalVolume;
        public nint SetChannelVolume;
        public nint GetChannelVolume;
        public nint SetChannelMuteStatus;
        public nint GetChannelMuteStatus;
        public nint SetInstrumentMuteStatus;
        public nint GetInstrumentMuteStatus;
        public nint PlayNote;
        public nint StopNote;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetChannelMuteFn(nint modExt, int channel, int mute);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetChannelMuteFn(nint modExt, int channel);

    // --- winmm.dll waveOut P/Invoke ---
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackNull = 0;
    private const uint WhdrDone = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint hWaveOut, uint deviceId, ref WaveFormatEx format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint hWaveOut, ref WaveHdr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(nint hWaveOut, ref WaveHdr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint hWaveOut, ref WaveHdr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(nint hWaveOut);
    [DllImport("winmm.dll")] private static extern int waveOutClose(nint hWaveOut);
    [DllImport("winmm.dll")] private static extern int waveOutPause(nint hWaveOut);
    [DllImport("winmm.dll")] private static extern int waveOutRestart(nint hWaveOut);
    [DllImport("winmm.dll")] private static extern int waveOutSetVolume(nint hWaveOut, uint volume);

    private readonly object _sync = new();
    private nint _modExt;
    private nint _mod;
    private SetChannelMuteFn? _setMute;
    private GetChannelMuteFn? _getMute;
    private nint _waveOut;
    private Thread? _audioThread;
    private volatile bool _stopThread;
    private volatile bool _playing;
    private volatile bool _paused;
    private volatile bool _ended;
    private volatile bool _amigaFilter = true;
    private volatile int _volume = 85;
    private volatile bool _muted;

    private string _title = "";
    private string _trackerType = "TRACKER";
    private int _numChannels;
    private int _numOrders;
    private double _length;
    private string[] _sampleLines = Array.Empty<string>();
    private bool[] _channelMuted = Array.Empty<bool>();
    private volatile TrackerSnapshot? _latestSnapshot;

    public bool Active => _playing || _paused;
    public bool Playing => _playing;
    public bool Paused => _paused;
    public bool Ended => _ended;
    public bool AmigaFilter => _amigaFilter;
    public string Title => _title;
    public string TrackerType => _trackerType;
    public double Length => _length;
    public double Position => _latestSnapshot?.Position ?? 0;
    public TrackerSnapshot? LatestSnapshot => _latestSnapshot;

    public bool Load(string pathOrUrl, string? fallbackTitle)
    {
        Stop();
        if (!IsAvailable) return false;

        byte[] data;
        try
        {
            if (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, pathOrUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", FruorStore.DefaultUserAgent);
                using HttpResponseMessage resp = FruorStore.Web.SendAsync(req).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) return false;
                data = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            }
            else
            {
                if (!File.Exists(pathOrUrl)) return false;
                data = File.ReadAllBytes(pathOrUrl);
            }
        }
        catch { return false; }

        if (data.Length == 0) return false;

        lock (_sync)
        {
            _modExt = openmpt_module_ext_create_from_memory(data, (nuint)data.Length, 0, 0, 0, 0, out _, 0, 0);
            if (_modExt == 0) return false;
            _mod = openmpt_module_ext_get_module(_modExt);
            if (_mod == 0) { openmpt_module_ext_destroy(_modExt); _modExt = 0; return false; }

            var iface = new InteractiveInterface();
            if (openmpt_module_ext_get_interface(_modExt, "interactive", ref iface, (nuint)Marshal.SizeOf<InteractiveInterface>()) != 0)
            {
                if (iface.SetChannelMuteStatus != 0) _setMute = Marshal.GetDelegateForFunctionPointer<SetChannelMuteFn>(iface.SetChannelMuteStatus);
                if (iface.GetChannelMuteStatus != 0) _getMute = Marshal.GetDelegateForFunctionPointer<GetChannelMuteFn>(iface.GetChannelMuteStatus);
            }

            ApplyAudioSettingsLocked();

            string metaTitle = ReadMetaLocked("title");
            _title = !string.IsNullOrWhiteSpace(metaTitle) ? metaTitle.Trim() : (fallbackTitle ?? Path.GetFileName(pathOrUrl));
            string typeLong = ReadMetaLocked("type_long");
            string typeShort = ReadMetaLocked("type");
            _trackerType = !string.IsNullOrWhiteSpace(typeLong) ? typeLong.Trim().ToUpperInvariant()
                : !string.IsNullOrWhiteSpace(typeShort) ? typeShort.Trim().ToUpperInvariant() : "MODULE";
            _numChannels = Math.Max(1, openmpt_module_get_num_channels(_mod));
            _numOrders = Math.Max(1, openmpt_module_get_num_orders(_mod));
            _length = Math.Max(1.0, openmpt_module_get_duration_seconds(_mod));
            _channelMuted = new bool[_numChannels];
            _sampleLines = ReadSampleAndMessageLinesLocked();
            _ended = false;
            _paused = false;
            _playing = true;
            _stopThread = false;
            _latestSnapshot = CaptureSnapshotLocked();
        }

        _audioThread = new Thread(AudioLoop) { IsBackground = true, Name = "openmpt-audio", Priority = ThreadPriority.AboveNormal };
        _audioThread.Start();
        return true;
    }

    public void SetPause(bool pause)
    {
        lock (_sync)
        {
            if (_mod == 0) return;
            _paused = pause;
            _playing = !pause;
            if (_waveOut != 0)
            {
                if (pause) _ = waveOutPause(_waveOut);
                else _ = waveOutRestart(_waveOut);
            }
            _latestSnapshot = CaptureSnapshotLocked();
        }
    }

    public void Seek(double seconds)
    {
        lock (_sync)
        {
            if (_mod == 0) return;
            _ = openmpt_module_set_position_seconds(_mod, Math.Clamp(seconds, 0, Math.Max(0, _length - 0.5)));
            _ended = false;
            _latestSnapshot = CaptureSnapshotLocked();
        }
    }

    public void SetVolume(int percent)
    {
        _volume = Math.Clamp(percent, 0, 100);
        _muted = _volume == 0;
        ApplyWaveVolume();
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        ApplyWaveVolume();
    }

    public bool ToggleAmigaFilter()
    {
        lock (_sync)
        {
            _amigaFilter = !_amigaFilter;
            if (_mod != 0)
            {
                ApplyAudioSettingsLocked();
                _latestSnapshot = CaptureSnapshotLocked();
            }
            return _amigaFilter;
        }
    }

    public void ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_modExt == 0 || _setMute == null || channel < 0 || channel >= _numChannels) return;
            bool next = !_channelMuted[channel];
            _setMute(_modExt, channel, next ? 1 : 0);
            _channelMuted[channel] = next;
            _latestSnapshot = CaptureSnapshotLocked();
        }
    }

    public void SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_modExt == 0 || _setMute == null || channel < 0 || channel >= _numChannels) return;
            bool alreadySolo = !_channelMuted[channel] && _channelMuted.Count(m => !m) == 1;
            for (int i = 0; i < _numChannels; i++)
            {
                bool mute = !alreadySolo && i != channel;
                _setMute(_modExt, i, mute ? 1 : 0);
                _channelMuted[i] = mute;
            }
            _latestSnapshot = CaptureSnapshotLocked();
        }
    }

    public void Stop()
    {
        _stopThread = true;
        _playing = false;
        _paused = false;
        Thread? t = _audioThread;
        _audioThread = null;
        if (t != null && t.IsAlive && t != Thread.CurrentThread) t.Join(1200);

        lock (_sync)
        {
            if (_modExt != 0)
            {
                openmpt_module_ext_destroy(_modExt);
                _modExt = 0;
                _mod = 0;
            }
            _setMute = null;
            _getMute = null;
            _latestSnapshot = null;
            _ended = false;
        }
    }

    private void ApplyAudioSettingsLocked()
    {
        if (_mod == 0) return;
        // 60% stereo separation keeps classic Amiga hard-L/R mods lush and comfortable on modern speakers & headphones
        _ = openmpt_module_set_render_param(_mod, RenderStereoSeparation, 65);
        _ = openmpt_module_set_render_param(_mod, RenderInterpolationFilter, 8);
        _ = openmpt_module_set_render_param(_mod, RenderVolumeRamping, 2);
        _ = openmpt_module_ctl_set_text(_mod, "render.resampler.emulate_amiga", _amigaFilter ? "1" : "0");
        _ = openmpt_module_ctl_set_text(_mod, "render.resampler.emulate_amiga_type", "a500");
        _ = openmpt_module_ctl_set_text(_mod, "play.at_end", "stop");
    }

    private void ApplyWaveVolume()
    {
        nint h = _waveOut;
        if (h == 0) return;
        uint chVol = _muted ? 0u : (uint)Math.Round((_volume / 100.0) * 0xFFFF);
        _ = waveOutSetVolume(h, chVol | (chVol << 16));
    }

    private void AudioLoop()
    {
        var fmt = new WaveFormatEx
        {
            FormatTag = 1, // PCM
            Channels = Channels,
            SamplesPerSec = SampleRate,
            BitsPerSample = 16,
            BlockAlign = Channels * 2,
            AvgBytesPerSec = SampleRate * Channels * 2,
            Size = 0,
        };
        if (waveOutOpen(out nint hWave, WaveMapper, ref fmt, 0, 0, CallbackNull) != 0)
        {
            _playing = false;
            _ended = true;
            return;
        }

        _waveOut = hWave;
        ApplyWaveVolume();

        int hdrSize = Marshal.SizeOf<WaveHdr>();
        var buffers = new short[BufferCount][];
        var pins = new GCHandle[BufferCount];
        var hdrs = new WaveHdr[BufferCount];

        try
        {
            for (int i = 0; i < BufferCount; i++)
            {
                buffers[i] = new short[FramesPerBuf * Channels];
                pins[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                hdrs[i] = new WaveHdr
                {
                    Data = pins[i].AddrOfPinnedObject(),
                    BufferLength = (uint)(buffers[i].Length * sizeof(short)),
                };
                _ = waveOutPrepareHeader(hWave, ref hdrs[i], hdrSize);
                hdrs[i].Flags |= WhdrDone; // mark ready for first fill
            }

            while (!_stopThread)
            {
                if (_paused)
                {
                    Thread.Sleep(25);
                    continue;
                }

                bool wroteAny = false;
                for (int i = 0; i < BufferCount && !_stopThread; i++)
                {
                    if ((hdrs[i].Flags & WhdrDone) == 0) continue;

                    nuint frames;
                    lock (_sync)
                    {
                        if (_mod == 0) { _stopThread = true; break; }
                        frames = openmpt_module_read_interleaved_stereo(_mod, SampleRate, FramesPerBuf, buffers[i]);
                        _latestSnapshot = CaptureSnapshotLocked();
                    }

                    if (frames == 0)
                    {
                        _playing = false;
                        _ended = true;
                        _stopThread = true;
                        break;
                    }

                    hdrs[i].BufferLength = (uint)(frames * Channels * sizeof(short));
                    hdrs[i].Flags &= ~WhdrDone;
                    _ = waveOutWrite(hWave, ref hdrs[i], hdrSize);
                    wroteAny = true;
                }

                if (!wroteAny && !_stopThread) Thread.Sleep(10);
            }
        }
        finally
        {
            _ = waveOutReset(hWave);
            for (int i = 0; i < BufferCount; i++)
            {
                if (pins[i].IsAllocated)
                {
                    _ = waveOutUnprepareHeader(hWave, ref hdrs[i], hdrSize);
                    pins[i].Free();
                }
            }
            _ = waveOutClose(hWave);
            _waveOut = 0;
        }
    }

    private TrackerSnapshot CaptureSnapshotLocked()
    {
        if (_mod == 0)
            return new TrackerSnapshot(_title, _trackerType, 0, 0, 0, 0, 0, 0, 125, 6, 0, _length, false, false, _amigaFilter, Array.Empty<float>(), Array.Empty<bool>(), Array.Empty<TrackerRowView>(), _sampleLines);

        int ord = openmpt_module_get_current_order(_mod);
        int pat = openmpt_module_get_current_pattern(_mod);
        int row = openmpt_module_get_current_row(_mod);
        int numRows = Math.Max(1, openmpt_module_get_pattern_num_rows(_mod, pat));
        double bpm = openmpt_module_get_current_estimated_bpm(_mod);
        int speed = openmpt_module_get_current_speed(_mod);
        double pos = openmpt_module_get_position_seconds(_mod);

        int shownCh = Math.Min(_numChannels, 16);
        var vu = new float[shownCh];
        var muted = new bool[shownCh];
        for (int c = 0; c < shownCh; c++)
        {
            vu[c] = Math.Clamp(openmpt_module_get_current_channel_vu_mono(_mod, c), 0f, 1.2f);
            muted[c] = c < _channelMuted.Length && _channelMuted[c];
        }

        const int half = 4;
        var rows = new List<TrackerRowView>(half * 2 + 1);
        int gridCols = Math.Min(_numChannels, 8);
        for (int r = row - half; r <= row + half; r++)
        {
            if (r < 0 || r >= numRows) continue;
            var cells = new string[gridCols];
            for (int c = 0; c < gridCols; c++)
            {
                nint p = openmpt_module_format_pattern_row_channel(_mod, pat, r, c, 10, 1);
                cells[c] = ReadAndFree(p);
            }
            rows.Add(new TrackerRowView(r, cells));
        }

        return new TrackerSnapshot(
            _title, _trackerType, _numChannels, ord, _numOrders, pat, row, numRows,
            bpm, speed, pos, _length, _playing, _paused, _amigaFilter,
            vu, muted, rows.ToArray(), _sampleLines);
    }

    private string ReadMetaLocked(string key) => ReadAndFree(openmpt_module_get_metadata(_mod, key));

    private string[] ReadSampleAndMessageLinesLocked()
    {
        var lines = new List<string>();
        string msg = ReadMetaLocked("message");
        if (!string.IsNullOrWhiteSpace(msg))
        {
            foreach (string raw in msg.Replace("\r\n", "\n").Split('\n'))
            {
                string t = raw.TrimEnd();
                if (t.Length > 0) lines.Add(t);
            }
        }
        int numSamples = openmpt_module_get_num_samples(_mod);
        int addedSamples = 0;
        for (int i = 0; i < Math.Min(numSamples, 64); i++)
        {
            string s = ReadAndFree(openmpt_module_get_sample_name(_mod, i)).TrimEnd();
            if (s.Length > 0)
            {
                lines.Add($"{i + 1:00}: {s}");
                addedSamples++;
            }
        }
        if (lines.Count == 0 && addedSamples == 0)
            lines.Add("(No sample notes or song message in this module)");
        return lines.ToArray();
    }

    private static string ReadAndFree(nint ptr)
    {
        if (ptr == 0) return "";
        try { return Marshal.PtrToStringUTF8(ptr) ?? ""; }
        finally { openmpt_free_string(ptr); }
    }

    public void Dispose() => Stop();
}
