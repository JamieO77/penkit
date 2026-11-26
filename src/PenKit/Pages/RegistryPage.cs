using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PenKit.Pages;

/// <summary>Registry backup/restore, clutter cleaning, and a simple key/value editor.</summary>
public sealed class RegistryPage : ContentControl
{
    static string BackupDir => Pen.P("registry-backups");

    readonly StackPanel _backups = new();
    readonly TextBox _path = new();
    readonly StackPanel _editor = new();
    string _loadedPath = "";  // the key actually loaded in the editor (edits/deletes target this, not the live text box)

    public RegistryPage()
    {
        var root = new DockPanel();
        var head = UI.Header("Registry", "Back up and restore the registry, clear common clutter, and edit keys. Every change here is logged; back up before you clean.",
            UI.Btn("Open regedit", () => Launch("regedit.exe")));
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        root.Children.Add(UI.Tabs(
            ("Backup & restore", () => UI.Scroll(BackupTab())),
            ("Clean", () => UI.Scroll(CleanTab())),
            ("Editor", () => UI.Scroll(EditorTab()))));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
    }

    static void Launch(string f, string a = "") { try { Process.Start(new ProcessStartInfo(f, a) { UseShellExecute = true }); } catch (Exception ex) { Log.Write($"{f}: {ex.Message}"); } }
    static string Stamp => DateTime.Now.ToString("yyyyMMdd-HHmm");

    // ---------- Backup / restore ----------

    UIElement BackupTab()
    {
        var col = new StackPanel();
        col.Children.Add(UI.Card(UI.Col(
            UI.T("Back up", 15, bold: true),
            UI.T("Exports to " + BackupDir + " on the pen. A full backup can be large and take a minute.", 11.5, UI.B("TextDim"), wrap: true),
            new Border { Height = 10 },
            new WrapPanel().With(
                UI.Btn("Full registry", () => Backup("full", "*FULL*"), primary: true),
                UI.Btn("HKCU (current user)", () => Backup("HKCU", "HKCU")),
                UI.Btn("HKLM\\SOFTWARE", () => Backup("HKLM-SOFTWARE", "HKLM\\SOFTWARE")),
                UI.Btn("HKLM\\SYSTEM", () => Backup("HKLM-SYSTEM", "HKLM\\SYSTEM")),
                UI.Btn("HKCU\\...\\Explorer", () => Backup("Explorer", "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer"))))));
        col.Children.Add(UI.Card(UI.Col(
            UI.Row(UI.T("Restore", 15, bold: true), UI.Btn("Refresh", () => LoadBackups())),
            UI.T("Double-click a backup to import it (merges into the registry). A restore can change system behaviour — be sure.", 11.5, UI.B("TextDim"), wrap: true),
            new Border { Height = 10 }, _backups)));
        LoadBackups();
        return col;
    }

    void Backup(string label, string what)
    {
        Directory.CreateDirectory(BackupDir);
        var outFile = Path.Combine(BackupDir, $"{label}-{Environment.MachineName}-{Stamp}.reg");
        string cmd = what == "*FULL*" ? $"regedit /e \"{outFile}\"" : $"reg export \"{what}\" \"{outFile}\" /y";
        Log.Write($"Registry backup: {label}");
        _ = Shell.Run("cmd.exe", "/c " + cmd).ContinueWith(_ => UI.RunUi(LoadBackups));
    }

    void LoadBackups()
    {
        _backups.Children.Clear();
        if (!Directory.Exists(BackupDir)) { _backups.Children.Add(UI.T("No backups yet.", 12, UI.Dim)); return; }
        foreach (var f in new DirectoryInfo(BackupDir).GetFiles("*.reg").OrderByDescending(f => f.LastWriteTime))
        {
            var fi = f;
            var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Background = System.Windows.Media.Brushes.Transparent, BorderBrush = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(4), Margin = new Thickness(0, 1, 0, 1) };
            row.Content = UI.Row(UI.T(fi.Name, 12.5, mono: true), UI.T($"   {fi.LastWriteTime:dd MMM HH:mm} · {TweaksPage.Size(fi.Length)}", 11, UI.B("TextDim"), mono: true));
            row.Click += (_, _) => { if (MessageBox.Show($"Import {fi.Name} into the registry?", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) { Log.Write("Registry restore: " + fi.Name); _ = Shell.Run("reg.exe", $"import \"{fi.FullName}\""); } };
            _backups.Children.Add(row);
        }
    }

    // ---------- Clean ----------

    UIElement CleanTab()
    {
        (string Name, string Desc, string Key)[] cleaners =
        [
            ("Recent documents", "Clears the Recent Items / RecentDocs list.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs"),
            ("Run dialog history", "Clears the Win+R typed-command history.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU"),
            ("Explorer address-bar history", "Clears typed paths in File Explorer.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths"),
            ("Open/Save dialog history", "Clears recently used files in open/save dialogs.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32"),
            ("UserAssist (program run counts)", "Clears the record of which programs you've launched.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist"),
            ("MUI cache", "Clears cached app display names (rebuilds automatically).", @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache"),
            ("Search box history", "Clears typed search history.", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery"),
        ];
        var col = new StackPanel();
        col.Children.Add(UI.Card(UI.Col(
            UI.T("These clear history/clutter keys. Each is backed up to the pen first, then emptied.", 12, UI.B("TextDim"), wrap: true),
            new Border { Height = 10 },
            UI.Btn("Clean all of the below", () => { foreach (var c in cleaners) CleanKey(c.Name, c.Key); }, primary: true))));
        foreach (var c in cleaners)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
            var btn = UI.Btn("Clean", () => CleanKey(c.Name, c.Key)); DockPanel.SetDock(btn, Dock.Right); btn.VerticalAlignment = VerticalAlignment.Center;
            d.Children.Add(btn);
            d.Children.Add(UI.Col(UI.T(c.Name, 13, bold: true), UI.T(c.Desc, 11.5, UI.B("TextDim"), wrap: true), UI.T(c.Key, 10.5, UI.B("TextDim"), mono: true)));
            col.Children.Add(UI.Card(d));
        }
        return col;
    }

    void CleanKey(string name, string key)
    {
        Directory.CreateDirectory(BackupDir);
        var safe = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Replace(' ', '_');
        var bak = Path.Combine(BackupDir, $"clean-{safe}-{Stamp}.reg");
        Log.Write($"Registry clean: {name}");
        // Only delete if the backup export succeeded (&&, not &), so we never wipe a key we failed to back up.
        _ = Shell.Run("cmd.exe", $"/c reg export \"{key}\" \"{bak}\" /y && (reg delete \"{key}\" /f & reg add \"{key}\" /f) || echo BACKUP FAILED - key left untouched");
    }

    // ---------- Editor ----------

    UIElement EditorTab()
    {
        _path.Text = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        _path.Background = UI.B("Panel2"); _path.Foreground = UI.B("Text"); _path.BorderBrush = UI.B("Line"); _path.CaretBrush = UI.B("Accent"); _path.FontFamily = UI.Mono; _path.FontSize = 12.5; _path.Padding = new Thickness(8, 6, 8, 6);
        _path.KeyDown += (_, e) => { if (e.Key == Key.Enter) LoadKey(); };
        var load = UI.Btn("Load", LoadKey, primary: true);
        var up = UI.Btn("↑ Parent", () => { var p = _path.Text.TrimEnd('\\'); var i = p.LastIndexOf('\\'); if (i > 0) { _path.Text = p[..i]; LoadKey(); } });
        var reg = UI.Btn("Open here in regedit", OpenRegedit);
        var add = UI.Btn("New value…", () => EditValue(null, null, null));

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var btns = UI.Row(load, up, add, reg); DockPanel.SetDock(btns, Dock.Right); btns.Margin = new Thickness(8, 0, 0, 0);
        bar.Children.Add(btns); bar.Children.Add(_path);

        var col = UI.Col(UI.T("Enter a key path (HKLM, HKCU, HKCR, HKU, HKCC) and Load it.", 11.5, UI.B("TextDim")), new Border { Height = 6 }, bar, _editor);
        LoadKey();
        return col;
    }

    async void LoadKey()
    {
        _editor.Children.Clear();
        _editor.Children.Add(UI.T("Reading…", 12, UI.Dim, mono: true));
        var path = _path.Text.Trim();
        var ps = ToPsPath(path);
        var j = await Shell.PowerShellJson($$"""
            $p = '{{ps.Replace("'", "''")}}'
            if (-not (Test-Path $p)) { @{error='key not found'} | ConvertTo-Json; return }
            $k = Get-Item $p
            $subs = @($k.GetSubKeyNames() | Sort-Object)
            $vals = @($k.GetValueNames() | Sort-Object | ForEach-Object { $n=$_; @{ name=$n; type=[string]$k.GetValueKind($n); data=[string]($k.GetValue($n)) } })
            @{ subs=$subs; vals=$vals } | ConvertTo-Json -Depth 4
            """);
        _editor.Children.Clear();
        if (j is not { } r || r.Str("error") != "") { _editor.Children.Add(UI.T("Key not found or unreadable: " + path, 12, UI.Bad)); return; }
        _loadedPath = path;

        if (r.TryGetProperty("subs", out var subs) && subs.GetArrayLength() > 0)
        {
            var sc = new StackPanel();
            sc.Children.Add(UI.Label("Subkeys"));
            var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var s in subs.EnumerateArray())
            {
                var name = s.GetString() ?? "";
                var b = new Button { Content = "▸ " + name, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, Padding = new Thickness(8, 4, 8, 4) };
                b.Click += (_, _) => { _path.Text = path.TrimEnd('\\') + "\\" + name; LoadKey(); };
                wrap.Children.Add(b);
            }
            sc.Children.Add(wrap);
            _editor.Children.Add(UI.Card(sc));
        }

        var vc = new StackPanel();
        vc.Children.Add(UI.Label("Values"));
        vc.Children.Add(new Border { Height = 6 });
        var vals = r.TryGetProperty("vals", out var vv) ? vv.EnumerateArray().ToList() : [];
        if (vals.Count == 0) vc.Children.Add(UI.T("(no values — this key only has subkeys or is empty)", 11.5, UI.Dim));
        foreach (var v in vals)
        {
            var nm = v.Str("name"); var ty = v.Str("type"); var da = v.Str("data");
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(UI.T(nm == "" ? "(Default)" : nm, 12.5, mono: true));
            var t = UI.Badge(ty, UI.Info); Grid.SetColumn(t, 1); g.Children.Add(t);
            var dt = UI.T(da, 12, UI.Lighten(UI.Info, 0.3), mono: true); dt.TextTrimming = System.Windows.TextTrimming.CharacterEllipsis; Grid.SetColumn(dt, 2); g.Children.Add(dt);
            // Only String/ExpandString/DWord/QWord edit safely as text; binary/multi-string would be corrupted, so offer delete only.
            var editable = ty is "String" or "ExpandString" or "DWord" or "QWord";
            var btns2 = editable ? UI.Row(SmallBtn("edit", () => EditValue(nm, ty, da)), SmallBtn("del", () => DeleteValue(nm)))
                                 : UI.Row(UI.Badge("edit in regedit", UI.Dim), SmallBtn("del", () => DeleteValue(nm)));
            Grid.SetColumn(btns2, 3); g.Children.Add(btns2);
            vc.Children.Add(g);
        }
        _editor.Children.Add(UI.Card(vc));
    }

    static Button SmallBtn(string t, Action a) { var b = new Button { Content = t, FontSize = 10.5, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(4, 0, 0, 0) }; b.Click += (_, _) => a(); return b; }

    void EditValue(string? name, string? type, string? data)
    {
        var dlg = new RegValueDialog(name, type, data);
        if (dlg.ShowDialog() != true) return;
        // Edits target the key that was LOADED, not whatever is currently typed in the path box.
        var keyPath = name == null ? _path.Text.Trim() : _loadedPath;
        var ps = ToPsPath(keyPath);
        var n = dlg.ValName.Replace("'", "''"); var d = dlg.ValData.Replace("'", "''");
        bool NumOk(out long val) { var ok = long.TryParse(dlg.ValData.Trim(), System.Globalization.NumberStyles.Integer, null, out val) || (dlg.ValData.Trim().StartsWith("0x") && long.TryParse(dlg.ValData.Trim()[2..], System.Globalization.NumberStyles.HexNumber, null, out val)); return ok; }
        if (dlg.ValType is "DWord" or "QWord" && !NumOk(out _)) { MessageBox.Show($"'{dlg.ValData}' isn't a valid number for a {dlg.ValType}.", "PenKit"); return; }
        string script = dlg.ValType switch
        {
            "DWord" => $"New-ItemProperty -LiteralPath '{ps}' -Name '{n}' -PropertyType DWord -Value {(NumOk(out var dw) ? dw : 0)} -Force | Out-Null; 'set'",
            "QWord" => $"New-ItemProperty -LiteralPath '{ps}' -Name '{n}' -PropertyType QWord -Value {(NumOk(out var qw) ? qw : 0)} -Force | Out-Null; 'set'",
            "ExpandString" => $"New-ItemProperty -LiteralPath '{ps}' -Name '{n}' -PropertyType ExpandString -Value '{d}' -Force | Out-Null; 'set'",
            _ => $"New-ItemProperty -LiteralPath '{ps}' -Name '{n}' -PropertyType String -Value '{d}' -Force | Out-Null; 'set'",
        };
        Log.Write($"Registry set: {keyPath}\\{dlg.ValName} = {dlg.ValData}");
        _ = Shell.PowerShellLogged(script).ContinueWith(_ => UI.RunUi(LoadKey));
    }

    void DeleteValue(string name)
    {
        if (MessageBox.Show($"Delete value '{(name == "" ? "(Default)" : name)}' from\n{_loadedPath}?", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var ps = ToPsPath(_loadedPath);
        Log.Write($"Registry delete value: {_loadedPath}\\{name}");
        _ = Shell.PowerShellLogged($"Remove-ItemProperty -LiteralPath '{ps}' -Name '{name.Replace("'", "''")}' -Force; 'deleted'").ContinueWith(_ => UI.RunUi(LoadKey));
    }

    void OpenRegedit()
    {
        var p = _path.Text.Trim();
        _ = Shell.PowerShell($"Set-ItemProperty 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Applets\\Regedit' LastKey 'Computer\\{p.Replace("'", "''")}' -ErrorAction SilentlyContinue")
            .ContinueWith(_ => UI.RunUi(() => Launch("regedit.exe")));
    }

    static string ToPsPath(string p)
    {
        p = p.Replace("Computer\\", "").Trim();
        var i = p.IndexOf('\\');
        var root = (i < 0 ? p : p[..i]).ToUpperInvariant();
        var rest = i < 0 ? "" : p[i..];
        var hive = root switch { "HKLM" or "HKEY_LOCAL_MACHINE" => "HKLM:", "HKCU" or "HKEY_CURRENT_USER" => "HKCU:", "HKCR" or "HKEY_CLASSES_ROOT" => "HKCR:", "HKU" or "HKEY_USERS" => "Registry::HKEY_USERS", "HKCC" or "HKEY_CURRENT_CONFIG" => "Registry::HKEY_CURRENT_CONFIG", _ => root + ":" };
        return hive + rest;
    }
}

public sealed class RegValueDialog : Window
{
    readonly TextBox _name = new(); readonly TextBox _data = new(); readonly ComboBox _type = new();
    public string ValName => _name.Text.Trim();
    public string ValData => _data.Text;
    public string ValType => (_type.SelectedItem as ComboBoxItem)?.Content as string ?? "String";

    public RegValueDialog(string? name, string? type, string? data)
    {
        Title = name == null ? "New value" : "Edit value"; Width = 440; Height = 250; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.B("Bg"); ResizeMode = ResizeMode.NoResize;
        foreach (var t in new[] { "String", "ExpandString", "DWord", "QWord" }) _type.Items.Add(new ComboBoxItem { Content = t });
        _type.SelectedIndex = Array.IndexOf(new[] { "String", "ExpandString", "DWord", "QWord" }, type is "String" or "ExpandString" or "DWord" or "QWord" ? type : "String");
        _name.Text = name ?? ""; _name.IsEnabled = name == null; _data.Text = data ?? "";
        foreach (var b in new[] { _name, _data }) { b.Background = UI.B("Panel2"); b.Foreground = UI.B("Text"); b.BorderBrush = UI.B("Line"); b.CaretBrush = UI.B("Accent"); b.FontFamily = UI.Mono; b.FontSize = 12.5; b.Padding = new Thickness(8, 6, 8, 6); }
        var ok = UI.Btn("Save", () => { DialogResult = true; Close(); }, primary: true);
        var cancel = UI.Btn("Cancel", () => { DialogResult = false; Close(); });
        Content = new Border { Padding = new Thickness(18), Child = UI.Col(
            UI.Label("Name"), new Border { Height = 4 }, _name, new Border { Height = 10 },
            UI.Label("Type"), new Border { Height = 4 }, _type, new Border { Height = 10 },
            UI.Label("Data"), new Border { Height = 4 }, _data, new Border { Height = 16 },
            UI.Row(ok, cancel)) };
    }
}

static class PanelExt
{
    public static WrapPanel With(this WrapPanel w, params UIElement[] kids) { foreach (var k in kids) w.Children.Add(k); return w; }
}
