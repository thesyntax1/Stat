using System.Windows;
using System.Windows.Controls;
using StatMonitor.Models;
using StatMonitor.ViewModels;

namespace StatMonitor.Views;

public partial class ProcessesView : UserControl
{
    public ProcessesView()
    {
        InitializeComponent();
    }

    private void OnProcessTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ProcessTreeNode node && DataContext is MainViewModel viewModel)
        {
            viewModel.SelectedProcess = node.Process;
        }
    }
}
