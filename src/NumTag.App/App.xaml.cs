using System.Windows;
using NumTag.App.Services;

namespace NumTag.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Глобальный обработчик необработанных исключений (лог + crash-report)
        DispatcherUnhandledException += (s, args) =>
        {
            Services.AppLogger.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show(
                $"Произошла ошибка: {args.Exception.Message}\n\nПодробности в журнале приложения.",
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var window = new MainWindow();
        window.Show();
    }
}
