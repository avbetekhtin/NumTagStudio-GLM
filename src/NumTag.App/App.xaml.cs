using System.Windows;
using NumTag.App.Services;

namespace NumTag.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Глобальный обработчик необработанных исключений (лог + понятное сообщение)
        DispatcherUnhandledException += (s, args) =>
        {
            var ex = args.Exception.GetBaseException();
            AppLogger.Error($"Unhandled UI exception: {ex.GetType().Name}", args.Exception);
            MessageBox.Show(
                $"Произошла ошибка: {ex.GetType().Name}\n\n{ex.Message}\n\n" +
                $"Подробности в журнале:\n%LOCALAPPDATA%\\NumTagStudio\\logs",
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var window = new MainWindow();
        window.Show();
    }
}
