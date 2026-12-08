namespace WpfClient.Models;

public sealed record TelegramLink(string Url, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(TelegramLink);
}
