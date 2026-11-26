using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace PenKit.Pages;

public sealed class Upgrade : Observable
{
    public string Name = "", Id = "", Version = "", Available = "";
    bool _sel = true; public bool Selected { get => _sel; set => Set(ref _sel, value); }
}

public sealed class TroubleshootPage : ContentControl
{
    const string HealthScript = """
        $since7 = (Get-Date).AddDays(-7); $since1 = (Get-Date).AddDays(-1)
        $ev = Get-WinEvent -FilterHashtable @{LogName='System','Application';Level=1,2;StartTime=$since7} -ErrorAction SilentlyContinue
        $top = $ev | Group-Object ProviderName | Sort-Object Count -Descending | Select-Object -First 40 | ForEach-Object {
          $last = $_.Group | Sort-Object TimeCreated -Descending | Select-Object -First 1
          $msg = ($last.Message -split "`r?`n")[0]; if ($msg.Length -gt 240) { $msg = $msg.Substring(0,240) + '…' }
          [pscustomobject]@{ source=$_.Name; count=$_.Count; id=$last.Id; log=$last.LogName; last=$last.TimeCreated.ToString('dd MMM HH:mm'); msg=$msg; level=$last.LevelDisplayName } }
        $crash = (Get-WinEvent -FilterHashtable @{LogName='System';Id=41;ProviderName='Microsoft-Windows-Kernel-Power';StartTime=(Get-Date).AddDays(-30)} -ErrorAction SilentlyContinue | Measure-Object).Count
        $bsod = (Get-WinEvent -FilterHashtable @{LogName='System';Id=1001;ProviderName='Microsoft-Windows-WER-SystemErrorReporting';StartTime=(Get-Date).AddDays(-30)} -ErrorAction SilentlyContinue | Measure-Object).Count
        $appCrash = (Get-WinEvent -FilterHashtable @{LogName='Application';Id=1000;StartTime=$since7} -ErrorAction SilentlyContinue | Measure-Object).Count
        $disks = Get-PhysicalDisk | ForEach-Object { "$($_.FriendlyName): $($_.HealthStatus)" }
        $diskBad = @(Get-PhysicalDisk | Where-Object HealthStatus -ne 'Healthy').Count
        $dev = @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Error' }) | ForEach-Object { "$($_.FriendlyName)" }
        $svc = @(Get-CimInstance Win32_Service -Filter "StartMode='Auto' AND State<>'Running'" | Where-Object { $_.Name -notmatch '^(gupdate|edgeupdate|MapsBroker|sppsvc|RemoteRegistry|WbioSrvc|BITS|TrustedInstaller|clr_optimization|wuauserv|GoogleUpdater|brave|tiledatamodelsvc|ShellHWDetection|CDPSvc|DoSvc|UsoSvc|cbdhsvc|webthreatdefsvc)' -and $_.Name -notmatch '_[0-9a-f]{4,}$' }) | ForEach-Object { "$($_.DisplayName) ($($_.Name))" }
        $rel = (Get-CimInstance Win32_ReliabilityStabilityMetrics -ErrorAction SilentlyContinue | Sort-Object TimeGenerated -Descending | Select-Object -First 1).SystemStabilityIndex
        $pend = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired')
        $startup = @(Get-CimInstance Win32_StartupCommand -ErrorAction SilentlyContinue).Count
        $c = Get-PSDrive C
        [pscustomobject]@{
          errors24 = @($ev | Where-Object TimeCreated -ge $since1).Count; errors7 = @($ev).Count
          crashes = $crash; bsod = $bsod; appCrash = $appCrash
          disks = ($disks -join '; '); diskBad = $diskBad
          devices = @($dev); services = @($svc)
          stability = if ($rel) { [math]::Round($rel,1) } else { -1 }
          pendingReboot = $pend; startup = $startup
          freeGb = [math]::Round($c.Free/1GB,1)
          top = @($top)
        } | ConvertTo-Json -Depth 4 -Compress
        """;

    readonly WrapPanel _cards = new();
    readonly StackPanel _issues = new();
    readonly StackPanel _errors = new();
    readonly StackPanel _upgrades = new();
    readonly TextBlock _healthSummary = UI.T("Scanning…", 12, UI.Dim, mono: true);
    readonly TextBlock _upStatus = UI.T("", 11.5, UI.B("TextDim"), mono: true);
    List<Upgrade> _ups = [];
    string _lastReport = "";
    bool _scanning, _checkingUpgrades, _upgrading;

    public TroubleshootPage()
    {
        var root = new DockPanel();
        var head = UI.Header("Troubleshooter", "Full health readout, repair tools, error logs and outdated apps.",
            UI.Btn("Export report", Export), UI.Btn("Re-scan", () => _ = Scan(), primary: true));
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(UI.Tabs(
            ("Health", () => UI.Scroll(UI.Col(_healthSummary, new Border { Height = 10 }, _cards, new Border { Height = 10 }, _issues))),
            ("Repair tools", () => UI.Scroll(Tools())),
            ("Error log", () => UI.Scroll(UI.Col(UI.Label("Top error & warning sources, last 7 days"), new Border { Height = 10 }, _errors))),
            ("Outdated apps", () => UI.Scroll(OutdatedTab()))));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
        _ = Scan();
        _ = CheckUpgrades();
    }

    UIElement OutdatedTab()
    {
        var tools = UI.Row(UI.Btn("Check for updates", () => _ = CheckUpgrades()), UI.Btn("Select all", () => { foreach (var u in _ups) u.Selected = true; }),
            UI.Btn("Clear", () => { foreach (var u in _ups) u.Selected = false; }), UI.Btn("Update selected", () => _ = RunUpgrades(), primary: true), _upStatus);
        tools.Margin = new Thickness(0, 0, 0, 12);
        return UI.Col(tools, _upgrades);
    }

    UIElement Tools()
    {
        (string Group, string Name, string Tip, Func<Task> Run)[] tools =
        [
            ("Windows repair", "System File Checker", "sfc /scannow: repairs corrupt Windows files (10–20 min)", () => Ps("sfc /scannow")),
            ("Windows repair", "DISM RestoreHealth", "Repairs the Windows image (needs internet, 10–30 min)", () => Ps("DISM /Online /Cleanup-Image /RestoreHealth")),
            ("Windows repair", "Check disk (online)", "chkdsk C: /scan without a reboot", () => Ps("chkdsk $env:SystemDrive /scan")),
            ("Windows repair", "Reset Windows Update", "Clears and restarts the update services", () => Ps("""
                Stop-Service wuauserv,bits,cryptsvc,msiserver -Force -ErrorAction SilentlyContinue
                $t = Get-Date -Format yyyyMMddHHmm
                Rename-Item "$env:windir\SoftwareDistribution" "SoftwareDistribution.old$t" -ErrorAction SilentlyContinue
                Rename-Item "$env:windir\System32\catroot2" "catroot2.old$t" -ErrorAction SilentlyContinue
                Start-Service wuauserv,bits,cryptsvc,msiserver -ErrorAction SilentlyContinue; 'Windows Update reset'
                """)),
            ("Windows repair", "Re-register Store apps", "Fixes broken Start, Settings or Store apps", () => Ps("Get-AppxPackage -AllUsers | Where-Object { $_.InstallLocation } | ForEach-Object { Add-AppxPackage -DisableDevelopmentMode -Register \"$($_.InstallLocation)\\AppXManifest.xml\" -ErrorAction SilentlyContinue }; 'done'")),
            ("Network", "Reset network stack", "Flush DNS, reset Winsock and TCP/IP. Restart after.", () => Ps("ipconfig /flushdns; netsh winsock reset; netsh int ip reset; ipconfig /release; ipconfig /renew")),
            ("Network", "Flush DNS", "Clears cached DNS lookups", () => Ps("ipconfig /flushdns; 'flushed'")),
            ("Network", "Release / renew IP", "", () => Ps("ipconfig /release; ipconfig /renew")),
            ("System", "Restart Explorer", "Fixes a frozen taskbar or Start menu", () => Ps("Stop-Process -Name explorer -Force; Start-Sleep 2; if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer }")),
            ("System", "Start stopped services", "Starts automatic services that aren't running", () => Ps("Get-CimInstance Win32_Service -Filter \"StartMode='Auto' AND State<>'Running'\" | ForEach-Object { try { Start-Service $_.Name -ErrorAction Stop; \"started $($_.Name)\" } catch {} }")),
            ("System", "Battery report", "powercfg battery health report (laptops)", async () => { var p = Report("battery", "html"); await Shell.Run("powercfg", $"/batteryreport /output \"{p}\""); Launch(p); }),
            ("System", "Energy / sleep report", "Finds what keeps the PC awake (60 s)", async () => { var p = Report("energy", "html"); await Shell.Run("powercfg", $"/energy /output \"{p}\""); Launch(p); }),
            ("Open", "Reliability Monitor", "", () => { Launch("perfmon.exe", "/rel"); return Task.CompletedTask; }),
            ("Open", "Event Viewer", "", () => { Launch("eventvwr.msc"); return Task.CompletedTask; }),
            ("Open", "Device Manager", "", () => { Launch("devmgmt.msc"); return Task.CompletedTask; }),
            ("Open", "Services", "", () => { Launch("services.msc"); return Task.CompletedTask; }),
            ("Open", "Memory diagnostic", "Schedules a RAM test at next restart", () => { Launch("mdsched.exe"); return Task.CompletedTask; }),
            ("Open", "Resource Monitor", "", () => { Launch("resmon.exe"); return Task.CompletedTask; }),
            ("Open", "Task Manager: startup", "", () => { Launch("taskmgr.exe", "/0 /startup"); return Task.CompletedTask; }),
        ];
        var col = new StackPanel();
        foreach (var grp in tools.GroupBy(t => t.Group))
        {
            var card = new StackPanel();
            card.Children.Add(UI.T(grp.Key, 14, bold: true));
            card.Children.Add(new Border { Height = 8 });
            var wrap = new WrapPanel();
            foreach (var t in grp)
            {
                var b = new Button { Content = t.Name, ToolTip = string.IsNullOrEmpty(t.Tip) ? null : t.Tip, Margin = new Thickness(0, 0, 8, 8), MinWidth = 180 };
                b.Click += async (_, _) => { b.IsEnabled = false; Log.Write($"=== {t.Name}"); try { await t.Run(); } finally { b.IsEnabled = true; Log.Write($"=== {t.Name} finished"); } };
                wrap.Children.Add(b);
            }
            card.Children.Add(wrap);
            col.Children.Add(UI.Card(card));
        }
        return col;
    }

    static Task Ps(string s) => Shell.PowerShellLogged(s);
    static string Report(string name, string ext) { Directory.CreateDirectory(Pen.P("reports")); return Pen.P("reports", $"{name}-{Environment.MachineName}-{DateTime.Now:yyyyMMdd-HHmm}.{ext}"); }
    static void Launch(string f, string a = "") { try { Process.Start(new ProcessStartInfo(f, a) { UseShellExecute = true }); } catch (Exception ex) { Log.Write($"{f}: {ex.Message}"); } }

    async Task Scan()
    {
        if (_scanning) return; _scanning = true;
        try {
        _cards.Children.Clear(); _issues.Children.Clear(); _errors.Children.Clear();
        _healthSummary.Text = "Scanning event logs, disks, devices and services…";
        var j = await Shell.PowerShellJson(HealthScript);
        if (j is not { } h) { _healthSummary.Text = "Scan failed (see console)."; return; }
        _healthSummary.Text = "";

        int I(string k) => int.TryParse(h.Str(k), out var v) ? v : 0;
        double.TryParse(h.Str("stability"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var stab);
        Stat("Stability index", stab < 0 ? "n/a" : $"{stab:0.0}/10", stab < 0 ? UI.Dim : stab >= 8 ? UI.Ok : stab >= 5 ? UI.Warn : UI.Bad);
        Stat("Errors 24h / 7d", $"{I("errors24")} / {I("errors7")}", I("errors24") == 0 ? UI.Ok : I("errors24") < 25 ? UI.Warn : UI.Bad);
        Stat("Shutdowns 30d", I("crashes").ToString(), I("crashes") == 0 ? UI.Ok : UI.Bad);
        Stat("Blue screens 30d", I("bsod").ToString(), I("bsod") == 0 ? UI.Ok : UI.Bad);
        Stat("App crashes 7d", I("appCrash").ToString(), I("appCrash") == 0 ? UI.Ok : I("appCrash") < 10 ? UI.Warn : UI.Bad);
        Stat("Disk health", I("diskBad") == 0 ? "all healthy" : $"{I("diskBad")} NOT HEALTHY", I("diskBad") == 0 ? UI.Ok : UI.Bad);
        double.TryParse(h.Str("freeGb"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var free);
        Stat("Free on C:", $"{free:0.#} GB", free > 50 ? UI.Ok : free > 15 ? UI.Warn : UI.Bad);
        Stat("Startup items", I("startup").ToString(), I("startup") < 15 ? UI.Ok : UI.Warn);
        Stat("Restart", h.Str("pendingReboot") == "True" ? "PENDING" : "not needed", h.Str("pendingReboot") == "True" ? UI.Warn : UI.Ok);

        var issues = new List<(string, string, string)>();
        if (h.TryGetProperty("devices", out var devs)) foreach (var d in devs.EnumerateArray()) issues.Add(("Device problem", d.GetString() ?? "", "Device Manager"));
        if (h.TryGetProperty("services", out var svcs)) foreach (var s in svcs.EnumerateArray()) issues.Add(("Service not running", s.GetString() ?? "", "Start stopped services"));
        if (I("diskBad") > 0) issues.Add(("Disk", h.Str("disks"), "Back up now; check disk"));
        if (I("bsod") > 0) issues.Add(("Blue screens", $"{I("bsod")} in 30 days", "Reliability Monitor, Memory diagnostic"));
        if (I("crashes") > 0) issues.Add(("Power loss / hard resets", $"{I("crashes")} unexpected shutdowns in 30 days", "Energy report, check PSU/battery"));
        if (h.Str("pendingReboot") == "True") issues.Add(("Restart pending", "Updates or installs are waiting for a restart", "Restart the PC"));

        var ic = new StackPanel();
        ic.Children.Add(UI.Row(UI.T("Detected issues", 15, bold: true), UI.Badge(issues.Count.ToString(), issues.Count == 0 ? UI.Ok : UI.Warn)));
        ic.Children.Add(new Border { Height = 6 });
        if (issues.Count == 0) ic.Children.Add(UI.T("Nothing obviously wrong.", 12, UI.Ok));
        foreach (var (kind, what, fix) in issues)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            g.Children.Add(UI.T(kind, 12, UI.Warn, mono: true));
            var w = UI.T(what, 12, wrap: true); Grid.SetColumn(w, 1); g.Children.Add(w);
            var f = UI.T("→ " + fix, 11.5, UI.B("TextDim")); Grid.SetColumn(f, 2); g.Children.Add(f);
            ic.Children.Add(g);
        }
        _issues.Children.Add(UI.Card(ic));

        var rep = new StringBuilder($"Troubleshooter report {Environment.MachineName} {DateTime.Now:yyyy-MM-dd HH:mm}\n\n");
        foreach (var (k, w, f) in issues) rep.AppendLine($"[{k}] {w}  -> {f}");
        rep.AppendLine("\nTop error sources (7 days):");
        if (h.TryGetProperty("top", out var top))
            foreach (var e in top.EnumerateArray())
            {
                rep.AppendLine($"{e.Str("count"),5}x  {e.Str("source")} (event {e.Str("id")}, {e.Str("log")}, last {e.Str("last")}): {e.Str("msg")}");
                var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(UI.T($"{e.Str("count")}×", 12.5, e.Str("level") == "Critical" ? UI.Bad : UI.Warn, mono: true, bold: true));
                var mid = UI.Col(
                    UI.Row(UI.T(e.Str("source"), 12.5, bold: true), UI.Badge($"ID {e.Str("id")}", UI.Info), UI.Badge(e.Str("log").ToUpperInvariant(), UI.Dim), UI.T("   last " + e.Str("last"), 11, UI.B("TextDim"), mono: true)),
                    UI.T(e.Str("msg"), 11, UI.B("TextDim"), wrap: true));
                Grid.SetColumn(mid, 1); g.Children.Add(mid);
                _errors.Children.Add(g);
            }
        if (_errors.Children.Count == 0) _errors.Children.Add(UI.T("No errors or warnings logged in the last 7 days.", 12, UI.Ok));
        _lastReport = rep.ToString();
        } finally { _scanning = false; }
    }

    void Stat(string label, string value, System.Windows.Media.Brush color) =>
        _cards.Children.Add(UI.Card(UI.Col(UI.Label(label), UI.T(value, 20, color, mono: true, bold: true)), 205));

    async Task CheckUpgrades()
    {
        if (_checkingUpgrades) return; _checkingUpgrades = true;
        try {
        _upgrades.Children.Clear();
        if (!Installed.WingetAvailable()) { _upStatus.Text = "winget not available on this PC"; return; }
        _upStatus.Text = "asking winget…";
        var o = await Shell.Capture("winget", "upgrade --accept-source-agreements --disable-interactivity --include-unknown");
        _ups = ParseTable(o);
        _upStatus.Text = $"{_ups.Count} update(s) available";
        if (_ups.Count == 0) { _upgrades.Children.Add(UI.T("Everything winget knows about is up to date.", 12, UI.Ok)); return; }
        foreach (var u in _ups)
        {
            var cb = new CheckBox { IsChecked = u.Selected, Margin = new Thickness(0, 3, 0, 3), Content = UI.Row(UI.T(u.Name, 12.5), UI.T($"   {u.Version} → ", 11.5, UI.B("TextDim"), mono: true), UI.T(u.Available, 11.5, UI.Ok, mono: true), UI.T("   " + u.Id, 10.5, UI.B("TextDim"), mono: true)) };
            cb.Click += (_, _) => u.Selected = cb.IsChecked == true;
            u.PropertyChanged += (_, _) => UI.RunUi(() => cb.IsChecked = u.Selected);
            _upgrades.Children.Add(cb);
        }
        } finally { _checkingUpgrades = false; }
    }

    static List<Upgrade> ParseTable(string o)
    {
        var lines = o.Replace("\r", "").Split('\n').Select(l => l.Contains('\b') ? l[(l.LastIndexOf('\b') + 1)..] : l).ToList();
        var hi = lines.FindIndex(l => l.TrimStart().StartsWith("Name") && l.Contains(" Id ") && l.Contains("Version"));
        if (hi < 0) return [];
        var head = lines[hi][lines[hi].IndexOf("Name")..];
        int cId = head.IndexOf("Id"), cVer = head.IndexOf("Version"), cAv = head.IndexOf("Available"), cSrc = head.IndexOf("Source");
        var res = new List<Upgrade>();
        foreach (var raw in lines.Skip(hi + 2))
        {
            var l = raw.TrimStart('…');
            if (l.Trim().Length == 0 || char.IsDigit(l.Trim()[0]) && l.Contains("upgrade")) break;
            if (l.Length < cAv) continue;
            string Cut(int a, int b) => a < l.Length ? l[a..Math.Min(b < 0 ? l.Length : b, l.Length)].Trim() : "";
            var u = new Upgrade { Name = Cut(0, cId), Id = Cut(cId, cVer), Version = Cut(cVer, cAv), Available = Cut(cAv, cSrc) };
            if (u.Id.Length > 0 && !u.Id.Contains(' ')) res.Add(u);
        }
        return res;
    }

    async Task RunUpgrades()
    {
        if (_upgrading) return; _upgrading = true;
        try {
        foreach (var u in _ups.Where(u => u.Selected).ToList())
        {
            Log.Write($"=== Updating {u.Name} {u.Version} → {u.Available}");
            var code = await Shell.Run("winget", $"upgrade --id {u.Id} -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity");
            Log.Write($"=== {u.Name}: exit {code}");
        }
        } finally { _upgrading = false; }
        await CheckUpgrades();
    }

    void Export()
    {
        var p = Report("troubleshoot", "txt");
        File.WriteAllText(p, _lastReport + "\nOutdated apps:\n" + string.Join("\n", _ups.Select(u => $"  {u.Name} ({u.Id}) {u.Version} -> {u.Available}")));
        Log.Write("Report saved: " + p);
        Launch(p);
    }
}
