using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using WpfClient.Models;

namespace WpfClient.Services;

public sealed partial class HttpOrdersApiClient
{
    public async Task ChangeOwnPasswordAsync(string currentPassword, string newPassword)
    {
        CancellationToken session;
        lock (_sessionLock) session = _session.Token;
        var current = GetTokens(session) ?? throw SessionExpiredError();
        if (current.AccessTokenExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))
            await RefreshAsync(session, current, session);

        var gate = GetRefreshGate(session);
        await gate.WaitAsync(session);
        try
        {
            current = GetTokens(session) ?? throw SessionExpiredError();
            using var request = new HttpRequestMessage(HttpMethod.Patch, "api/auth/me/password")
            {
                Content = JsonContent.Create(new { currentPassword, newPassword })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue(current.TokenType, current.AccessToken);
            using var response = await httpClient.SendAsync(request, session);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                ResetSession(session, expired: true);
                throw SessionExpiredError();
            }
            await EnsureSuccessWithApiMessageAsync(response, session);
            PersistTokens(session, await ReadTokensAsync(response, session));
        }
        finally { gate.Release(); }
    }

    public async Task<bool> IsTelegramLinkedAsync(CancellationToken ct) =>
        (await GetJsonAsync<TelegramStatus>("api/telegram/link", ct)
            ?? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])).Linked;

    public async Task<TelegramLink> CreateTelegramLinkAsync(CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, "api/telegram/link", null, ct);
        return await response.Content.ReadFromJsonAsync<TelegramLink>(ct)
            ?? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"]);
    }

    public async Task UnlinkTelegramAsync(CancellationToken ct)
    {
        using var response = await DeleteAsync("api/telegram/link", ct);
    }

    private sealed record TelegramStatus(bool Linked);
}
