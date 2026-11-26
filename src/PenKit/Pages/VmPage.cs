using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace PenKit.Pages;

public sealed class VmConfig
{
    public string BaseImageUrl { get; set; } = "";
    public string QemuIndexUrl { get; set; } = "";
    public string User { get; set; } = "jamie";
    public List<VmMachine> Machines { get; set; } = [];
}

public sealed class VmMachine
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#2CE5A7";
    public int MemoryMb { get; set; } = 2048;
    public int Cpus { get; set; } = 2;
    public int DiskGb { get; set; } = 16;
    public int SshPort { get; set; } = 2222;
    public List<string> Packages { get; set; } = [];
    public bool Desktop { get; set; }
}

/// <summary>
/// Portable QEMU VMs that live on the pen. Layout:
///   vm\qemu\qemu-system-x86_64.exe, qemu-img.exe      (portable QEMU)
///   vm\base\debian-13-genericcloud-amd64.qcow2         (download once)
///   vm\images\&lt;id&gt;.qcow2                             (each machine's own disk)
///   vm\keys\id_ed25519(.pub), vm\credentials.txt       (generated)
/// First boot is provisioned by cloud-init from a tiny HTTP seed PenKit serves to the VM.
/// </summary>
public sealed class VmPage : ContentControl
{
    readonly VmConfig _cfg = Json.LoadConfig<VmConfig>("vm.json");
    readonly StackPanel _status = new();
    readonly WrapPanel _machines = new();
    readonly Dictionary<string, Process> _running = new();
    readonly HashSet<string> _starting = new();

    static string Qemu => Pen.P("vm", "qemu", "qemu-system-x86_64.exe");
    static string QemuImg => Pen.P("vm", "qemu", "qemu-img.exe");
    string BaseImage => Pen.P("vm", "base", Path.GetFileName(new Uri(_cfg.BaseImageUrl).LocalPath));
    static string Img(VmMachine m) => Pen.P("vm", "images", m.Id + ".qcow2");
    static string Provisioned(VmMachine m) => Pen.P("vm", "images", m.Id + ".provisioned");
    static string KeyPath => Pen.P("vm", "keys", "id_ed25519");

    public VmPage()
    {
        var root = new StackPanel();
        root.Children.Add(UI.Header("VM Loader", "Linux machines that run from the pen with portable QEMU. Choose SSH-only (headless, opens a terminal) or a full desktop window.",
            UI.Btn("Refresh", Refresh)));
        root.Children.Add(_status);
        root.Children.Add(UI.Label("Machines"));
        _machines.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(_machines);
        Content = UI.Scroll(root);
        Refresh();
    }

    void Refresh()
    {
        _status.Children.Clear();
        var qemu = File.Exists(Qemu); var baseOk = File.Exists(BaseImage);
        var steps = UI.Col(
            UI.T("Readiness", 15, bold: true), new Border { Height = 6 },
            UI.KV("qemu", qemu ? "on pen" : "MISSING", qemu ? UI.Ok : UI.Bad),
            UI.KV("base image", baseOk ? Path.GetFileName(BaseImage) + $" ({TweaksPage.Size(new FileInfo(BaseImage).Length)})" : "MISSING", baseOk ? UI.Ok : UI.Bad),
            UI.KV("acceleration", "checking…", UI.Dim));
        var accel = (Grid)steps.Children[^1];
        var tools = UI.Row(
            UI.Btn("Download QEMU + Debian to pen", () => _ = Prepare(), primary: !(qemu && baseOk), tip: "About 250 MB (QEMU) + 350 MB (Debian 13 cloud image), from qemu.weilnetz.de and cloud.debian.org"),
            UI.Btn("Enable Hypervisor Platform", () => _ = EnableWhpx(), tip: "Turns on the Windows feature QEMU uses for hardware acceleration. Needs a restart."));
        tools.Margin = new Thickness(0, 12, 0, 0);
        steps.Children.Add(tools);
        _status.Children.Add(UI.Card(steps, 640));
        _ = CheckAccel(accel);

        _machines.Children.Clear();
        foreach (var m in _cfg.Machines) _machines.Children.Add(MachineCard(m, qemu && baseOk));
    }

    static async Task CheckAccel(Grid kv)
    {
        var s = (await Shell.PowerShell("try { (Get-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -ErrorAction Stop).State } catch { 'Unknown' }")).Trim();
        var v = (TextBlock)kv.Children[1];
        v.Text = s == "Enabled" ? "WHPX enabled (fast)" : $"WHPX {s.ToLowerInvariant()}: VMs will run in slow software mode";
        v.Foreground = s == "Enabled" ? UI.Ok : UI.Warn;
    }

    Border MachineCard(VmMachine m, bool ready)
    {
        var c = UI.Hex(m.Color);
        var exists = File.Exists(Img(m));
        var prov = File.Exists(Provisioned(m));
        var running = _running.TryGetValue(m.Id, out var p) && !p.HasExited;
        var state = running ? "RUNNING" : !exists ? "NOT CREATED" : !prov ? "NEEDS FIRST BOOT" : "READY";

        var col = new StackPanel();
        col.Children.Add(new Border { Height = 3, Background = c, CornerRadius = new CornerRadius(2), Margin = new Thickness(-14, -14, -14, 10) });
        col.Children.Add(UI.Row(UI.T(m.Name, 15, bold: true), UI.Badge(state, running ? UI.Info : state == "READY" ? UI.Ok : UI.Warn)));
        col.Children.Add(UI.T($"{m.Cpus} vCPU · {m.MemoryMb / 1024.0:0.#} GB RAM · {m.DiskGb} GB disk · ssh :{m.SshPort}", 11.5, UI.B("TextDim"), mono: true));
        col.Children.Add(UI.T(m.Desktop ? "XFCE desktop in a window, or headless SSH" : "Headless server, SSH in from Windows", 11.5, UI.B("TextDim")));
        col.Children.Add(new Border { Height = 12 });
        var row = UI.Row(
            UI.Btn("▶ SSH only", () => _ = Start(m, desktop: false), primary: true),
            UI.Btn("▶ Desktop window", () => _ = Start(m, desktop: true)),
            UI.Btn("■ Stop", () => Stop(m)));
        row.IsEnabled = ready;
        col.Children.Add(row);
        col.Children.Add(new Border { Height = 8 });
        col.Children.Add(UI.Row(
            UI.Btn("Open SSH", () => OpenSsh(m)),
            UI.Btn("Reset disk", () => Reset(m), tip: "Deletes this machine's disk so the next start builds it fresh")));
        return UI.Card(col, 430);
    }

    // ---------------- Preparation ----------------

    async Task Prepare()
    {
        if (MessageBox.Show("Download to the pen:\n\n• QEMU for Windows (latest qemu-w64-setup, ~250 MB) from qemu.weilnetz.de\n• Debian 13 cloud image (~350 MB) from cloud.debian.org\n\nContinue?", "PenKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Directory.CreateDirectory(Pen.P("vm", "base"));
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $pen = '{{Pen.Root}}'
            if (-not (Test-Path "$pen\vm\qemu\qemu-system-x86_64.exe")) {
              $idx = (Invoke-WebRequest '{{_cfg.QemuIndexUrl}}' -UseBasicParsing).Links.href | Where-Object { $_ -match '^qemu-w64-setup-\d+\.exe$' } | Sort-Object | Select-Object -Last 1
              "QEMU installer: $idx"
              $setup = "$env:TEMP\$idx"
              Invoke-WebRequest ('{{_cfg.QemuIndexUrl}}' + $idx) -OutFile $setup -UseBasicParsing
              $7z = "$env:ProgramFiles\7-Zip\7z.exe"
              if (Test-Path $7z) { & $7z x $setup "-o$pen\vm\qemu" -y | Out-Null; Remove-Item "$pen\vm\qemu\`$PLUGINSDIR" -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item "$pen\vm\qemu\uninstall.exe" -ErrorAction SilentlyContinue }
              else { Start-Process $setup -ArgumentList '/S', "/D=$pen\vm\qemu" -Wait }
              Remove-Item $setup -ErrorAction SilentlyContinue
              'QEMU ready'
            }
            $img = "{{BaseImage}}"
            if (-not (Test-Path $img)) { "Downloading Debian image..."; Start-BitsTransfer -Source '{{_cfg.BaseImageUrl}}' -Destination $img; 'Debian image ready' }
            """;
        await Shell.PowerShellLogged(script);
        Refresh();
    }

    static async Task EnableWhpx()
    {
        await Shell.PowerShellLogged("Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All -NoRestart | Out-String");
        MessageBox.Show("Windows Hypervisor Platform is enabled. Restart the PC for it to take effect.", "PenKit");
    }

    static async Task EnsureKey()
    {
        if (File.Exists(KeyPath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
        await Shell.Run("ssh-keygen.exe", $"-t ed25519 -N \"\" -C penkit-vm -f \"{KeyPath}\"");
    }

    /// <summary>OpenSSH refuses keys with open permissions (and the pen may be exFAT with no ACLs), so use a locked-down temp copy.</summary>
    static string LocalKeyCopy()
    {
        var dst = Path.Combine(Path.GetTempPath(), "penkit_vm_key");
        File.Copy(KeyPath, dst, true);
        Process.Start(new ProcessStartInfo("icacls.exe", $"\"{dst}\" /inheritance:r /grant:r \"{Environment.UserName}:R\"") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
        return dst;
    }

    string Password()
    {
        var f = Pen.P("vm", "credentials.txt");
        if (File.Exists(f)) return File.ReadAllLines(f).First(l => l.StartsWith("password=")).Split('=', 2)[1];
        var pw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace("/", "x").Replace("+", "y").TrimEnd('=');
        File.WriteAllText(f, $"user={_cfg.User}\npassword={pw}\n");
        return pw;
    }

    // ---------------- Run ----------------

    async Task Start(VmMachine m, bool desktop)
    {
        if (_running.TryGetValue(m.Id, out var p) && !p.HasExited) { if (!desktop) OpenSsh(m); return; }
        if (!_starting.Add(m.Id)) return;  // a start is already in progress for this machine
        try { await StartCore(m, desktop); } finally { _starting.Remove(m.Id); }
    }

    async Task StartCore(VmMachine m, bool desktop)
    {
        await EnsureKey();
        Directory.CreateDirectory(Pen.P("vm", "images"));
        if (!File.Exists(Img(m)))
        {
            Log.Write($"Creating disk for {m.Name}…");
            File.Copy(BaseImage, Img(m));
            await Shell.Run(QemuImg, $"resize \"{Img(m)}\" {m.DiskGb}G");
            File.Delete(Provisioned(m));
        }

        HttpListener? seed = null; int seedPort = 0;
        var firstBoot = !File.Exists(Provisioned(m));
        if (firstBoot) (seed, seedPort) = StartSeed(m);

        var accel = "-accel whpx,kernel-irqchip=off -accel tcg";
        var display = desktop ? "-vga virtio -display sdl,gl=off -device usb-ehci -device usb-tablet" : "-display none -vga none";
        var smbios = firstBoot ? $"-smbios type=1,serial=ds=nocloud;s=http://10.0.2.2:{seedPort}/" : "";
        var args = $"-name \"{m.Name}\" -machine q35 {accel} -cpu max -smp {m.Cpus} -m {m.MemoryMb} " +
                   $"-drive file=\"{Img(m)}\",if=virtio,cache=writeback,discard=unmap " +
                   $"-netdev user,id=n0,hostfwd=tcp:127.0.0.1:{m.SshPort}-:22 -device virtio-net-pci,netdev=n0 " +
                   $"-device virtio-rng-pci {display} {smbios}";
        Log.Write($"Starting {m.Name} ({(desktop ? "desktop" : "ssh")}){(firstBoot ? " — first boot: installing packages, this takes a few minutes" : "")}");
        Log.Write("qemu " + args);
        var proc = new Process { StartInfo = new ProcessStartInfo(Qemu, args) { UseShellExecute = false, CreateNoWindow = !desktop, WorkingDirectory = Path.GetDirectoryName(Qemu)! }, EnableRaisingEvents = true };
        proc.Exited += (_, _) => UI.RunUi(() => { Log.Write($"{m.Name} stopped (exit {proc.ExitCode})"); seed?.Stop(); Refresh(); });
        proc.Start();
        _running[m.Id] = proc;
        Refresh();

        if (!desktop)
        {
            Log.Write($"Waiting for SSH on 127.0.0.1:{m.SshPort}…");
            for (var i = 0; i < (firstBoot ? 360 : 90) && !proc.HasExited; i++)
            {
                if (await SshUp(m.SshPort) && (!firstBoot || File.Exists(Provisioned(m)))) { OpenSsh(m); return; }
                await Task.Delay(2000);
            }
            Log.Write("SSH didn't come up in time; try Open SSH in a minute.");
        }
    }

    static async Task<bool> SshUp(int port)
    {
        try
        {
            using var c = new TcpClient();
            var t = c.ConnectAsync("127.0.0.1", port);
            if (await Task.WhenAny(t, Task.Delay(1500)) != t || !c.Connected) return false;
            var buf = new byte[16];
            var r = c.GetStream().ReadAsync(buf);
            return await Task.WhenAny(r.AsTask(), Task.Delay(2500)) == r.AsTask() && Encoding.ASCII.GetString(buf, 0, r.Result).StartsWith("SSH-");
        }
        catch { return false; }
    }

    void OpenSsh(VmMachine m)
    {
        if (!File.Exists(KeyPath)) { Log.Write("No VM key yet; start the machine first."); return; }
        var key = LocalKeyCopy();
        var args = $"-i \"{key}\" -p {m.SshPort} -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL {_cfg.User}@127.0.0.1";
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe");
        if (File.Exists(wt)) Process.Start(new ProcessStartInfo(wt, $"--title \"{m.Name}\" ssh {args}") { UseShellExecute = true });
        else Process.Start(new ProcessStartInfo("ssh.exe", args) { UseShellExecute = true });
    }

    void Stop(VmMachine m)
    {
        if (!_running.TryGetValue(m.Id, out var p) || p.HasExited) return;
        // graceful: ask the guest to power off over SSH, kill if it ignores us
        var key = LocalKeyCopy();
        Process.Start(new ProcessStartInfo("ssh.exe", $"-i \"{key}\" -p {m.SshPort} -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=5 {_cfg.User}@127.0.0.1 sudo poweroff") { CreateNoWindow = true, UseShellExecute = false });
        _ = Task.Delay(20000).ContinueWith(_ => { try { if (!p.HasExited) p.Kill(); } catch { } });
        Log.Write($"Stopping {m.Name}…");
    }

    void Reset(VmMachine m)
    {
        if (_running.TryGetValue(m.Id, out var p) && !p.HasExited) { MessageBox.Show("Stop the machine first.", "PenKit"); return; }
        if (MessageBox.Show($"Delete the disk of {m.Name}? Everything inside the VM is lost.", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        File.Delete(Img(m)); File.Delete(Provisioned(m));
        Log.Write($"{m.Name} disk deleted");
        Refresh();
    }

    /// <summary>Serves cloud-init NoCloud seed to the guest (reachable from the VM as 10.0.2.2:port) and marks the machine provisioned when cloud-init phones home.</summary>
    (HttpListener, int) StartSeed(VmMachine m)
    {
        var port = FreePort();
        var pub = File.ReadAllText(KeyPath + ".pub").Trim();
        var pkgs = string.Join("\n", m.Packages.Select(p => "  - " + p));
        var desktopCmds = m.Desktop ? "  - systemctl set-default graphical.target\n  - systemctl enable lightdm\n" : "";
        var userData = $$"""
            #cloud-config
            hostname: {{m.Id}}
            users:
              - name: {{_cfg.User}}
                groups: [sudo]
                shell: /bin/bash
                sudo: ALL=(ALL) NOPASSWD:ALL
                lock_passwd: false
                ssh_authorized_keys:
                  - {{pub}}
            chpasswd:
              expire: false
              users:
                - name: {{_cfg.User}}
                  password: {{Password()}}
                  type: text
            ssh_pwauth: true
            package_update: true
            packages:
            {{pkgs}}
            runcmd:
            {{desktopCmds}}  - systemctl enable --now qemu-guest-agent || true
            phone_home:
              url: http://10.0.2.2:{{port}}/done
              post: [hostname]
            power_state:
              mode: {{(m.Desktop ? "reboot" : "none")}}
              condition: true
            """;
        var meta = $"instance-id: {m.Id}-{DateTime.UtcNow:yyyyMMddHHmm}\nlocal-hostname: {m.Id}\n";
        var l = new HttpListener();
        l.Prefixes.Add($"http://127.0.0.1:{port}/"); // QEMU user-net maps the guest's 10.0.2.2 to host loopback
        l.Start();
        _ = Task.Run(async () =>
        {
            while (l.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await l.GetContextAsync(); } catch { break; }
                var path = ctx.Request.Url!.AbsolutePath.Trim('/');
                var body = path switch { "user-data" => userData, "meta-data" => meta, "vendor-data" => "", "network-config" => "", _ => "" };
                if (path == "done")
                {
                    File.WriteAllText(Provisioned(m), DateTime.Now.ToString("s"));
                    Log.Write($"{m.Name}: first-boot setup finished");
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.StatusCode = path is "user-data" or "meta-data" or "vendor-data" or "done" ? 200 : 404;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });
        Log.Write($"cloud-init seed on :{port} (user {_cfg.User}, password in vm\\credentials.txt)");
        return (l, port);
    }

    static int FreePort() { var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); var p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); return p; }
}
