using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KerisStudio;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _gate = new(1, 1); // one conversation with the mouse at a time
    private readonly List<(int Id, Func<int?> Get, Action<int> Set)> _fields = [];
    private ComboBox? _effect;
    private Slider? _polling;
    private int[]? _shown; // the values the controls were filled from
    private int _profile = -1; // the active onboard profile at the last read
    private readonly ObservableCollection<string> _log = [];
    private string? _readError; // the last failed read, so auto-refresh logs it once

    public MainWindow()
    {
        InitializeComponent();
        BuildEditor();
        LogList.ItemsSource = _log;
        ProfileBox.ItemsSource = Enumerable.Range(1, 5).Select(n => $"Profile {n}").ToArray();
        VersionText.Text = $"Keris Studio {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        Nav.SelectedIndex = 0;
        _timer.Tick += async (_, _) => { if (_gate.CurrentCount > 0) await RefreshAsync(auto: true); };
        Loaded += OnLoaded;
        Activated += (_, _) => Classes.Set("inactive", false);
        Deactivated += (_, _) => Classes.Set("inactive", true);
        Closed += (_, _) => _timer.Stop();
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        await RefreshAsync();
        if (!Program.SmokeTest) return;

        // Lay out every page once, so a broken control fails the build check.
        Licenses.IsExpanded = true;
        for (var i = 0; i < Nav.ItemCount; i++)
        {
            Nav.SelectedIndex = i;
            UpdateLayout();
        }
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown(0);
    }

    private void BuildEditor()
    {
        Steps(Group(Power), "Sleep after", Mouse.Idle, ("1 minute", 0), ("2 minutes", 1), ("3 minutes", 2), ("5 minutes", 3), ("10 minutes", 4), ("Never", 255));
        Steps(Group(Power), "Battery alert", Mouse.Alert, ("Never", 0), ("20%", 10), ("25%", 20), ("50%", 30));
        _polling = Steps(Group(Performance), "Polling rate", Mouse.Polling, ("125 Hz", 0), ("250 Hz", 1), ("500 Hz", 2), ("1000 Hz", 3),
            ("2000 Hz", 4), ("4000 Hz", 5), ("8000 Hz", 6));
        _polling.Maximum = 3; // higher with a Polling Booster
        Steps(Group(Performance), "Debounce", Mouse.Debounce, ("12 ms", 2), ("16 ms", 3), ("20 ms", 4), ("24 ms", 5), ("28 ms", 6), ("32 ms", 7));
        Choice(Group(Performance), "Lift-off distance", Mouse.LiftOff, ("Low", 0), ("High", 1));
        Choice(Group(Performance), "Angle snapping", Mouse.Snapping, ("Off", 0), ("On", 1));
        Dots(Group(Performance), "Angle tuning", Mouse.Tuning, -20, -10, -5, 0, 5, 10, 20);
        Choice(Group(Lighting), "Effect", Mouse.LedMode, ("Static", 0), ("Breathing", 1), ("Color cycle", 2), ("Reactive", 4), ("Battery", 6));
        Range(Group(Lighting), "Brightness", Mouse.Brightness, 0, 100, 1);
        var colorGroup = Group(Lighting);
        AddColor(colorGroup, "Lighting color", Mouse.LedColor);
        var colorCard = (Control)colorGroup.Parent!;
        var effect = _effect!;
        // list items 2 (color cycle) and 4 (battery) pick their own colors
        effect.SelectionChanged += (_, _) => colorCard.IsVisible = effect.SelectedIndex is not (2 or 4);
        for (var i = 0; i < 4; i++)
        {
            var stage = Group(DpiPage, $"Stage {i + 1}");
            Range(stage, "DPI", Mouse.Dpi + i, 100, 36000, 50);
            AddColor(stage, "Color", Mouse.DpiColor + i);
        }
    }

    /// <summary>A new card on the page; rows go into the returned panel.</summary>
    private static StackPanel Group(Panel page, string? title = null)
    {
        var panel = new StackPanel { Spacing = 8 };
        if (title != null) panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        var card = new Border { Child = panel };
        card.Classes.Add("card");
        page.Children.Add(card);
        return panel;
    }

    private static void Row(Panel group, string label, Control control)
    {
        var row = new DockPanel { MinHeight = 36 };
        row.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(control, label);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(control);
        group.Children.Add(row);
    }

    private void Choice(Panel page, string label, int id, params (string Name, int Value)[] options)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Name).ToArray(), Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
        var last = 0; // kept when the mouse reports something not in the list
        Row(page, label, box);
        if (id == Mouse.LedMode) _effect = box;
        _fields.Add((id, () => box.SelectedIndex >= 0 ? options[box.SelectedIndex].Value : last,
            v => { last = v; box.SelectedIndex = Array.FindIndex(options, o => o.Value == v); }));
    }

    private Slider Steps(Panel page, string label, int id, params (string Name, int Value)[] options)
    {
        var current = options[0].Value;
        var text = new TextBlock { Width = 90, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Text = options[0].Name };
        var slider = new Slider { Maximum = options.Length - 1, TickFrequency = 1, IsSnapToTickEnabled = true,
            TickPlacement = TickPlacement.BottomRight, LargeChange = 1 };
        slider.ValueChanged += (_, _) => { var o = options[(int)slider.Value]; current = o.Value; text.Text = o.Name; };
        var panel = new DockPanel();
        DockPanel.SetDock(text, Dock.Right);
        panel.Children.Add(text);
        panel.Children.Add(slider);
        Row(page, label, panel);
        AutomationProperties.SetName(slider, label);
        _fields.Add((id, () => current, v =>
        {
            var index = Array.FindIndex(options, o => o.Value == v);
            if (index >= 0 && index <= slider.Maximum) { slider.Value = index; text.Text = options[index].Name; }
            else text.Text = $"Unknown ({v})";
            current = v;
        }));
        return slider;
    }

    private void Range(Panel page, string label, int id, int min, int max, int step)
    {
        var box = new TextBox { Width = 72, Height = 32, MinHeight = 32, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 10, VerticalAlignment = VerticalAlignment.Center };
        var syncing = false;
        slider.ValueChanged += (_, _) => { if (!syncing) box.Text = ((int)Math.Round(slider.Value)).ToString(); };
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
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
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetName(slider, label);
        _fields.Add((id, () => int.TryParse(box.Text, out var v) ? v : null, v => box.Text = v.ToString()));
    }

    private void AddColor(Panel group, string label, int id)
    {
        var picker = new ColorPicker(label) { HorizontalAlignment = HorizontalAlignment.Left };
        Row(group, label, picker);
        _fields.Add((id, () => picker.Value, picker.Set));
    }

    /// <summary>Fixed points on a line, like Armoury Crate's angle tuning.</summary>
    private void Dots(Panel page, string label, int id, params int[] values)
    {
        const int cell = 48;
        var current = 0;
        var area = new Grid { Width = cell * values.Length, HorizontalAlignment = HorizontalAlignment.Left };
        var line = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(cell / 2, 15, cell / 2, 0) };
        line.Classes.Add("track");
        area.Children.Add(line);
        var points = new UniformGrid { Rows = 1 };
        var buttons = new List<RadioButton>();
        foreach (var value in values)
        {
            var dot = new RadioButton { GroupName = label, MinWidth = 0, Width = 20, Height = 32, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(dot, $"{label} {value}");
            dot.IsCheckedChanged += (_, _) => { if (dot.IsChecked == true) current = value; };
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

    private void OnNavigate(object? sender, SelectionChangedEventArgs e)
    {
        var selected = Nav.SelectedIndex;
        if (selected < 0) return;
        Control[] pages = [OverviewPage, PerformancePage, DpiScroll, LightingPage, PowerPage, LogsPage, AboutPage];
        for (var i = 0; i < pages.Length; i++) pages[i].IsVisible = i == selected;
        PageTitle.Text = AutomationProperties.GetName((Control)Nav.SelectedItem!);

        var about = pages[selected] == AboutPage;
        Footer.IsVisible = RefreshButton.IsVisible = !about && pages[selected] != LogsPage;
        if (about && LicenseText.ItemsSource == null)
            LicenseText.ItemsSource = $"{ReadText("LICENSE")}\n\n{ReadText("THIRD-PARTY-LICENSES.txt")}"
                .ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
    }

    private static string ReadText(string name)
    {
        using var reader = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private void OnOpenProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "https://github.com/LokiAnomaly/keris-studio") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LinkError.Text = ex.Message;
            LinkError.IsVisible = true;
        }
    }

    private void Log(string message)
    {
        _log.Insert(0, $"{DateTime.Now:HH:mm:ss}  {message}");
        while (_log.Count > 200) _log.RemoveAt(_log.Count - 1);
    }

    /// <summary>Logs a failure and says so next to the buttons, so it is not missed.</summary>
    private void Fail(string message)
    {
        Log(message);
        Problem.IsVisible = true;
    }

    private void OnClearLog(object? sender, RoutedEventArgs e) => _log.Clear();

    private async void OnCopyDiagnostics(object? sender, RoutedEventArgs e)
    {
        await _gate.WaitAsync();
        try
        {
            var report = await Task.Run(Mouse.Diagnostics);
            report += "Log:\n" + string.Join('\n', _log);
            var clipboard = GetTopLevel(this)?.Clipboard ?? throw new InvalidOperationException("No clipboard.");
            await clipboard.SetTextAsync(report);
            Log("Diagnostics copied. Read them through before posting.");
        }
        catch (Exception ex) { Log($"Could not copy diagnostics: {ex.Message}"); }
        finally { _gate.Release(); }
    }

    private void Fill(int[] values)
    {
        _shown = values;
        foreach (var f in _fields) f.Set(values[f.Id]);
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e)
    {
        _shown = null; // discard unapplied edits
        Problem.IsVisible = false;
        await RefreshAsync();
    }

    private void OnAutoRefresh(object? sender, RoutedEventArgs e) => _timer.IsEnabled = AutoBox.IsChecked == true;

    private async Task RefreshAsync(bool auto = false)
    {
        await _gate.WaitAsync();
        try
        {
            var reading = await Task.Run(Mouse.ReadAll);
            Cards.Children.Clear();
            foreach (var (title, lines) in reading.Sections) Cards.Children.Add(Card(title, lines));
            _polling!.Maximum = reading.Booster ? 6 : 3;
            if (!Edited()) Fill(reading.Values);
            // keep a profile the user has picked but not switched to yet
            if (ProfileBox.SelectedIndex < 0 || ProfileBox.SelectedIndex == _profile)
                ProfileBox.SelectedIndex = reading.Profile < 5 ? reading.Profile : -1;
            _profile = reading.Profile;
            if (!auto || _readError != null) Log("Read the mouse.");
            if (_readError != null) Problem.IsVisible = false;
            _readError = null;
        }
        catch (Exception ex)
        {
            Cards.Children.Clear(); // do not leave old values on screen
            if (!auto || ex.Message != _readError) Fail(ex.Message);
            _readError = ex.Message;
        }
        finally { _gate.Release(); }
    }

    private async void OnApply(object? sender, RoutedEventArgs e)
    {
        if (_shown is not { } shown) return;
        var wanted = (int[])shown.Clone();
        foreach (var f in _fields)
        {
            if (f.Get() is not { } v)
            {
                Fail("One of the number boxes is empty or not a number.");
                return;
            }
            wanted[f.Id] = v;
        }
        await RunAsync(() => Mouse.Apply(wanted, shown), "Applied and read back. Not saved yet.");
    }

    private async void OnSave(object? sender, RoutedEventArgs e) =>
        await RunAsync(Mouse.Save, "Save command accepted.");

    private async void OnSwitchProfile(object? sender, RoutedEventArgs e)
    {
        var profile = ProfileBox.SelectedIndex;
        if (profile < 0 || profile == _profile) return;
        if (Edited())
        {
            Fail("Apply or Refresh your edits before switching profile.");
            return;
        }
        await RunAsync(() => Mouse.SwitchProfile(profile), $"Switched to profile {profile + 1}.");
    }

    private async Task RunAsync(Action action, string done)
    {
        await _gate.WaitAsync();
        try
        {
            await Task.Run(action);
            Log(done);
            Problem.IsVisible = false;
            _shown = null;
        }
        catch (Exception ex) { Fail(ex.Message); }
        finally { _gate.Release(); }
        await RefreshAsync(auto: true); // the action is already logged
    }

    private static Border Card(string title, string[] lines)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var line in lines) panel.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
        var card = new Border { Child = panel };
        card.Classes.Add("card");
        return card;
    }
}
