// Spoke-Fruor (fruor.exe): pure WPF + Roda-Look 1968 walnut TV & media Spoke.
// Runs standalone (no arguments or media files/URLs) or in Roda deck pipe mode (`fruor.exe --vlc <folder>`).
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace Fruor;

internal sealed record Command(string Cmd, string[]? Items = null, string[]? Names = null, string[]?[]? Options = null,
    string?[]? ArtUrls = null, string?[]? LyricsUrls = null, int Index = 0, string? Drive = null,
    double Seconds = 0, double? StartAt = null, float Bass = 0, float Treble = 0, string? Preset = null,
    float? Brightness = null, float? Contrast = null, float? Saturation = null, int? Volume = null,
    bool? FavMode = null, bool? Starred = null, int? Glass = null, bool? Fill = null, bool? Glow = null,
    bool? Scanlines = null, bool? Silent = null, bool? ShowMusic = null, bool? OnlineLyrics = null,
    EpgItem[]? Epg = null);

internal static class Program
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 1 && string.Equals(args[0], "--vlc", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 2) return 2;
            string? sf2 = null;
            string? ytdlp = null;
            bool loudnessNorm = true;
            for (int i = 2; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--soundfont", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    sf2 = args[++i];
                else if (string.Equals(args[i], "--ytdlp", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    ytdlp = args[++i];
                else if (string.Equals(args[i], "--no-loudness", StringComparison.OrdinalIgnoreCase))
                    loudnessNorm = false;
            }
            return RunPipe(args[1], sf2 ?? FruorStore.FindSoundFont(), loudnessNorm, ytdlp ?? WebChannelClient.FindYtDlp());
        }
        return RunStandalone(args);
    }

    private static int RunPipe(string vlcFolder, string? soundFont, bool loudnessNorm, string? ytDlpPath)
    {
        var utf8 = new UTF8Encoding(false);
        var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var writing = new object();
        void Write(string line)
        {
            lock (writing) output.WriteLine(line);
        }

        try { LibVlc.Load(vlcFolder); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or FileNotFoundException)
        {
            Write(JsonSerializer.Serialize(new { @event = "error", text = "VLC's engine could not be loaded: " + ex.Message }));
            return 1;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new VideoWindow(standalone: false);
        nint surface = window.Picture;

        var player = new Player(surface, window.ShowPicture, () => window.CropRatio, Write,
            window.SetChannelIndex, window.SetChannels, window.ShowOsd, window.SetMuted, window.SetSubsActive, window.SetPlaybackState, window.SetFavState, window.SetTvPrefs, window.SetEpg,
            window.SetMusicStage, window.SetTrackerStage, window.SetLiveCaption, soundFontPath: soundFont, showMusicCrt: false, loudnessNorm: loudnessNorm, ytDlpPath: ytDlpPath);
        window.Closed += () => player.Send(new Command("stop"));
        window.PlayPauseRequested += () => player.Send(new Command("playpause"));
        window.StopRequested += () => player.Send(new Command("stop"));
        window.SeekRequested += sec => player.Send(new Command("seek", Seconds: sec));
        window.SeekDeltaRequested += delta => player.Send(new Command("seekdelta", Seconds: delta));
        window.StepChannelRequested += delta => player.Send(new Command(delta > 0 ? "next" : "previous"));
        window.TuneChannelRequested += idx => player.Send(new Command("jump", Index: idx));
        window.PictureChanged += (b, c, s) => player.Send(new Command("picture", Brightness: b, Contrast: c, Saturation: s));
        window.VolumeChanged += v => player.Send(new Command("volume", Volume: v));
        window.MuteRequested += () => player.Send(new Command("mute"));
        window.SubtitlesRequested += () => player.Send(new Command("subtitles"));
        window.AiCaptionsRequested += mode => Write(JsonSerializer.Serialize(new { @event = "aicaptions", mode }));
        window.GenerateSrtRequested += mode => Write(JsonSerializer.Serialize(new { @event = "generatesrt", mode }));
        window.TrackerActionRequested += (act, ch) => player.Send(new Command("tracker", Drive: act, Index: ch));
        window.SleepTimerRequested += mins => player.Send(new Command("sleep", Seconds: mins * 60));
        window.FavToggleRequested += () => Write("{\"event\":\"favtoggle\"}");
        window.FavModeRequested += () => Write("{\"event\":\"favmode\"}");
        window.TvPrefsChanged += (glass, fill, glow, scanlines) => Write(JsonSerializer.Serialize(new { @event = "tvprefs", glass, fill, glow, scanlines }));

        var playing = new Thread(() =>
        {
            try { player.Run(); }
            catch (Exception ex) { Write(JsonSerializer.Serialize(new { @event = "error", text = ex.Message })); }
            app.Dispatcher.BeginInvoke(() => { window.ShutdownNow(); app.Shutdown(0); });
        }) { IsBackground = true, Name = "player" };
        playing.SetApartmentState(ApartmentState.MTA);

        var reading = new Thread(() =>
        {
            while (input.ReadLine() is { } line)
            {
                try
                {
                    Command? command = JsonSerializer.Deserialize<Command>(line, Options);
                    if (command?.Cmd != null) player.Send(command);
                }
                catch (JsonException) { Write("{\"event\":\"error\",\"text\":\"Not a command.\"}"); }
            }
            player.Send(new Command("quit"));
        }) { IsBackground = true, Name = "commands" };

        playing.Start();
        reading.Start();
        app.Run();
        return 0;
    }

    private static int RunStandalone(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };

        string? vlcDir = FruorStore.FindVlcFolder();
        if (vlcDir == null)
        {
            MessageBoxResult pick = MessageBox.Show(
                "Spoke-Fruor needs VLC (libvlc.dll) to play video and streams.\n\nInstall VLC in Roda's Spokes page, or click Yes to locate your VLC folder now.",
                "Spoke-Fruor",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (pick == MessageBoxResult.Yes)
            {
                var dlg = new OpenFolderDialog { Title = "Select the folder containing libvlc.dll" };
                if (dlg.ShowDialog() == true && File.Exists(Path.Combine(dlg.FolderName, "libvlc.dll")))
                    vlcDir = dlg.FolderName;
            }
            if (vlcDir == null) return 1;
        }

        try { LibVlc.Load(vlcDir); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or FileNotFoundException)
        {
            MessageBox.Show("VLC's engine could not be loaded:\n\n" + ex.Message, "Spoke-Fruor", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }

        var window = new VideoWindow(standalone: true);
        nint surface = window.Picture;

        StandaloneSession? session = null;
        var player = new Player(
            surface,
            window.ShowPicture,
            () => window.CropRatio,
            _ => { },
            idx =>
            {
                window.SetChannelIndex(idx);
                if (session != null) window.Dispatcher.BeginInvoke(() => session.OnChannelIndex(idx));
            },
            window.SetChannels,
            window.ShowOsd,
            window.SetMuted,
            window.SetSubsActive,
            (playing, paused, title, pos, len, seekable) =>
            {
                window.SetPlaybackState(playing, paused, title, pos, len, seekable);
                if (session != null) window.Dispatcher.BeginInvoke(() => session.OnPlaybackProgress(pos, len, seekable));
            },
            window.SetFavState,
            window.SetTvPrefs,
            window.SetEpg,
            window.SetMusicStage,
            window.SetTrackerStage,
            window.SetLiveCaption,
            soundFontPath: FruorStore.FindSoundFont(),
            showMusicCrt: true,
            ytDlpPath: WebChannelClient.FindYtDlp());

        session = new StandaloneSession(player, window);

        LibraryDialog? openLib = null;
        void OpenLibrary()
        {
            if (openLib is { IsLoaded: true }) { openLib.Activate(); return; }
            openLib = new LibraryDialog(session) { Owner = window };
            openLib.Closed += (_, _) => openLib = null;
            openLib.Show();
        }

        window.PlayPauseRequested += () => player.Send(new Command("playpause"));
        window.StopRequested += () => player.Send(new Command("stop"));
        window.SeekRequested += sec => player.Send(new Command("seek", Seconds: sec));
        window.SeekDeltaRequested += delta => player.Send(new Command("seekdelta", Seconds: delta));
        window.StepChannelRequested += delta => player.Send(new Command(delta > 0 ? "next" : "previous"));
        window.TuneChannelRequested += idx => player.Send(new Command("jump", Index: idx));
        window.PictureChanged += (b, c, s) => player.Send(new Command("picture", Brightness: b, Contrast: c, Saturation: s));
        window.VolumeChanged += v => player.Send(new Command("volume", Volume: v));
        window.MuteRequested += () => player.Send(new Command("mute"));
        window.SubtitlesRequested += () => player.Send(new Command("subtitles"));
        window.TrackerActionRequested += (act, ch) => player.Send(new Command("tracker", Drive: act, Index: ch));
        window.SleepTimerRequested += mins => player.Send(new Command("sleep", Seconds: mins * 60));
        window.CrtSoundsChanged += on => session.SaveSilent(!on);
        window.FavToggleRequested += () => session.ToggleCurrentFavourite();
        window.FavModeRequested += () => _ = session.ToggleFavModeAsync();
        window.TvPrefsChanged += (glass, fill, glow, scanlines) => session.SaveTvPrefs(glass, fill, glow, scanlines);
        window.LibraryRequested += OpenLibrary;
        window.Closed += () => { session.FlushResume(); player.Send(new Command("quit")); };

        var playing = new Thread(() =>
        {
            try { player.Run(); }
            catch { }
        }) { IsBackground = true, Name = "player" };
        playing.SetApartmentState(ApartmentState.MTA);
        playing.Start();

        window.ContentRendered += async (_, _) =>
        {
            session.ApplySavedTvPrefs();
            string[] mediaArgs = args.Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith('-')).ToArray();
            if (mediaArgs.Length > 0)
            {
                session.PlayLocalFiles(mediaArgs);
                return;
            }
            string source = session.Memory.Channels ?? FruorStore.DefaultDirectory();
            await session.LoadSourceAsync(source, autoPlay: false);
            window.ShowOsd("PRESS O FOR LIBRARY");
            OpenLibrary();
        };

        app.Run(window);
        player.Send(new Command("quit"));
        playing.Join(1500);
        return 0;
    }
}
