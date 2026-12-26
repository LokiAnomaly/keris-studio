using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace KerisStudio;

/// <summary>A color swatch that opens presets and hue, saturation and brightness sliders.</summary>
public sealed class ColorPicker : StackPanel
{
    private readonly Border _swatch = new() { Width = 72, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
    private readonly Slider _hue = new() { Maximum = 360 }, _sat = new() { Maximum = 100 }, _val = new() { Maximum = 100 };
    private bool _syncing;

    public int Value { get; private set; }

    public ColorPicker(string name)
    {
        var button = new Button { Content = _swatch, Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        var panel = new StackPanel { Width = 240 };
        var presets = new WrapPanel();
        foreach (var rgb in new[] { 0xFF0000, 0xFF8000, 0xFFFF00, 0x31FF00, 0x00FFFF, 0x003DFF, 0xC100FF, 0xFF0080, 0xFFFFFF })
        {
            var preset = new Button { Width = 32, Height = 26, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0),
                Content = new Border { Width = 24, Height = 18, CornerRadius = new CornerRadius(3), Background = Brush(rgb) } };
            preset.Click += (_, _) => { Set(rgb); SyncSliders(); };
            presets.Children.Add(preset);
        }
        panel.Children.Add(presets);
        foreach (var (label, slider) in new[] { ("Color", _hue), ("Strength", _sat), ("Brightness", _val) })
        {
            panel.Children.Add(new TextBlock { Text = label });
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, _) => { if (!_syncing) Set(FromHsv(_hue.Value, _sat.Value / 100, _val.Value / 100)); };
            panel.Children.Add(slider);
        }
        // rainbow strip under the hue slider
        var rainbow = new LinearGradientBrush { EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(ToColor(FromHsv(i * 60, 1, 1)), i / 6.0));
        panel.Children.Insert(3, new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = rainbow });

        var card = new Border { Child = panel, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var popup = new Popup { Child = card, PlacementTarget = button, StaysOpen = false };
        button.Click += (_, _) => { SyncSliders(); popup.IsOpen = true; };
        Children.Add(button);
        Children.Add(popup);
        Set(0);
    }

    public void Set(int rgb)
    {
        Value = rgb;
        _swatch.Background = Brush(rgb);
        ToolTip = $"#{rgb:X6}";
    }

    private void SyncSliders()
    {
        double r = (Value >> 16 & 255) / 255.0, g = (Value >> 8 & 255) / 255.0, b = (Value & 255) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        var h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        _syncing = true;
        _hue.Value = (h * 60 + 360) % 360;
        _sat.Value = max == 0 ? 0 : d / max * 100;
        _val.Value = max * 100;
        _syncing = false;
    }

    private static int FromHsv(double h, double s, double v)
    {
        int Channel(int n)
        {
            var k = (n + h / 60) % 6;
            return (int)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))));
        }
        return Channel(5) << 16 | Channel(3) << 8 | Channel(1);
    }

    private static Color ToColor(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static SolidColorBrush Brush(int rgb) => new(ToColor(rgb));
}
