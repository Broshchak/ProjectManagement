using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WpfClient.Services;

public sealed class RememberedSessionStore
{
    private readonly byte[] _serverKey;
    private readonly string _path;

    public RememberedSessionStore(Uri server, string? directory = null)
    {
        _serverKey = SHA256.HashData(Encoding.UTF8.GetBytes(server.AbsoluteUri));
        _path = Path.Combine(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectManagement"),
            $"session-{Convert.ToHexString(_serverKey)}.bin");
    }

    // A second client must not send the same rotating refresh token while this client owns it.
    internal FileStream? TryAcquire()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            return new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal RememberedSession? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var data = ProtectedData.Unprotect(File.ReadAllBytes(_path), _serverKey, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<RememberedSession>(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            return null;
        }
    }

    internal void Save(RememberedSession session)
    {
        var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(session), _serverKey, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var pending = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(pending, data);
            File.Move(pending, _path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    internal void Clear()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }
}

internal sealed class RememberedSession
{
    public string RefreshToken { get; init; } = "";
    public DateTimeOffset ExpiresAt { get; init; }
}
