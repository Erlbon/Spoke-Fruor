// fruor.exe --vlc <folder with libvlc.dll>. Commands come as JSON lines on standard input, events leave as JSON lines
// on standard output (README.md). It ends when its input closes, so it never outlives the program that started it.
using System.Text;
using System.Text.Json;

namespace Fruor;

internal sealed record Command(string Cmd, string[]? Items = null, int Index = 0, string? Drive = null,
    double Seconds = 0, float Bass = 0, float Treble = 0);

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
        nint surface = window.Handle;   // made now, on this thread, so libVLC has somewhere to draw before it is shown

        var player = new Player(surface, window.ShowPicture, Write);
        window.Closed += () => player.Send(new Command("stop"));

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

/// <summary>Where a film's picture is drawn. Hidden while only sound plays; it never takes the keyboard when it shows.</summary>
internal sealed class VideoWindow : Form
{
    public new event Action? Closed;

    public VideoWindow()
    {
        Text = "Roda deck";
        BackColor = Color.Black;
        ClientSize = new Size(960, 540);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
    }

    protected override bool ShowWithoutActivation => true;

    public void ShowPicture(bool wanted) => BeginInvoke(() =>
    {
        if (wanted && !Visible) Show();
        else if (!wanted && Visible) Hide();
    });

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            Closed?.Invoke();
        }
        base.OnFormClosing(e);
    }
}
