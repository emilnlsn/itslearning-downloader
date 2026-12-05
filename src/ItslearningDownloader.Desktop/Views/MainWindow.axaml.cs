using System.Collections.Specialized;
using Avalonia.Controls;
using ItslearningDownloader.Desktop.ViewModels;

namespace ItslearningDownloader.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _subscribedViewModel;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        Opened -= OnWindowOpened;
        if (DataContext is MainWindowViewModel viewModel)
        {
            _subscribedViewModel = viewModel;
            viewModel.FilteredActivityLog.CollectionChanged += OnActivityLogCollectionChanged;
            await viewModel.InitializeAsync();
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CancelCurrentOperation();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Closing -= OnWindowClosing;
        Closed -= OnWindowClosed;
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.FilteredActivityLog.CollectionChanged -= OnActivityLogCollectionChanged;
            _subscribedViewModel = null;
        }
    }

    private void OnActivityLogCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add &&
            _subscribedViewModel is { FilteredActivityLog.Count: > 0 } vm)
        {
            ActivityLogListBox.ScrollIntoView(vm.FilteredActivityLog[^1]);
        }
    }
}
