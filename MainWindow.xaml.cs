using System.Windows;
using System.Windows.Controls;

namespace KerisStudio;

public partial class MainWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _gate = new(1, 1); // one conversation with the mouse at a time
    private readonly List<(int Id, Func<int?> Get, Action<int> Set)> _fields = [];
    private int[]? _shown; // the values the controls were filled from

    public MainWindow()
    {
        InitializeComponent();
        BuildEditor();
        _timer.Tick += async (_, _) => { if (_gate.CurrentCount > 0) await RefreshAsync(); };
        Loaded += async (_, _) => await RefreshAsync();
    }

    private void BuildEditor()
    {
        Choice("Sleep after", Mouse.Idle, ("1 minute", 0), ("2 minutes", 1), ("3 minutes", 2), ("5 minutes", 3), ("10 minutes", 4), ("Never", 255));
        Choice("Battery alert", Mouse.Alert, ("Never", 0), ("20%", 10), ("25%", 20), ("50%", 30));
        Choice("Lift-off distance", Mouse.LiftOff, ("Low", 0), ("High", 1));
        Choice("Polling rate", Mouse.Polling, ("125 Hz", 0), ("250 Hz", 1), ("500 Hz", 2), ("1000 Hz", 3));
        Choice("Angle snapping", Mouse.Snapping, ("Off", 0), ("On", 1));
        Number("Angle tuning (-20 to 20)", Mouse.Tuning);
        Choice("Lighting", Mouse.LedMode, ("Static", 0), ("Breathing", 1), ("Color cycle", 2), ("Reactive", 4), ("Battery", 6));
        Number("Brightness (0 to 100)", Mouse.Brightness);
        Color("Lighting color (RRGGBB)", Mouse.LedColor);
        for (var i = 0; i < 4; i++)
        {
            Number($"DPI stage {i + 1}", Mouse.Dpi + i);
            Color($"Stage {i + 1} color", Mouse.DpiColor + i);
        }
    }

    private void Row(string label, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(new TextBlock { Text = label, Width = 200, VerticalAlignment = VerticalAlignment.Center });
        control.Width = 160;
        control.HorizontalAlignment = HorizontalAlignment.Left;
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        row.Children.Add(control);
        Editor.Children.Add(row);
    }

    private void Choice(string label, int id, params (string Name, int Value)[] options)
    {
        var box = new ComboBox { SelectedValuePath = "Tag" };
        foreach (var (name, value) in options) box.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        Row(label, box);
        _fields.Add((id, () => box.SelectedValue as int?, v => box.SelectedValue = v));
    }

    private void Number(string label, int id)
    {
        var box = new TextBox();
        Row(label, box);
        _fields.Add((id, () => int.TryParse(box.Text, out var v) ? v : null, v => box.Text = v.ToString()));
    }

    private void Color(string label, int id)
    {
        var box = new TextBox { MaxLength = 6 };
        Row(label, box);
        _fields.Add((id, () => box.Text.Length == 6 && int.TryParse(box.Text, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null,
            v => box.Text = v.ToString("X6")));
    }

    // An untouched unknown value (empty list choice) counts as unchanged.
    private bool Edited() => _shown != null && _fields.Any(f => f.Get() is { } v ? v != _shown[f.Id] : IsKnown(f.Id, _shown[f.Id]));

    private static bool IsKnown(int id, int value) => !(id == Mouse.LedMode && value is not (0 or 1 or 2 or 4 or 6));

    private void Fill(int[] values)
    {
        _shown = values;
        foreach (var f in _fields) f.Set(values[f.Id]);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        _shown = null; // discard unapplied edits
        await RefreshAsync();
    }

    private void OnAutoRefresh(object sender, RoutedEventArgs e) => _timer.IsEnabled = AutoBox.IsChecked == true;

    private async Task RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var reading = await Task.Run(Mouse.ReadAll);
            Cards.Children.Clear();
            foreach (var (title, lines) in reading.Sections) Cards.Children.Add(Card(title, lines));
            if (!Edited()) Fill(reading.Values);
            Status.Text = $"Read at {DateTime.Now:T}.";
        }
        catch (Exception ex)
        {
            Cards.Children.Clear(); // do not leave old values on screen
            Status.Text = ex.Message;
        }
        finally { _gate.Release(); }
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } shown) return;
        var wanted = (int[])shown.Clone();
        foreach (var f in _fields)
        {
            if (f.Get() is { } v) wanted[f.Id] = v;
            else if (IsKnown(f.Id, shown[f.Id]))
            {
                Result.Text = "One of the boxes is empty or not a valid number or color.";
                return;
            }
        }
        await RunAsync(() => Mouse.Apply(wanted, shown), "Applied and read back. Not saved yet.");
    }

    private async void OnSave(object sender, RoutedEventArgs e) =>
        await RunAsync(Mouse.Save, "Save command accepted.");

    private async Task RunAsync(Action action, string done)
    {
        await _gate.WaitAsync();
        try
        {
            await Task.Run(action);
            Result.Text = done;
            _shown = null;
        }
        catch (Exception ex) { Result.Text = ex.Message; }
        finally { _gate.Release(); }
        await RefreshAsync();
    }

    private static Border Card(string title, string[] lines)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var line in lines) panel.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
        var card = new Border
        {
            Child = panel, Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }
}
