using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PenKit;

/// <summary>Locates the pen root (folder holding config\catalog.json).</summary>
public static class Pen
{
    public static readonly string Root = FindRoot();

    static string FindRoot()
    {
        var env = Environment.GetEnvironmentVariable("PENKIT_ROOT");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "config", "catalog.json"))) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "config", "catalog.json"))) return dir.FullName;
            var dev = Path.Combine(dir.FullName, "pen");
            if (File.Exists(Path.Combine(dev, "config", "catalog.json"))) return dev;
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    public static string P(params string[] parts) => Path.Combine([Root, .. parts]);
}

public static class Log
{
    static readonly object Gate = new();
    public static event Action<string>? Line;

    public static void Write(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Pen.P("logs"));
                File.AppendAllText(Pen.P("logs", $"penkit-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine);
            }
            catch { /* pen may be read-only; UI log still works */ }
        }
        Line?.Invoke(line);
    }
}

public static class Shell
{
    /// <summary>Runs a process hidden, streams output to the log, returns exit code.</summary>
    public static async Task<int> Run(string file, string args, CancellationToken ct = default, bool quiet = false)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        if (!quiet) Log.Write($"> {Path.GetFileName(file)} {args}");
        using var p = new Process { StartInfo = psi };
        void OnData(object _, DataReceivedEventArgs e)
        {
            if (quiet || string.IsNullOrWhiteSpace(e.Data)) return;
            var t = e.Data.Trim();
            if (t.Length > 1 && t.All(c => "-\\|/ █▒░".Contains(c))) return; // spinner noise from winget
            // PowerShell serializes its information/progress streams as CLIXML on stderr — drop that noise
            if (t.StartsWith("#< CLIXML") || t.StartsWith("<Objs ") || t.StartsWith("<Obj ") || (t.StartsWith("<") && t.Contains("schemas.microsoft.com/powershell"))) return;
            Log.Write("  " + t);
        }
        p.OutputDataReceived += OnData;
        p.ErrorDataReceived += OnData;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
        return p.ExitCode;
    }

    public static async Task<string> Capture(string file, string args)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi)!;
        // Read both streams concurrently — if stderr fills its pipe while we only read stdout, the child blocks and we deadlock.
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        await Task.WhenAll(outTask, errTask);
        await p.WaitForExitAsync();
        return outTask.Result;
    }

    /// <summary>Helpers available to every config script (tweaks, cleanup, security checks).</summary>
    const string Prelude = """
        $ProgressPreference='SilentlyContinue'; $ErrorActionPreference='Continue'
        function RegGet($p,$n){ try { Get-ItemPropertyValue -Path $p -Name $n -ErrorAction Stop } catch { $null } }
        function RegSet($p,$n,$v,$t='DWord'){ if(-not (Test-Path $p)){ New-Item -Path $p -Force | Out-Null }; New-ItemProperty -Path $p -Name $n -Value $v -PropertyType $t -Force | Out-Null }
        function RegDel($p,$n){ Remove-ItemProperty -Path $p -Name $n -ErrorAction SilentlyContinue }
        function Is($cond){ if($cond){ '1' } else { '0' } }
        function DirSize($paths){ $t=0; foreach($p in $paths){ if(Test-Path $p){ $t += (Get-ChildItem $p -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum } }; [int64]$t }
        function Wipe($paths){ foreach($p in $paths){ if(Test-Path $p){ Get-ChildItem $p -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue } } }

        """;

    static string Enc(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(Prelude + script));

    /// <summary>Runs a PowerShell script (encoded, so no quoting issues) and returns stdout.</summary>
    public static Task<string> PowerShell(string script) =>
        Capture("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Enc(script));

    /// <summary>Runs a PowerShell script streaming its output to the log.</summary>
    public static Task<int> PowerShellLogged(string script, CancellationToken ct = default) =>
        Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Enc(script), ct, quiet: false);

    /// <summary>Runs a script whose output is JSON (ConvertTo-Json appended by caller).</summary>
    public static async Task<JsonElement?> PowerShellJson(string script)
    {
        var o = (await PowerShell(script)).Trim();
        if (o.Length == 0) return null;
        try { return JsonDocument.Parse(o).RootElement.Clone(); }
        catch { Log.Write("bad JSON from script: " + (o.Length > 200 ? o[..200] : o)); return null; }
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    public static T LoadConfig<T>(string name) where T : new()
    {
        var p = Pen.P("config", name);
        return System.IO.File.Exists(p) ? JsonSerializer.Deserialize<T>(System.IO.File.ReadAllText(p), Opts) ?? new() : new();
    }
    public static string Str(this JsonElement e, string prop) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";
    public static IEnumerable<JsonElement> Items(this JsonElement? e) =>
        e is null ? [] : e.Value.ValueKind == JsonValueKind.Array ? e.Value.EnumerateArray() : [e.Value];
}

// ---------- Catalog ----------

public sealed class Catalog
{
    public List<AppGroup> Groups { get; set; } = [];

    public static Catalog Load()
    {
        var json = File.ReadAllText(Pen.P("config", "catalog.json"));
        return JsonSerializer.Deserialize<Catalog>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
    }
}

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Raise(n); return true;
    }
}

public sealed class AppGroup : Observable
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#2CE5A7";
    public List<AppItem> Apps { get; set; } = [];

    bool _updating;
    /// <summary>Tri-state: true all, false none, null some.</summary>
    public bool? AllSelected
    {
        get
        {
            var avail = Apps.Where(a => a.CanInstall).ToList();
            if (avail.Count == 0 || avail.All(a => !a.Selected)) return false;
            return avail.All(a => a.Selected) ? true : null;
        }
        set
        {
            _updating = true;
            var on = value != false;
            foreach (var a in Apps.Where(a => a.CanInstall)) a.Selected = on;
            _updating = false;
            Raise();
        }
    }

    public void Hook()
    {
        foreach (var a in Apps)
            a.PropertyChanged += (_, e) =>
            {
                if (_updating) return;
                if (e.PropertyName is nameof(AppItem.Selected) or nameof(AppItem.CanInstall)) Raise(nameof(AllSelected));
                if (e.PropertyName is nameof(AppItem.Installed)) Raise(nameof(InstalledCount));
            };
    }

    public int InstalledCount => Apps.Count(a => a.Installed);
}

public sealed class AppItem : Observable
{
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Source { get; set; } = "winget"; // winget | local
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    public string Args { get; set; } = "";
    public string Note { get; set; } = "";

    bool _selected, _installed;
    string _status = "";
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public bool Installed { get => _installed; set { if (Set(ref _installed, value)) Raise(nameof(Badge)); } }
    public string Status { get => _status; set { if (Set(ref _status, value)) Raise(nameof(Badge)); } }

    public string FullPath => Path.Combine(Pen.Root, File);
    public bool Missing => Source == "local" && !System.IO.File.Exists(FullPath);
    public bool CanInstall => !Missing;
    public string SourceLabel => Source == "local" ? "PEN" : "WINGET";
    public string Detail => !string.IsNullOrEmpty(Note) ? Note : Source == "local" ? File : Id;

    public string Badge =>
        !string.IsNullOrEmpty(Status) ? Status :
        Missing ? "NOT ON PEN" :
        Installed ? "INSTALLED" : "";
}

// ---------- Installed-state detection ----------

public static class Installed
{
    public static HashSet<string> RegistryNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] keys = [@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"];
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (var k in keys)
            {
                using var root = hive.OpenSubKey(k);
                if (root == null) continue;
                foreach (var sub in root.GetSubKeyNames())
                {
                    using var s = root.OpenSubKey(sub);
                    if (s?.GetValue("DisplayName") is string n) names.Add(n);
                }
            }
        return names;
    }

    /// <summary>Winget IDs currently installed (via winget export, one call).</summary>
    public static async Task<HashSet<string>> WingetIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tmp = Path.Combine(Path.GetTempPath(), "penkit-winget.json");
        try
        {
            await Shell.Run("winget", $"export -o \"{tmp}\" --accept-source-agreements --disable-interactivity", quiet: true);
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(tmp));
            foreach (var src in doc.RootElement.GetProperty("Sources").EnumerateArray())
                foreach (var pkg in src.GetProperty("Packages").EnumerateArray())
                    ids.Add(pkg.GetProperty("PackageIdentifier").GetString() ?? "");
        }
        catch (Exception ex) { Log.Write("winget scan failed: " + ex.Message); }
        return ids;
    }

    public static bool WingetAvailable()
    {
        var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        return System.IO.File.Exists(p);
    }
}
