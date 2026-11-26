using System.Windows;
using System.Windows.Controls;

namespace PenKit.Pages;

/// <summary>Antivirus status, registered products, threat history and scan controls (Microsoft Defender).</summary>
public sealed class AvPage : ContentControl
{
    const string StatusScript = """
        $mp = try { Get-MpComputerStatus -ErrorAction Stop } catch { $null }
        $pref = try { Get-MpPreference -ErrorAction Stop } catch { $null }
        $prod = Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct -ErrorAction SilentlyContinue | ForEach-Object {
          $s = $_.productState; [pscustomobject]@{ name=$_.displayName; enabled=(($s -band 0x1000) -ne 0); updated=(($s -band 0x10) -eq 0) } }
        $threats = try { Get-MpThreatDetection -ErrorAction Stop | Sort-Object InitialDetectionTime -Descending | Select-Object -First 20 | ForEach-Object {
          $t = Get-MpThreat -ThreatID $_.ThreatID -ErrorAction SilentlyContinue
          [pscustomobject]@{ name=if($t){$t.ThreatName}else{"ID $($_.ThreatID)"}; time=$_.InitialDetectionTime.ToString('dd MMM HH:mm'); action=[string]$_.ThreatStatusID; resources=($_.Resources -join '; ') } } } catch { @() }
        [pscustomobject]@{
          defenderPresent = ($mp -ne $null)
          realtime = if($mp){$mp.RealTimeProtectionEnabled}else{$false}
          tamper = if($mp){$mp.IsTamperProtected}else{$false}
          sigAge = if($mp){$mp.AntivirusSignatureAge}else{-1}
          sigVer = if($mp){$mp.AntivirusSignatureVersion}else{''}
          lastQuick = if($mp -and $mp.QuickScanEndTime){$mp.QuickScanEndTime.ToString('dd MMM HH:mm')}else{'never'}
          lastFull = if($mp -and $mp.FullScanEndTime){$mp.FullScanEndTime.ToString('dd MMM HH:mm')}else{'never'}
          pua = if($pref){[int]$pref.PUAProtection}else{-1}
          products = @($prod)
          threats = @($threats)
        } | ConvertTo-Json -Depth 4 -Compress
        """;

    readonly WrapPanel _cards = new();
    readonly StackPanel _products = new();
    readonly StackPanel _threats = new();
    bool _busy;

    public AvPage()
    {
        var root = new DockPanel();
        var head = UI.Header("AV Checker", "Antivirus status, other security products, threat history and scans. Runs Microsoft Defender scans directly.",
            UI.Btn("Update definitions", () => _ = Run("Update-MpSignature", "Updating definitions")),
            UI.Btn("Quick scan", () => _ = Run("Start-MpScan -ScanType QuickScan", "Quick scan")),
            UI.Btn("Full scan", () => _ = Run("Start-MpScan -ScanType FullScan", "Full scan (long)")),
            UI.Btn("Offline scan", () => OfflineScan()),
            UI.Btn("Refresh", () => _ = Load(), primary: true));
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        root.Children.Add(UI.Scroll(UI.Col(
            UI.Label("Protection status"), new Border { Height = 8 }, _cards,
            new Border { Height = 14 }, UI.Label("Security products registered with Windows"), new Border { Height = 8 }, _products,
            new Border { Height = 14 }, UI.Label("Threat history"), new Border { Height = 8 }, _threats)));
        Content = new Border { Padding = new Thickness(28, 22, 16, 10), Child = root };
        _ = Load();
    }

    async Task Run(string script, string what)
    {
        if (_busy) { MessageBox.Show("A scan or update is already running.", "PenKit"); return; }
        _busy = true;
        try { Log.Write($"=== AV: {what}"); await Shell.PowerShellLogged(script + "; 'done'"); }
        finally { _busy = false; }
        await Load();
    }

    static void OfflineScan()
    {
        if (MessageBox.Show("A Defender Offline scan RESTARTS the PC now and scans before Windows loads (about 15 minutes). Save your work first. Continue?", "PenKit", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            _ = Shell.PowerShellLogged("Start-MpWDOScan");
    }

    async Task Load()
    {
        _cards.Children.Clear(); _products.Children.Clear(); _threats.Children.Clear();
        _cards.Children.Add(UI.Card(UI.T("Reading Defender status…", 12, UI.Dim, mono: true), 300));
        var j = await Shell.PowerShellJson(StatusScript);
        _cards.Children.Clear();
        if (j is not { } h) { _cards.Children.Add(UI.Card(UI.T("Could not read AV status (see console).", 12, UI.Bad), 400)); return; }

        if (h.Str("defenderPresent") == "True")
        {
            bool rt = h.Str("realtime") == "True", tp = h.Str("tamper") == "True";
            int.TryParse(h.Str("sigAge"), out var age);
            int.TryParse(h.Str("pua"), out var pua);
            Stat("Real-time protection", rt ? "ON" : "OFF", rt ? UI.Ok : UI.Bad);
            Stat("Tamper protection", tp ? "ON" : "OFF", tp ? UI.Ok : UI.Warn);
            Stat("Definitions", age < 0 ? "?" : $"{age} day(s) old", age <= 1 ? UI.Ok : age <= 3 ? UI.Warn : UI.Bad);
            Stat("PUA blocking", pua == 1 ? "ON" : pua < 0 ? "?" : "OFF", pua == 1 ? UI.Ok : UI.Warn);
            Stat("Last quick scan", h.Str("lastQuick"), h.Str("lastQuick") == "never" ? UI.Warn : UI.Ok);
            Stat("Last full scan", h.Str("lastFull"), UI.Info);
        }
        else _cards.Children.Add(UI.Card(UI.T("Microsoft Defender isn't the active AV here (a third-party product may be in charge). See the products below.", 12, UI.Warn, wrap: true), 420));

        if (h.TryGetProperty("products", out var prods) && prods.GetArrayLength() > 0)
            foreach (var p in prods.EnumerateArray())
            {
                var en = p.Str("enabled") == "True"; var up = p.Str("updated") == "True";
                _products.Children.Add(UI.Card(UI.Col(UI.T(p.Str("name"), 13.5, bold: true),
                    UI.Row(UI.Badge(en ? "ENABLED" : "DISABLED", en ? UI.Ok : UI.Bad), UI.Badge(up ? "UP TO DATE" : "OUT OF DATE", up ? UI.Ok : UI.Warn))), 320));
            }
        else _products.Children.Add(UI.T("No products registered.", 12, UI.Dim));

        if (h.TryGetProperty("threats", out var th) && th.GetArrayLength() > 0)
            foreach (var t in th.EnumerateArray())
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(UI.T(t.Str("time"), 11.5, UI.B("TextDim"), mono: true));
                var mid = UI.Col(UI.T(t.Str("name"), 12.5, UI.Warn, bold: true), UI.T(t.Str("resources"), 11, UI.B("TextDim"), wrap: true));
                Grid.SetColumn(mid, 1); g.Children.Add(mid);
                _threats.Children.Add(g);
            }
        else _threats.Children.Add(UI.T("No threats recorded. Clean.", 12, UI.Ok));
    }

    void Stat(string label, string value, System.Windows.Media.Brush color) =>
        _cards.Children.Add(UI.Card(UI.Col(UI.Label(label), UI.T(value, 18, color, mono: true, bold: true)), 215));
}
