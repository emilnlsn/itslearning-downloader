using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ItslearningDownloader.Desktop.Services;
using ItslearningDownloader.Desktop.ViewModels;
using ItslearningDownloader.Desktop.Views;

namespace ItslearningDownloader.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow();
            var platformService = new AvaloniaPlatformService(() => TopLevel.GetTopLevel(mainWindow));
            var viewModel = new MainWindowViewModel(
                new EnvConfigService(),
                platformService,
                new PlaywrightBrowserSetupService(),
                new ItslearningSyncService(),
                new AvaloniaUiDispatcher());

            mainWindow.DataContext = viewModel;
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
