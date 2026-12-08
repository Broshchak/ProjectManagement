using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WpfClient.Models;
using WpfClient.Services;
using WpfClient.ViewModels;

namespace WpfClient.Views;

public partial class ProfileView : UserControl
{
    private static LocalizationManager T => LocalizationManager.Instance;
    private CancellationTokenSource? _visible;
    private TelegramLink? _link;

    public ProfileView() => InitializeComponent();

    private async void Profile_Loaded(object sender, RoutedEventArgs e)
    {
        _visible = new();
        await RefreshTelegramAsync();
    }

    private void Profile_Unloaded(object sender, RoutedEventArgs e)
    {
        _visible?.Cancel();
        _visible?.Dispose();
        _visible = null;
        ClearPasswords();
        PasswordMessage.Text = TelegramStatus.Text = TelegramError.Text = "";
        PasswordForm.IsEnabled = TelegramActions.IsEnabled = true;
        LinkButton.Visibility = UnlinkButton.Visibility = Visibility.Collapsed;
        ShowLink(null);
    }

    private void ClearPasswords()
    {
        CurrentPassword.Clear();
        NewPassword.Clear();
        ConfirmPassword.Clear();
    }

    private async void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (_visible is null || DataContext is not MainViewModel { ProfileApi: { } api }) return;
        var ct = _visible.Token;
        string current = CurrentPassword.Password;
        string password = NewPassword.Password;
        if (current.Length == 0 || password.Length == 0 || ConfirmPassword.Password.Length == 0)
        {
            PasswordMessage.Text = T["ProfilePasswordRequired"];
            return;
        }
        if (password != ConfirmPassword.Password)
        {
            PasswordMessage.Text = T["ProfilePasswordMismatch"];
            return;
        }

        PasswordForm.IsEnabled = false;
        PasswordMessage.Text = "";
        try
        {
            await api.ChangeOwnPasswordAsync(current, password);
            if (ct.IsCancellationRequested) return;
            PasswordMessage.Text = T["ProfilePasswordChanged"];
            ClearPasswords();
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) PasswordMessage.Text = ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested) PasswordForm.IsEnabled = true;
        }
    }

    private async void RefreshTelegram_Click(object sender, RoutedEventArgs e) => await RefreshTelegramAsync();

    private Task RefreshTelegramAsync() => RunTelegramAsync(async (api, ct) =>
    {
        var linked = await api.IsTelegramLinkedAsync(ct);
        ct.ThrowIfCancellationRequested();
        SetTelegramStatus(linked);
    });

    private async void CreateLink_Click(object sender, RoutedEventArgs e) => await RunTelegramAsync(async (api, ct) =>
    {
        ShowLink(null);
        var link = await api.CreateTelegramLinkAsync(ct);
        ct.ThrowIfCancellationRequested();
        ShowLink(link);
    });

    private async void Unlink_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(T["TelegramConfirmUnlink"], "Telegram", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunTelegramAsync(async (api, ct) =>
        {
            await api.UnlinkTelegramAsync(ct);
            ct.ThrowIfCancellationRequested();
            SetTelegramStatus(false);
            ShowLink(null);
        });
    }

    private async Task RunTelegramAsync(Func<HttpOrdersApiClient, CancellationToken, Task> action)
    {
        if (_visible is null || DataContext is not MainViewModel { ProfileApi: { } api }) return;
        var ct = _visible.Token;
        TelegramActions.IsEnabled = false;
        TelegramError.Text = "";
        try { await action(api, ct); }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) TelegramError.Text = ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested) TelegramActions.IsEnabled = true;
        }
    }

    private void SetTelegramStatus(bool linked)
    {
        TelegramStatus.Text = T[linked ? "TelegramLinked" : "TelegramNotLinked"];
        UnlinkButton.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        LinkButton.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;
        if (linked) ShowLink(null);
    }

    private void ShowLink(TelegramLink? link)
    {
        _link = link;
        LinkDetails.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        LinkExpiry.Text = link is null ? "" : T.Format("TelegramLinkExpires", KyivTime.From(link.ExpiresAt.UtcDateTime));
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (_link is null) return;
        if (_link.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            TelegramError.Text = LinkExpiry.Text;
            ShowLink(null);
            return;
        }
        if (!Uri.TryCreate(_link.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "t.me")
        {
            TelegramError.Text = T["ApiNoData"];
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { TelegramError.Text = T["ApiNoData"]; }
    }
}
