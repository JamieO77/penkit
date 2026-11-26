using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PenKit.Pages;

/// <summary>
/// On-demand local LLM. Uses Ollama if it's installed/running; otherwise a portable llama.cpp
/// server placed in llm\ on the pen. Models are downloaded on demand (several GB each).
/// </summary>
public sealed class LlmPage : ContentControl
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    const string Ollama = "http://127.0.0.1:11434";

    readonly ComboBox _model = new();
    readonly TextBox _prompt = new();
    readonly TextBox _out = new();
    readonly TextBlock _status = UI.T("", 11.5, UI.B("TextDim"), mono: true);
    readonly TextBox _pull = new();
    bool _busy;

    public LlmPage()
    {
        Style(_model); _model.Width = 280;
        _out.Background = UI.Hex("#0B0C0E"); _out.Foreground = UI.Hex("#C8CDD3"); _out.BorderBrush = UI.B("Line"); _out.BorderThickness = new Thickness(1);
        _out.IsReadOnly = true; _out.FontFamily = (System.Windows.Media.FontFamily)Application.Current.Resources["Sans"]; _out.FontSize = 13;
        _out.Padding = new Thickness(12); _out.TextWrapping = TextWrapping.Wrap; _out.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        StyleBox(_prompt); _prompt.AcceptsReturn = true; _prompt.TextWrapping = TextWrapping.Wrap; _prompt.Height = 70;
        _prompt.KeyDown += (_, e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; _ = Send(); } };
        StyleBox(_pull); _pull.Width = 220; _pull.ToolTip = "e.g. llama3.2  ·  qwen2.5:3b  ·  phi3.5";

        var root = new DockPanel();
        var head = UI.Header("Portable LLM", "Run a local model on demand. It only runs when you press Send — nothing loads automatically. No internet needed once a model is downloaded; uses your GPU if it can, else CPU.",
            UI.Btn("Refresh", () => _ = Load(), primary: true));
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(UI.Col(UI.Label("Model"), new Border { Height = 4 }, _model).M(0, 0, 16, 8));
        bar.Children.Add(UI.Col(UI.Label("Pull any model"), new Border { Height = 4 }, UI.Row(_pull, UI.Btn("Download", () => _ = Pull()).M(8, 0, 0, 0))).M(0, 0, 16, 8));
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        // One-click small models — download on demand, run only when you press Send.
        var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        quick.Children.Add(UI.Label("quick get:  "));
        foreach (var (label, id) in new[] { ("Llama 3.2 1B (~1.3 GB)", "llama3.2:1b"), ("Qwen2.5 3B (~2 GB)", "qwen2.5:3b"), ("Phi-3.5 (~2.2 GB)", "phi3.5"), ("Gemma2 2B (~1.6 GB)", "gemma2:2b"), ("Dolphin-Llama3 8B (~4.7 GB)", "dolphin-llama3") })
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, Padding = new Thickness(9, 4, 9, 4) };
            b.Click += (_, _) => { _pull.Text = id; _ = Pull(); };
            quick.Children.Add(b);
        }
        DockPanel.SetDock(quick, Dock.Top); root.Children.Add(quick);

        DockPanel.SetDock(_status, Dock.Top); _status.Margin = new Thickness(0, 2, 0, 10); root.Children.Add(_status);

        var inputRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var send = UI.Btn("Send  (Ctrl+Enter)", () => _ = Send(), primary: true);
        var clear = UI.Btn("Clear", () => _out.Clear());
        var btns = UI.Row(send, clear); DockPanel.SetDock(btns, Dock.Right); btns.Margin = new Thickness(8, 0, 0, 0); btns.VerticalAlignment = VerticalAlignment.Center;
        inputRow.Children.Add(btns); inputRow.Children.Add(_prompt);
        DockPanel.SetDock(inputRow, Dock.Bottom); root.Children.Add(inputRow);

        root.Children.Add(_out);
        Content = new Border { Padding = new Thickness(28, 22, 28, 16), Child = root };
        _ = Load();
    }

    async Task Load()
    {
        _model.Items.Clear();
        _status.Text = "Looking for a local model engine…";
        try
        {
            var r = await Http.GetStringAsync($"{Ollama}/api/tags");
            using var doc = JsonDocument.Parse(r);
            var models = doc.RootElement.GetProperty("models").EnumerateArray().Select(m => m.GetProperty("name").GetString()).Where(s => s != null).ToList();
            foreach (var m in models) _model.Items.Add(m);
            if (_model.Items.Count > 0) { _model.SelectedIndex = 0; _status.Text = $"Ollama running · {_model.Items.Count} model(s) installed. GPU used automatically if available."; }
            else _status.Text = "Ollama is running but no models yet. Pull one above (e.g. llama3.2 ≈ 2 GB, qwen2.5:3b ≈ 2 GB).";
        }
        catch
        {
            var hasOllama = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"))
                || Installed.WingetAvailable();
            _status.Text = hasOllama
                ? "Ollama is installed but not responding. Press Start Ollama."
                : "No local LLM engine found. Install Ollama from the App Installer, or drop a portable llama.cpp server in the pen's llm\\ folder.";
            _model.Items.Add(hasOllama ? "(start Ollama)" : "(no engine)");
            _model.SelectedIndex = 0;
            if (hasOllama)
            {
                UI.RunUi(() => { });
            }
        }
    }

    async Task Pull()
    {
        var name = _pull.Text.Trim();
        if (name.Length == 0 || _busy) return;
        _busy = true;
        _out.AppendText($"Downloading model '{name}' — this can be several GB…\r\n");
        try
        {
            // Ensure Ollama is up
            await EnsureOllama();
            var req = new HttpRequestMessage(HttpMethod.Post, $"{Ollama}/api/pull") { Content = new StringContent(JsonSerializer.Serialize(new { name, stream = true }), Encoding.UTF8, "application/json") };
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            using var s = await resp.Content.ReadAsStreamAsync();
            using var rdr = new StreamReader(s);
            string? line; string last = ""; string? err = null;
            while ((line = await rdr.ReadLineAsync()) != null)
            {
                if (line.Length == 0) continue;
                try
                {
                    var el = JsonDocument.Parse(line).RootElement;
                    if (el.TryGetProperty("error", out var e)) { err = e.GetString(); break; }
                    if (el.TryGetProperty("status", out var st) && st.GetString() is { } sv && sv != last) { UI.RunUi(() => _status.Text = "pull: " + sv); last = sv; }
                }
                catch { }
            }
            if (err != null) { _out.AppendText($"Pull failed: {err}\r\n"); _status.Text = "pull failed"; }
            else { _out.AppendText($"Model '{name}' ready.\r\n"); await Load(); }
        }
        catch (Exception ex) { _out.AppendText("Pull failed: " + ex.Message + "\r\n"); }
        finally { _busy = false; }
    }

    async Task Send()
    {
        var prompt = _prompt.Text.Trim();
        var model = _model.SelectedItem as string ?? "";
        if (prompt.Length == 0 || _busy) return;
        if (model.StartsWith("(")) { await EnsureOllama(); await Load(); return; }
        _busy = true;
        _prompt.Text = "";
        _out.AppendText($"\r\n▶ You: {prompt}\r\n\r\n");
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{Ollama}/api/generate")
            { Content = new StringContent(JsonSerializer.Serialize(new { model, prompt, stream = true }), Encoding.UTF8, "application/json") };
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            using var s = await resp.Content.ReadAsStreamAsync();
            using var rdr = new StreamReader(s);
            string? line;
            while ((line = await rdr.ReadLineAsync()) != null)
            {
                if (line.Length == 0) continue;
                try
                {
                    var el = JsonDocument.Parse(line).RootElement;
                    if (el.TryGetProperty("error", out var e)) { UI.RunUi(() => _out.AppendText($"[model error: {e.GetString()}]\r\n")); break; }
                    if (el.TryGetProperty("response", out var rp) && rp.GetString() is { } tok) UI.RunUi(() => { _out.AppendText(tok); _out.ScrollToEnd(); });
                }
                catch { }
            }
            _out.AppendText("\r\n");
        }
        catch (Exception ex) { _out.AppendText("\r\nError: " + ex.Message + "\r\n(If Ollama isn't running, press Refresh.)\r\n"); }
        finally { _busy = false; }
    }

    static async Task EnsureOllama()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");
        if (!File.Exists(exe)) return;
        if (Process.GetProcessesByName("ollama").Length == 0)
        {
            try { Process.Start(new ProcessStartInfo(exe, "serve") { UseShellExecute = false, CreateNoWindow = true }); Log.Write("Started Ollama"); await Task.Delay(2500); } catch { }
        }
    }

    static void Style(ComboBox c) { c.Background = UI.B("Panel2"); c.Foreground = UI.B("Text"); c.BorderBrush = UI.B("Line"); c.FontFamily = UI.Mono; c.FontSize = 12; c.Padding = new Thickness(8, 5, 8, 5); c.VerticalContentAlignment = VerticalAlignment.Center; }
    static void StyleBox(TextBox t) { t.Background = UI.B("Panel2"); t.Foreground = UI.B("Text"); t.BorderBrush = UI.B("Line"); t.CaretBrush = UI.B("Accent"); t.FontFamily = UI.Mono; t.FontSize = 13; t.Padding = new Thickness(8, 6, 8, 6); }
}
