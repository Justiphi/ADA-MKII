using System.Security.Cryptography;
using System.Text;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Companion;

/// <summary>Keeps the device token in a file only this Windows user can decrypt.</summary>
public sealed class ProtectedSessionStore(string path) : ISessionStore
{
    public async Task<string?> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            // Copied from another PC or user, or damaged. Signing in again replaces it.
            return null;
        }
    }

    public async Task SetTokenAsync(string token, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser);
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        File.Delete(path);
        return Task.CompletedTask;
    }
}
