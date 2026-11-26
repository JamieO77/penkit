using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PenKit.Pages;

/// <summary>
/// Tweak definitions live in plain text so PowerShell needs no JSON escaping:
///   @@ id=x; group=Performance; name=Do thing; risk=low; default=true
///   @desc One line description
///   --check   (prints 1/0, or bytes for cleanup)
///   --apply
///   --revert
/// </summary>
public sealed class TweakFile
{
    public List<Tweak> Tweaks { get; set; } = [];

    public static TweakFile Load(string name)
    {
        var f = new TweakFile();
        var path = Pen.P("config", name);
        if (!System.IO.File.Exists(path)) return f;
        Tweak? cur = null; StringBuilder? sec = null; string secName = "";
        void Flush()
        {
            if (cur == null || sec == null) return;
            var s = sec.ToString().Trim();
            if (secName == "check") cur.Check = s; else if (secName == "apply") cur.Apply = s; else if (secName == "revert") cur.Revert = s;
            sec = null;
        }
        foreach (var raw in System.IO.File.ReadAllLines(path))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("@@"))
            {
                Flush();
                cur = new Tweak();
                foreach (var kv in line[2..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var i = kv.IndexOf('='); if (i < 0) continue;
                    var k = kv[..i].Trim().ToLowerInvariant(); var v = kv[(i + 1)..].Trim();
                    switch (k)
                    {
                        case "id": cur.Id = v; break;
                        case "group": cur.Group = v; break;
                        case "name": cur.Name = v; break;
                        case "risk": cur.Risk = v.ToLowerInvariant(); break;
                        case "default": cur.Default = v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    }
                }
                f.Tweaks.Add(cur);
            }
            else if (cur != null && line.StartsWith("@desc")) cur.Desc = line[5..].Trim();
            else if (cur != null && line.StartsWith("--") && line.Length > 2 && char.IsLetter(line[2]))
            { Flush(); secName = line[2..].Trim().ToLowerInvariant(); sec = new StringBuilder(); }
            else if (sec != null) sec.AppendLine(raw);
        }
        Flush();
        return f;
    }
}

public sealed class Tweak : Observable
{
    public string Id { get; set; } = "";
    public string Group { get; set; } = "General";
    public string Name { get; set; } = "";
    public string Desc { get; set; } = "";
    /// <summary>Optimizer: prints 1 if already applied. Cleaner: prints bytes reclaimable.</summary>
    public string Check { get; set; } = "";
    public string Apply { get; set; } = "";
    public string Revert { get; set; } = "";
    public string Risk { get; set; } = "low"; // low | medium | high
    public bool Default { get; set; }

    bool _sel; string _state = "";
    public bool Selected { get => _sel; set => Set(ref _sel, value); }
    public string State { get => _state; set => Set(ref _state, value); }
    public long Bytes { get; set; }  // cleaner: measured reclaimable bytes
}

/// <summary>Data-driven page for Sys Optimizer (config\tweaks.json) and Sys Cleaner (config\cleanup.json).</summary>
public class TweaksPage : ContentControl
{
    public enum Mode { Optimizer, Cleaner }
    readonly Mode _mode;
    readonly List<Tweak> _items;
    readonly TextBlock _summary = UI.T("", 12, UI.B("TextDim"), mono: true);
    readonly CheckBox _restore = new() { Content = "Create a restore point first (recommended)", IsChecked = true, Margin = new Thickness(0, 6, 0, 12) };
    readonly Button _run;
    bool _busy;

    public TweaksPage(Mode mode)
    {
        _mode = mode;
        _items = TweakFile.Load(mode == Mode.Optimizer ? "tweaks.txt" : "cleanup.txt").Tweaks;
        // Nothing pre-selected — the user ticks exactly what they want (Cleaner especially must not run unticked items).
        foreach (var t in _items) { t.Selected = false; t.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Tweak.Selected)) UpdateSummary(); }; }

        _run = UI.Btn(mode == Mode.Optimizer ? "Apply selected" : "Clean selected", () => _ = Run(), primary: true);
        var root = new StackPanel();
        root.Children.Add(mode == Mode.Optimizer
            ? UI.Header("Sys Optimizer", "Speed, privacy and usability tweaks for Windows 11. Each one shows its current state and can be reverted.",
                UI.Btn("Recommended", () => { foreach (var t in _items) t.Selected = t.Default && t.State != "APPLIED"; }),
                UI.Btn("Clear", () => { foreach (var t in _items) t.Selected = false; }),
                UI.Btn("Re-check", () => _ = Check()), _run)
            : UI.Header("Sys Cleaner", "Measures how much each target would free before deleting anything.",
                UI.Btn("Select all", () => { foreach (var t in _items) t.Selected = true; }),
                UI.Btn("Clear", () => { foreach (var t in _items) t.Selected = false; }),
                UI.Btn("Re-scan", () => _ = Check()), _run));
        root.Children.Add(_summary);
        if (mode == Mode.Optimizer) root.Children.Add(_restore); else root.Children.Add(new Border { Height = 12 });

        var wrap = new WrapPanel();
        foreach (var grp in _items.GroupBy(t => t.Group))
        {
            var list = new StackPanel();
            list.Children.Add(UI.T(grp.Key, 15, bold: true));
            list.Children.Add(new Border { Height = 8 });
            foreach (var t in grp) list.Children.Add(Row(t));
            wrap.Children.Add(UI.Card(list, 560));
        }
        root.Children.Add(wrap);
        Content = UI.Scroll(root);
        _ = Check();
    }

    UIElement Row(Tweak t)
    {
        var accent = t.Risk switch { "high" => UI.Bad, "medium" => UI.Warn, _ => UI.Ok };
        var cb = new CheckBox { Tag = accent };
        cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(Tweak.Selected)) { Source = t, Mode = BindingMode.TwoWay });
        var desc = UI.T(t.Desc, 11, UI.B("TextDim"), wrap: true); desc.MaxWidth = 360;
        cb.Content = UI.Col(UI.Row(UI.T(t.Name, 13), t.Risk != "low" ? UI.Badge(t.Risk.ToUpperInvariant(), accent) : new Border()), desc);

        var state = UI.T("…", 10.5, UI.Dim, mono: true, bold: true);
        void Paint() { state.Text = t.State; state.Foreground = t.State.EndsWith("B") || t.State.Contains("MB") || t.State.Contains("GB") ? UI.Warn : UI.StatusBrush(t.State); }
        t.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Tweak.State)) UI.RunUi(Paint); };

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(state);
        if (_mode == Mode.Optimizer && !string.IsNullOrWhiteSpace(t.Revert))
        {
            var rv = new Button { Content = "revert", Padding = new Thickness(6, 1, 6, 1), FontSize = 10, Margin = new Thickness(8, 0, 0, 0) };
            rv.Click += async (_, _) => { if (_busy) return; _busy = true; try { Log.Write($"Reverting: {t.Name}"); await Shell.PowerShellLogged(t.Revert); } finally { _busy = false; } await Check(); };
            right.Children.Add(rv);
        }
        var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); d.Children.Add(cb);
        return d;
    }

    /// <summary>One PowerShell run evaluates every check and returns {id: value}.</summary>
    async Task Check()
    {
        _summary.Text = _mode == Mode.Optimizer ? "Checking current state…" : "Measuring…";
        var sb = new StringBuilder("$r=[ordered]@{};");
        foreach (var t in _items.Where(t => !string.IsNullOrWhiteSpace(t.Check)))
            sb.Append($"try{{$r['{t.Id}']=[string](& {{ {t.Check} }})}}catch{{$r['{t.Id}']='?'}};");
        sb.Append("$r | ConvertTo-Json -Compress");
        var j = await Shell.PowerShellJson(sb.ToString());
        long total = 0; int applied = 0;
        foreach (var t in _items)
        {
            var v = j?.Str(t.Id)?.Trim() ?? "?";
            if (_mode == Mode.Optimizer)
            {
                t.State = v == "1" ? "APPLIED" : v == "0" ? "NOT SET" : string.IsNullOrWhiteSpace(t.Check) ? "" : "UNKNOWN";
                if (v == "1") applied++;
            }
            else
            {
                if (long.TryParse(v.Split('\n').LastOrDefault()?.Trim(), out var bytes))
                { total += bytes; t.Bytes = bytes; t.State = string.IsNullOrWhiteSpace(t.Check) ? "" : Size(bytes); }
                else { t.Bytes = 0; t.State = string.IsNullOrWhiteSpace(t.Check) ? "" : "— (measured on run)"; }
            }
        }
        _applied = applied; _total = total;
        UpdateSummary();
    }

    int _applied; long _total;
    void UpdateSummary() => UI.RunUi(() =>
    {
        if (_mode == Mode.Optimizer)
        {
            var sel = _items.Count(t => t.Selected);
            _summary.Text = $"{_items.Count} tweaks · {_applied} already applied · {sel} selected";
        }
        else
        {
            var selItems = _items.Where(t => t.Selected).ToList();
            var selBytes = selItems.Sum(t => t.Bytes);
            _summary.Text = $"{_items.Count} targets · about {Size(_total)} reclaimable in total · {selItems.Count} selected ≈ {Size(selBytes)}";
        }
    });

    public static string Size(long b) => b switch
    {
        >= 1L << 30 => $"{b / (double)(1L << 30):N1} GB",
        >= 1L << 20 => $"{b / (double)(1L << 20):N0} MB",
        >= 1L << 10 => $"{b / 1024.0:N0} KB",
        _ => $"{b} B",
    };

    async Task Run()
    {
        var sel = _items.Where(t => t.Selected && !string.IsNullOrWhiteSpace(t.Apply)).ToList();
        if (sel.Count == 0 || _busy) return;
        var risky = sel.Where(t => t.Risk is "high" or "medium").Select(t => $"• {t.Name} [{t.Risk.ToUpperInvariant()}]").ToList();
        if (risky.Count > 0 && MessageBox.Show("These can delete data or change system behaviour:\n\n" + string.Join("\n", risky) + "\n\nContinue?", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _busy = true; _run.IsEnabled = false;
        try
        {
            if (_mode == Mode.Optimizer && _restore.IsChecked == true)
            {
                Log.Write("Creating restore point…");
                await Shell.PowerShellLogged("""
                    New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' -Name SystemRestorePointCreationFrequency -Value 0 -PropertyType DWord -Force | Out-Null
                    Enable-ComputerRestore -Drive "$env:SystemDrive\" -ErrorAction SilentlyContinue
                    Checkpoint-Computer -Description 'PenKit before tweaks' -RestorePointType MODIFY_SETTINGS
                    'restore point created'
                    """);
            }
            foreach (var t in sel)
            {
                t.State = "RUNNING…";
                Log.Write($"=== {t.Name}");
                var code = await Shell.PowerShellLogged(t.Apply);
                t.State = code == 0 ? "DONE" : $"ERROR {code}";
                t.Selected = false;
            }
            Log.Write($"{(_mode == Mode.Optimizer ? "Tweaks" : "Cleanup")} finished. Some changes need sign-out or restart.");
        }
        finally { _busy = false; _run.IsEnabled = true; await Check(); }
    }
}

public sealed class CleanerPage : TweaksPage { public CleanerPage() : base(Mode.Cleaner) { } }
