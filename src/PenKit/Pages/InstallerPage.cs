using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace PenKit.Pages;

public sealed class InstallerPage : ContentControl
{
    readonly Catalog _cat;
    readonly TextBlock _summary = UI.T("", 12, UI.B("TextDim"), mono: true);
    readonly ProgressBar _bar = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 0, 0, 16), Background = UI.Hex("#1E2226"), BorderThickness = new Thickness(0), Foreground = UI.Ok };
    readonly Button _go, _cancel;
    CancellationTokenSource? _cts;

    IEnumerable<AppItem> All => _cat.Groups.SelectMany(g => g.Apps);

    public InstallerPage()
    {
        _cat = Catalog.Load();
        foreach (var g in _cat.Groups) g.Hook();

        _go = UI.Btn("Install selected", () => _ = Install(), primary: true);
        _cancel = UI.Btn("Cancel", () => _cts?.Cancel()); _cancel.IsEnabled = false;

        var root = new StackPanel();
        root.Children.Add(UI.Header("App Installer", "Your own apps install silently from the pen; everything else via winget (needs internet).",
            UI.Btn("Select all", () => SetAll(true)),
            UI.Btn("Missing only", SelectMissing, tip: "Select every app that isn't installed on this PC"),
            UI.Btn("Clear", () => SetAll(false)),
            _cancel, _go));
        root.Children.Add(_summary);
        root.Children.Add(_bar);
        _bar.Visibility = Visibility.Hidden;

        var wrap = new WrapPanel();
        foreach (var g in _cat.Groups) wrap.Children.Add(GroupCard(g));
        root.Children.Add(wrap);
        Content = UI.Scroll(root);

        foreach (var a in All) a.PropertyChanged += (_, _) => UpdateSummary();
        UpdateSummary();
        _ = DetectInstalled();
    }

    Border GroupCard(AppGroup g)
    {
        var color = UI.Hex(g.Color);
        var head = new CheckBox { IsThreeState = false, Tag = color, Content = UI.Row(UI.T(g.Name, 15, bold: true)) };
        head.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(AppGroup.AllSelected)) { Source = g, Mode = BindingMode.TwoWay });
        // clicking a partially-selected group selects all of it
        head.Click += (_, _) => { if (head.IsChecked == null) g.AllSelected = true; };

        var count = UI.T("", 11, UI.B("TextDim"), mono: true);
        count.SetBinding(TextBlock.TextProperty, new Binding(nameof(AppGroup.InstalledCount)) { Source = g, StringFormat = $"{{0}}/{g.Apps.Count} installed" });

        var headRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(count, Dock.Right); headRow.Children.Add(count); headRow.Children.Add(head);

        var list = new StackPanel();
        foreach (var a in g.Apps) list.Children.Add(AppRow(a, color));

        var stripe = new Border { Height = 3, Background = color, CornerRadius = new CornerRadius(2), Margin = new Thickness(-14, -14, -14, 12) };
        return UI.Card(UI.Col(stripe, headRow, list), 400);
    }

    static UIElement AppRow(AppItem a, Brush color)
    {
        var cb = new CheckBox { Tag = color, IsEnabled = a.CanInstall };
        cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(AppItem.Selected)) { Source = a, Mode = BindingMode.TwoWay });
        var name = UI.T(a.Name + (string.IsNullOrEmpty(a.Version) ? "" : $"  {a.Version}"), 13);
        var detail = UI.T(a.Detail, 10.5, UI.B("TextDim"), mono: true);
        cb.Content = UI.Col(name, detail);

        var badge = new Border { CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 1), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        var bt = UI.T("", 10, mono: true, bold: true);
        badge.Child = bt;
        void Paint()
        {
            bt.Text = a.Badge;
            badge.Visibility = string.IsNullOrEmpty(a.Badge) ? Visibility.Collapsed : Visibility.Visible;
            var c = a.Badge.StartsWith("INSTALLING") || a.Badge.StartsWith("QUEUED") ? UI.Info : UI.StatusBrush(a.Badge);
            bt.Foreground = c; badge.BorderBrush = c;
        }
        a.PropertyChanged += (_, _) => UI.RunUi(Paint);
        Paint();

        var src = UI.T(a.SourceLabel, 9.5, UI.B("TextDim"), mono: true);
        src.Margin = new Thickness(8, 0, 0, 0);
        var right = UI.Row(badge, src);
        var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); d.Children.Add(cb);
        return d;
    }

    void SetAll(bool on) { foreach (var g in _cat.Groups) g.AllSelected = on; }
    void SelectMissing() { foreach (var a in All) a.Selected = a.CanInstall && !a.Installed; }

    void UpdateSummary() => UI.RunUi(() =>
    {
        var sel = All.Count(a => a.Selected);
        _summary.Text = $"{All.Count()} apps · {All.Count(a => a.Installed)} already installed · {sel} selected";
        if (_cts == null) _go.Content = sel > 0 ? $"Install selected ({sel})" : "Install selected";
    });

    async Task DetectInstalled()
    {
        _summary.Text = "Checking what's already installed…";
        var names = await Task.Run(Installed.RegistryNames);
        var ids = Installed.WingetAvailable() ? await Installed.WingetIds() : [];
        // winget export misses some apps (e.g. self-updating browsers), so also match the uninstall-registry display name.
        // Match the whole name or a name followed by a boundary, so "Git" doesn't match "GitHub Desktop".
        bool NameInstalled(string name) => names.Any(n =>
            n.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase));
        foreach (var a in All)
            a.Installed = (a.Source == "winget" && ids.Contains(a.Id)) || NameInstalled(a.Name);
        UpdateSummary();
    }

    async Task Install()
    {
        var queue = All.Where(a => a.Selected && a.CanInstall).ToList();
        if (queue.Count == 0) return;
        if (queue.Any(a => a.Source == "winget") && !Installed.WingetAvailable())
        {
            MessageBox.Show("winget (App Installer) is missing on this PC, so store/online apps can't be installed. Install 'App Installer' from the Microsoft Store first.", "PenKit");
            return;
        }

        _cts = new CancellationTokenSource();
        _go.IsEnabled = false; _cancel.IsEnabled = true;
        foreach (var a in queue) a.Status = "QUEUED";
        int done = 0, ok = 0;
        _bar.Value = 0; _bar.Visibility = Visibility.Visible;
        try
        {
            foreach (var a in queue)
            {
                _cts.Token.ThrowIfCancellationRequested();
                a.Status = "INSTALLING…";
                Log.Write($"=== Installing {a.Name} ({a.SourceLabel})");
                int code;
                if (a.Source == "local")
                    code = await Shell.Run(a.FullPath, a.Args, _cts.Token);
                else
                    code = await Shell.Run("winget", $"install --id {a.Id} -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", _cts.Token);

                // winget: 0 ok, -1978335189 (0x8A15002B) = already installed / no upgrade
                var success = code == 0 || code == -1978335189 || code == 3010;
                a.Status = success ? (code == 3010 ? "DONE · REBOOT" : "DONE") : $"ERROR {code}";
                if (success) { a.Installed = true; a.Selected = false; ok++; }
                Log.Write($"=== {a.Name}: exit {code}");
                _bar.Value = ++done / (double)queue.Count;
            }
        }
        catch (OperationCanceledException) { Log.Write("Install cancelled"); }
        finally
        {
            foreach (var a in queue.Where(a => a.Status is "QUEUED" or "INSTALLING…")) a.Status = "";
            _cts = null; _go.IsEnabled = true; _cancel.IsEnabled = false;
            Log.Write($"Install run finished: {ok}/{queue.Count} succeeded");
            UpdateSummary();
        }
    }
}
