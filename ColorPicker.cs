using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KerisStudio;

/// <summary>A color swatch that opens presets, a saturation/brightness square, a hue bar and a hex box.</summary>
public sealed class ColorPicker : StackPanel
{
    private const double W = 260, SquareH = 160, BarH = 16, Thumb = 16;

    private readonly Border _swatch = new() { Width = 72, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
    private readonly Border _preview = new() { Width = 40, Height = 32, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
    private readonly Border _hueFill = new() { CornerRadius = new CornerRadius(6) };
    private readonly Ellipse _squareThumb = NewThumb(), _hueThumb = NewThumb();
    private readonly TextBox _hex = new() { Width = 100, Height = 32, MinHeight = 32, MaxLength = 7, VerticalContentAlignment = VerticalAlignment.Center };
    private double _h, _s, _v; // kept here so the hue survives black and white
    private bool _syncing;

    public int Value { get; private set; }

    public ColorPicker(string name)
    {
        var button = new Button { Content = _swatch, Padding = new Thickness(6) };
        AutomationProperties.SetName(button, name);

        var presets = new WrapPanel { Width = W };
        foreach (var rgb in new[] { 0xFF0000, 0xFF8000, 0xFFFF00, 0x31FF00, 0x00FFFF, 0x003DFF, 0xC100FF, 0xFF0080, 0xFFFFFF })
        {
            var preset = new Button { Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0), CornerRadius = new CornerRadius(12),
                Content = new Ellipse { Width = 20, Height = 20, Fill = Brush(rgb) } };
            AutomationProperties.SetName(preset, $"#{rgb:X6}");
            preset.Click += (_, _) => { Set(rgb); Show(); };
            presets.Children.Add(preset);
        }

        var square = Area("Saturation and brightness", SquareH, _squareThumb,
            [_hueFill,
             Layer(Gradient(false, Colors.White, Color.FromArgb(0, 255, 255, 255))),
             Layer(Gradient(true, Color.FromArgb(0, 0, 0, 0), Colors.Black))],
            (x, y) => { _s = x; _v = 1 - y; },
            (dx, dy) => { _s = Clamp(_s + dx); _v = Clamp(_v - dy); });

        var rainbow = Enumerable.Range(0, 7).Select(i => ToColor(FromHsv(i * 60, 1, 1))).ToArray();
        var hue = Area("Hue", BarH, _hueThumb, [Layer(Gradient(false, rainbow))],
            (x, _) => _h = x * 360,
            (dx, dy) => _h = Math.Clamp(_h + (dx + dy) * 360, 0, 360));

        _hex.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || _syncing) return;
            var text = (_hex.Text ?? "").TrimStart('#');
            if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return;
            Set(rgb);
            Show(keepText: true);
        };
        AutomationProperties.SetName(_hex, "Hex color");

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bottom.Children.Add(_preview);
        bottom.Children.Add(_hex);

        var panel = new StackPanel { Width = W, Spacing = 14 };
        panel.Children.AddRange([square, hue, presets, bottom]);

        var flyout = new Flyout { Content = panel };
        flyout.Opening += (_, _) => Show();
        button.Flyout = flyout;
        Children.Add(button);
        Set(0);
    }

    public void Set(int rgb)
    {
        Value = rgb;
        _swatch.Background = _preview.Background = Brush(rgb);
        ToolTip.SetTip(this, $"#{rgb:X6}");

        double r = (rgb >> 16 & 255) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        var h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        if (d > 0) _h = (h * 60 + 360) % 360;
        _s = max == 0 ? 0 : d / max;
        _v = max;
    }

    /// <summary>A change made in the square or the hue bar.</summary>
    private void Pick()
    {
        Value = FromHsv(_h, _s, _v);
        _swatch.Background = _preview.Background = Brush(Value);
        ToolTip.SetTip(this, $"#{Value:X6}");
        Show();
    }

    private void Show(bool keepText = false)
    {
        _hueFill.Background = Brush(FromHsv(_h, 1, 1));
        Canvas.SetLeft(_squareThumb, _s * W - Thumb / 2);
        Canvas.SetTop(_squareThumb, (1 - _v) * SquareH - Thumb / 2);
        Canvas.SetLeft(_hueThumb, _h / 360 * W - Thumb / 2);
        Canvas.SetTop(_hueThumb, (BarH - Thumb) / 2);
        if (keepText) return;
        _syncing = true;
        _hex.Text = $"#{Value:X6}";
        _syncing = false;
    }

    /// <summary>A surface picked with the pointer or the arrow keys. Positions are 0 to 1.</summary>
    private Panel Area(string name, double height, Ellipse thumb, Control[] layers,
        Action<double, double> point, Action<double, double> nudge)
    {
        var area = new Panel { Width = W, Height = height, Focusable = true, Cursor = new Cursor(StandardCursorType.Cross) };
        AutomationProperties.SetName(area, name);
        area.Children.AddRange(layers);
        var canvas = new Canvas();
        canvas.Children.Add(thumb);
        area.Children.Add(canvas);

        void At(PointerEventArgs e)
        {
            var p = e.GetPosition(area);
            point(Clamp(p.X / W), Clamp(p.Y / height));
            Pick();
        }

        area.PointerPressed += (_, e) => { e.Pointer.Capture(area); area.Focus(); At(e); e.Handled = true; };
        area.PointerMoved += (_, e) => { if (ReferenceEquals(e.Pointer.Captured, area)) At(e); };
        area.PointerReleased += (_, e) => e.Pointer.Capture(null);
        area.KeyDown += (_, e) =>
        {
            var (dx, dy) = e.Key switch
            {
                Key.Left => (-0.01, 0.0), Key.Right => (0.01, 0.0),
                Key.Up => (0.0, -0.01), Key.Down => (0.0, 0.01),
                _ => (0.0, 0.0),
            };
            if (dx == 0 && dy == 0) return;
            nudge(dx, dy);
            Pick();
            e.Handled = true;
        };
        return area;
    }

    private static Ellipse NewThumb() => new() { Width = Thumb, Height = Thumb, Stroke = Brushes.White, StrokeThickness = 3 };
    private static Border Layer(IBrush brush) => new() { Background = brush, CornerRadius = new CornerRadius(6) };

    private static LinearGradientBrush Gradient(bool vertical, params Color[] colors)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(vertical ? 0 : 1, vertical ? 1 : 0, RelativeUnit.Relative),
        };
        for (var i = 0; i < colors.Length; i++)
            brush.GradientStops.Add(new GradientStop(colors[i], (double)i / (colors.Length - 1)));
        return brush;
    }

    private static double Clamp(double v) => Math.Clamp(v, 0, 1);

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
