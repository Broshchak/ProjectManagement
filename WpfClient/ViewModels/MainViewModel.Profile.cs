using System.Windows.Input;
using WpfClient.Models;
using WpfClient.Services;

namespace WpfClient.ViewModels;

public sealed partial class MainViewModel
{
    private bool _signingOut;

    public bool RememberMe { get; set; }
    public string? CurrentUserLogin { get; private set; }
    internal HttpOrdersApiClient? ProfileApi => _apiClient as HttpOrdersApiClient;
    public bool CanLinkTelegram => Can("telegram.link");

    public async Task RestoreSessionAsync()
    {
        if (_isSigningIn || IsAuthenticated || _apiSettings.ConfigurationError is not null || ProfileApi is not { } api)
            return;

        _isSigningIn = true;
        OnPropertyChanged(nameof(CanSignIn));
        try
        {
            if (await api.RestoreSessionAsync() is { } user)
            {
                RememberMe = api.IsSessionRemembered;
                OnPropertyChanged(nameof(RememberMe));
                LoginName = user.Login;
                await StartAuthenticatedSessionAsync(user);
            }
        }
        catch (Exception ex)
        {
            LoginError = T.Format("SignInFailed", ex.Message);
        }
        finally
        {
            _isSigningIn = false;
            OnPropertyChanged(nameof(CanSignIn));
        }
    }

    private async Task<bool> StartAuthenticatedSessionAsync(AuthenticatedUser user)
    {
        _sessionVersion++;
        LoginError = null;
        _permissions = (user.Permissions ?? []).ToHashSet(StringComparer.Ordinal);
        _currentUserId = user.Id;
        CurrentUserLogin = user.Login;
        OnPropertyChanged(nameof(CurrentUserLogin));
        CurrentUserName = user.FullName;
        IsAuthenticated = true;
        CurrentRoleName = user.Role;
        RefreshNavigationItems();

        await LoadClientDataAsync();
        if (SelectedItem.Key == "Roles" && _roleEditor is not null) await _roleEditor.LoadAsync();
        if (SelectedItem.Key == "Workflow" && _workflowEditor is not null) await _workflowEditor.LoadAsync();
        return IsAuthenticated;
    }

    private async Task SignOutFromServerAsync()
    {
        _signingOut = true;
        CommandManager.InvalidateRequerySuggested();
        StopLiveUpdates();
        string? error = null;
        try
        {
            if (_apiClient is IAuthApiClient auth) await auth.SignOutAsync();
        }
        catch (Exception ex)
        {
            error = T.Format("SignOutFailed", ex.Message);
        }
        finally
        {
            SignOut(resetApiSession: false);
            LoginError = error;
            _signingOut = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public async Task EndSessionOnCloseAsync()
    {
        StopLiveUpdates();
        if (ProfileApi is not { } api) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await api.EndSessionOnCloseAsync(timeout.Token); }
        catch (Exception ex) when (ex is ApiException or System.Net.Http.HttpRequestException or OperationCanceledException) { }
    }
}
