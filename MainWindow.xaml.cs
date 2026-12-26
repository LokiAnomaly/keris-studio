using System.Windows;
using System.Windows.Controls;

namespace KerisStudio;

public partial class MainWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _gate = new(1, 1); // one conversation with the mouse at a time
    private readonly List<(int Id, Func<int?> Get, Action<int> Set)> _fields = [];
    private ComboBox? _effect;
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
        foreach (var page in new[] { Performance, DpiPage, Lighting, Power }) page.Margin = new Thickness(0, 4, 12, 0);
        Steps(Power, "Sleep after", Mouse.Idle, ("1 minute", 0), ("2 minutes", 1), ("3 minutes", 2), ("5 minutes", 3), ("10 minutes", 4), ("Never", 255));
        Steps(Power, "Battery alert", Mouse.Alert, ("Never", 0), ("20%", 10), ("25%", 20), ("50%", 30));
        Steps(Performance, "Polling rate", Mouse.Polling, ("125 Hz", 0), ("250 Hz", 1), ("500 Hz", 2), ("1000 Hz", 3));
        Choice(Performance, "Lift-off distance", Mouse.LiftOff, ("Low", 0), ("High", 1));
        Choice(Performance, "Angle snapping", Mouse.Snapping, ("Off", 0), ("On", 1));
        Dots(Performance, "Angle tuning", Mouse.Tuning, -20, -10, -5, 0, 5, 10, 20);
        Choice(Lighting, "Effect", Mouse.LedMode, ("Static", 0), ("Breathing", 1), ("Color cycle", 2), ("Reactive", 4), ("Battery", 6));
        Range(Lighting, "Brightness", Mouse.Brightness, 0, 100, 1);
        var colorRow = AddColor(Lighting, "Lighting color", Mouse.LedColor);
        // color cycle (2) and battery (6) pick their own colors
        var effect = (ComboBox)_effect!;
        effect.SelectionChanged += (_, _) =>
            colorRow.Visibility = effect.SelectedValue is 2 or 6 ? Visibility.Collapsed : Visibility.Visible;
        for (var i = 0; i < 4; i++)
        {
            Range(DpiPage, $"DPI stage {i + 1}", Mouse.Dpi + i, 100, 36000, 50);
            AddColor(DpiPage, $"Stage {i + 1} color", Mouse.DpiColor + i);
        }
    }

    private static DockPanel Row(Panel page, string label, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        row.Children.Add(control);
        page.Children.Add(row);
        return row;
    }

    private void Choice(Panel page, string label, int id, params (string Name, int Value)[] options)
    {
        var box = new ComboBox { SelectedValuePath = "Tag", Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (name, value) in options) box.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        var last = 0; // kept when the mouse reports something not in the list
        Row(page, label, box);
        if (id == Mouse.LedMode) _effect = box;
        _fields.Add((id, () => box.SelectedValue as int? ?? last, v => { last = v; box.SelectedValue = v; }));
    }

    private void Steps(Panel page, string label, int id, params (string Name, int Value)[] options)
    {
        var current = options[0].Value;
        var text = new TextBlock { Width = 90, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Text = options[0].Name };
        var slider = new Slider { Maximum = options.Length - 1, TickFrequency = 1, IsSnapToTickEnabled = true,
            TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight, LargeChange = 1 };
        slider.ValueChanged += (_, _) => { var o = options[(int)slider.Value]; current = o.Value; text.Text = o.Name; };
        var panel = new DockPanel();
        DockPanel.SetDock(text, Dock.Right);
        panel.Children.Add(text);
        panel.Children.Add(slider);
        Row(page, label, panel);
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        _fields.Add((id, () => current, v =>
        {
            var index = Array.FindIndex(options, o => o.Value == v);
            if (index >= 0) { slider.Value = index; text.Text = options[index].Name; }
            else text.Text = $"Unknown ({v})";
            current = v;
        }));
    }

    private void Range(Panel page, string label, int id, int min, int max, int step)
    {
        var box = new TextBox { Width = 80, Margin = new Thickness(12, 0, 0, 0) };
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 10, VerticalAlignment = VerticalAlignment.Center };
        var syncing = false;
        slider.ValueChanged += (_, _) => { if (!syncing) box.Text = ((int)Math.Round(slider.Value)).ToString(); };
        box.TextChanged += (_, _) =>
        {
            if (!int.TryParse(box.Text, out var v) || v < min || v > max) return;
            syncing = true;
            slider.Value = v;
            syncing = false;
        };
        var panel = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        panel.Children.Add(box);
        panel.Children.Add(slider);
        Row(page, label, panel);
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        _fields.Add((id, () => int.TryParse(box.Text, out var v) ? v : null, v => box.Text = v.ToString()));
    }

    private DockPanel AddColor(Panel page, string label, int id)
    {
        var picker = new ColorPicker(label);
        var row = Row(page, label, picker);
        _fields.Add((id, () => picker.Value, picker.Set));
        return row;
    }

    /// <summary>Fixed points on a line, like Armoury Crate's angle tuning.</summary>
    private void Dots(Panel page, string label, int id, params int[] values)
    {
        const int cell = 48;
        var current = 0;
        var area = new Grid { Width = cell * values.Length, HorizontalAlignment = HorizontalAlignment.Left };
        var line = new System.Windows.Shapes.Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(cell / 2, 15, cell / 2, 0) };
        line.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextFillColorSecondaryBrush");
        area.Children.Add(line);
        var points = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var buttons = new List<RadioButton>();
        foreach (var value in values)
        {
            var dot = new RadioButton { GroupName = label, MinWidth = 0, Width = 20, Height = 32, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(dot, $"{label} {value}");
            dot.Checked += (_, _) => current = value;
            buttons.Add(dot);
            var column = new StackPanel();
            column.Children.Add(dot);
            column.Children.Add(new TextBlock { Text = value.ToString(), HorizontalAlignment = HorizontalAlignment.Center });
            points.Children.Add(column);
        }
        area.Children.Add(points);
        Row(page, label, area);
        _fields.Add((id, () => current, v =>
        {
            current = v; // a value between the points stays as it is, with no dot selected
            for (var i = 0; i < values.Length; i++) buttons[i].IsChecked = values[i] == v;
        }));
    }

    private bool Edited() => _shown != null && _fields.Any(f => f.Get() != _shown[f.Id]);

    private void OnTab(object sender, SelectionChangedEventArgs e)
    {
        if (Host == null) return; // raised while XAML is still loading
        for (var i = 0; i < Host.Children.Count; i++)
            Host.Children[i].Visibility = i == Tabs.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
    }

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
            if (f.Get() is not { } v)
            {
                Result.Text = "One of the number boxes is empty or not a number.";
                return;
            }
            wanted[f.Id] = v;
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
