using System.Windows;
using System.Windows.Input;

namespace NumTag.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new ViewModels.MainViewModel(this);
    }
}
