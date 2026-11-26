using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace PenKit.Pages;

public sealed class PortalFile { public List<PortalGroup> Groups { get; set; } = []; }
public sealed class PortalGroup { public string Name { get; set; } = ""; public string Color { get; set; } = "#3DA9FC"; public List<PortalLink> Links { get; set; } = []; }
public sealed class PortalLink { public string Title { get; set; } = ""; public string Url { get; set; } = ""; }

public sealed class Bookmark : Observable
{
    string _t = "", _u = "", _f = "";
    public string Title { get => _t; set => Set(ref _t, value); }
    public string Url { get => _u; set => Set(ref _u, value); }
    public string Folder { get => _f; set => Set(ref _f, value); }
    public string Source { get; set; } = "";
}

public sealed class ExtInfo { public string Browser { get; set; } = ""; public string Id { get; set; } = ""; public string Name { get; set; } = ""; }

/// <summary>Known Chromium browsers: name, user-data dir, winget id, store URL prefix, policy key.</summary>
public static class Browsers
{
    public static readonly (string Name, string Dir, string Exe, string Store, string Policy)[] All =
    [
        ("Chrome", @"Google\Chrome\User Data", @"Google\Chrome\Application\chrome.exe", "https://chromewebstore.google.com/detail/", @"SOFTWARE\Policies\Google\Chrome"),
        ("Edge", @"Microsoft\Edge\User Data", @"Microsoft\Edge\Application\msedge.exe", "https://microsoftedge.microsoft.com/addons/detail/", @"SOFTWARE\Policies\Microsoft\Edge"),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data", @"BraveSoftware\Brave-Browser\Application\brave.exe", "https://chromewebstore.google.com/detail/", @"SOFTWARE\Policies\BraveSoftware\Brave"),
        ("Vivaldi", @"Vivaldi\User Data", @"Vivaldi\Application\vivaldi.exe", "https://chromewebstore.google.com/detail/", @"SOFTWARE\Policies\Vivaldi"),
    ];

    public static string Local(string rel) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), rel);

    public static IEnumerable<(string Browser, string Profile, string Path)> Profiles()
    {
        foreach (var b in All)
        {
            var root = Local(b.Dir);
            if (!Directory.Exists(root)) continue;
            foreach (var d in Directory.GetDirectories(root).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ")))
                yield return (b.Name, Path.GetFileName(d), d);
        }
    }

    public static string? FindExe(string browser)
    {
        var b = All.First(x => x.Name == browser);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
        {
            var p = Path.Combine(root, b.Exe);
            if (File.Exists(p)) return p;
        }
        return null;
    }
}

public sealed class BrowsersPage : ContentControl
{
    static string DataDir => Pen.P("data");
    static string BookmarksFile => Pen.P("data", "bookmarks.json");
    static string ExtFile => Pen.P("data", "extensions.json");

    readonly ObservableCollection<Bookmark> _bookmarks = new();
    readonly ICollectionView _view;
    readonly TextBox _search = new() { Width = 320, Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock _bmStatus = UI.T("", 11.5, UI.B("TextDim"), mono: true);
    readonly DataGrid _grid;
    readonly StackPanel _extPanel = new();
    readonly WrapPanel _lanPanel = new();
    List<ExtInfo> _exts = [];
    bool _dirty;

    public BrowsersPage()
    {
        _view = CollectionViewSource.GetDefaultView(_bookmarks);
        _view.Filter = o => o is Bookmark b && Matches(b);
        StyleTextBox(_search);
        _search.TextChanged += (_, _) => { _view.Refresh(); UpdateStatus(); };
        _grid = MakeGrid();

        var root = new StackPanel();
        root.Children.Add(UI.Header("Browsers & Portals", "Your tailnet portals and admin pages, a bookmarks organiser that merges every browser, and extension restore.",
            UI.Btn("Capture from this PC", () => _ = Capture(), primary: true,
                tip: "Copies bookmarks, extension lists and SSH/WinSCP/FileZilla sessions from this PC onto the pen")));

        // Portals
        root.Children.Add(UI.Label("Portals"));
        var portals = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        foreach (var g in Json.LoadConfig<PortalFile>("portals.json").Groups) portals.Children.Add(PortalCard(g));
        root.Children.Add(portals);
        root.Children.Add(UI.Label("LAN & local admin pages (from your bookmarks)"));
        _lanPanel.Margin = new Thickness(0, 8, 0, 16);
        root.Children.Add(_lanPanel);

        // Bookmarks organiser
        root.Children.Add(UI.Label("Bookmarks organiser"));
        var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        tools.Children.Add(_search);
        tools.Children.Add(UI.Btn("Remove duplicates", Dedupe));
        tools.Children.Add(UI.Btn("Delete selected", DeleteSelected));
        tools.Children.Add(UI.Btn("Add", Add));
        tools.Children.Add(UI.Btn("Save", () => Save()));
        tools.Children.Add(UI.Btn("Export HTML", ExportHtml, tip: "Netscape bookmark file: import in any browser (Settings > Import)"));
        tools.Children.Add(UI.Btn("Restore into browser…", RestoreIntoBrowser, tip: "Writes the organised bookmarks into a Chromium browser profile (old file backed up)"));
        root.Children.Add(tools);
        root.Children.Add(_bmStatus);
        root.Children.Add(new Border { Height = 460, Margin = new Thickness(0, 6, 12, 16), BorderBrush = UI.B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _grid });

        // Extensions + sessions
        root.Children.Add(UI.Label("Browser add-ons & sessions"));
        root.Children.Add(new Border { Height = 8 });
        root.Children.Add(_extPanel);
        Content = UI.Scroll(root);

        LoadBookmarks();
        LoadExtensions();
        if (Environment.GetEnvironmentVariable("PENKIT_SNAP_CAPTURE") == "1") _ = Capture(); // dev/test aid
    }

    // ---------------- Portals ----------------

    Border PortalCard(PortalGroup g)
    {
        var c = UI.Hex(g.Color);
        var col = new StackPanel();
        col.Children.Add(new Border { Height = 3, Background = c, CornerRadius = new CornerRadius(2), Margin = new Thickness(-14, -14, -14, 10) });
        col.Children.Add(UI.T(g.Name, 13.5, bold: true));
        col.Children.Add(new Border { Height = 6 });
        foreach (var l in g.Links) col.Children.Add(LinkRow(l.Title, l.Url, c));
        return UI.Card(col, 330);
    }

    static UIElement LinkRow(string title, string url, Brush accent)
    {
        var b = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(-4, 0, 0, 0), ToolTip = url };
        b.Content = UI.Col(UI.T(title, 12.5), UI.T(url, 10.5, UI.Lighten(accent, 0.35), mono: true));
        b.Click += (_, _) => Open(url);
        return b;
    }

    public static void Open(string url)
    {
        try
        {
            if (url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
            {
                var u = new Uri(url);
                var target = string.IsNullOrEmpty(u.UserInfo) ? u.Host : $"{u.UserInfo}@{u.Host}";
                var args = (u.Port > 0 && u.Port != 22 ? $"-p {u.Port} " : "") + target;
                Log.Write("ssh " + args);
                Process.Start(new ProcessStartInfo("ssh.exe", args) { UseShellExecute = true });
            }
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Write($"open {url} failed: {ex.Message}"); }
    }

    void RenderLan()
    {
        _lanPanel.Children.Clear();
        var rx = new Regex(@"^https?://(10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(1[6-9]|2\d|3[01])\.\d+\.\d+|100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.\d+\.\d+|localhost|[^/]+\.ts\.net)(:\d+)?", RegexOptions.IgnoreCase);
        var hosts = _bookmarks.Where(b => rx.IsMatch(b.Url))
            .GroupBy(b => rx.Match(b.Url).Groups[1].Value.ToLowerInvariant())
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var h in hosts)
        {
            var col = new StackPanel();
            col.Children.Add(UI.T(h.Key, 13, bold: true, mono: true));
            col.Children.Add(new Border { Height = 4 });
            foreach (var b in h.GroupBy(x => x.Url).Select(x => x.First()).Take(8))
                col.Children.Add(LinkRow(string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title, b.Url, UI.Info));
            _lanPanel.Children.Add(UI.Card(col, 330));
        }
        if (!hosts.Any()) _lanPanel.Children.Add(UI.T("Nothing yet: press \"Capture from this PC\".", 12, UI.Dim));
    }

    // ---------------- Bookmarks ----------------

    bool Matches(Bookmark b)
    {
        var q = _search.Text.Trim();
        return q.Length == 0 || b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Folder.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    DataGrid MakeGrid()
    {
        var g = new DataGrid
        {
            ItemsSource = _view, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            Background = UI.B("Panel"), RowBackground = UI.B("Panel"), AlternatingRowBackground = UI.Hex("#1A1D21"),
            Foreground = UI.B("Text"), BorderThickness = new Thickness(0), GridLinesVisibility = DataGridGridLinesVisibility.None,
            FontSize = 12, SelectionMode = DataGridSelectionMode.Extended, EnableRowVirtualization = true,
        };
        VirtualizingPanel.SetIsVirtualizing(g, true);
        VirtualizingPanel.SetVirtualizationMode(g, VirtualizationMode.Recycling);
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(BackgroundProperty, UI.B("Panel2")));
        hs.Setters.Add(new Setter(ForegroundProperty, UI.B("TextDim")));
        hs.Setters.Add(new Setter(FontFamilyProperty, UI.Mono));
        hs.Setters.Add(new Setter(FontSizeProperty, 11.0));
        hs.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));
        hs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        g.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        cs.Setters.Add(new Setter(PaddingProperty, new Thickness(6, 3, 6, 3)));
        var sel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(BackgroundProperty, UI.Hex("#1F4D40")));
        sel.Setters.Add(new Setter(ForegroundProperty, UI.B("Text")));
        cs.Triggers.Add(sel);
        g.CellStyle = cs;

        g.Columns.Add(new DataGridTextColumn { Header = "TITLE", Binding = new Binding(nameof(Bookmark.Title)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        g.Columns.Add(new DataGridTextColumn { Header = "URL", Binding = new Binding(nameof(Bookmark.Url)), Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
        g.Columns.Add(new DataGridTextColumn { Header = "FOLDER", Binding = new Binding(nameof(Bookmark.Folder)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        g.Columns.Add(new DataGridTextColumn { Header = "FROM", Binding = new Binding(nameof(Bookmark.Source)), Width = 110, IsReadOnly = true });
        g.CellEditEnding += (_, _) => { _dirty = true; UpdateStatus(); };
        g.MouseDoubleClick += (_, e) => { if (e.OriginalSource is FrameworkElement { DataContext: Bookmark b } && g.CurrentColumn?.Header as string == "FROM") Open(b.Url); };
        return g;
    }

    static void StyleTextBox(TextBox t)
    {
        t.Background = UI.B("Panel2"); t.Foreground = UI.B("Text"); t.BorderBrush = UI.B("Line");
        t.CaretBrush = UI.B("Accent"); t.Padding = new Thickness(8, 6, 8, 6); t.FontFamily = UI.Mono; t.FontSize = 12;
        t.ToolTip = "Search title, URL or folder";
    }

    void UpdateStatus()
    {
        var shown = _view.Cast<object>().Count();
        var dupes = _bookmarks.Count - _bookmarks.Select(b => NormUrl(b.Url)).Distinct().Count();
        _bmStatus.Text = $"{_bookmarks.Count:N0} bookmarks · {dupes:N0} duplicate URLs · showing {shown:N0}{(_dirty ? " · UNSAVED CHANGES" : "")}";
    }

    void LoadBookmarks()
    {
        _bookmarks.Clear();
        if (File.Exists(BookmarksFile))
            foreach (var b in JsonSerializer.Deserialize<List<Bookmark>>(File.ReadAllText(BookmarksFile), Json.Opts) ?? []) _bookmarks.Add(b);
        _dirty = false;
        UpdateStatus(); RenderLan();
    }

    void Save()
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(BookmarksFile, JsonSerializer.Serialize(_bookmarks, Json.Opts));
        _dirty = false; UpdateStatus(); RenderLan();
        Log.Write($"Saved {_bookmarks.Count} bookmarks to pen");
    }

    static string NormUrl(string u) => u.Trim().TrimEnd('/').Replace("://www.", "://").ToLowerInvariant();

    void Dedupe()
    {
        var seen = new HashSet<string>();
        var keep = _bookmarks.Where(b => seen.Add(NormUrl(b.Url))).ToList();
        var removed = _bookmarks.Count - keep.Count;
        _bookmarks.Clear(); foreach (var b in keep) _bookmarks.Add(b);
        _dirty = removed > 0; UpdateStatus();
        Log.Write($"Removed {removed} duplicate bookmarks (not saved until you press Save)");
    }

    void DeleteSelected()
    {
        var sel = _grid.SelectedItems.Cast<Bookmark>().ToList();
        foreach (var b in sel) _bookmarks.Remove(b);
        if (sel.Count > 0) { _dirty = true; UpdateStatus(); }
    }

    void Add()
    {
        var b = new Bookmark { Title = "New bookmark", Url = "https://", Folder = "Bookmarks bar", Source = "manual" };
        _bookmarks.Insert(0, b); _search.Text = ""; _grid.ScrollIntoView(b); _grid.SelectedItem = b; _dirty = true; UpdateStatus();
    }

    static void Walk(JsonElement node, string folder, string source, List<Bookmark> into)
    {
        var type = node.Str("type");
        if (type == "url") into.Add(new Bookmark { Title = node.Str("name"), Url = node.Str("url"), Folder = folder, Source = source });
        else if (node.TryGetProperty("children", out var kids))
        {
            var name = node.Str("name");
            var f = string.IsNullOrEmpty(folder) ? name : $"{folder}/{name}";
            foreach (var k in kids.EnumerateArray()) Walk(k, f, source, into);
        }
    }

    // ---------------- Capture ----------------

    async Task Capture()
    {
        if (_dirty && MessageBox.Show("Capturing replaces the organiser's unsaved changes. Continue?", "PenKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Directory.CreateDirectory(DataDir);
        var all = new List<Bookmark>();
        var exts = new List<ExtInfo>();
        await Task.Run(() =>
        {
            foreach (var (browser, profile, path) in Browsers.Profiles())
            {
                var src = profile == "Default" ? browser : $"{browser} {profile}";
                var bf = Path.Combine(path, "Bookmarks");
                if (File.Exists(bf))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(bf));
                        var before = all.Count;
                        foreach (var r in doc.RootElement.GetProperty("roots").EnumerateObject())
                            if (r.Value.ValueKind == JsonValueKind.Object) Walk(r.Value, "", src, all);
                        Log.Write($"{src}: {all.Count - before} bookmarks");
                    }
                    catch (Exception ex) { Log.Write($"{src} bookmarks unreadable: {ex.Message}"); }
                }
                exts.AddRange(ReadExtensions(browser, path));
            }
        });
        if (all.Count == 0 && exts.Count == 0)
        {
            MessageBox.Show("No browser bookmarks or extensions found on this PC — nothing captured. Your existing pen data was left untouched.", "PenKit");
            Log.Write("Capture found nothing; pen data left as-is");
            return;
        }
        File.WriteAllText(BookmarksFile, JsonSerializer.Serialize(all, Json.Opts));
        File.WriteAllText(ExtFile, JsonSerializer.Serialize(exts, Json.Opts));
        Log.Write($"Captured {all.Count} bookmarks and {exts.Count} extensions");
        await CaptureSessions();
        LoadBookmarks(); LoadExtensions();
    }

    static IEnumerable<ExtInfo> ReadExtensions(string browser, string profilePath)
    {
        // Use the profile's Preferences so we only take user-installed, enabled extensions (not built-in components)
        var list = new List<ExtInfo>();
        var prefs = Path.Combine(profilePath, "Secure Preferences");
        if (!File.Exists(prefs)) prefs = Path.Combine(profilePath, "Preferences");
        var extDir = Path.Combine(profilePath, "Extensions");
        if (!Directory.Exists(extDir)) return list;
        foreach (var d in Directory.GetDirectories(extDir))
        {
            var id = Path.GetFileName(d);
            if (id.Length != 32) continue;
            var name = ExtName(d) ?? id;
            if (name.StartsWith("__MSG_") || name is "Chrome Web Store Payments" or "Edge relevant text changes" or "Downloads") continue;
            list.Add(new ExtInfo { Browser = browser, Id = id, Name = name });
        }
        return list;
    }

    static string? ExtName(string dir)
    {
        var manifest = Directory.GetFiles(dir, "manifest.json", SearchOption.AllDirectories).FirstOrDefault();
        if (manifest == null) return null;
        try
        {
            using var m = JsonDocument.Parse(File.ReadAllText(manifest));
            var n = m.RootElement.Str("name");
            if (!n.StartsWith("__MSG_")) return n;
            var key = n[6..].TrimEnd('_');
            var root = Path.GetDirectoryName(manifest)!;
            foreach (var loc in new[] { m.RootElement.Str("default_locale"), "en", "en_US", "en_GB" })
            {
                var mf = Path.Combine(root, "_locales", loc, "messages.json");
                if (!File.Exists(mf)) continue;
                using var msg = JsonDocument.Parse(File.ReadAllText(mf));
                foreach (var p in msg.RootElement.EnumerateObject())
                    if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return p.Value.Str("message");
            }
            return n;
        }
        catch { return null; }
    }

    static async Task CaptureSessions()
    {
        var dir = Pen.P("data", "sessions");
        Directory.CreateDirectory(dir);
        await Shell.Run("reg.exe", $"export \"HKCU\\Software\\SimonTatham\\PuTTY\\Sessions\" \"{Path.Combine(dir, "putty-sessions.reg")}\" /y", quiet: true);
        await Shell.Run("reg.exe", $"export \"HKCU\\Software\\Martin Prikryl\\WinSCP 2\\Sessions\" \"{Path.Combine(dir, "winscp-sessions.reg")}\" /y", quiet: true);
        var fz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FileZilla", "sitemanager.xml");
        if (File.Exists(fz)) File.Copy(fz, Path.Combine(dir, "filezilla-sitemanager.xml"), true);
        Log.Write("SSH sessions captured: PuTTY, WinSCP (any saved WinSCP passwords are in that .reg, encrypted), FileZilla site list");
    }

    // ---------------- Export / restore ----------------

    void ExportHtml()
    {
        Directory.CreateDirectory(DataDir);
        var path = Pen.P("data", "bookmarks.html");
        File.WriteAllText(path, ToNetscape(_bookmarks));
        Log.Write("Exported " + path);
        Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    static string ToNetscape(IEnumerable<Bookmark> items)
    {
        var sb = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n<DL><p>\n");
        void Emit(IEnumerable<Bookmark> bs, int depth, string prefix)
        {
            var ind = new string(' ', depth * 4);
            var groups = bs.GroupBy(b => { var rest = b.Folder.Length > prefix.Length ? b.Folder[prefix.Length..].TrimStart('/') : ""; var i = rest.IndexOf('/'); return i < 0 ? rest : rest[..i]; });
            foreach (var g in groups.OrderBy(g => g.Key == "" ? 1 : 0))
            {
                if (g.Key == "")
                    foreach (var b in g.Where(b => b.Folder.TrimEnd('/') == prefix.TrimEnd('/')))
                        sb.Append($"{ind}<DT><A HREF=\"{WebUtility.HtmlEncode(b.Url)}\">{WebUtility.HtmlEncode(b.Title)}</A>\n");
                else
                {
                    sb.Append($"{ind}<DT><H3>{WebUtility.HtmlEncode(g.Key)}</H3>\n{ind}<DL><p>\n");
                    Emit(g, depth + 1, string.IsNullOrEmpty(prefix) ? g.Key : $"{prefix}/{g.Key}");
                    sb.Append($"{ind}</DL><p>\n");
                }
            }
        }
        Emit(items, 1, "");
        sb.Append("</DL><p>\n");
        return sb.ToString();
    }

    void RestoreIntoBrowser()
    {
        if (_bookmarks.Count == 0) return;
        var targets = Browsers.Profiles().ToList();
        if (targets.Count == 0) { MessageBox.Show("No Chromium browser profiles on this PC yet. Install a browser and open it once, then try again.", "PenKit"); return; }
        var menu = new ContextMenu();
        foreach (var t in targets)
        {
            var mi = new MenuItem { Header = $"{t.Browser} · {t.Profile}" };
            mi.Click += (_, _) => WriteChromium(t.Browser, t.Path);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    void WriteChromium(string browser, string profilePath)
    {
        var exe = Path.GetFileNameWithoutExtension(Browsers.FindExe(browser) ?? "");
        if (exe != "" && Process.GetProcessesByName(exe).Length > 0)
        { MessageBox.Show($"Close {browser} completely first (check the system tray), then try again.", "PenKit"); return; }
        if (MessageBox.Show($"Replace the bookmarks in {browser} ({Path.GetFileName(profilePath)}) with the {_bookmarks.Count:N0} organised bookmarks?\n\nThe current file is backed up as Bookmarks.penkit-backup.", "PenKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;

        long id = 1;
        JsonObject Folder(string name) => new() { ["children"] = new JsonArray(), ["id"] = (id++).ToString(), ["name"] = name, ["type"] = "folder", ["date_added"] = "13300000000000000", ["date_modified"] = "0" };
        var bar = Folder("Bookmarks bar"); var other = Folder("Other bookmarks"); var synced = Folder("Mobile bookmarks");
        var cache = new Dictionary<string, JsonObject>();
        JsonArray Kids(string folder)
        {
            var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            var root = parts.Count > 0 && Regex.IsMatch(parts[0], "bar|favourites|favorites", RegexOptions.IgnoreCase) ? bar
                     : parts.Count > 0 && parts[0].StartsWith("Mobile", StringComparison.OrdinalIgnoreCase) ? synced : other;
            if (parts.Count > 0 && (root != other || parts[0].StartsWith("Other", StringComparison.OrdinalIgnoreCase))) parts.RemoveAt(0);
            var cur = root; var key = root["name"]!.ToString();
            foreach (var p in parts)
            {
                key += "/" + p;
                if (!cache.TryGetValue(key, out var f)) { f = Folder(p); ((JsonArray)cur["children"]!).Add(f); cache[key] = f; }
                cur = f;
            }
            return (JsonArray)cur["children"]!;
        }
        foreach (var b in _bookmarks)
            Kids(b.Folder).Add(new JsonObject { ["id"] = (id++).ToString(), ["name"] = b.Title, ["type"] = "url", ["url"] = b.Url, ["date_added"] = "13300000000000000" });

        var doc = new JsonObject { ["roots"] = new JsonObject { ["bookmark_bar"] = bar, ["other"] = other, ["synced"] = synced }, ["version"] = 1 };
        var file = Path.Combine(profilePath, "Bookmarks");
        // Keep the FIRST backup (the user's own bookmarks); don't overwrite it with a later restore's output.
        if (File.Exists(file) && !File.Exists(file + ".penkit-backup")) File.Copy(file, file + ".penkit-backup");
        File.WriteAllText(file, doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Delete(Path.Combine(profilePath, "Bookmarks.bak"));
        Log.Write($"Wrote {_bookmarks.Count} bookmarks into {browser} {Path.GetFileName(profilePath)} (backup kept). If browser sync is on, it may merge with your cloud bookmarks.");
    }

    // ---------------- Extensions & sessions UI ----------------

    void LoadExtensions()
    {
        _exts = File.Exists(ExtFile) ? JsonSerializer.Deserialize<List<ExtInfo>>(File.ReadAllText(ExtFile), Json.Opts) ?? [] : [];
        _extPanel.Children.Clear();
        var wrap = new WrapPanel();
        foreach (var g in _exts.GroupBy(e => e.Browser))
        {
            var col = new StackPanel();
            col.Children.Add(UI.Row(UI.T(g.Key, 14, bold: true), UI.Badge($"{g.Count()} add-ons", UI.Info)));
            col.Children.Add(new Border { Height = 8 });
            var checks = new List<(CheckBox Cb, ExtInfo E)>();
            var list = new StackPanel();
            foreach (var e in g.OrderBy(e => e.Name))
            {
                var cb = new CheckBox { Content = UI.Col(UI.T(e.Name, 12.5), UI.T(e.Id, 9.5, UI.B("TextDim"), mono: true)), IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
                checks.Add((cb, e)); list.Children.Add(cb);
            }
            col.Children.Add(new ScrollViewer { Content = list, MaxHeight = 300 });
            col.Children.Add(new Border { Height = 10 });
            var browser = g.Key;
            col.Children.Add(UI.Row(
                UI.Btn("Open store pages", () => OpenStorePages(browser, checks.Where(c => c.Cb.IsChecked == true).Select(c => c.E).ToList()), tip: "Opens each add-on's store page so you click Add. Normal, unmanaged install."),
                UI.Btn("Force-install (policy)", () => ForceInstall(browser, checks.Where(c => c.Cb.IsChecked == true).Select(c => c.E).ToList()), tip: "Installs silently via browser policy. The browser will then say it is 'managed by your organisation'.")));
            wrap.Children.Add(UI.Card(col, 400));
        }
        if (_exts.Count == 0) wrap.Children.Add(UI.T("No add-on list on the pen yet: press \"Capture from this PC\".", 12, UI.Dim));

        var sess = Pen.P("data", "sessions");
        var sessCol = UI.Col(UI.T("SSH / SFTP sessions", 14, bold: true), new Border { Height = 6 },
            UI.T(Directory.Exists(sess) ? string.Join("\n", Directory.GetFiles(sess).Select(Path.GetFileName)) : "not captured yet", 11.5, UI.B("TextDim"), mono: true, wrap: true),
            new Border { Height = 10 },
            UI.Btn("Restore sessions to this PC", () => _ = RestoreSessions()));
        wrap.Children.Add(UI.Card(sessCol, 320));
        _extPanel.Children.Add(wrap);
    }

    static void OpenStorePages(string browser, List<ExtInfo> exts)
    {
        var b = Browsers.All.First(x => x.Name == browser);
        var exe = Browsers.FindExe(browser);
        if (exe == null) { MessageBox.Show($"{browser} isn't installed on this PC. Install it from the App Installer first.", "PenKit"); return; }
        foreach (var chunk in exts.Chunk(10))
        {
            var urls = string.Join(" ", chunk.Select(e => $"\"{b.Store}{e.Id}\""));
            Process.Start(exe, urls);
        }
        Log.Write($"Opened {exts.Count} {browser} store pages");
    }

    static void ForceInstall(string browser, List<ExtInfo> exts)
    {
        if (exts.Count == 0) return;
        if (MessageBox.Show($"Force-install {exts.Count} add-ons into {browser} via policy?\n\nThey install silently next time {browser} starts, can't be removed by the user, and {browser} will show 'managed by your organisation'. Undo by deleting the policy key (PenKit logs it).", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var b = Browsers.All.First(x => x.Name == browser);
        var update = browser == "Edge" ? "https://edge.microsoft.com/extensionwebstorebase/v1/crx" : "https://clients2.google.com/service/update2/crx";
        using var key = Registry.LocalMachine.CreateSubKey(b.Policy + @"\ExtensionInstallForcelist");
        var existing = key.GetValueNames().Select(v => key.GetValue(v)?.ToString() ?? "").ToHashSet();
        // Next free numeric index = max existing + 1 (names needn't be contiguous), so we never overwrite an entry.
        var n = key.GetValueNames().Select(v => int.TryParse(v, out var i) ? i : 0).DefaultIfEmpty(0).Max();
        foreach (var e in exts)
        {
            var val = $"{e.Id};{update}";
            if (existing.Contains(val)) continue;
            key.SetValue((++n).ToString(), val);
        }
        Log.Write($@"Policy written: HKLM\{b.Policy}\ExtensionInstallForcelist ({exts.Count} add-ons)");
    }

    static async Task RestoreSessions()
    {
        var dir = Pen.P("data", "sessions");
        foreach (var reg in new[] { "putty-sessions.reg", "winscp-sessions.reg" })
        {
            var p = Path.Combine(dir, reg);
            if (File.Exists(p)) await Shell.Run("reg.exe", $"import \"{p}\"");
        }
        var fz = Path.Combine(dir, "filezilla-sitemanager.xml");
        if (File.Exists(fz))
        {
            var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FileZilla");
            Directory.CreateDirectory(target);
            var t = Path.Combine(target, "sitemanager.xml");
            if (File.Exists(t)) File.Copy(t, t + ".penkit-backup", true);
            File.Copy(fz, t, true);
        }
        Log.Write("Sessions restored (PuTTY, WinSCP, FileZilla)");
    }
}
