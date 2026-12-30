// Fast IPTV category filter dialog for Spoke-Fruor (dark walnut/charcoal Roda styling):
// Hide all / Show all, instant search + Show matching / Hide matching, auto-detected prefix chips (click to filter,
// double-click to toggle whole country/group block), quick Hide Adult / 24/7 presets, Shift+Click range toggle, and
// automatic allowlist vs blocklist compaction in deck.json.
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Fruor;

internal sealed partial class CategoryFilterDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private readonly IReadOnlyList<(string Name, int Count)> _all;
    private readonly HashSet<string> _hidden;
    private readonly Label _summary = new() { AutoSize = true };
    private readonly Label _modeBadge = new() { AutoSize = true };
    private readonly TextBox _search = new() { PlaceholderText = "Filter categories (e.g. NO, UK, sport, news, 24/7, XXX)..." };
    private readonly Button _btnShowMatch = new();
    private readonly Button _btnHideMatch = new();
    private readonly FlowLayoutPanel _chipsPanel = new() { AutoSize = true, WrapContents = true };
    private readonly Button _viewAll = new();
    private readonly Button _viewKept = new();
    private readonly Button _viewHidden = new();
    private readonly ListBox _list = new() { IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24 };

    private List<(string Name, int Count)> _shown = new();
    private string? _activePrefix;
    private int _viewMode; // 0 = All, 1 = Kept, 2 = Hidden
    private int _lastClicked = -1;

    private CategoryFilter? _result;
    public CategoryFilter? ResultFilter => _result;

    [GeneratedRegex(@"^([A-Za-z0-9/]+)\s*[\|:\-]", RegexOptions.Compiled)]
    private static partial Regex PrefixRegex();

    [GeneratedRegex(@"\b(xxx|adult|18\+|porn|erotic)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AdultRegex();

    [GeneratedRegex(@"(24/7|24x7|\bppv\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex Dump247Regex();

    public CategoryFilterDialog(string title, IReadOnlyList<(string Name, int Count)> categories, CategoryFilter? existing)
    {
        _all = categories;
        _hidden = existing?.ComputeHidden(categories.Select(c => c.Name)) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Text = title;
        ClientSize = new Size(620, 560);
        MinimumSize = new Size(520, 440);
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

        // Row 0: Summary + Show All / Hide All
        var topRow = new Panel { Dock = DockStyle.Top, Height = 30 };
        _summary.Location = new Point(0, 6);
        _summary.ForeColor = Color.FromArgb(236, 232, 224);
        _modeBadge.ForeColor = Color.FromArgb(136, 214, 236);
        var btnShowAll = MakeBtn("Show all");
        var btnHideAll = MakeBtn("Hide all");
        btnShowAll.Anchor = btnHideAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnHideAll.Location = new Point(topRow.Width - btnHideAll.Width, 1);
        btnShowAll.Location = new Point(btnHideAll.Left - btnShowAll.Width - 6, 1);
        btnShowAll.Click += (_, _) => { _hidden.Clear(); RefreshAll(); };
        btnHideAll.Click += (_, _) => { foreach (var c in _all) _hidden.Add(c.Name); RefreshAll(); };
        topRow.Controls.AddRange([_summary, btnShowAll, btnHideAll]);
        root.Controls.Add(topRow, 0, 0);

        // Row 1: Search + Show matching / Hide matching
        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 6, 0, 4) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _search.Dock = DockStyle.Fill;
        _search.BackColor = Color.FromArgb(14, 17, 21);
        _search.ForeColor = Color.White;
        _search.TextChanged += (_, _) => { _lastClicked = -1; RefreshList(); };
        StyleBtn(_btnShowMatch, "✓ Show matching", hot: true);
        StyleBtn(_btnHideMatch, "✕ Hide matching");
        _btnShowMatch.Margin = new Padding(6, 0, 4, 0);
        _btnHideMatch.Margin = new Padding(0);
        _btnShowMatch.Click += (_, _) => { foreach (var c in _shown) _hidden.Remove(c.Name); RefreshAll(); };
        _btnHideMatch.Click += (_, _) => { foreach (var c in _shown) _hidden.Add(c.Name); RefreshAll(); };
        searchRow.Controls.Add(_search, 0, 0);
        searchRow.Controls.Add(_btnShowMatch, 1, 0);
        searchRow.Controls.Add(_btnHideMatch, 2, 0);
        root.Controls.Add(searchRow, 0, 1);

        // Row 2: Auto-detected Prefix Chips
        _chipsPanel.Dock = DockStyle.Top;
        _chipsPanel.Margin = new Padding(0, 2, 0, 4);
        root.Controls.Add(_chipsPanel, 0, 2);

        // Row 3: View filter pills + Quick Hide presets
        var viewRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
        StyleBtn(_viewAll, "All");
        StyleBtn(_viewKept, "Kept");
        StyleBtn(_viewHidden, "Hidden");
        _viewAll.Click += (_, _) => { _viewMode = 0; _lastClicked = -1; RefreshList(); };
        _viewKept.Click += (_, _) => { _viewMode = 1; _lastClicked = -1; RefreshList(); };
        _viewHidden.Click += (_, _) => { _viewMode = 2; _lastClicked = -1; RefreshList(); };
        var btnAdult = MakeBtn("Hide Adult / XXX");
        var btn247 = MakeBtn("Hide 24/7 & PPV");
        btnAdult.Margin = new Padding(14, 0, 4, 0);
        btnAdult.Click += (_, _) => { foreach (var c in _all) if (AdultRegex().IsMatch(c.Name)) _hidden.Add(c.Name); RefreshAll(); };
        btn247.Click += (_, _) => { foreach (var c in _all) if (Dump247Regex().IsMatch(c.Name)) _hidden.Add(c.Name); RefreshAll(); };
        viewRow.Controls.AddRange([_viewAll, _viewKept, _viewHidden, btnAdult, btn247]);
        root.Controls.Add(viewRow, 0, 3);

        // Row 4: Category list (click to toggle, Shift+Click range)
        _list.Dock = DockStyle.Fill;
        _list.BackColor = Color.FromArgb(14, 17, 21);
        _list.ForeColor = Color.FromArgb(236, 232, 224);
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.DrawItem += DrawCategoryRow;
        _list.MouseDown += OnListMouseDown;
        root.Controls.Add(_list, 0, 4);

        // Row 5: Footer
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 36, Margin = new Padding(0, 8, 0, 0) };
        _modeBadge.Location = new Point(0, 9);
        var btnApply = MakeBtn("Apply filter", hot: true);
        var btnCancel = MakeBtn("Cancel");
        var btnReset = MakeBtn("Reset");
        btnApply.Anchor = btnCancel.Anchor = btnReset.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Location = new Point(foot.Width - btnCancel.Width, 4);
        btnApply.Location = new Point(btnCancel.Left - btnApply.Width - 6, 4);
        btnReset.Location = new Point(btnApply.Left - btnReset.Width - 6, 4);
        btnReset.Click += (_, _) => { _hidden.Clear(); _search.Text = ""; _activePrefix = null; _viewMode = 0; RefreshAll(); };
        btnApply.Click += (_, _) =>
        {
            _result = CategoryFilter.FromHidden(_all.Select(c => c.Name).ToList(), _hidden);
            DialogResult = DialogResult.OK;
            Close();
        };
        foot.Controls.AddRange([_modeBadge, btnReset, btnApply, btnCancel]);
        root.Controls.Add(foot, 0, 5);

        Controls.Add(root);
        CancelButton = btnCancel;
        RefreshAll();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }

    private static string? ExtractPrefix(string name)
    {
        Match m = PrefixRegex().Match(name.Trim());
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
    }

    private void RefreshAll()
    {
        RebuildChips();
        RefreshList();
    }

    private void RebuildChips()
    {
        _chipsPanel.SuspendLayout();
        _chipsPanel.Controls.Clear();
        var counts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, _) in _all)
        {
            string? p = ExtractPrefix(name);
            if (p == null) continue;
            if (!counts.TryGetValue(p, out var list)) counts[p] = list = new();
            list.Add(name);
        }
        var top = counts.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key).Take(12).ToList();
        if (top.Count == 0)
        {
            _chipsPanel.Visible = false;
            _chipsPanel.ResumeLayout();
            return;
        }
        _chipsPanel.Visible = true;
        foreach (var (pfx, names) in top)
        {
            int kept = names.Count(n => !_hidden.Contains(n));
            bool active = string.Equals(_activePrefix, pfx, StringComparison.OrdinalIgnoreCase);
            var chip = new Button
            {
                Text = $"{pfx} ({kept}/{names.Count})",
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Height = 24,
                Margin = new Padding(0, 0, 5, 4),
                Padding = new Padding(4, 0, 4, 0),
                Font = new Font("Segoe UI", 8.2f, active ? FontStyle.Bold : FontStyle.Regular),
                BackColor = active ? Color.FromArgb(26, 98, 124) : kept == 0 ? Color.FromArgb(18, 21, 25) : Color.FromArgb(30, 36, 44),
                ForeColor = active ? Color.White : kept == 0 ? Color.FromArgb(128, 134, 142) : Color.FromArgb(228, 234, 238),
            };
            chip.FlatAppearance.BorderColor = active ? Color.FromArgb(112, 224, 248) : Color.FromArgb(58, 68, 78);
            chip.Click += (_, _) =>
            {
                _activePrefix = string.Equals(_activePrefix, pfx, StringComparison.OrdinalIgnoreCase) ? null : pfx;
                _lastClicked = -1;
                RefreshAll();
            };
            chip.DoubleClick += (_, _) =>
            {
                bool hideGroup = kept > 0;
                foreach (string n in names)
                {
                    if (hideGroup) _hidden.Add(n); else _hidden.Remove(n);
                }
                RefreshAll();
            };
            _chipsPanel.Controls.Add(chip);
        }
        _chipsPanel.ResumeLayout();
    }

    private void RefreshList()
    {
        string q = _search.Text.Trim();
        _shown = _all.Where(c =>
        {
            bool hid = _hidden.Contains(c.Name);
            if (_viewMode == 1 && hid) return false;
            if (_viewMode == 2 && !hid) return false;
            if (_activePrefix != null && !string.Equals(ExtractPrefix(c.Name), _activePrefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (q.Length > 0 && !c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }).ToList();

        int keptCats = _all.Count(c => !_hidden.Contains(c.Name));
        int keptItems = _all.Where(c => !_hidden.Contains(c.Name)).Sum(c => c.Count);
        int totalItems = _all.Sum(c => c.Count);
        _summary.Text = totalItems > 0
            ? $"Keeping {keptCats} of {_all.Count} categories  ·  {keptItems:N0} of {totalItems:N0} items"
            : $"Keeping {keptCats} of {_all.Count} categories";

        var preview = CategoryFilter.FromHidden(_all.Select(c => c.Name).ToList(), _hidden);
        _modeBadge.Text = preview == null
            ? "All categories visible"
            : string.Equals(preview.Mode, "only", StringComparison.OrdinalIgnoreCase)
                ? $"Allowlist ({preview.Categories.Count} kept — new junk stays hidden)"
                : $"Blocklist ({preview.Categories.Count} hidden)";

        bool filtered = q.Length > 0 || _activePrefix != null;
        _btnShowMatch.Text = filtered ? $"✓ Show matching ({_shown.Count})" : "✓ Show all";
        _btnHideMatch.Text = filtered ? $"✕ Hide matching ({_shown.Count})" : "✕ Hide all";

        StyleBtn(_viewAll, $"All ({_all.Count})", hot: _viewMode == 0);
        StyleBtn(_viewKept, $"Kept ({keptCats})", hot: _viewMode == 1);
        StyleBtn(_viewHidden, $"Hidden ({_all.Count - keptCats})", hot: _viewMode == 2);

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var item in _shown) _list.Items.Add(item.Name);
        _list.EndUpdate();
    }

    private void OnListMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int idx = _list.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= _shown.Count) return;

        bool targetHide = !_hidden.Contains(_shown[idx].Name);
        if ((ModifierKeys & Keys.Shift) != 0 && _lastClicked >= 0 && _lastClicked < _shown.Count)
        {
            int lo = Math.Min(_lastClicked, idx);
            int hi = Math.Max(_lastClicked, idx);
            for (int i = lo; i <= hi; i++)
            {
                if (targetHide) _hidden.Add(_shown[i].Name); else _hidden.Remove(_shown[i].Name);
            }
        }
        else
        {
            if (targetHide) _hidden.Add(_shown[idx].Name); else _hidden.Remove(_shown[idx].Name);
        }
        _lastClicked = idx;
        RefreshAll();
    }

    private void DrawCategoryRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _shown.Count) return;
        var (name, count) = _shown[e.Index];
        bool kept = !_hidden.Contains(name);

        using var bg = new SolidBrush(kept ? Color.FromArgb(16, 20, 26) : Color.FromArgb(13, 15, 19));
        e.Graphics.FillRectangle(bg, e.Bounds);

        var checkRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top + 4, 15, 15);
        using (var cb = new SolidBrush(kept ? Color.FromArgb(30, 118, 148) : Color.FromArgb(22, 26, 32)))
        using (var cp = new Pen(kept ? Color.FromArgb(112, 224, 248) : Color.FromArgb(68, 76, 86)))
        {
            e.Graphics.FillRectangle(cb, checkRect);
            e.Graphics.DrawRectangle(cp, checkRect);
        }
        if (kept)
        {
            using var ck = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, "✓", ck, checkRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        Color fg = kept ? Color.FromArgb(236, 236, 232) : Color.FromArgb(128, 134, 142);
        var textRect = new Rectangle(checkRect.Right + 8, e.Bounds.Top, Math.Max(40, e.Bounds.Width - 105), e.Bounds.Height);
        using var font = new Font("Segoe UI", 9.2f, kept ? FontStyle.Regular : FontStyle.Strikeout);
        TextRenderer.DrawText(e.Graphics, name, font, textRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (count > 0)
        {
            var cntRect = new Rectangle(e.Bounds.Right - 72, e.Bounds.Top, 64, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, count.ToString("N0"), Font, cntRect, Color.FromArgb(148, 162, 174), TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
    }

    private static Button MakeBtn(string text, bool hot = false)
    {
        var b = new Button();
        StyleBtn(b, text, hot);
        return b;
    }

    private static void StyleBtn(Button b, string text, bool hot = false)
    {
        b.Text = text;
        b.AutoSize = true;
        b.Height = 27;
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = hot ? Color.FromArgb(26, 92, 118) : Color.FromArgb(30, 36, 44);
        b.ForeColor = hot ? Color.White : Color.FromArgb(228, 226, 220);
        b.FlatAppearance.BorderColor = hot ? Color.FromArgb(112, 224, 248) : Color.FromArgb(62, 70, 80);
    }
}
