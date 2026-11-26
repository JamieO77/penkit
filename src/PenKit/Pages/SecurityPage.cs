using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PenKit.Pages;

public sealed class SecCheck : Observable
{
    public string Id = "", Name = "", Desc = "", Area = "General", Severity = "medium", Script = "", Fix = "";
    public HashSet<string> Profiles = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Refs = new(StringComparer.OrdinalIgnoreCase);
    string _result = "", _detail = "";
    public string Result { get => _result; set => Set(ref _result, value); }
    public string Detail { get => _detail; set => Set(ref _detail, value); }
}

public sealed class SecurityPage : ContentControl
{
    public static readonly (string Key, string Name, string Color)[] ProfileDefs =
    [
        ("CE", "Cyber Essentials", "#2CE5A7"),
        ("ISO", "ISO 27001", "#3DA9FC"),
        ("CIS", "CIS Windows 11", "#FFB020"),
        ("PCI", "PCI DSS", "#FF4FD1"),
    ];

    readonly List<SecCheck> _checks = LoadChecks();
    readonly Dictionary<string, ToggleButton> _profileToggles = new();
    readonly WrapPanel _scores = new() { Margin = new Thickness(0, 6, 0, 10) };
    readonly StackPanel _list = new();
    readonly Button _scan, _fix, _report;
    bool _busy;

    public SecurityPage()
    {
        _scan = UI.Btn("Run audit", () => _ = Scan(), primary: true);
        _fix = UI.Btn("Fix failed (where possible)", () => _ = FixFailed()); _fix.IsEnabled = false;
        _report = UI.Btn("Export report", Export); _report.IsEnabled = false;

        var root = new StackPanel();
        root.Children.Add(UI.Header("Security Checker",
            "Audits this PC against the technical controls of the selected standards. It checks the Windows side only: ISO 27001 and PCI DSS also need policies and processes no tool can verify.",
            _report, _fix, _scan));

        var toggles = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        toggles.Children.Add(UI.Label("profiles  "));
        foreach (var (key, name, color) in ProfileDefs)
        {
            var cb = new CheckBox { Content = name, IsChecked = key is "CE" or "CIS", Tag = UI.Hex(color), Margin = new Thickness(0, 0, 22, 0) };
            cb.Click += (_, _) => Render();
            _profileToggles[key] = cb;
            toggles.Children.Add(cb);
        }
        root.Children.Add(toggles);
        root.Children.Add(_scores);
        root.Children.Add(_list);
        Content = UI.Scroll(root);
        Render();
    }

    IEnumerable<string> ActiveProfiles => _profileToggles.Where(p => p.Value.IsChecked == true).Select(p => p.Key);
    IEnumerable<SecCheck> Visible => _checks.Where(c => c.Profiles.Overlaps(ActiveProfiles));

    void Render()
    {
        _scores.Children.Clear();
        foreach (var (key, name, color) in ProfileDefs.Where(p => ActiveProfiles.Contains(p.Key)))
        {
            var cs = _checks.Where(c => c.Profiles.Contains(key)).ToList();
            var done = cs.Where(c => c.Result is "PASS" or "FAIL" or "WARN").ToList();
            var pass = done.Count(c => c.Result == "PASS");
            var pct = done.Count == 0 ? "—" : $"{pass * 100 / done.Count}%";
            var fails = done.Count(c => c.Result == "FAIL");
            _scores.Children.Add(UI.Card(UI.Col(
                UI.Label(name),
                UI.Row(UI.T(pct, 26, UI.Hex(color), mono: true, bold: true)),
                UI.T(done.Count == 0 ? $"{cs.Count} checks · not run" : $"{pass}/{done.Count} pass · {fails} fail", 11.5, UI.B("TextDim"), mono: true)), 230, UI.Hex(color)));
        }

        _list.Children.Clear();
        foreach (var area in Visible.GroupBy(c => c.Area))
        {
            var col = new StackPanel();
            col.Children.Add(UI.T(area.Key, 15, bold: true));
            col.Children.Add(new Border { Height = 6 });
            foreach (var c in area) col.Children.Add(CheckRow(c));
            _list.Children.Add(UI.Card(col));
        }
    }

    UIElement CheckRow(SecCheck c)
    {
        var res = string.IsNullOrEmpty(c.Result) ? "—" : c.Result;
        var color = c.Result == "" ? UI.Dim : UI.StatusBrush(c.Result);
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(UI.T(res, 11, color, mono: true, bold: true));

        var tags = UI.Row();
        foreach (var (key, _, col) in ProfileDefs.Where(p => c.Profiles.Contains(p.Key)))
            tags.Children.Add(UI.Badge(c.Refs.TryGetValue(key, out var r) && r != "" ? $"{key} {r}" : key, UI.Hex(col)));
        var sev = c.Severity == "high" ? UI.Bad : c.Severity == "low" ? UI.Dim : UI.Warn;
        var title = UI.Row(UI.T(c.Name, 13), UI.Badge(c.Severity.ToUpperInvariant(), sev));
        var mid = UI.Col(title, UI.T(string.IsNullOrEmpty(c.Detail) ? c.Desc : c.Detail, 11, UI.B("TextDim"), mono: !string.IsNullOrEmpty(c.Detail), wrap: true));
        Grid.SetColumn(mid, 1); g.Children.Add(mid);
        Grid.SetColumn(tags, 2); tags.VerticalAlignment = VerticalAlignment.Top; g.Children.Add(tags);
        return g;
    }

    async Task Scan()
    {
        if (_busy) return; _busy = true; _scan.IsEnabled = false;
        try
        {
            var todo = Visible.ToList();
            foreach (var c in todo) { c.Result = "…"; c.Detail = ""; }
            Render();
            Log.Write($"Security audit: {todo.Count} checks ({string.Join(", ", ActiveProfiles)})");
            var sb = new StringBuilder("$r=[ordered]@{};");
            foreach (var c in todo)
                sb.Append($"try{{$r['{c.Id}']=[string]((& {{ {c.Script} }}) -join ' ')}}catch{{$r['{c.Id}']='WARN|check error: '+$_.Exception.Message}};");
            sb.Append("$r | ConvertTo-Json -Compress");
            var j = await Shell.PowerShellJson(sb.ToString());
            foreach (var c in todo)
            {
                var v = (j?.Str(c.Id) ?? "").Trim();
                var i = v.IndexOf('|');
                c.Result = (i > 0 ? v[..i] : v).Trim().ToUpperInvariant() switch { "PASS" => "PASS", "FAIL" => "FAIL", "WARN" => "WARN", _ => "WARN" };
                c.Detail = i > 0 ? v[(i + 1)..].Trim() : v == "" ? "no result" : v;
                if (c.Result == "FAIL") Log.Write($"FAIL  {c.Name}: {c.Detail}");
            }
            var f = todo.Count(c => c.Result == "FAIL");
            Log.Write($"Audit done: {todo.Count(c => c.Result == "PASS")} pass, {todo.Count(c => c.Result == "WARN")} warn, {f} fail");
            _fix.IsEnabled = todo.Any(c => c.Result == "FAIL" && c.Fix != "");
            _report.IsEnabled = true;
        }
        finally { _busy = false; _scan.IsEnabled = true; Render(); }
    }

    async Task FixFailed()
    {
        var fixable = Visible.Where(c => c.Result == "FAIL" && c.Fix != "").ToList();
        if (fixable.Count == 0) return;
        if (MessageBox.Show("PenKit will change these settings:\n\n" + string.Join("\n", fixable.Select(c => "• " + c.Name)) +
                "\n\nSome (BitLocker, RDP, SMB) can affect how you use this PC. Continue?", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _busy = true; _fix.IsEnabled = false;
        try { foreach (var c in fixable) { Log.Write($"=== Fixing: {c.Name}"); await Shell.PowerShellLogged(c.Fix); } }
        finally { _busy = false; }
        await Scan();
    }

    void Export()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"<html><head><meta charset='utf-8'><title>Security audit {Environment.MachineName}</title><style>body{{background:#0f1113;color:#e6e8eb;font-family:Segoe UI;padding:24px}}td,th{{padding:6px 10px;border-bottom:1px solid #2a2f35;text-align:left}}.PASS{{color:#2ce5a7}}.FAIL{{color:#ff5470}}.WARN{{color:#ffb020}}</style></head><body>");
        sb.AppendLine($"<h1>Security audit: {Environment.MachineName}</h1><p>{DateTime.Now:yyyy-MM-dd HH:mm} · profiles: {string.Join(", ", ActiveProfiles)}</p><table><tr><th>Result</th><th>Check</th><th>Detail</th><th>Standards</th></tr>");
        foreach (var c in Visible)
            sb.AppendLine($"<tr><td class='{c.Result}'>{c.Result}</td><td>{System.Net.WebUtility.HtmlEncode(c.Name)}</td><td>{System.Net.WebUtility.HtmlEncode(c.Detail)}</td><td>{string.Join(", ", c.Profiles.Select(p => c.Refs.TryGetValue(p, out var r) && r != "" ? $"{p} {r}" : p))}</td></tr>");
        sb.AppendLine("</table></body></html>");
        Directory.CreateDirectory(Pen.P("reports"));
        var path = Pen.P("reports", $"security-{Environment.MachineName}-{DateTime.Now:yyyyMMdd-HHmm}.html");
        File.WriteAllText(path, sb.ToString());
        Log.Write("Report saved: " + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>
    /// config\security.txt:
    ///   @@ id=x; area=Firewall; name=...; severity=high; CE=Firewalls; ISO=A.8.20; CIS=9.1.1; PCI=1.5.1
    ///   @desc ...
    ///   --check   (prints PASS|detail, FAIL|detail or WARN|detail)
    ///   --fix
    /// A profile key present in the header (even empty) means the check belongs to that profile.
    /// </summary>
    public static List<SecCheck> LoadChecks()
    {
        var list = new List<SecCheck>();
        var path = Pen.P("config", "security.txt");
        if (!File.Exists(path)) return list;
        SecCheck? cur = null; StringBuilder? sec = null; string secName = "";
        void Flush() { if (cur != null && sec != null) { if (secName == "check") cur.Script = sec.ToString().Trim(); else if (secName == "fix") cur.Fix = sec.ToString().Trim(); } sec = null; }
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("@@"))
            {
                Flush(); cur = new SecCheck(); list.Add(cur);
                foreach (var kv in line[2..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var i = kv.IndexOf('='); var k = (i < 0 ? kv : kv[..i]).Trim(); var v = i < 0 ? "" : kv[(i + 1)..].Trim();
                    switch (k.ToLowerInvariant())
                    {
                        case "id": cur.Id = v; break;
                        case "name": cur.Name = v; break;
                        case "area": cur.Area = v; break;
                        case "severity": cur.Severity = v.ToLowerInvariant(); break;
                        case "ce" or "iso" or "cis" or "pci": cur.Profiles.Add(k.ToUpperInvariant()); cur.Refs[k.ToUpperInvariant()] = v; break;
                    }
                }
            }
            else if (cur != null && line.StartsWith("@desc")) cur.Desc = line[5..].Trim();
            else if (cur != null && line.StartsWith("--") && line.Length > 2 && char.IsLetter(line[2])) { Flush(); secName = line[2..].Trim().ToLowerInvariant(); sec = new StringBuilder(); }
            else if (sec != null) sec.AppendLine(raw);
        }
        Flush();
        return list;
    }
}
