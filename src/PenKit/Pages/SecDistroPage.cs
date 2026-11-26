using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace PenKit.Pages;

/// <summary>Boots a live security ISO (Kali, etc.) in QEMU from the pen, with a command cheatsheet.
/// Reuses the portable QEMU that the VM Loader downloads.</summary>
public sealed class SecDistroPage : ContentControl
{
    static string Qemu => Pen.P("vm", "qemu", "qemu-system-x86_64.exe");
    static string QemuImg => Pen.P("vm", "qemu", "qemu-img.exe");
    static string IsoDir => Pen.P("vm", "iso");
    static string PersistDisk => Pen.P("vm", "images", "secdistro-persist.qcow2");

    readonly StackPanel _status = new();
    readonly ComboBox _iso = new();
    readonly ComboBox _ram = new();
    readonly CheckBox _persist = new() { Content = "Attach a 20 GB persistent work disk", IsChecked = false, Margin = new Thickness(0, 8, 0, 0) };
    Process? _running;
    bool _booting;

    static readonly (string Name, string Url)[] Suggested =
    [
        ("Kali Linux (live)", "https://www.kali.org/get-kali/#kali-live"),
        ("Tails", "https://tails.net/install/"),
        ("Parrot Security", "https://parrotsec.org/download/"),
        ("SystemRescue", "https://www.system-rescue.org/Download/"),
    ];

    public SecDistroPage()
    {
        _ram.Items.Add("2 GB"); _ram.Items.Add("4 GB"); _ram.Items.Add("8 GB"); _ram.SelectedIndex = 1; Style(_ram); _ram.Width = 110;
        Style(_iso); _iso.Width = 420;

        var root = new DockPanel();
        var head = UI.Header("Security Distro", "Boot a live security or rescue ISO in a window from the pen. Good for offline scans, forensics and recovery.",
            UI.Btn("Open ISO folder", () => { Directory.CreateDirectory(IsoDir); Process.Start("explorer.exe", IsoDir); }),
            UI.Btn("Rescan ISOs", Refresh),
            UI.Btn("▶ Boot", () => Boot(), primary: true));
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

        root.Children.Add(UI.Scroll(UI.Col(
            _status,
            new Border { Height = 10 },
            UI.Card(UI.Col(
                UI.T("Boot a live ISO", 15, bold: true),
                UI.T("Put an .iso in vm\\iso (button above), then pick it here. It boots live; your PC's disks are left alone unless you choose to mount them inside the distro.", 11.5, UI.B("TextDim"), wrap: true),
                new Border { Height = 12 },
                UI.Row(UI.Col(UI.Label("ISO"), new Border { Height = 4 }, _iso).M(0, 0, 16, 0), UI.Col(UI.Label("Memory"), new Border { Height = 4 }, _ram)),
                _persist), 760),
            new Border { Height = 14 },
            UI.Label("Where to get a distro (download on the host, then drop the ISO in vm\\iso)"),
            new Border { Height = 8 },
            Downloads(),
            new Border { Height = 14 },
            UI.Label("Quick command cheatsheet (run inside the distro)"),
            new Border { Height = 8 },
            Cheatsheet())));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
        Refresh();
    }

    void Refresh()
    {
        _status.Children.Clear();
        var qemu = File.Exists(Qemu);
        _status.Children.Add(UI.Card(UI.Col(
            UI.KV("qemu", qemu ? "on pen" : "MISSING — use VM Loader > Download first", qemu ? UI.Ok : UI.Bad)), 640));
        _iso.Items.Clear();
        if (Directory.Exists(IsoDir))
            foreach (var f in Directory.GetFiles(IsoDir, "*.iso")) _iso.Items.Add(Path.GetFileName(f));
        if (_iso.Items.Count > 0) _iso.SelectedIndex = 0;
        else _iso.Items.Add("(no ISO in vm\\iso yet)");
        _iso.SelectedIndex = 0;
    }

    async void Boot()
    {
        if (!File.Exists(Qemu)) { MessageBox.Show("QEMU isn't on the pen yet. Open the VM Loader and press Download first.", "PenKit"); return; }
        var iso = _iso.SelectedItem as string ?? "";
        var isoPath = Path.Combine(IsoDir, iso);
        if (!File.Exists(isoPath)) { MessageBox.Show("Put an .iso in vm\\iso and press Rescan ISOs.", "PenKit"); return; }
        if (_running is { HasExited: false } || _booting) { MessageBox.Show("A distro is already running or starting.", "PenKit"); return; }
        _booting = true;
        try {
        int mb = _ram.SelectedIndex switch { 0 => 2048, 2 => 8192, _ => 4096 };
        var persist = "";
        if (_persist.IsChecked == true)
        {
            if (!File.Exists(PersistDisk)) { Directory.CreateDirectory(Pen.P("vm", "images")); await Shell.Run(QemuImg, $"create -f qcow2 \"{PersistDisk}\" 20G"); }
            persist = $"-drive file=\"{PersistDisk}\",if=virtio,cache=writeback ";
        }
        var args = $"-name \"{iso}\" -machine q35 -accel whpx,kernel-irqchip=off -accel tcg -cpu max -smp 4 -m {mb} " +
                   $"-cdrom \"{isoPath}\" -boot d {persist}" +
                   $"-netdev user,id=n0 -device virtio-net-pci,netdev=n0 -vga virtio -display sdl,gl=off -device usb-ehci -device usb-tablet -device virtio-rng-pci";
        Log.Write($"Booting security distro: {iso} ({mb} MB RAM{(_persist.IsChecked == true ? ", persistent disk" : ", live only")})");
        Log.Write("qemu " + args);
        _running = new Process { StartInfo = new ProcessStartInfo(Qemu, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Qemu)! }, EnableRaisingEvents = true };
        _running.Exited += (_, _) => Log.Write($"{iso} window closed");
        try { _running.Start(); } catch (Exception ex) { Log.Write("boot failed: " + ex.Message); }
        } finally { _booting = false; }
    }

    UIElement Downloads()
    {
        var wrap = new WrapPanel();
        foreach (var (name, url) in Suggested)
        {
            var col = UI.Col(UI.T(name, 13, bold: true), new Border { Height = 6 }, UI.Btn("Open download page", () => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })));
            wrap.Children.Add(UI.Card(col, 250));
        }
        return wrap;
    }

    static UIElement Cheatsheet()
    {
        (string, string)[] cmds =
        [
            ("List disks / partitions", "sudo fdisk -l ; lsblk -f"),
            ("Mount the Windows drive", "sudo mkdir -p /mnt/win && sudo mount /dev/sda2 /mnt/win"),
            ("Recover files to the pen", "sudo mount /dev/sdb1 /mnt/pen ; cp -r /mnt/win/Users/you /mnt/pen/rescue"),
            ("Scan a drive for malware (ClamAV)", "sudo freshclam && sudo clamscan -r -i /mnt/win"),
            ("Check filesystem", "sudo ntfsfix /dev/sda2   # NTFS   |   sudo fsck /dev/sda2"),
            ("Reset a Windows password (chntpw)", "cd /mnt/win/Windows/System32/config && sudo chntpw -u Administrator SAM"),
            ("Wipe free space", "sudo dd if=/dev/zero of=/mnt/win/zero bs=1M ; sudo rm /mnt/win/zero"),
            ("Network scan", "sudo nmap -sn 192.168.1.0/24"),
            ("Image a disk to the pen", "sudo dd if=/dev/sda of=/mnt/pen/disk.img bs=4M status=progress"),
        ];
        var col = new StackPanel();
        foreach (var (what, cmd) in cmds)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(UI.T(what, 12));
            var c = UI.T(cmd, 11.5, UI.Lighten(UI.Info, 0.2), mono: true, wrap: true); Grid.SetColumn(c, 1); g.Children.Add(c);
            col.Children.Add(g);
        }
        return UI.Card(UI.Col(col, new Border { Height = 6 }, UI.T("chntpw resets the password by editing the SAM; it's for your own machines when you're locked out.", 10.5, UI.B("TextDim"), wrap: true)));
    }

    static void Style(ComboBox c) { c.Background = UI.B("Panel2"); c.Foreground = UI.B("Text"); c.BorderBrush = UI.B("Line"); c.FontFamily = UI.Mono; c.FontSize = 12; c.Padding = new Thickness(8, 5, 8, 5); c.VerticalContentAlignment = VerticalAlignment.Center; }
}

static class MExt
{
    public static T M<T>(this T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
}
