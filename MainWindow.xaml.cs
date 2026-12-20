using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Nexus.Services;
using Nexus.ViewModels;

namespace Nexus;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var config = new ConfigService();
        var launch = new LaunchService();
        var vm = new MainViewModel(config, launch);
        vm.TopUpRequested += NavigateTopUp;
        DataContext = vm;

        _ = InitializeTopUpWebViewAsync();
    }

    private bool _topUpWebViewReady;
    private async Task InitializeTopUpWebViewAsync()
    {
        try
        {
            await TopUpWebView.EnsureCoreWebView2Async();
            TopUpWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            TopUpWebView.NavigationStarting += (_, _) =>
                Dispatcher.BeginInvoke(() => { if (DataContext is MainViewModel vm) vm.IsTopUpLoading = true; });
            TopUpWebView.NavigationCompleted += (_, _) =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (DataContext is MainViewModel vm) vm.IsTopUpLoading = false;
                    TopUpBackButton.IsEnabled = TopUpWebView.CoreWebView2.CanGoBack;
                });
            _topUpWebViewReady = true;
        }
        catch
        {
            // No WebView2 runtime: top-up rows fall back to the browser.
            _topUpWebViewReady = false;
        }
    }

    private void NavigateTopUp(string name, string url)
    {
        if (!_topUpWebViewReady)
        {
            if (DataContext is MainViewModel vm) vm.IsTopUpOpen = false;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
            return;
        }
        try { TopUpWebView.Source = new Uri(url); }
        catch { }
    }

    private void TopUpBack_Click(object sender, RoutedEventArgs e)
    {
        if (_topUpWebViewReady && TopUpWebView.CoreWebView2.CanGoBack) TopUpWebView.CoreWebView2.GoBack();
    }

    private void TopUpReload_Click(object sender, RoutedEventArgs e)
    {
        if (_topUpWebViewReady) TopUpWebView.Reload();
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void SettingsBackdrop_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.IsSettingsOpen = false;
    }

    private void OptionsButton_Click(object sender, RoutedEventArgs e) => OptionsPopup.IsOpen = !OptionsPopup.IsOpen;

    private void TopUpPickerBackdrop_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.IsTopUpPickerOpen = false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not MainViewModel vm) return;
        if (vm.IsTopUpOpen) { vm.IsTopUpOpen = false; e.Handled = true; }
        else if (vm.IsTopUpPickerOpen) { vm.IsTopUpPickerOpen = false; e.Handled = true; }
        else if (vm.IsSettingsOpen) { vm.IsSettingsOpen = false; e.Handled = true; }
    }
}