// Self-hosted media server browser & connect dialog in pure WPF + Roda-Look (Subsonic/Navidrome, Jellyfin/Emby, Plex + plex.tv/link PIN).
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Fruor;

internal sealed class ServerBrowserDialog : Window
{
    private readonly StandaloneSession _session;
    private readonly ListBox _serverList;
    private readonly ListBox _sectionList;
    private readonly ListBox _itemList;
    private readonly TextBox _searchBox;
    private readonly TextBlock _status;
    private readonly Stack<List<ServerEntry>> _history = new();
    private readonly Stack<string> _crumb = new();
    private List<ServerSection> _sections = new();
    private List<ServerEntry> _currentItems = new();
    private MediaServerAccount? _activeServer;

    public ServerBrowserDialog(StandaloneSession session)
    {
        _session = session;
        FruorTheme.StyleWindow(this, "Media Servers (Subsonic / Jellyfin / Plex)", 860, 580);
        ShowInTaskbar = false;

        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: servers (top) + sections (bottom)
        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var srvPane = new DockPanel();
        var srvHdr = FruorTheme.Label("Connected servers", bold: true);
        srvHdr.Margin = new Thickness(0, 0, 0, 4);
        DockPanel.SetDock(srvHdr, Dock.Top);
        srvPane.Children.Add(srvHdr);

        var srvBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        srvBtns.Children.Add(FruorTheme.Btn("Connect...", AddServer, accent: true));
        srvBtns.Children.Add(FruorTheme.Btn("Remove", RemoveSelectedServer));
        DockPanel.SetDock(srvBtns, Dock.Bottom);
        srvPane.Children.Add(srvBtns);

        _serverList = FruorTheme.List();
        _serverList.SelectionChanged += (_, _) => _ = LoadSelectedServerAsync();
        srvPane.Children.Add(_serverList);
        Grid.SetRow(srvPane, 0);
        left.Children.Add(srvPane);

        var secPane = new DockPanel();
        var secHdr = FruorTheme.Label("Libraries", bold: true);
        secHdr.Margin = new Thickness(0, 0, 0, 4);
        DockPanel.SetDock(secHdr, Dock.Top);
        secPane.Children.Add(secHdr);
        _sectionList = FruorTheme.List();
        _sectionList.SelectionChanged += (_, _) => _ = LoadSelectedSectionAsync();
        secPane.Children.Add(_sectionList);
        Grid.SetRow(secPane, 2);
        left.Children.Add(secPane);

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // Right: browse / search / play
        var right = new DockPanel();
        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var backBtn = FruorTheme.Btn("← Back", GoBack);
        DockPanel.SetDock(backBtn, Dock.Left);
        topBar.Children.Add(backBtn);

        var searchBtn = FruorTheme.Btn("Search", () => _ = DoSearchAsync());
        searchBtn.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(searchBtn, Dock.Right);
        topBar.Children.Add(searchBtn);

        _searchBox = FruorTheme.Box();
        _searchBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = DoSearchAsync(); };
        topBar.Children.Add(_searchBox);
        DockPanel.SetDock(topBar, Dock.Top);
        right.Children.Add(topBar);

        var bottomBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _status = FruorTheme.Label("Connect Subsonic, Jellyfin or Plex to browse your library.", muted: true, size: 12);
        var playBtn = FruorTheme.Btn("Play", () => _ = OpenOrPlaySelectedAsync(), accent: true);
        var closeBtn = FruorTheme.Btn("Close", Close);
        closeBtn.Margin = new Thickness(0);
        var actionBtns = new StackPanel { Orientation = Orientation.Horizontal };
        actionBtns.Children.Add(playBtn);
        actionBtns.Children.Add(closeBtn);
        DockPanel.SetDock(actionBtns, Dock.Right);
        bottomBar.Children.Add(actionBtns);
        bottomBar.Children.Add(_status);
        DockPanel.SetDock(bottomBar, Dock.Bottom);
        right.Children.Add(bottomBar);

        _itemList = FruorTheme.List();
        _itemList.MouseDoubleClick += (_, _) => _ = OpenOrPlaySelectedAsync();
        right.Children.Add(_itemList);

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        Content = FruorTheme.Card(grid, new Thickness(2));
        RefreshServers();
    }

    private void RefreshServers()
    {
        _serverList.Items.Clear();
        foreach (MediaServerAccount s in _session.Memory.MediaServers)
            _serverList.Items.Add($"{s.Name}  ({s.Kind})");
        if (_serverList.Items.Count > 0 && _serverList.SelectedIndex < 0)
            _serverList.SelectedIndex = 0;
    }

    private void AddServer()
    {
        var dlg = new AddMediaServerDialog { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Account != null)
        {
            _session.Memory.MediaServers.Add(dlg.Account);
            _session.Save();
            RefreshServers();
            _serverList.SelectedIndex = _session.Memory.MediaServers.Count - 1;
        }
    }

    private void RemoveSelectedServer()
    {
        int idx = _serverList.SelectedIndex;
        if (idx < 0 || idx >= _session.Memory.MediaServers.Count) return;
        _session.Memory.MediaServers.RemoveAt(idx);
        _session.Save();
        _activeServer = null;
        _sections.Clear();
        _sectionList.Items.Clear();
        _currentItems.Clear();
        _itemList.Items.Clear();
        RefreshServers();
    }

    private async Task LoadSelectedServerAsync()
    {
        int idx = _serverList.SelectedIndex;
        if (idx < 0 || idx >= _session.Memory.MediaServers.Count) return;
        _activeServer = _session.Memory.MediaServers[idx];
        _history.Clear();
        _crumb.Clear();
        _sectionList.Items.Clear();
        _itemList.Items.Clear();
        _status.Text = "Loading libraries...";
        try
        {
            _sections = await MediaServerClient.GetSectionsAsync(_activeServer);
            foreach (ServerSection s in _sections) _sectionList.Items.Add(s.Name);
            _status.Text = $"{_activeServer.Name}  ·  {_sections.Count} sections";
            if (_sections.Count > 0) _sectionList.SelectedIndex = 0;
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task LoadSelectedSectionAsync()
    {
        if (_activeServer == null) return;
        int idx = _sectionList.SelectedIndex;
        if (idx < 0 || idx >= _sections.Count) return;
        ServerSection sec = _sections[idx];
        _history.Clear();
        _crumb.Clear();
        _status.Text = "Loading...";
        try
        {
            List<ServerEntry> entries = await MediaServerClient.BrowseSectionAsync(_activeServer, sec);
            ShowItems(entries, sec.Name);
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private void ShowItems(List<ServerEntry> items, string label)
    {
        _currentItems = items;
        _itemList.Items.Clear();
        foreach (ServerEntry it in items)
        {
            string icon = it.IsContainer ? "▸ " : it.IsVideo ? "▶ " : "♪ ";
            string sub = string.IsNullOrWhiteSpace(it.Subtitle) ? "" : $"  —  {it.Subtitle}";
            _itemList.Items.Add($"{icon}{it.Name}{sub}");
        }
        _status.Text = $"{label}  ·  {items.Count} items";
    }

    private void GoBack()
    {
        if (_history.Count == 0) return;
        List<ServerEntry> prev = _history.Pop();
        string lbl = _crumb.Count > 0 ? _crumb.Pop() : (_activeServer?.Name ?? "");
        ShowItems(prev, lbl);
    }

    private async Task DoSearchAsync()
    {
        if (_activeServer == null) return;
        string q = _searchBox.Text.Trim();
        if (q.Length == 0) return;
        _status.Text = "Searching...";
        try
        {
            List<ServerEntry> res = await MediaServerClient.SearchAsync(_activeServer, q);
            _history.Push(_currentItems);
            _crumb.Push(_activeServer.Name);
            ShowItems(res, $"Search: {q}");
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task OpenOrPlaySelectedAsync()
    {
        if (_activeServer == null) return;
        int idx = _itemList.SelectedIndex;
        if (idx < 0 || idx >= _currentItems.Count) return;
        ServerEntry item = _currentItems[idx];

        if (item.IsContainer)
        {
            _status.Text = "Loading...";
            try
            {
                List<ServerEntry> children = await MediaServerClient.DrillDownAsync(_activeServer, item);
                _history.Push(_currentItems);
                _crumb.Push(item.Name);
                ShowItems(children, item.Name);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            return;
        }

        var playable = _currentItems.Where(i => !i.IsContainer && !string.IsNullOrEmpty(i.StreamUrl)).ToList();
        int startIdx = playable.FindIndex(i => i.Id == item.Id);
        if (startIdx < 0) startIdx = 0;
        var entries = playable.Select(i => new MediaEntry(i.Name, i.StreamUrl!, ArtUrl: i.ArtUrl, LyricsUrl: i.LyricsUrl)).ToList();
        _session.PlayCustomItems(entries, startIdx, item.ResumeSeconds, _activeServer, item.Id);
    }
}

internal sealed class AddMediaServerDialog : Window
{
    private readonly ComboBox _kind;
    private readonly TextBox _name;
    private readonly TextBox _server;
    private readonly TextBox _user;
    private readonly PasswordBox _secret;
    private readonly TextBlock _status;
    private readonly Button _pinBtn;
    private CancellationTokenSource? _pinCts;

    public MediaServerAccount? Account { get; private set; }

    public AddMediaServerDialog()
    {
        FruorTheme.StyleWindow(this, "Connect Media Server", 460, 425);
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;

        var stack = new StackPanel { Margin = new Thickness(14) };

        void Row(string lbl, UIElement ctrl)
        {
            var tb = FruorTheme.Label(lbl, muted: true, size: 12);
            tb.Margin = new Thickness(0, 6, 0, 3);
            stack.Children.Add(tb);
            stack.Children.Add(ctrl);
        }

        _kind = FruorTheme.Combo();
        _kind.Items.Add("Subsonic / Navidrome");
        _kind.Items.Add("Jellyfin / Emby");
        _kind.Items.Add("Plex");
        _kind.SelectedIndex = 0;
        Row("Server type", _kind);

        _name = FruorTheme.Box("My Media Server");
        Row("Name", _name);

        _server = FruorTheme.Box("http://192.168.1.10:4533");
        Row("Server address", _server);

        _user = FruorTheme.Box();
        Row("Username", _user);

        _secret = FruorTheme.PassBox();
        Row("Password / API key / Plex token", _secret);

        _pinBtn = FruorTheme.Btn("Sign in via plex.tv/link PIN...", () => _ = StartPlexPinAsync());
        _pinBtn.Margin = new Thickness(0, 8, 0, 0);
        _pinBtn.Visibility = Visibility.Collapsed;
        stack.Children.Add(_pinBtn);

        _kind.SelectionChanged += (_, _) =>
        {
            _pinBtn.Visibility = _kind.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (_kind.SelectedIndex == 0 && (_server.Text.Contains(":8096") || _server.Text.Contains(":32400"))) _server.Text = "http://192.168.1.10:4533";
            else if (_kind.SelectedIndex == 1) _server.Text = "http://192.168.1.10:8096";
            else if (_kind.SelectedIndex == 2) _server.Text = "http://192.168.1.10:32400";
        };

        _status = FruorTheme.Label("", muted: true, size: 12);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 8, 0, 8);
        stack.Children.Add(_status);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button connect = FruorTheme.Btn("Connect", () => _ = ConnectAsync(), accent: true);
        connect.IsDefault = true;
        Button cancel = FruorTheme.Btn("Cancel", () => { _pinCts?.Cancel(); DialogResult = false; });
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0);
        btns.Children.Add(connect);
        btns.Children.Add(cancel);
        stack.Children.Add(btns);

        Content = FruorTheme.Card(stack, new Thickness(2));
        Closed += (_, _) => _pinCts?.Cancel();
    }

    private async Task StartPlexPinAsync()
    {
        _pinCts?.Cancel();
        _pinCts = new CancellationTokenSource();
        CancellationToken token = _pinCts.Token;
        _status.Text = "Requesting plex.tv/link PIN...";
        try
        {
            var pin = await MediaServerClient.StartPlexPinAsync();
            if (pin == null) { _status.Text = "Could not reach plex.tv"; return; }
            _status.Text = $"Enter code {pin.Value.Code} at plex.tv/link";
            try { Process.Start(new ProcessStartInfo("https://plex.tv/link") { UseShellExecute = true }); } catch { }
            for (int i = 0; i < 60 && !token.IsCancellationRequested; i++)
            {
                await Task.Delay(2000, token);
                string? auth = await MediaServerClient.PollPlexPinAsync(pin.Value.PinId);
                if (!string.IsNullOrEmpty(auth))
                {
                    _secret.Password = auth;
                    _status.Text = "Plex token received. Click Connect.";
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task ConnectAsync()
    {
        string kind = _kind.SelectedIndex switch { 1 => "jellyfin", 2 => "plex", _ => "subsonic" };
        var acct = new MediaServerAccount
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Kind = kind,
            Name = string.IsNullOrWhiteSpace(_name.Text) ? kind : _name.Text.Trim(),
            Server = MediaServerClient.NormalizeBase(_server.Text),
            Username = _user.Text.Trim(),
        };
        _status.Text = "Connecting...";
        var (ok, err) = await MediaServerClient.AuthenticateAsync(acct, _secret.Password.Trim());
        if (ok)
        {
            Account = acct;
            DialogResult = true;
        }
        else
        {
            _status.Text = err ?? "Connection failed";
        }
    }
}
