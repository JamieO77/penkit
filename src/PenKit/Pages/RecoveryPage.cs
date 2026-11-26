using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace PenKit.Pages;

/// <summary>
/// Recovery tools for YOUR OWN machines: local account management (enable/disable/reset),
/// BitLocker key + driver backup, restore points, and boot-to-recovery shortcuts.
/// It manages accounts; it does NOT extract or crack stored passwords.
/// </summary>
public sealed class RecoveryPage : ContentControl
{
    const string AccountsScript = """
        $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction SilentlyContinue | ForEach-Object { ($_.Name -split '\\')[-1] })
        Get-LocalUser | ForEach-Object {
          [pscustomobject]@{
            name=$_.Name; enabled=$_.Enabled; admin=($admins -contains $_.Name)
            last=if($_.LastLogon){$_.LastLogon.ToString('dd MMM yyyy')}else{'never'}
            pwLast=if($_.PasswordLastSet){$_.PasswordLastSet.ToString('dd MMM yyyy')}else{'n/a'}
            builtin=($_.SID.Value -like '*-500' -or $_.SID.Value -like '*-501')
          } } | ConvertTo-Json -Depth 3 -Compress
        """;

    readonly StackPanel _accounts = new();

    public RecoveryPage()
    {
        var root = new DockPanel();
        var head = UI.Header("Recovery", "Tools to get back into and recover your own machines. Account tools manage logins; they don't read or crack existing passwords.",
            UI.Btn("Refresh accounts", () => _ = LoadAccounts(), primary: true));
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

        root.Children.Add(UI.Tabs(
            ("Local accounts", () => UI.Scroll(UI.Col(
                CreateAccountCard(),
                new Border { Height = 14 },
                UI.T("Local user accounts on this PC", 15, bold: true),
                UI.T("Reset a password or enable an account when you're locked out. Changes apply to local accounts only, not Microsoft/work accounts. PenKit resets and manages accounts — it does not read or recover existing passwords.", 11.5, UI.B("TextDim"), wrap: true),
                new Border { Height = 12 }, _accounts))),
            ("Keys & drivers", () => UI.Scroll(KeysTab())),
            ("Restore points", () => UI.Scroll(RestoreTab())),
            ("Boot & recovery", () => UI.Scroll(BootTab()))));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
        _ = LoadAccounts();
    }

    UIElement CreateAccountCard()
    {
        var user = new TextBox(); var pw = new PasswordBox(); var admin = new CheckBox { Content = "Administrator", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        foreach (var b in new Control[] { user, pw }) { b.Background = UI.B("Panel2"); b.Foreground = UI.B("Text"); b.BorderBrush = UI.B("Line"); b.FontFamily = UI.Mono; b.FontSize = 12.5; b.Padding = new Thickness(8, 6, 8, 6); b.Width = 190; }
        user.Text = "support";
        var create = UI.Btn("Create account", () =>
        {
            var u = user.Text.Trim();
            if (u.Length == 0) return;
            if (pw.Password.Length < 4) { MessageBox.Show("Give the account a password (at least 4 characters).", "PenKit"); return; }
            var isAdmin = admin.IsChecked == true;
            if (MessageBox.Show($"Create local {(isAdmin ? "ADMIN" : "standard")} account '{u}' on this PC?", "PenKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            Log.Write($"Creating {(isAdmin ? "admin" : "standard")} account {u}");
            var grp = isAdmin ? "Add-LocalGroupMember -SID 'S-1-5-32-544' -Member $u -ErrorAction SilentlyContinue;" : "";
            _ = Shell.PowerShellLogged($"$u='{u.Replace("'", "''")}'; $p=ConvertTo-SecureString '{pw.Password.Replace("'", "''")}' -AsPlainText -Force; New-LocalUser -Name $u -Password $p -FullName $u -Description 'PenKit support account' -ErrorAction Stop | Out-Null; {grp} \"account $u created\"")
                .ContinueWith(_ => UI.RunUi(() => { pw.Clear(); _ = LoadAccounts(); }));
        }, primary: true);
        return UI.Card(UI.Col(
            UI.T("Create a support account", 14, bold: true),
            UI.T("A spare local admin you can sign in with if your main account is locked out. Create it on a PC you own, note the password, and remove it when done.", 11.5, UI.B("TextDim"), wrap: true),
            new Border { Height = 10 },
            UI.Row(UI.Col(UI.Label("Username"), new Border { Height = 4 }, user).M(0, 0, 14, 0),
                   UI.Col(UI.Label("Password"), new Border { Height = 4 }, pw).M(0, 0, 14, 0),
                   UI.Col(UI.Label("Type"), new Border { Height = 4 }, admin).M(0, 0, 14, 0),
                   create)));
    }

    async Task LoadAccounts()
    {
        _accounts.Children.Clear();
        _accounts.Children.Add(UI.T("Reading accounts…", 12, UI.Dim, mono: true));
        var j = await Shell.PowerShellJson(AccountsScript);
        _accounts.Children.Clear();
        foreach (var a in j.Items())
        {
            var name = a.Str("name"); var enabled = a.Str("enabled") == "True"; var admin = a.Str("admin") == "True"; var builtin = a.Str("builtin") == "True";
            var card = new StackPanel();
            card.Children.Add(UI.Row(UI.T(name, 14, bold: true),
                UI.Badge(enabled ? "ENABLED" : "DISABLED", enabled ? UI.Ok : UI.Dim),
                admin ? UI.Badge("ADMIN", UI.Warn) : new Border(),
                builtin ? UI.Badge("BUILT-IN", UI.Info) : new Border()));
            card.Children.Add(UI.T($"last logon {a.Str("last")} · password set {a.Str("pwLast")}", 11, UI.B("TextDim"), mono: true));
            card.Children.Add(new Border { Height = 10 });
            card.Children.Add(UI.Row(
                UI.Btn("Reset password", () => ResetPassword(name)),
                enabled ? UI.Btn("Disable", () => Toggle(name, false)) : UI.Btn("Enable", () => Toggle(name, true)),
                admin ? UI.Btn("Remove admin", () => Admin(name, false)) : UI.Btn("Make admin", () => Admin(name, true))));
            _accounts.Children.Add(UI.Card(card, 440));
        }
    }

    void ResetPassword(string user)
    {
        var dlg = new PwPrompt(user);
        if (dlg.ShowDialog() != true || dlg.Value.Length == 0) return;
        Log.Write($"Resetting password for {user}");
        _ = Shell.PowerShellLogged($"$p = ConvertTo-SecureString '{dlg.Value.Replace("'", "''")}' -AsPlainText -Force; Set-LocalUser -Name '{user.Replace("'", "''")}' -Password $p; \"password reset for {user}\"");
    }

    void Toggle(string user, bool on)
    {
        Log.Write($"{(on ? "Enabling" : "Disabling")} {user}");
        _ = Shell.PowerShellLogged($"{(on ? "Enable" : "Disable")}-LocalUser -Name '{user.Replace("'", "''")}'; 'done'").ContinueWith(_ => UI.RunUi(() => _ = LoadAccounts()));
    }

    void Admin(string user, bool add)
    {
        if (!add && MessageBox.Show($"Remove admin rights from {user}?", "PenKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Log.Write($"{(add ? "Adding" : "Removing")} admin for {user}");
        _ = Shell.PowerShellLogged($"{(add ? "Add" : "Remove")}-LocalGroupMember -SID 'S-1-5-32-544' -Member '{user.Replace("'", "''")}' -ErrorAction SilentlyContinue; 'done'").ContinueWith(_ => UI.RunUi(() => _ = LoadAccounts()));
    }

    UIElement KeysTab()
    {
        return UI.Col(
            Tool("Back up BitLocker recovery keys", "Saves every drive's 48-digit recovery key to the pen. Keep the pen safe.", () =>
            {
                var dir = Pen.P("recovery", "bitlocker"); Directory.CreateDirectory(dir);
                return $"$out='{dir.Replace("'", "''")}'; Get-BitLockerVolume | ForEach-Object {{ $k=($_.KeyProtector | Where-Object KeyProtectorType -eq 'RecoveryPassword'); if($k){{ \"$($_.MountPoint) $($k.RecoveryPassword)\" | Out-File \"$out\\$($_.MountPoint.TrimEnd(':'))-{Environment.MachineName}.txt\" }} }}; \"keys saved to $out\"";
            }),
            Tool("Export all drivers", "Exports installed drivers to the pen so you can reinstall them after a rebuild.", () =>
            {
                var dir = Pen.P("recovery", "drivers", Environment.MachineName); Directory.CreateDirectory(dir);
                return $"Export-WindowsDriver -Online -Destination '{dir.Replace("'", "''")}' | Out-Null; \"drivers exported to {dir.Replace("'", "''")}\"";
            }),
            Tool("Save product key & system info", "Writes the Windows product key (if retrievable), edition and hardware IDs to the pen.", () =>
            {
                var dir = Pen.P("recovery"); Directory.CreateDirectory(dir);
                return $"$f='{dir.Replace("'", "''")}\\sysinfo-{Environment.MachineName}.txt'; " +
                       "\"Machine: $env:COMPUTERNAME\",\"OEM key: $((Get-CimInstance SoftwareLicensingService).OA3xOriginalProductKey)\",\"Edition: $((Get-CimInstance Win32_OperatingSystem).Caption)\",\"Installed: $((Get-CimInstance Win32_OperatingSystem).InstallDate)\" | Out-File $f; " +
                       "Get-ComputerInfo | Out-File -Append $f; \"saved to $f\"";
            }));
    }

    UIElement RestoreTab()
    {
        var list = new StackPanel();
        _ = LoadRestore(list);
        return UI.Col(
            UI.Row(UI.Btn("Create restore point now", () => { Log.Write("Creating restore point"); _ = Shell.PowerShellLogged("Enable-ComputerRestore -Drive \"$env:SystemDrive\\\"; Checkpoint-Computer -Description 'PenKit manual' -RestorePointType MODIFY_SETTINGS; 'done'").ContinueWith(_ => UI.RunUi(() => _ = LoadRestore(list))); }, primary: true),
                UI.Btn("Open System Restore", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("rstrui.exe") { UseShellExecute = true }))),
            new Border { Height = 12 }, UI.Label("Existing restore points"), new Border { Height = 8 }, list);
    }

    static async Task LoadRestore(StackPanel list)
    {
        list.Children.Clear();
        list.Children.Add(UI.T("Reading…", 12, UI.Dim, mono: true));
        var j = await Shell.PowerShellJson("Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Sort-Object CreationTime -Descending | ForEach-Object { [pscustomobject]@{ seq=$_.SequenceNumber; desc=$_.Description; time=$_.ConvertToDateTime($_.CreationTime).ToString('dd MMM yyyy HH:mm') } } | ConvertTo-Json -Compress");
        list.Children.Clear();
        var any = false;
        foreach (var r in j.Items()) { any = true; list.Children.Add(UI.Row(UI.T(r.Str("time"), 12, UI.Info, mono: true), UI.T("   " + r.Str("desc"), 12))); }
        if (!any) list.Children.Add(UI.T("No restore points (System Protection may be off).", 12, UI.Warn));
    }

    UIElement BootTab()
    {
        return UI.Col(
            Tool("Reboot to Recovery / Advanced startup", "Restarts into the Windows Recovery Environment (Safe Mode, Startup Repair, command prompt).", () => "shutdown /r /o /t 5 /c 'PenKit recovery reboot'; 'rebooting in 5s'", confirm: "Restart into the recovery environment now?"),
            Tool("Enable Safe Mode boot menu (F8)", "Brings back the legacy F8 boot menu so you can reach Safe Mode at startup.", () => "bcdedit /set `{default`} bootmenupolicy Legacy; 'F8 menu enabled'"),
            Tool("Run Startup Repair", "Opens the recovery environment to fix boot problems.", () => "reagentc /boottore; shutdown /r /t 5; 'rebooting to recovery'", confirm: "Reboot into Startup Repair now?"),
            Tool("Check recovery environment status", "Shows whether WinRE is enabled and healthy.", () => "reagentc /info"),
            Tool("Create recovery drive (opens tool)", "Windows' own tool to build a bootable USB recovery drive.", () => "Start-Process RecoveryDrive.exe; 'opened'"));
    }

    static UIElement Tool(string title, string desc, Func<string> script, string? confirm = null)
    {
        var b = UI.Btn("Run", () =>
        {
            if (confirm != null && MessageBox.Show(confirm, "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Log.Write($"=== {title}");
            _ = Shell.PowerShellLogged(script());
        }, primary: true);
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(b, Dock.Right); b.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(b);
        d.Children.Add(UI.Col(UI.T(title, 13.5, bold: true), UI.T(desc, 11.5, UI.B("TextDim"), wrap: true)));
        return UI.Card(d);
    }
}

/// <summary>Tiny modal to enter a new password.</summary>
public sealed class PwPrompt : Window
{
    readonly PasswordBox _pw = new();
    public string Value => _pw.Password;
    public PwPrompt(string user)
    {
        Title = "Set password"; Width = 360; Height = 170; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.B("Bg"); ResizeMode = ResizeMode.NoResize;
        _pw.Background = UI.B("Panel2"); _pw.Foreground = UI.B("Text"); _pw.BorderBrush = UI.B("Line"); _pw.FontFamily = UI.Mono; _pw.FontSize = 13; _pw.Padding = new Thickness(8, 6, 8, 6);
        var ok = UI.Btn("Set password", () => { DialogResult = true; Close(); }, primary: true);
        var cancel = UI.Btn("Cancel", () => { DialogResult = false; Close(); });
        Content = new Border { Padding = new Thickness(18), Child = UI.Col(
            UI.T($"New password for {user}", 13, bold: true), new Border { Height = 10 }, _pw, new Border { Height = 14 },
            UI.Row(ok, cancel)) };
        _pw.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { DialogResult = true; Close(); } };
        Loaded += (_, _) => _pw.Focus();
    }
}
