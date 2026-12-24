using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// Fetches a public web page as plain text. Server-side only.
///
/// Implementations must refuse any address that is not on the public internet,
/// after every redirect: the server sits beside the database and the user's home
/// network, and an address can come from a stranger.
/// </summary>
public interface IWebPageReader
{
    /// <exception cref="WebUnavailableException">It could not be read, for a reason worth telling the user.</exception>
    Task<WebPage> ReadAsync(Uri address, CancellationToken cancellationToken);
}
