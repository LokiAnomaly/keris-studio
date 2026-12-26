using System.Windows;
using System.Windows.Controls;

namespace KerisStudio;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => OnRefresh(this, new RoutedEventArgs());
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        Status.Text = "Reading the mouse…";
        try
        {
            var sections = await Task.Run(Mouse.ReadAll);
            Cards.Children.Clear();
            foreach (var (title, lines) in sections) Cards.Children.Add(Card(title, lines));
            Status.Text = $"Read at {DateTime.Now:T}. Read-only: nothing was changed.";
        }
        catch (Exception ex)
        {
            Cards.Children.Clear(); // do not leave old values on screen
            Status.Text = ex.Message;
        }
        finally { RefreshButton.IsEnabled = true; }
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
