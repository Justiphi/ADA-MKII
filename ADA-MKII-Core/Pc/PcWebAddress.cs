using System.Diagnostics.CodeAnalysis;

namespace ADA_MKII_Core.Pc;

/// <summary>
/// The one definition of a web address the PC may open. Shared so that the
/// address the user approves is character for character the one that opens.
/// </summary>
public static class PcWebAddress
{
    private const int MaxLength = 2000;

    public static bool TryNormalise(string? raw, [NotNullWhen(true)] out string? url)
    {
        url = null;

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            // "https://bank.example@evil.example" reads as the wrong site.
            || uri.UserInfo.Length > 0
            || uri.Host.Length == 0)
        {
            return false;
        }

        // The ASCII form of the host, so a lookalike letter from another alphabet
        // shows up as xn--... in the approval prompt instead of passing for the real thing.
        var ascii = new UriBuilder(uri) { Host = uri.IdnHost }.Uri.AbsoluteUri;

        if (ascii.Length > MaxLength)
        {
            return false;
        }

        url = ascii;
        return true;
    }
}
