using System.Windows;
using System.Windows.Input;
using StatMonitor.ViewModels;

namespace StatMonitor;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        Loaded += OnLoaded;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _viewModel.Dispose();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            _viewModel.RefreshCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        var page = e.Key switch
        {
            Key.D1 => "Dashboard",
            Key.D2 => "Processes",
            Key.D3 => "Network",
            Key.D4 => "Connections",
            Key.D5 => "Sensors",
            Key.D6 => "Alerts",
            Key.D7 => "Settings",
            _ => null
        };

        if (page is not null)
        {
            _viewModel.NavigateCommand.Execute(page);
            e.Handled = true;
        }
    }
}
