using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PenKit.Pages;

public sealed class OverviewPage : ContentControl
{
    const string SysScript = """
        $os = Get-CimInstance Win32_OperatingSystem
        $cs = Get-CimInstance Win32_ComputerSystem
        $cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
        $c = Get-PSDrive C
        $fw = (Get-NetFirewallProfile | Where-Object { -not $_.Enabled }).Count
        $mp = try { Get-MpComputerStatus -ErrorAction Stop } catch { $null }
        $bl = try { (Get-BitLockerVolume -MountPoint C: -ErrorAction Stop).ProtectionStatus.ToString() } catch { 'Unknown' }
        $hv = (Get-CimInstance Win32_ComputerSystem).HypervisorPresent
        $whpx = try { (Get-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -ErrorAction Stop).State.ToString() } catch { 'Unknown' }
        $pend = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired')
        $err = (Get-WinEvent -FilterHashtable @{LogName='System','Application';Level=1,2;StartTime=(Get-Date).AddHours(-24)} -ErrorAction SilentlyContinue | Measure-Object).Count
        [pscustomobject]@{
          os = "$($os.Caption) $($os.Version) (build $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').DisplayVersion))"
          model = "$($cs.Manufacturer) $($cs.Model)"
          cpu = $cpu
          ram = "{0:N1} GB total, {1:N1} GB free" -f ($cs.TotalPhysicalMemory/1GB), ($os.FreePhysicalMemory/1MB)
          disk = "{0:N0} GB free of {1:N0} GB" -f ($c.Free/1GB), (($c.Used+$c.Free)/1GB)
          diskPct = [math]::Round($c.Free/($c.Used+$c.Free)*100)
          uptime = ((Get-Date) - $os.LastBootUpTime).ToString('d\d\ hh\h\ mm\m')
          fwOff = $fw
          av = if ($mp) { if ($mp.RealTimeProtectionEnabled) { 'ON' } else { 'OFF' } } else { 'Unknown' }
          avAge = if ($mp) { $mp.AntivirusSignatureAge } else { -1 }
          bitlocker = $bl
          hypervisor = $hv
          whpx = $whpx
          pendingReboot = $pend
          errors24h = $err
        } | ConvertTo-Json -Compress
        """;

    readonly WrapPanel _sys = new();
    readonly WrapPanel _modules = new();

    public OverviewPage()
    {
        var root = new StackPanel();
        root.Children.Add(UI.Header("System overview", $"{Environment.MachineName}  ·  everything PenKit can do on this machine, at a glance",
            UI.Btn("Refresh", () => _ = Load())));
        root.Children.Add(UI.Label("Host readout"));
        _sys.Margin = new Thickness(0, 8, 0, 18);
        root.Children.Add(_sys);
        root.Children.Add(UI.Label("Modules"));
        _modules.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(_modules);
        Content = UI.Scroll(root);
        BuildModules();
        _ = Load();
    }

    void BuildModules()
    {
        var cat = SafeCatalog();
        int apps = cat?.Groups.Sum(g => g.Apps.Count) ?? 0;
        int onPen = cat?.Groups.SelectMany(g => g.Apps).Count(a => a.Source == "local" && !a.Missing) ?? 0;
        int tweaks = TweakFile.Load("tweaks.txt").Tweaks.Count;
        int cleans = TweakFile.Load("cleanup.txt").Tweaks.Count;
        int checks = SecurityPage.LoadChecks().Count;
        int portals = Json.LoadConfig<PortalFile>("portals.json").Groups.Sum(g => g.Links.Count);
        bool qemu = File.Exists(Pen.P("vm", "qemu", "qemu-system-x86_64.exe"));
        int images = Directory.Exists(Pen.P("vm", "images")) ? Directory.GetFiles(Pen.P("vm", "images"), "*.qcow2").Length : 0;

        Module("install", "⬇", "App Installer", $"{apps} apps in {cat?.Groups.Count ?? 0} groups", $"{onPen} of your own installers on the pen", "#2CE5A7");
        Module("browsers", "◎", "Browsers & Portals", $"{portals} portals & admin pages", "bookmarks organiser, extension restore", "#3DA9FC");
        Module("optimize", "⚡", "Sys Optimizer", $"{tweaks} speed & privacy tweaks", "restore point before changes", "#FFB020");
        Module("clean", "✦", "Sys Cleaner", $"{cleans} cleanup targets", "measures space before deleting", "#FF4FD1");
        Module("vm", "▣", "VM Loader", qemu ? $"QEMU ready · {images} image(s)" : "QEMU not on pen yet", "SSH-only or full desktop", "#A78BFA");
        Module("security", "⛨", "Security Checker", $"{checks} checks", "Cyber Essentials · ISO 27001 · CIS · PCI DSS", "#FF5470");
        Module("trouble", "✚", "Troubleshooter", "errors, issues, outdated apps", "repair tools: SFC, DISM, network reset", "#22D3EE");
    }

    static Catalog? SafeCatalog() { try { return Catalog.Load(); } catch { return null; } }

    void Module(string key, string icon, string title, string line1, string line2, string color)
    {
        var c = UI.Hex(color);
        var body = UI.Col(
            UI.Row(UI.T(icon, 18, c), new Border { Width = 10 }, UI.T(title, 15, bold: true)),
            new Border { Height = 10 },
            UI.T(line1, 12.5, mono: true),
            UI.T(line2, 12, UI.B("TextDim"), wrap: true));
        var card = UI.Card(body, 300);
        card.Cursor = Cursors.Hand;
        card.MouseEnter += (_, _) => card.BorderBrush = c;
        card.MouseLeave += (_, _) => card.BorderBrush = UI.B("Line");
        card.MouseLeftButtonUp += (_, _) => MainWindow.Instance?.Go(key);
        _modules.Children.Add(card);
    }

    async Task Load()
    {
        _sys.Children.Clear();
        _sys.Children.Add(UI.Card(UI.T("Reading system…", 12, UI.Dim, mono: true), 300));
        var j = await Shell.PowerShellJson(SysScript);
        _sys.Children.Clear();
        if (j is not { } s) { _sys.Children.Add(UI.Card(UI.T("Could not read system info (see console).", 12, UI.Bad), 400)); return; }

        _sys.Children.Add(UI.Card(UI.Col(
            UI.KV("os", s.Str("os")), UI.KV("model", s.Str("model")), UI.KV("cpu", s.Str("cpu")),
            UI.KV("memory", s.Str("ram")), UI.KV("uptime", s.Str("uptime"))), 560));

        int.TryParse(s.Str("diskPct"), out var pct);
        int.TryParse(s.Str("fwOff"), out var fwOff);
        int.TryParse(s.Str("errors24h"), out var errs);
        int.TryParse(s.Str("avAge"), out var avAge);
        var bl = s.Str("bitlocker");
        _sys.Children.Add(UI.Card(UI.Col(
            UI.KV("disk C:", s.Str("disk"), pct < 10 ? UI.Bad : pct < 20 ? UI.Warn : UI.Ok),
            UI.KV("firewall", fwOff == 0 ? "ALL PROFILES ON" : $"{fwOff} PROFILE(S) OFF", fwOff == 0 ? UI.Ok : UI.Bad),
            UI.KV("defender", s.Str("av") + (avAge >= 0 ? $" · sigs {avAge}d old" : ""), s.Str("av") == "ON" && avAge <= 3 ? UI.Ok : UI.Warn),
            UI.KV("bitlocker", bl == "On" ? "ON" : bl.ToUpperInvariant(), bl == "On" ? UI.Ok : UI.Warn),
            UI.KV("errors 24h", errs.ToString(), errs == 0 ? UI.Ok : errs < 20 ? UI.Warn : UI.Bad),
            UI.KV("reboot", s.Str("pendingReboot") == "True" ? "PENDING" : "not needed", s.Str("pendingReboot") == "True" ? UI.Warn : UI.Ok),
            UI.KV("vm accel", s.Str("whpx") == "Enabled" ? "WHPX ENABLED" : $"WHPX {s.Str("whpx").ToUpperInvariant()}", s.Str("whpx") == "Enabled" ? UI.Ok : UI.Warn),
            UI.KV("winget", Installed.WingetAvailable() ? "available" : "MISSING", Installed.WingetAvailable() ? UI.Ok : UI.Bad)), 420));
    }
}
