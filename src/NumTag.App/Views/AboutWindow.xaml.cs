using System.Windows;

namespace NumTag.App.Views;

public partial class AboutWindow : Window
{
    public string VersionText => $"Версия приложения: {NumTag.Core.AppInfo.Version}";

    public AboutWindow()
    {
        InitializeComponent();
        DataContext = this;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
