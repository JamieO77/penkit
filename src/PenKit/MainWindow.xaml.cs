using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using PenKit.Pages;

namespace PenKit;

public partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }
    readonly Dictionary<string, Func<UIElement>> _factories = new();
    readonly Dictionary<string, UIElement> _pages = new();
    readonly Dictionary<string, RadioButton> _navButtons = new();

    public static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        Ver.Text = $"admin console v{typeof(App).Assembly.GetName().Version?.ToString(3)}";
        HostLine.Text = $"HOST  {Environment.MachineName}  {(IsAdmin ? "[ADMIN]" : "[USER]")}";
        PenLine.Text = $"PEN   {Pen.Root}";

        Log.Line += l => Dispatcher.BeginInvoke(() =>
        {
            LogBox.AppendText(l + Environment.NewLine);
            if (LogBox.LineCount > 3000) LogBox.Text = LogBox.Text[^60000..];
            LogBox.ScrollToEnd();
        });
        ToggleLog.Click += (_, _) =>
        {
            var show = LogBox.Visibility != Visibility.Visible;
            LogBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ToggleLog.Content = show ? "hide" : "show";
        };
        OpenLogs.Click += (_, _) => { System.IO.Directory.CreateDirectory(Pen.P("logs")); Process.Start("explorer.exe", Pen.P("logs")); };

        Section("INSTALL & SET UP");
        Add("overview", "◈  Overview", () => new OverviewPage());
        Add("install", "⬇  App Installer", () => new InstallerPage());
        Add("browsers", "◎  Browsers & Portals", () => new BrowsersPage());
        Section("TUNE & CLEAN");
        Add("optimize", "⚡  Sys Optimizer", () => new TweaksPage(TweaksPage.Mode.Optimizer));
        Add("clean", "✦  Sys Cleaner", () => new CleanerPage());
        Add("registry", "⊞  Registry", () => new RegistryPage());
        Add("console", "❯_  Console", () => new ConsolePage());
        Section("RUN");
        Add("vm", "▣  VM Loader", () => new VmPage());
        Add("secdistro", "⬣  Security Distro", () => new SecDistroPage());
        Add("llm", "✺  Portable LLM", () => new LlmPage());
        Section("PROTECT & RECOVER");
        Add("security", "⛨  Security Checker", () => new SecurityPage());
        Add("av", "◉  AV Checker", () => new AvPage());
        Add("recovery", "✚  Recovery", () => new RecoveryPage());
        Add("backup", "⧉  Backup & Clone", () => new BackupPage());
        Section("DIAGNOSE");
        Add("trouble", "◇  Troubleshooter", () => new TroubleshootPage());

        Log.Write($"PenKit started on {Environment.MachineName}, pen root {Pen.Root}, admin={IsAdmin}");
        Go("overview");

        // Dev aid: PENKIT_SNAP=<dir> renders every page to PNG off-screen, then exits.
        var snap = Environment.GetEnvironmentVariable("PENKIT_SNAP");
        if (!string.IsNullOrEmpty(snap))
        {
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; ShowInTaskbar = false;
            Loaded += async (_, _) =>
            {
                var wait = int.TryParse(Environment.GetEnvironmentVariable("PENKIT_SNAP_WAIT"), out var w) ? w : 15000;
                foreach (var key in (Environment.GetEnvironmentVariable("PENKIT_SNAP_PAGES") ?? string.Join(",", _factories.Keys)).Split(','))
                {
                    Go(key);
                    await Task.Delay(wait);
                    var root = (FrameworkElement)Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(root);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    System.IO.Directory.CreateDirectory(snap);
                    using var fs = System.IO.File.Create(System.IO.Path.Combine(snap, key + ".png"));
                    enc.Save(fs);
                }
                Close();
            };
        }
    }

    void Section(string title)
    {
        Nav.Children.Add(new TextBlock
        {
            Text = title, Margin = new Thickness(20, 16, 0, 4), FontSize = 10,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("Mono"),
            Foreground = UI.Hex("#5A636C"),
        });
    }

    void Add(string key, string title, Func<UIElement> factory)
    {
        _factories[key] = factory;
        var rb = new RadioButton { Content = title, GroupName = "nav", Style = (Style)FindResource("Nav") };
        rb.Checked += (_, _) => Show(key);
        _navButtons[key] = rb;
        Nav.Children.Add(rb);
    }

    public void Go(string key) => _navButtons[key].IsChecked = true;

    void Show(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            try { page = _factories[key](); }
            catch (Exception ex) { Log.Write($"page {key} failed: {ex}"); page = UI.Scroll(UI.T("This page failed to load: " + ex.Message, 14, UI.Bad, wrap: true)); }
            _pages[key] = page;
        }
        Host.Content = page;
    }
}
