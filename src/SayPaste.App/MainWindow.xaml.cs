using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace SayPaste.App;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    internal MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnClosing(object? sender, CancelEventArgs args)
    {
        if (((App)Application.Current).IsExiting)
            return;
        args.Cancel = true;
        ViewModel.ReleaseTest();
        Hide();
    }

    private async void OnTestPressed(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
        TestButton.Focus();
        TestButton.CaptureMouse();
        await ViewModel.StartTestAsync();
    }

    private void OnTestReleased(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
        ViewModel.ReleaseTest();
        TestButton.ReleaseMouseCapture();
    }

    private void OnTestCaptureLost(object sender, MouseEventArgs args) => ViewModel.ReleaseTest();
    private void OnTestFocusLost(object sender, KeyboardFocusChangedEventArgs args) => ViewModel.ReleaseTest();

    private async void OnTestKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Space)
            return;
        args.Handled = true;
        if (!args.IsRepeat)
            await ViewModel.StartTestAsync();
    }

    private void OnTestKeyUp(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Space)
        {
            args.Handled = true;
            ViewModel.ReleaseTest();
        }
    }
}
