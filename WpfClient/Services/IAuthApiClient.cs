using WpfClient.Models;

namespace WpfClient.Services;

public interface IAuthApiClient
{
    Task<AuthenticatedUser> SignInAsync(string login, string password, CancellationToken cancellationToken = default);

    Task<AuthenticatedUser> SignInAsync(string login, string password, bool rememberMe, CancellationToken cancellationToken = default);
    Task<AuthenticatedUser?> RestoreSessionAsync(CancellationToken cancellationToken = default);
    Task SignOutAsync(CancellationToken cancellationToken = default);
    void SignOut();
}
