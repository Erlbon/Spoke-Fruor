// fruor.exe --vlc <folder with libvlc.dll>. Commands come as JSON lines on standard input, events leave as JSON lines
// on standard output (README.md). It ends when its input closes, so it never outlives the program that started it.
using System.Text;
using System.Text.Json;

namespace Fruor;

internal sealed record Command(string Cmd, string[]? Items = null, string[]? Names = null, string[]?[]? Options = null, int Index = 0, string? Drive = null,
    double Seconds = 0, float Bass = 0, float Treble = 0,
    float? Brightness = null, float? Contrast = null, float? Saturation = null, int? Volume = null,
    bool? FavMode = null, bool? Starred = null, int? Glass = null, bool? Fill = null, bool? Glow = null);

internal static class Program
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    [STAThread]
    private static int Main(string[] args)
    {
        var utf8 = new UTF8Encoding(false);
        var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var writing = new object();
        void Write(string line)
        {
            lock (writing) output.WriteLine(line);
        }

        if (args.Length != 2 || args[0] != "--vlc") return 2;
        try { LibVlc.Load(args[1]); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or FileNotFoundException)
        {
            Write(JsonSerializer.Serialize(new { @event = "error", text = "VLC's engine could not be loaded: " + ex.Message }));
            return 1;
        }

        ApplicationConfiguration.Initialize();
        var window = new VideoWindow();
        _ = window.Handle;
        nint surface = window.Picture;   // made now, on this thread, so libVLC has somewhere to draw before it is shown

        var player = new Player(surface, window.ShowPicture, () => window.CropRatio, Write,
            window.SetChannelIndex, window.SetChannels, window.ShowOsd, window.SetMuted, window.SetSubsActive, window.SetPlaybackState, window.SetFavState, window.SetTvPrefs);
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
        window.FavToggleRequested += () => Write("{\"event\":\"favtoggle\"}");
        window.FavModeRequested += () => Write("{\"event\":\"favmode\"}");
        window.TvPrefsChanged += (glass, fill, glow) => Write(JsonSerializer.Serialize(new { @event = "tvprefs", glass, fill, glow }));

        var playing = new Thread(() =>
        {
            try { player.Run(); }
            catch (Exception ex) { Write(JsonSerializer.Serialize(new { @event = "error", text = ex.Message })); }
            window.BeginInvoke(Application.ExitThread);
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
        Application.Run();
        return 0;
    }
}
