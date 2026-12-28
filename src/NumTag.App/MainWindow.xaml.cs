using System.ComponentModel;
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

    private void Window_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is System.Windows.Controls.TextBox textBox)
            textBox.SelectAll();
    }

    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        (DataContext as ViewModels.MainViewModel)?.ZoomByWheel(e.Delta);
        e.Handled = true;
    }

    private void Preview_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel vm) return;
        vm.StartPreviewDrag(e.GetPosition((IInputElement)sender));
        ((UIElement)sender).CaptureMouse();
    }

    private void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm && e.LeftButton == MouseButtonState.Pressed)
            vm.MovePreviewDrag(e.GetPosition((IInputElement)sender));
    }

    private void Preview_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        (DataContext as ViewModels.MainViewModel)?.EndPreviewDrag();
        ((UIElement)sender).ReleaseMouseCapture();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm && !vm.ConfirmClose())
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
