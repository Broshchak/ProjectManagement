using System.ComponentModel;
using System.Windows;
using WpfClient.ViewModels;

namespace WpfClient;

public partial class MainWindow : Window
{
    private bool _closing;
    private bool _canClose;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += RestoreSessionOnLoad;
    }

    private async void RestoreSessionOnLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreSessionOnLoad;
        if (DataContext is MainViewModel vm) await vm.RestoreSessionAsync();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _canClose || DataContext is not MainViewModel vm) return;
        e.Cancel = true;
        if (_closing || !vm.ConfirmDiscardWorkflow()) return;

        _closing = true;
        IsEnabled = false;
        await Task.Yield();
        await vm.EndSessionOnCloseAsync();
        _canClose = true;
        Close();
    }
}
