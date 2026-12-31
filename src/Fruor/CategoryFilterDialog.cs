// Fast IPTV category filter dialog in pure WPF + Roda-Look (instant search, prefix chips, Shift-click range toggle,
// Select/Clear visible, auto Allowlist/Blocklist compaction).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Fruor;

internal sealed class CategoryFilterDialog : Window
{
    private sealed class CatRow
    {
        public string Name { get; init; } = "";
        public int Count { get; init; }
        public bool Checked { get; set; }
        public string Prefix { get; init; } = "";
    }

    private readonly List<CatRow> _all;
    private readonly List<CatRow> _visible = new();
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly TextBlock _summary;
    private int _lastClickedIndex = -1;

    public CategoryFilter? ResultFilter { get; private set; }

    public CategoryFilterDialog(string title, IReadOnlyList<(string Name, int Count)> categories, CategoryFilter? existing)
    {
        FruorTheme.StyleWindow(this, $"Filter categories — {title}", 560, 580);
        ShowInTaskbar = false;

        _all = categories.Select(c => new CatRow
        {
            Name = c.Name,
            Count = c.Count,
            Checked = existing == null || existing.Allows(c.Name),
            Prefix = ExtractPrefix(c.Name),
        }).ToList();

        var root = new DockPanel { Margin = new Thickness(12) };

        // Top search + quick actions
        var topStack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _search = FruorTheme.Box();
        _search.ToolTip = "Type to filter categories (e.g. NO, UK, Sport, 4K...)";
        _search.TextChanged += (_, _) => RebuildList();
        var clearSearch = FruorTheme.Btn("Clear", () => _search.Text = "");
        clearSearch.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(clearSearch, Dock.Right);
        searchRow.Children.Add(clearSearch);
        searchRow.Children.Add(_search);
        topStack.Children.Add(searchRow);

        // Quick prefix chips
        var prefixes = _all.Where(c => !string.IsNullOrEmpty(c.Prefix))
            .GroupBy(c => c.Prefix, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).Take(10).Select(g => g.Key).ToList();
        if (prefixes.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (string p in prefixes)
            {
                string prefix = p;
                var chip = FruorTheme.Btn(prefix, () => TogglePrefix(prefix));
                chip.Padding = new Thickness(8, 2, 8, 2);
                chip.FontSize = 11.5;
                chip.Margin = new Thickness(0, 0, 4, 4);
                chips.Children.Add(chip);
            }
            topStack.Children.Add(chips);
        }

        var btnBar = new WrapPanel();
        btnBar.Children.Add(FruorTheme.Btn("Keep visible", () => SetVisible(true)));
        btnBar.Children.Add(FruorTheme.Btn("Hide visible", () => SetVisible(false)));
        btnBar.Children.Add(FruorTheme.Btn("Only visible", OnlyVisible));
        btnBar.Children.Add(FruorTheme.Btn("All on", () => { foreach (CatRow r in _all) r.Checked = true; RebuildList(); }));
        btnBar.Children.Add(FruorTheme.Btn("All off", () => { foreach (CatRow r in _all) r.Checked = false; RebuildList(); }));
        topStack.Children.Add(btnBar);

        DockPanel.SetDock(topStack, Dock.Top);
        root.Children.Add(topStack);

        // Bottom summary + Apply / Cancel
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _summary = FruorTheme.Label("", muted: true, size: 12);
        var ok = FruorTheme.Btn("Apply filter", ApplyAndClose, accent: true);
        ok.IsDefault = true;
        var cancel = FruorTheme.Btn("Cancel", () => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0);
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
        rightBtns.Children.Add(ok);
        rightBtns.Children.Add(cancel);
        DockPanel.SetDock(rightBtns, Dock.Right);
        bottom.Children.Add(rightBtns);
        bottom.Children.Add(_summary);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _list = FruorTheme.List();
        _list.PreviewMouseLeftButtonDown += OnListClick;
        root.Children.Add(_list);

        Content = FruorTheme.Card(root, new Thickness(2));
        RebuildList();
        Loaded += (_, _) => _search.Focus();
    }

    private void RebuildList()
    {
        string q = _search.Text.Trim();
        _visible.Clear();
        _list.Items.Clear();
        foreach (CatRow r in _all)
        {
            if (q.Length > 0 && !r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            _visible.Add(r);
            var cb = new CheckBox
            {
                IsChecked = r.Checked,
                Foreground = r.Checked ? FruorTheme.Text : FruorTheme.Muted,
                Content = r.Count > 0 ? $"{r.Name} ({r.Count})" : r.Name,
                IsHitTestVisible = false,
                Margin = new Thickness(2, 2, 2, 2),
            }.As("RodaCheckBox");
            _list.Items.Add(cb);
        }
        int kept = _all.Count(c => c.Checked);
        _summary.Text = $"Showing {kept} of {_all.Count} categories  (Shift+click for range)";
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        DependencyObject? dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListBoxItem) dep = VisualTreeHelper.GetParent(dep);
        if (dep is not ListBoxItem item) return;
        int idx = _list.ItemContainerGenerator.IndexFromContainer(item);
        if (idx < 0 || idx >= _visible.Count) return;

        bool target = !_visible[idx].Checked;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _lastClickedIndex >= 0 && _lastClickedIndex < _visible.Count)
        {
            int from = Math.Min(_lastClickedIndex, idx);
            int to = Math.Max(_lastClickedIndex, idx);
            for (int i = from; i <= to; i++) _visible[i].Checked = target;
        }
        else
        {
            _visible[idx].Checked = target;
        }
        _lastClickedIndex = idx;
        RebuildList();
        e.Handled = true;
    }

    private void TogglePrefix(string prefix)
    {
        var matches = _all.Where(c => string.Equals(c.Prefix, prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        bool anyOff = matches.Any(c => !c.Checked);
        foreach (CatRow r in matches) r.Checked = anyOff;
        RebuildList();
    }

    private void SetVisible(bool check)
    {
        foreach (CatRow r in _visible) r.Checked = check;
        RebuildList();
    }

    private void OnlyVisible()
    {
        var set = new HashSet<CatRow>(_visible);
        foreach (CatRow r in _all) r.Checked = set.Contains(r);
        RebuildList();
    }

    private void ApplyAndClose()
    {
        var kept = _all.Where(c => c.Checked).Select(c => c.Name).ToList();
        var hidden = _all.Where(c => !c.Checked).Select(c => c.Name).ToList();
        if (hidden.Count == 0)
            ResultFilter = null;
        else if (kept.Count <= hidden.Count)
            ResultFilter = new CategoryFilter { Mode = "allow", Categories = kept };
        else
            ResultFilter = new CategoryFilter { Mode = "block", Categories = hidden };
        DialogResult = true;
    }

    private static string ExtractPrefix(string name)
    {
        int sep = name.IndexOfAny(['|', ':', '-', '/']);
        if (sep is >= 2 and <= 6)
        {
            string p = name[..sep].Trim().ToUpperInvariant();
            if (p.Length >= 2 && p.All(c => char.IsLetterOrDigit(c) || c == ' ')) return p;
        }
        return "";
    }
}
