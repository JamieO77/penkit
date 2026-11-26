using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PenKit;

/// <summary>Small builders so pages stay readable without heaps of XAML.</summary>
public static class UI
{
    public static Brush B(string key) => (Brush)Application.Current.Resources[key];
    public static Brush Hex(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    public static FontFamily Mono => (FontFamily)Application.Current.Resources["Mono"];

    public static readonly Brush Ok = Hex("#4ADE9E"), Warn = Hex("#F5C073"), Bad = Hex("#F58196"), Info = Hex("#7BC2FD"), Dim = Hex("#8B939C");

    /// <summary>Mix a colour toward white; used so small coloured text stays legible on charcoal.</summary>
    public static Brush Lighten(Brush b, double amt = 0.4)
    {
        if (b is not SolidColorBrush s) return b;
        var c = s.Color;
        byte M(byte v) => (byte)(v + (255 - v) * amt);
        var r = new SolidColorBrush(Color.FromRgb(M(c.R), M(c.G), M(c.B))); r.Freeze(); return r;
    }

    static Brush Tint(Brush b, byte alpha)
    {
        var c = ((SolidColorBrush)b).Color;
        var r = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); r.Freeze(); return r;
    }

    public static TextBlock T(string text, double size = 13, Brush? fg = null, bool mono = false, bool bold = false, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = fg ?? B("Text"),
        FontFamily = mono ? Mono : (FontFamily)Application.Current.Resources["Sans"],
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Label(string text) => T(text.ToUpperInvariant(), 11, B("TextDim"), mono: true);

    public static Border Card(UIElement child, double? width = null, Brush? accent = null)
    {
        var b = new Border { Style = (Style)Application.Current.Resources["Card"], Child = child };
        if (width is { } w) { b.Width = w; b.HorizontalAlignment = HorizontalAlignment.Left; }
        if (accent != null) { b.BorderBrush = accent; b.BorderThickness = new Thickness(1, 1, 1, 1); }
        return b;
    }

    public static Border Badge(string text, Brush color) => new()
    {
        Background = Tint(color, 28),
        BorderBrush = Tint(color, 110), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
        Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = T(text, 10.5, Lighten(color, 0.55), mono: true, bold: true),
    };

    public static Button Btn(string text, Action onClick, bool primary = false, string? tip = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), ToolTip = tip };
        if (primary) b.Style = (Style)Application.Current.Resources["Primary"];
        b.Click += (_, _) => onClick();
        return b;
    }

    public static StackPanel Row(params UIElement[] kids)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var k in kids) s.Children.Add(k);
        return s;
    }

    public static StackPanel Col(params UIElement[] kids)
    {
        var s = new StackPanel();
        foreach (var k in kids) s.Children.Add(k);
        return s;
    }

    /// <summary>Standard page header: title, subtitle and a right-hand toolbar.</summary>
    public static Grid Header(string title, string sub, params UIElement[] tools)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Col(T(title, 22, bold: true), T(sub, 12, B("TextDim"), wrap: true));
        g.Children.Add(left);
        var right = Row(tools); right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1); g.Children.Add(right);
        return g;
    }

    public static ScrollViewer Scroll(UIElement child) => new() { Content = child, Padding = new Thickness(28, 22, 16, 22), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    /// <summary>Key/value readout line used on dashboards.</summary>
    public static Grid KV(string key, string value, Brush? valueColor = null)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(Label(key));
        var v = T(value, 12.5, valueColor, mono: true); Grid.SetColumn(v, 1); g.Children.Add(v);
        return g;
    }

    public static Brush StatusBrush(string s) => s.ToUpperInvariant() switch
    {
        "PASS" or "OK" or "APPLIED" or "INSTALLED" or "DONE" => Ok,
        "WARN" or "PARTIAL" or "UPDATE" => Warn,
        "FAIL" or "ERROR" or "NOT ON PEN" => Bad,
        _ => Info,
    };

    public static void RunUi(Action a) => Application.Current.Dispatcher.Invoke(a);

    /// <summary>A lazy tab strip: pages build on first view. Returns the whole control.</summary>
    public static FrameworkElement Tabs(params (string Name, Func<UIElement> Build)[] tabs)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var host = new ContentControl();
        var cache = new Dictionary<string, UIElement>();
        var buttons = new List<(ToggleButton Btn, string Key)>();
        void Go(string key, Func<UIElement> build)
        {
            if (!cache.TryGetValue(key, out var ui)) cache[key] = ui = build();
            host.Content = ui;
            foreach (var (b, k) in buttons) b.IsChecked = k == key;
        }
        foreach (var (name, build) in tabs)
        {
            var tb = new ToggleButton { Content = name, Style = (Style)Application.Current.Resources["Tab"] };
            tb.Checked += (_, _) => Go(name, build);
            tb.Click += (_, _) => Go(name, build);
            buttons.Add((tb, name));
            strip.Children.Add(tb);
        }
        var root = new DockPanel();
        DockPanel.SetDock(strip, Dock.Top);
        root.Children.Add(strip);
        root.Children.Add(host);
        if (tabs.Length > 0) Go(tabs[0].Name, tabs[0].Build);
        buttons[0].Btn.IsChecked = true;
        return root;
    }
}
