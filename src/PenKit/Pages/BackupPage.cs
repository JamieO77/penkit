using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PenKit.Pages;

public sealed class BackupItem : Observable
{
    public string Path = ""; public string Label = "";
    bool _sel; public bool Selected { get => _sel; set => Set(ref _sel, value); }
    long _size = -1; public long Size { get => _size; set { if (Set(ref _size, value)) Raise(nameof(SizeText)); } }
    public string SizeText => _size < 0 ? "…" : TweaksPage.Size(_size);
    public bool Exists => Directory.Exists(Path) || File.Exists(Path);
}

/// <summary>Mirror or archive selected folders, with optional AES-256 password (via 7-Zip) on an archive.</summary>
public sealed class BackupPage : ContentControl
{
    readonly List<BackupItem> _items = new();
    readonly StackPanel _list = new();
    readonly TextBox _dest = new();
    readonly PasswordBox _pw = new();
    readonly ComboBox _mode = new();
    readonly TextBlock _status = UI.T("", 12, UI.B("TextDim"), mono: true);
    readonly Button _go;
    bool _busy;

    static string SevenZip()
    {
        foreach (var p in new[] { @"C:\Program Files\7-Zip\7z.exe", @"C:\Program Files (x86)\7-Zip\7z.exe" })
            if (File.Exists(p)) return p;
        return "";
    }

    public BackupPage()
    {
        AddPreset("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        AddPreset("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        AddPreset("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        AddPreset("Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        AddPreset("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        AddPreset("Browser bookmarks & profiles", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data", "Default"));
        AddPreset("Whole user profile", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        _mode.Items.Add("Mirror (exact copy, incremental)"); _mode.Items.Add("Archive (.7z / .zip)"); _mode.SelectedIndex = 0;
        StyleCombo(_mode); _mode.Width = 280;
        _mode.SelectionChanged += (_, _) => { _pw.IsEnabled = _mode.SelectedIndex == 1; _status.Text = _mode.SelectedIndex == 1 && SevenZip() == "" && _pw.Password.Length > 0 ? "7-Zip not found: password archives need 7-Zip installed." : ""; };

        _dest.Text = Pen.P("backups");
        StyleBox(_dest); _dest.Width = 460;
        StylePw(_pw); _pw.IsEnabled = false;

        _go = UI.Btn("Back up selected", () => _ = RunBackup(), primary: true);

        var root = new DockPanel();
        var head = UI.Header("Backup & Clone", "Copy selected folders to the pen or another drive. Archive mode can lock the backup with a password (AES-256).",
            UI.Btn("Add folder…", AddFolder), UI.Btn("Measure sizes", () => _ = Measure()), _go);
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

        var opts = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        opts.Children.Add(Field("Destination", _dest));
        opts.Children.Add(Field("Mode", _mode));
        opts.Children.Add(Field("Password (archive only)", _pw));
        DockPanel.SetDock(opts, Dock.Top); root.Children.Add(opts);
        DockPanel.SetDock(_status, Dock.Top); _status.Margin = new Thickness(0, 0, 0, 10); root.Children.Add(_status);

        root.Children.Add(UI.Scroll(UI.Card(_list)));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
        Render();
        UpdateStatus();
    }

    void AddPreset(string label, string path) => _items.Add(new BackupItem { Label = label, Path = path });

    void AddFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Add a folder to back up" };
        if (dlg.ShowDialog() == true)
        {
            _items.Add(new BackupItem { Label = Path.GetFileName(dlg.FolderName.TrimEnd('\\')), Path = dlg.FolderName, Selected = true });
            Render(); UpdateStatus();
        }
    }

    void Render()
    {
        _list.Children.Clear();
        foreach (var it in _items)
        {
            var cb = new CheckBox { IsChecked = it.Selected, IsEnabled = it.Exists, Margin = new Thickness(0, 4, 0, 4) };
            cb.Checked += (_, _) => { it.Selected = true; UpdateStatus(); };
            cb.Unchecked += (_, _) => { it.Selected = false; UpdateStatus(); };
            var size = UI.T("", 11.5, UI.Warn, mono: true);
            size.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(BackupItem.SizeText)) { Source = it });
            cb.Content = UI.Col(UI.Row(UI.T(it.Label, 13), it.Exists ? new Border() : UI.Badge("MISSING", UI.Bad)), UI.T(it.Path, 10.5, UI.B("TextDim"), mono: true));
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            DockPanel.SetDock(size, Dock.Right); d.Children.Add(size); d.Children.Add(cb);
            _list.Children.Add(d);
        }
    }

    void UpdateStatus()
    {
        var sel = _items.Where(i => i.Selected && i.Exists).ToList();
        var known = sel.Where(i => i.Size >= 0).Sum(i => i.Size);
        _status.Text = $"{sel.Count} selected" + (known > 0 ? $" · about {TweaksPage.Size(known)}" : " · press Measure sizes for totals");
    }

    async Task Measure()
    {
        foreach (var it in _items.Where(i => i.Exists))
        {
            it.Size = -1;
            var o = await Shell.PowerShell($"[int64]((Get-ChildItem -LiteralPath '{it.Path.Replace("'", "''")}' -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum)");
            it.Size = long.TryParse(o.Trim(), out var v) ? v : 0;
            UpdateStatus();
        }
    }

    async Task RunBackup()
    {
        var sel = _items.Where(i => i.Selected && i.Exists).ToList();
        if (sel.Count == 0 || _busy) return;
        var dest = _dest.Text.Trim();
        if (dest.Length == 0) { MessageBox.Show("Pick a destination folder.", "PenKit"); return; }
        var archive = _mode.SelectedIndex == 1;
        var pw = _pw.Password;
        if (archive && pw.Length > 0 && SevenZip() == "")
        { MessageBox.Show("Password archives need 7-Zip. Install it from the App Installer, or clear the password to make a plain .zip.", "PenKit"); return; }

        _busy = true; _go.IsEnabled = false;
        try
        {
            Directory.CreateDirectory(dest);
            if (archive)
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
                var sevenZip = SevenZip();
                var paths = string.Join(" ", sel.Select(i => $"\"{i.Path.TrimEnd('\\')}\""));
                if (sevenZip != "")
                {
                    var outFile = Path.Combine(dest, $"{Environment.MachineName}-backup-{stamp}.7z");
                    var pwArg = pw.Length > 0 ? $"\"-p{pw}\" -mhe=on" : "";
                    Log.Write($"Archiving {sel.Count} folders → {outFile}{(pw.Length > 0 ? " (encrypted)" : "")}");
                    var code = await Shell.Run(sevenZip, $"a -t7z -mx=5 -ssw -bb0 {pwArg} \"{outFile}\" {paths}");
                    Log.Write(code == 0 ? $"Done: {outFile}" : $"7-Zip exited {code}");
                }
                else
                {
                    var outFile = Path.Combine(dest, $"{Environment.MachineName}-backup-{stamp}.zip");
                    Log.Write($"Zipping {sel.Count} folders → {outFile} (no password: 7-Zip not installed)");
                    var items = string.Join(",", sel.Select(i => $"'{i.Path.Replace("'", "''")}'"));
                    await Shell.PowerShellLogged($"Compress-Archive -Path {items} -DestinationPath '{outFile.Replace("'", "''")}' -Force; 'done'");
                }
            }
            else
            {
                // Give each source a unique, non-empty target folder so two same-named sources never mirror onto each other.
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var idx = 0;
                foreach (var it in sel)
                {
                    idx++;
                    var src = it.Path.TrimEnd('\\');
                    var baseName = SafeName(string.IsNullOrWhiteSpace(it.Label) ? src.Replace(":", "").Replace("\\", "-") : it.Label);
                    if (baseName.Length == 0) baseName = "folder";
                    var name = baseName; while (!used.Add(name.ToLowerInvariant())) name = $"{baseName}-{idx}";
                    var target = Path.Combine(dest, Environment.MachineName, name);
                    // /MIR purges the target: refuse if the destination sits inside the source, which would recurse and delete.
                    if (Path.GetFullPath(target).StartsWith(Path.GetFullPath(src) + "\\", StringComparison.OrdinalIgnoreCase))
                    { Log.Write($"Skipped {src}: destination is inside the source (mirror would recurse)."); continue; }
                    Directory.CreateDirectory(target);
                    Log.Write($"Mirroring {src} → {target}");
                    await Shell.Run("robocopy.exe", $"\"{src}\" \"{target}\" /MIR /XJ /R:1 /W:1 /NFL /NDL /NP");
                }
                Log.Write($"Mirror finished under {Path.Combine(dest, Environment.MachineName)}");
            }
            if (MessageBox.Show("Backup finished. Open the destination?", "PenKit", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Process.Start("explorer.exe", dest);
        }
        finally { _busy = false; _go.IsEnabled = true; }
    }

    static string SafeName(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars()));

    static UIElement Field(string label, UIElement control) => UI.Col(UI.Label(label), new Border { Height = 4 }, control).Margin(0, 0, 16, 8);
    static void StyleBox(TextBox t) { t.Background = UI.B("Panel2"); t.Foreground = UI.B("Text"); t.BorderBrush = UI.B("Line"); t.CaretBrush = UI.B("Accent"); t.FontFamily = UI.Mono; t.FontSize = 12; t.Padding = new Thickness(8, 6, 8, 6); }
    static void StylePw(PasswordBox t) { t.Background = UI.B("Panel2"); t.Foreground = UI.B("Text"); t.BorderBrush = UI.B("Line"); t.CaretBrush = UI.B("Accent"); t.FontFamily = UI.Mono; t.FontSize = 12; t.Padding = new Thickness(8, 6, 8, 6); t.Width = 200; }
    static void StyleCombo(ComboBox c) { c.Background = UI.B("Panel2"); c.Foreground = UI.B("Text"); c.BorderBrush = UI.B("Line"); c.FontFamily = UI.Mono; c.FontSize = 12; c.Padding = new Thickness(8, 5, 8, 5); c.VerticalContentAlignment = VerticalAlignment.Center; }
}

static class LayoutExt
{
    public static T Margin<T>(this T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
}
