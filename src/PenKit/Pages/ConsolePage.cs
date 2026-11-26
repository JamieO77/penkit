using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PenKit.Pages;

/// <summary>A command runner with one-click helpers. Runs each command fresh (PowerShell or CMD) and streams output here.</summary>
public sealed class ConsolePage : ContentControl
{
    readonly TextBox _input = new();
    readonly TextBox _out = new();
    readonly ComboBox _shell = new();
    readonly List<string> _history = new();
    int _histIdx = -1;
    bool _busy;

    public ConsolePage()
    {
        _shell.Items.Add("PowerShell"); _shell.Items.Add("CMD"); _shell.SelectedIndex = 0;
        StyleCombo(_shell);

        _out.Background = UI.Hex("#0B0C0E"); _out.Foreground = UI.Hex("#9AA3AD"); _out.BorderThickness = new Thickness(1);
        _out.BorderBrush = UI.B("Line"); _out.IsReadOnly = true; _out.FontFamily = UI.Mono; _out.FontSize = 12;
        _out.Padding = new Thickness(12); _out.TextWrapping = TextWrapping.NoWrap;
        _out.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; _out.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _out.Text = $"PenKit console on {Environment.MachineName} — running as {(MainWindow.IsAdmin ? "ADMINISTRATOR" : "standard user")}.\r\nType a command and press Enter, or use a helper below. Output is also saved to the log.\r\n\r\n";

        _input.Background = UI.B("Panel2"); _input.Foreground = UI.B("Text"); _input.CaretBrush = UI.B("Accent");
        _input.BorderBrush = UI.B("Line"); _input.FontFamily = UI.Mono; _input.FontSize = 13; _input.Padding = new Thickness(10, 8, 10, 8);
        _input.KeyDown += OnKey;

        var run = UI.Btn("Run", () => _ = Run(_input.Text), primary: true);
        var clear = UI.Btn("Clear", () => _out.Clear());
        var openReal = UI.Btn("Open real shell", OpenRealShell, tip: "Opens an interactive admin PowerShell/CMD window");

        var inputRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var prompt = UI.T("❯", 16, UI.B("Accent"), mono: true); prompt.Margin = new Thickness(0, 0, 8, 0); prompt.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(prompt, Dock.Left);
        var rightBtns = UI.Row(run, clear); DockPanel.SetDock(rightBtns, Dock.Right); rightBtns.Margin = new Thickness(8, 0, 0, 0);
        inputRow.Children.Add(prompt); inputRow.Children.Add(rightBtns); inputRow.Children.Add(_input);

        var root = new DockPanel();
        var head = UI.Header("Console", "Run commands with one-click helpers. Everything runs with this app's admin rights.",
            _shell, openReal);
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(inputRow, Dock.Top); root.Children.Add(inputRow);

        var helpers = new ScrollViewer { Content = Helpers(), MaxHeight = 232, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(helpers, Dock.Bottom); root.Children.Add(helpers);
        root.Children.Add(new Border { BorderBrush = UI.B("Line"), BorderThickness = new Thickness(0), Child = _out });

        Content = new Border { Padding = new Thickness(28, 22, 28, 16), Child = root };
    }

    void OnKey(object? s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; _ = Run(_input.Text); }
        else if (e.Key == Key.Up && _history.Count > 0) { e.Handled = true; _histIdx = Math.Max(0, (_histIdx < 0 ? _history.Count : _histIdx) - 1); _input.Text = _history[_histIdx]; _input.CaretIndex = _input.Text.Length; }
        else if (e.Key == Key.Down && _histIdx >= 0) { e.Handled = true; _histIdx++; if (_histIdx >= _history.Count) { _histIdx = -1; _input.Text = ""; } else _input.Text = _history[_histIdx]; _input.CaretIndex = _input.Text.Length; }
    }

    void Append(string s) => UI.RunUi(() => { _out.AppendText(s); _out.ScrollToEnd(); });

    async Task Run(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd.Length == 0 || _busy) return;
        if (_history.LastOrDefault() != cmd) _history.Add(cmd);
        _histIdx = -1;
        var cmdStr = cmd;
        _input.Text = "";
        _busy = true;
        var isPs = _shell.SelectedIndex == 0;
        Append($"❯ {cmdStr}\r\n");
        Log.Write($"[console:{(isPs ? "ps" : "cmd")}] {cmdStr}");
        try
        {
            var psi = isPs
                ? new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " +
                    "\"$ProgressPreference='SilentlyContinue';" + cmdStr.Replace("\"", "\\\"") + "\"")
                : new ProcessStartInfo("cmd.exe", "/c " + cmdStr);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) Append(e.Data + "\r\n"); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Append(e.Data + "\r\n"); };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            await p.WaitForExitAsync();
            Append($"[exit {p.ExitCode}]\r\n\r\n");
        }
        catch (Exception ex) { Append("ERROR: " + ex.Message + "\r\n\r\n"); }
        finally { _busy = false; }
    }

    void OpenRealShell()
    {
        var isPs = _shell.SelectedIndex == 0;
        try { Process.Start(new ProcessStartInfo(isPs ? "powershell.exe" : "cmd.exe") { UseShellExecute = true }); }
        catch (Exception ex) { Append("ERROR: " + ex.Message + "\r\n"); }
    }

    UIElement Helpers()
    {
        // Each helper either runs immediately, or (prefix "?") drops a template into the input for you to edit.
        (string Group, string Label, string Cmd)[] items =
        [
            ("Network", "IP config", "ipconfig /all"),
            ("Network", "Ping", "?ping -n 4 "),
            ("Network", "Trace route", "?tracert "),
            ("Network", "Open ports", "Get-NetTCPConnection -State Listen | Sort-Object LocalPort | Select-Object LocalAddress,LocalPort,OwningProcess,@{n='Proc';e={(Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).Name}} | Format-Table -Auto"),
            ("Network", "Active connections", "Get-NetTCPConnection -State Established | Select-Object LocalPort,RemoteAddress,RemotePort,@{n='Proc';e={(Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).Name}} | Format-Table -Auto"),
            ("Network", "DNS servers", "Get-DnsClientServerAddress | Where-Object ServerAddresses | Format-Table -Auto"),
            ("Network", "Wi-Fi passwords", "(netsh wlan show profiles) | Select-String ':(.+)$' | ForEach-Object { $n=$_.Matches.Groups[1].Value.Trim(); netsh wlan show profile name=\"$n\" key=clear | Select-String 'Key Content' | ForEach-Object { \"$n = $($_.ToString().Split(':')[1].Trim())\" } }"),
            ("System", "System info", "systeminfo"),
            ("System", "Top CPU processes", "Get-Process | Sort-Object CPU -Descending | Select-Object -First 15 Name,Id,@{n='CPU(s)';e={[math]::Round($_.CPU,1)}},@{n='RAM(MB)';e={[math]::Round($_.WS/1MB)}} | Format-Table -Auto"),
            ("System", "Top RAM processes", "Get-Process | Sort-Object WS -Descending | Select-Object -First 15 Name,Id,@{n='RAM(MB)';e={[math]::Round($_.WS/1MB)}} | Format-Table -Auto"),
            ("System", "Startup programs", "Get-CimInstance Win32_StartupCommand | Select-Object Name,Command,Location | Format-Table -Auto -Wrap"),
            ("System", "Running services", "Get-Service | Where-Object Status -eq Running | Sort-Object DisplayName | Select-Object Status,Name,DisplayName | Format-Table -Auto"),
            ("System", "Scheduled tasks (ready)", "Get-ScheduledTask | Where-Object State -eq Ready | Select-Object TaskPath,TaskName | Format-Table -Auto"),
            ("System", "Uptime", "(Get-CimInstance Win32_OperatingSystem).LastBootUpTime"),
            ("System", "Environment vars", "Get-ChildItem Env: | Sort-Object Name | Format-Table -Auto"),
            ("Disk", "Drives & free space", "Get-PSDrive -PSProvider FileSystem | Select-Object Name,@{n='Used(GB)';e={[math]::Round($_.Used/1GB,1)}},@{n='Free(GB)';e={[math]::Round($_.Free/1GB,1)}} | Format-Table -Auto"),
            ("Disk", "Biggest folders here", "?Get-ChildItem 'C:\\' -Directory | ForEach-Object { [pscustomobject]@{Folder=$_.Name; GB=[math]::Round((Get-ChildItem $_.FullName -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum/1GB,2)} } | Sort-Object GB -Descending | Select-Object -First 15 | Format-Table -Auto"),
            ("Disk", "SMART / disk health", "Get-PhysicalDisk | Select-Object FriendlyName,MediaType,HealthStatus,@{n='Size(GB)';e={[math]::Round($_.Size/1GB)}} | Format-Table -Auto"),
            ("Apps", "List installed apps", "Get-ItemProperty 'HKLM:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*','HKLM:\\Software\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*' | Where-Object DisplayName | Select-Object DisplayName,DisplayVersion,Publisher | Sort-Object DisplayName | Format-Table -Auto"),
            ("Apps", "Search winget", "?winget search "),
            ("Apps", "Install via winget", "?winget install --id  -e --silent --accept-package-agreements --accept-source-agreements"),
            ("Apps", "Uninstall via winget", "?winget uninstall --id "),
            ("Apps", "All winget updates", "winget upgrade --all --silent --accept-package-agreements --accept-source-agreements --disable-interactivity"),
            ("Apps", "Download a file", "?Invoke-WebRequest '' -OutFile \"$env:USERPROFILE\\Downloads\\file\""),
            ("Users", "Local users", "Get-LocalUser | Select-Object Name,Enabled,LastLogon,PasswordLastSet | Format-Table -Auto"),
            ("Users", "Local admins", "Get-LocalGroupMember -SID 'S-1-5-32-544' | Select-Object Name,ObjectClass | Format-Table -Auto"),
            ("Users", "Who am I (groups & privileges)", "whoami /all"),
            ("Users", "Logged-on users", "query user 2>$null; if(-not $?){ (Get-CimInstance Win32_LoggedOnUser).Antecedent.Name | Sort-Object -Unique }"),
            ("Security", "Firewall status", "Get-NetFirewallProfile | Select-Object Name,Enabled,DefaultInboundAction,DefaultOutboundAction | Format-Table -Auto"),
            ("Security", "Defender status", "Get-MpComputerStatus | Select-Object AMRunningMode,RealTimeProtectionEnabled,IsTamperProtected,AntivirusSignatureAge,QuickScanEndTime | Format-List"),
            ("Security", "BitLocker status", "Get-BitLockerVolume | Select-Object MountPoint,VolumeStatus,ProtectionStatus,EncryptionPercentage | Format-Table -Auto"),
            ("Security", "Recent failed logons", "Get-WinEvent -FilterHashtable @{LogName='Security';Id=4625;StartTime=(Get-Date).AddDays(-7)} -MaxEvents 20 -ErrorAction SilentlyContinue | Select-Object TimeCreated,@{n='User';e={$_.Properties[5].Value}} | Format-Table -Auto"),
            ("Maintenance", "Pending reboot?", "(Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending') -or (Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired')"),
            ("Maintenance", "Installed updates", "Get-HotFix | Sort-Object InstalledOn -Descending | Select-Object -First 20 HotFixID,Description,InstalledOn | Format-Table -Auto"),
            ("Maintenance", "Group policy result", "gpresult /r /scope computer"),
            ("Maintenance", "Driver list", "Get-CimInstance Win32_PnPSignedDriver | Where-Object DeviceName | Select-Object DeviceName,DriverVersion,DriverDate | Sort-Object DeviceName | Format-Table -Auto"),
            ("Disk", "Find large files (>500 MB)", "?Get-ChildItem 'C:\\Users' -Recurse -File -ErrorAction SilentlyContinue | Where-Object Length -gt 500MB | Sort-Object Length -Descending | Select-Object FullName,@{n='GB';e={[math]::Round($_.Length/1GB,2)}} | Format-Table -Auto"),
            ("Run", "Open Run dialog", "RUN"),
            ("Run", "Control Panel", "control"),
            ("Run", "God Mode (all settings)", "explorer shell:::{ED7BA470-8E54-465E-825C-99712043E01C}"),
            ("Run", "Programs & Features", "appwiz.cpl"),
            ("Run", "Disk Cleanup", "cleanmgr"),
        ];
        var col = new StackPanel();
        foreach (var grp in items.GroupBy(i => i.Group))
        {
            var card = new StackPanel();
            card.Children.Add(UI.T(grp.Key, 12.5, bold: true));
            card.Children.Add(new Border { Height = 6 });
            var wrap = new WrapPanel();
            foreach (var it in grp)
            {
                var b = new Button { Content = it.Label, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, Padding = new Thickness(10, 5, 10, 5) };
                b.Click += (_, _) =>
                {
                    if (it.Cmd == "RUN") { _input.Text = ""; OpenRun(); }
                    else if (it.Cmd.StartsWith("?")) { _input.Focus(); _input.Text = it.Cmd[1..]; _input.CaretIndex = _input.Text.Length; }
                    else _ = Run(it.Cmd);
                };
                wrap.Children.Add(b);
            }
            card.Children.Add(wrap);
            col.Children.Add(UI.Card(card));
        }
        return col;
    }

    static void OpenRun()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:::{2559a1f3-21d7-11d4-bdaf-00c04f60b9f0}") { UseShellExecute = true }); } catch { }
    }

    static void StyleCombo(ComboBox c)
    {
        c.Background = UI.B("Panel2"); c.Foreground = UI.B("Text"); c.BorderBrush = UI.B("Line");
        c.FontFamily = UI.Mono; c.FontSize = 12; c.Padding = new Thickness(10, 5, 10, 5); c.Width = 130;
        c.VerticalContentAlignment = VerticalAlignment.Center; c.Margin = new Thickness(0, 0, 8, 0);
    }
}
