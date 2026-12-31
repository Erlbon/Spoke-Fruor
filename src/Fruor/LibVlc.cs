// The part of libVLC 3's C interface that fruor uses (include/vlc/*.h). libVLC is LGPL 2.1+ and is not part of this
// program: it is loaded at run time from the folder given with --vlc.
using System.Runtime.InteropServices;

namespace Fruor;

internal static class LibVlc
{
    private const string Lib = "libvlc";

    // libvlc_state_t
    public const int NothingSpecial = 0, Opening = 1, Buffering = 2, Playing = 3, Paused = 4, Stopped = 5, Ended = 6, Error = 7;

    // libvlc_meta_t
    public const int MetaTitle = 0, MetaArtist = 1, MetaAlbum = 4, MetaNowPlaying = 12, MetaArtworkUrl = 15;

    public const int ParseNetwork = 0x01;

    private static nint _library;

    public static void Load(string folder)
    {
        NativeLibrary.Load(Path.Combine(folder, "libvlccore.dll"));
        _library = NativeLibrary.Load(Path.Combine(folder, "libvlc.dll"));
        NativeLibrary.SetDllImportResolver(typeof(LibVlc).Assembly, (name, _, _) => name == Lib ? _library : 0);
    }

    public static string? Meta(nint media, int which)
    {
        nint text = libvlc_media_get_meta(media, which);
        if (text == 0) return null;
        try { return Marshal.PtrToStringUTF8(text); }
        finally { libvlc_free(text); }
    }

    public static nint CreateInstance(string? soundFontPath, bool loudnessNorm = true)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(soundFontPath) && File.Exists(soundFontPath))
            args.Add("--soundfont=" + soundFontPath);
        if (loudnessNorm)
        {
            args.Add("--audio-replay-gain-mode=track");
            args.Add("--audio-replay-gain-preamp=0");
            args.Add("--audio-replay-gain-default=-4");
        }
        if (args.Count == 0) return libvlc_new(0, 0);
        nint[] ptrs = new nint[args.Count];
        try
        {
            for (int i = 0; i < args.Count; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            return libvlc_new_argv(ptrs.Length, ptrs);
        }
        finally
        {
            foreach (nint p in ptrs) if (p != 0) Marshal.FreeCoTaskMem(p);
        }
    }

    [DllImport(Lib)] public static extern nint libvlc_new(int argc, nint argv);
    [DllImport(Lib, EntryPoint = "libvlc_new")] private static extern nint libvlc_new_argv(int argc, nint[] argv);
    [DllImport(Lib)] public static extern void libvlc_release(nint instance);
    [DllImport(Lib)] public static extern void libvlc_free(nint pointer);
    [DllImport(Lib)] public static extern nint libvlc_media_new_location(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string mrl);
    [DllImport(Lib)] public static extern nint libvlc_media_new_path(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Lib)] public static extern void libvlc_media_add_option(nint media, [MarshalAs(UnmanagedType.LPUTF8Str)] string option);
    [DllImport(Lib)] public static extern void libvlc_media_release(nint media);
    [DllImport(Lib)] public static extern int libvlc_media_parse_with_options(nint media, int flags, int timeout);
    [DllImport(Lib)] public static extern int libvlc_media_get_parsed_status(nint media);
    [DllImport(Lib)] private static extern int libvlc_media_get_stats(nint media, [Out] int[] stats);

    /// <summary>Whether any sound or picture ever came out of it.</summary>
    public static bool Decoded(nint media)
    {
        var stats = new int[15];   // libvlc_media_stats_t: fifteen 4-byte numbers; decoded video is the 7th, audio the 8th
        return libvlc_media_get_stats(media, stats) != 0 && (stats[6] > 0 || stats[7] > 0);
    }
    [DllImport(Lib)] private static extern nint libvlc_media_get_meta(nint media, int which);
    [DllImport(Lib)] public static extern nint libvlc_media_subitems(nint media);
    [DllImport(Lib)] public static extern void libvlc_media_list_lock(nint list);
    [DllImport(Lib)] public static extern void libvlc_media_list_unlock(nint list);
    [DllImport(Lib)] public static extern int libvlc_media_list_count(nint list);
    [DllImport(Lib)] public static extern nint libvlc_media_list_item_at_index(nint list, int index);
    [DllImport(Lib)] public static extern void libvlc_media_list_release(nint list);
    [DllImport(Lib)] public static extern nint libvlc_media_player_new(nint instance);
    [DllImport(Lib)] public static extern void libvlc_media_player_release(nint player);
    [DllImport(Lib)] public static extern void libvlc_media_player_set_media(nint player, nint media);
    [DllImport(Lib)] public static extern void libvlc_media_player_set_hwnd(nint player, nint window);
    [DllImport(Lib)] public static extern int libvlc_media_player_play(nint player);
    [DllImport(Lib)] public static extern void libvlc_media_player_set_pause(nint player, int pause);
    [DllImport(Lib)] public static extern void libvlc_media_player_stop(nint player);
    [DllImport(Lib)] public static extern int libvlc_media_player_get_state(nint player);
    [DllImport(Lib)] public static extern long libvlc_media_player_get_time(nint player);
    [DllImport(Lib)] public static extern void libvlc_media_player_set_time(nint player, long milliseconds);
    [DllImport(Lib)] public static extern long libvlc_media_player_get_length(nint player);
    [DllImport(Lib)] public static extern int libvlc_media_player_is_seekable(nint player);
    [DllImport(Lib)] public static extern uint libvlc_media_player_has_vout(nint player);
    // libvlc_video_adjust_option_t
    public const uint AdjustEnable = 0, AdjustContrast = 1, AdjustBrightness = 2, AdjustHue = 3, AdjustSaturation = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackDescription
    {
        public int Id;
        public nint Name;
        public nint Next;
    }

    public static List<(int Id, string Name)> SubtitleTracks(nint player)
    {
        var list = new List<(int, string)>();
        nint head = libvlc_video_get_spu_description(player);
        if (head == 0) return list;
        try
        {
            for (nint p = head; p != 0;)
            {
                var td = Marshal.PtrToStructure<TrackDescription>(p);
                string name = td.Name != 0 ? (Marshal.PtrToStringUTF8(td.Name) ?? $"Track {td.Id}") : $"Track {td.Id}";
                list.Add((td.Id, name));
                p = td.Next;
            }
        }
        finally { libvlc_track_description_list_release(head); }
        return list;
    }

    [DllImport(Lib)] public static extern void libvlc_video_set_mouse_input(nint player, uint on);
    [DllImport(Lib)] public static extern void libvlc_video_set_key_input(nint player, uint on);
    [DllImport(Lib)] public static extern void libvlc_video_set_crop_geometry(nint player, [MarshalAs(UnmanagedType.LPUTF8Str)] string? geometry);
    [DllImport(Lib)] public static extern void libvlc_video_set_adjust_int(nint player, uint option, int value);
    [DllImport(Lib)] public static extern void libvlc_video_set_adjust_float(nint player, uint option, float value);
    [DllImport(Lib)] public static extern int libvlc_video_get_spu(nint player);
    [DllImport(Lib)] public static extern int libvlc_video_set_spu(nint player, int spu);
    [DllImport(Lib)] private static extern nint libvlc_video_get_spu_description(nint player);
    [DllImport(Lib)] private static extern void libvlc_track_description_list_release(nint list);
    [DllImport(Lib)] public static extern int libvlc_media_player_add_slave(nint player, uint type, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri, [MarshalAs(UnmanagedType.I1)] bool select);

    /// <summary>Attaches and activates a local subtitle file (.srt/.ass/.vtt) on the currently playing media.</summary>
    public static bool AddSubtitleFile(nint player, string path)
    {
        if (player == 0 || string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string uri = new Uri(Path.GetFullPath(path)).AbsoluteUri;
        return libvlc_media_player_add_slave(player, 0 /* libvlc_media_slave_type_subtitle */, uri, true) == 0;
    }
    [DllImport(Lib)] public static extern int libvlc_audio_get_volume(nint player);
    [DllImport(Lib)] public static extern int libvlc_audio_set_volume(nint player, int volume);
    [DllImport(Lib)] public static extern int libvlc_audio_get_mute(nint player);
    [DllImport(Lib)] public static extern void libvlc_audio_set_mute(nint player, int status);
    [DllImport(Lib)] public static extern nint libvlc_audio_equalizer_new_from_preset(uint index);
    [DllImport(Lib)] public static extern int libvlc_audio_equalizer_set_amp_at_index(nint equalizer, float amp, uint band);
    [DllImport(Lib)] public static extern void libvlc_audio_equalizer_release(nint equalizer);
    [DllImport(Lib)] public static extern int libvlc_media_player_set_equalizer(nint player, nint equalizer);
}
