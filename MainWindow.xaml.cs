using System.Windows;
using System.Windows.Controls;

namespace KerisStudio;

public partial class MainWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _gate = new(1, 1); // one conversation with the mouse at a time
    private bool _picked; // keep the user's unapplied choice while refreshing

    public MainWindow()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => { if (_gate.CurrentCount > 0) await RefreshAsync(); };
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        _picked = false;
        await RefreshAsync();
    }

    private void OnAutoRefresh(object sender, RoutedEventArgs e) => _timer.IsEnabled = AutoBox.IsChecked == true;

    private void OnPicked(object? sender, EventArgs e) => _picked = true;

    private async Task RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var reading = await Task.Run(Mouse.ReadAll);
            Cards.Children.Clear();
            foreach (var (title, lines) in reading.Sections) Cards.Children.Add(Card(title, lines));
            if (!_picked && !IdleBox.IsDropDownOpen && !AlertBox.IsDropDownOpen)
            {
                IdleBox.SelectedValue = reading.Idle.ToString();
                AlertBox.SelectedValue = reading.Alert.ToString();
            }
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
        byte? idle = byte.TryParse(IdleBox.SelectedValue as string, out var i) ? i : null;
        byte? alert = byte.TryParse(AlertBox.SelectedValue as string, out var a) ? a : null;
        await RunAsync(() => Mouse.SetPower(idle, alert), "Applied and read back. Not saved yet.");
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
            _picked = false;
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
