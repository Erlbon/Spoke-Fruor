// Self-hosted Media Servers browser & connection dialogs for standalone Spoke-Fruor (dark walnut/charcoal Roda styling):
// Subsonic / OpenSubsonic (Navidrome, Airsonic, Gonic), Jellyfin / Emby, and Plex (with 1-click plex.tv/link PIN).
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Fruor;

internal sealed class ServerBrowserDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private readonly StandaloneSession _session;
    private readonly FlowLayoutPanel _serverStrip = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
    private readonly FlowLayoutPanel _sectionStrip = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
    private readonly TextBox _search = new() { PlaceholderText = "Server search (artist, album, movie, show)..." };
    private readonly Button _btnBack = new() { Text = "← Back", Visible = false };
    private readonly Label _crumb = new() { AutoSize = true };
    private readonly ListBox _list = new() { IntegralHeight = false };
    private readonly Label _status = new() { AutoSize = true };

    private MediaServerAccount? _activeServer;
    private List<ServerSection> _sections = new();
    private ServerSection? _activeSection;
    private readonly Stack<(string Label, List<ServerEntry> Items)> _history = new();
    private List<ServerEntry> _entries = new();

    public ServerBrowserDialog(StandaloneSession session)
    {
        _session = session;
        Text = "Spoke-Fruor — Media Servers";
        ClientSize = new Size(620, 540);
        MinimumSize = new Size(500, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        BackColor = Color.FromArgb(20, 24, 29);
        ForeColor = Color.FromArgb(236, 232, 224);
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 6 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(_serverStrip, 0, 0);
        root.Controls.Add(_sectionStrip, 0, 1);

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 6, 0, 4) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _search.Dock = DockStyle.Fill;
        _search.BackColor = Color.FromArgb(14, 17, 21);
        _search.ForeColor = Color.White;
        var btnSearch = MakeBtn("Search", hot: true);
        btnSearch.Margin = new Padding(6, 0, 0, 0);
        btnSearch.Click += async (_, _) => await RunSearchAsync();
        searchRow.Controls.Add(_search, 0, 0);
        searchRow.Controls.Add(btnSearch, 1, 0);
        root.Controls.Add(searchRow, 0, 2);

        var navRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        StyleBtn(_btnBack, "← Back");
        _btnBack.Click += (_, _) => PopHistory();
        _crumb.ForeColor = Color.FromArgb(136, 214, 236);
        _crumb.Margin = new Padding(4, 6, 0, 0);
        navRow.Controls.AddRange([_btnBack, _crumb]);
        root.Controls.Add(navRow, 0, 3);

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Color.FromArgb(12, 15, 19);
        _list.ForeColor = Color.FromArgb(232, 238, 244);
        _list.DoubleClick += async (_, _) => await ActivateSelectedAsync();
        root.Controls.Add(_list, 0, 4);

        var foot = new Panel { Dock = DockStyle.Bottom, Height = 34, Margin = new Padding(0, 8, 0, 0) };
        _status.Location = new Point(0, 8);
        _status.ForeColor = Color.FromArgb(136, 214, 236);
        var btnPlay = MakeBtn("Open / Play", hot: true);
        var btnClose = MakeBtn("Close");
        btnClose.DialogResult = DialogResult.Cancel;
        btnPlay.Anchor = btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnClose.Location = new Point(foot.Width - btnClose.Width, 3);
        btnPlay.Location = new Point(btnClose.Left - btnPlay.Width - 6, 3);
        btnPlay.Click += async (_, _) => await ActivateSelectedAsync();
        foot.Controls.AddRange([_status, btnPlay, btnClose]);
        root.Controls.Add(foot, 0, 5);

        Controls.Add(root);
        AcceptButton = btnSearch;
        CancelButton = btnClose;

        _activeServer = _session.Memory.MediaServers.FirstOrDefault();
        RebuildServerStrip();
        Shown += async (_, _) => { if (_activeServer != null) await LoadServerAsync(_activeServer); else _status.Text = "Click '+ Connect server...' to add Subsonic, Jellyfin, or Plex."; };
    }

    private void RebuildServerStrip()
    {
        _serverStrip.Controls.Clear();
        foreach (MediaServerAccount srv in _session.Memory.MediaServers)
        {
            bool active = _activeServer?.Id == srv.Id;
            var btn = MakeBtn($"{srv.Name} ({srv.Kind})", hot: active);
            btn.Margin = new Padding(0, 0, 6, 4);
            btn.Click += async (_, _) => await LoadServerAsync(srv);
            _serverStrip.Controls.Add(btn);
        }
        var btnAdd = MakeBtn("+ Connect server...", hot: _session.Memory.MediaServers.Count == 0);
        btnAdd.Margin = new Padding(0, 0, 6, 4);
        btnAdd.Click += async (_, _) =>
        {
            using var dlg = new AddMediaServerDialog();
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Account is { } acc)
            {
                _session.Memory.MediaServers.Add(acc);
                _session.Save();
                await LoadServerAsync(acc);
            }
        };
        _serverStrip.Controls.Add(btnAdd);

        if (_activeServer != null)
        {
            var btnDel = MakeBtn("Remove");
            btnDel.Margin = new Padding(0, 0, 0, 4);
            btnDel.Click += async (_, _) =>
            {
                _session.Memory.MediaServers.RemoveAll(s => s.Id == _activeServer.Id);
                _session.Save();
                _activeServer = _session.Memory.MediaServers.FirstOrDefault();
                RebuildServerStrip();
                if (_activeServer != null) await LoadServerAsync(_activeServer);
                else { _sections.Clear(); _entries.Clear(); _sectionStrip.Controls.Clear(); _list.Items.Clear(); _status.Text = "No servers connected."; }
            };
            _serverStrip.Controls.Add(btnDel);
        }
    }

    private async Task LoadServerAsync(MediaServerAccount srv)
    {
        _activeServer = srv;
        _history.Clear();
        RebuildServerStrip();
        _status.Text = $"Connecting to {srv.Name}...";
        try
        {
            _sections = await MediaServerClient.GetSectionsAsync(srv);
            RebuildSectionStrip();
            if (_sections.Count > 0) await LoadSectionAsync(_sections[0]);
            else { _entries = new(); RenderEntries(); _status.Text = "No libraries found."; }
        }
        catch (Exception ex) { _status.Text = "Error: " + ex.Message; }
    }

    private void RebuildSectionStrip()
    {
        _sectionStrip.Controls.Clear();
        foreach (ServerSection sec in _sections)
        {
            bool active = _activeSection?.Id == sec.Id;
            var btn = MakeBtn(sec.Name, hot: active);
            btn.Margin = new Padding(0, 0, 5, 4);
            btn.Click += async (_, _) => await LoadSectionAsync(sec);
            _sectionStrip.Controls.Add(btn);
        }
    }

    private async Task LoadSectionAsync(ServerSection sec)
    {
        if (_activeServer == null) return;
        _activeSection = sec;
        _history.Clear();
        RebuildSectionStrip();
        _status.Text = $"Loading {sec.Name}...";
        try
        {
            _entries = await MediaServerClient.BrowseSectionAsync(_activeServer, sec);
            _crumb.Text = $"{_activeServer.Name} / {sec.Name}";
            RenderEntries();
        }
        catch (Exception ex) { _status.Text = "Error: " + ex.Message; }
    }

    private async Task RunSearchAsync()
    {
        if (_activeServer == null) return;
        string q = _search.Text.Trim();
        if (q.Length < 2) return;
        _status.Text = $"Searching {_activeServer.Name}...";
        try
        {
            _history.Clear();
            _entries = await MediaServerClient.SearchAsync(_activeServer, q);
            _crumb.Text = $"{_activeServer.Name} / Search: \"{q}\"";
            RenderEntries();
        }
        catch (Exception ex) { _status.Text = "Error: " + ex.Message; }
    }

    private void RenderEntries()
    {
        _btnBack.Visible = _history.Count > 0;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (ServerEntry e in _entries)
        {
            string icon = e.IsContainer ? "▸ " : (e.IsVideo ? "▶ " : "♪ ");
            string sub = string.IsNullOrWhiteSpace(e.Subtitle) ? "" : $"   ({e.Subtitle})";
            _list.Items.Add(icon + e.Name + sub);
        }
        _list.EndUpdate();
        _status.Text = $"{_entries.Count} items";
    }

    private void PopHistory()
    {
        if (_history.Count == 0) return;
        var (lbl, prev) = _history.Pop();
        _crumb.Text = lbl;
        _entries = prev;
        RenderEntries();
    }

    private async Task ActivateSelectedAsync()
    {
        if (_activeServer == null || _list.SelectedIndex < 0 || _list.SelectedIndex >= _entries.Count) return;
        ServerEntry entry = _entries[_list.SelectedIndex];
        if (entry.IsContainer)
        {
            _status.Text = $"Opening {entry.Name}...";
            try
            {
                List<ServerEntry> children = await MediaServerClient.DrillDownAsync(_activeServer, entry);
                _history.Push((_crumb.Text, _entries));
                _crumb.Text = $"{_crumb.Text} / {entry.Name}";
                _entries = children;
                RenderEntries();
            }
            catch (Exception ex) { _status.Text = "Error: " + ex.Message; }
            return;
        }

        // Playable item: queue all playable siblings so album tracks or episodes auto-advance!
        var playable = _entries.Where(e => !e.IsContainer && !string.IsNullOrEmpty(e.StreamUrl)).ToList();
        int idx = playable.FindIndex(e => e.Id == entry.Id);
        if (idx < 0) return;
        var items = playable.Select(e => new MediaEntry(e.Name, e.StreamUrl!, null, e.Subtitle, null, e.ArtUrl, e.LyricsUrl)).ToList();
        _session.PlayCustomItems(items, idx, entry.ResumeSeconds, _activeServer, entry.Id);
        Close();
    }

    private static Button MakeBtn(string text, bool hot = false) { var b = new Button(); StyleBtn(b, text, hot); return b; }
    private static void StyleBtn(Button b, string text, bool hot = false)
    {
        b.Text = text; b.AutoSize = true; b.Height = 27; b.FlatStyle = FlatStyle.Flat;
        b.BackColor = hot ? Color.FromArgb(26, 92, 118) : Color.FromArgb(30, 36, 44);
        b.ForeColor = hot ? Color.White : Color.FromArgb(228, 226, 220);
        b.FlatAppearance.BorderColor = hot ? Color.FromArgb(112, 224, 248) : Color.FromArgb(62, 70, 80);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }
}

internal sealed class AddMediaServerDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public MediaServerAccount? Account { get; private set; }

    public AddMediaServerDialog()
    {
        Text = "Connect Media Server";
        ClientSize = new Size(440, 340);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 24, 29);
        ForeColor = Color.FromArgb(236, 232, 224);
        Font = new Font("Segoe UI", 9.5f);

        var kindBox = new ComboBox { Left = 16, Top = 32, Width = 406, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        kindBox.Items.AddRange(["Subsonic / Navidrome", "Jellyfin / Emby", "Plex"]);
        kindBox.SelectedIndex = 0;

        var nameBox = new TextBox { Left = 16, Top = 84, Width = 406, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White, PlaceholderText = "Home Music / Living Room" };
        var urlBox = new TextBox { Left = 16, Top = 136, Width = 406, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White, PlaceholderText = "http://192.168.1.20:4533" };
        var userLbl = new Label { Text = "Username", Left = 16, Top = 168, AutoSize = true };
        var userBox = new TextBox { Left = 16, Top = 188, Width = 406, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var secLbl = new Label { Text = "Password", Left = 16, Top = 220, AutoSize = true };
        var secBox = new TextBox { Left = 16, Top = 240, Width = 406, UseSystemPasswordChar = true, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var status = new Label { Left = 16, Top = 270, Width = 406, Height = 22, ForeColor = Color.FromArgb(136, 214, 236) };

        var btnPin = new Button { Text = "Plex PIN...", Left = 16, Top = 296, Width = 96, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(30, 36, 44), ForeColor = Color.White, Visible = false };
        var btnConnect = new Button { Text = "Connect", Left = 250, Top = 296, Width = 82, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(26, 92, 118), ForeColor = Color.White };
        var btnCancel = new Button { Text = "Cancel", Left = 340, Top = 296, Width = 82, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(30, 36, 44), ForeColor = Color.White, DialogResult = DialogResult.Cancel };

        kindBox.SelectedIndexChanged += (_, _) =>
        {
            int idx = kindBox.SelectedIndex;
            userLbl.Visible = userBox.Visible = idx != 2;
            btnPin.Visible = idx == 2;
            secLbl.Text = idx == 0 ? "Password" : idx == 1 ? "Password (or API Key with blank username)" : "X-Plex-Token (or click Plex PIN...)";
            urlBox.PlaceholderText = idx == 0 ? "http://192.168.1.20:4533" : idx == 1 ? "http://192.168.1.20:8096" : "http://192.168.1.20:32400";
        };

        btnPin.Click += async (_, _) =>
        {
            btnPin.Enabled = false;
            status.Text = "Requesting plex.tv/link PIN...";
            var pin = await MediaServerClient.StartPlexPinAsync();
            if (pin == null) { status.Text = "Could not reach plex.tv"; btnPin.Enabled = true; return; }
            status.Text = $"Enter code  {pin.Value.Code}  at https://plex.tv/link ...";
            try { Process.Start(new ProcessStartInfo("https://plex.tv/link") { UseShellExecute = true }); } catch { }
            for (int i = 0; i < 45 && !IsDisposed; i++)
            {
                await Task.Delay(2000);
                string? token = await MediaServerClient.PollPlexPinAsync(pin.Value.PinId);
                if (!string.IsNullOrEmpty(token)) { secBox.Text = token; status.Text = "Plex token received!"; break; }
            }
            btnPin.Enabled = true;
        };

        btnConnect.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(urlBox.Text) || string.IsNullOrWhiteSpace(secBox.Text)) return;
            btnConnect.Enabled = false;
            status.Text = "Testing connection...";
            string kind = kindBox.SelectedIndex switch { 1 => "jellyfin", 2 => "plex", _ => "subsonic" };
            var acc = new MediaServerAccount
            {
                Kind = kind,
                Name = string.IsNullOrWhiteSpace(nameBox.Text) ? kindBox.Text : nameBox.Text.Trim(),
                Server = urlBox.Text.Trim(),
                Username = userBox.Text.Trim(),
            };
            var (ok, err) = await MediaServerClient.AuthenticateAsync(acc, secBox.Text);
            if (ok) { Account = acc; DialogResult = DialogResult.OK; Close(); return; }
            status.Text = err ?? "Connection failed";
            btnConnect.Enabled = true;
        };

        Controls.AddRange([
            new Label { Text = "Server type", Left = 16, Top = 12, AutoSize = true }, kindBox,
            new Label { Text = "Display name", Left = 16, Top = 64, AutoSize = true }, nameBox,
            new Label { Text = "Server URL", Left = 16, Top = 116, AutoSize = true }, urlBox,
            userLbl, userBox, secLbl, secBox, status, btnPin, btnConnect, btnCancel
        ]);
        AcceptButton = btnConnect;
        CancelButton = btnCancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }
}
