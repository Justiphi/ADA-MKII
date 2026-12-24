using System.Net;
using System.Text;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_API.Web;

/// <summary>
/// Reads one page over plain HTTP: no scripts, no cookies, no sign-in. The client
/// it is given must use <see cref="PublicInternet.CreateHandler"/>.
/// </summary>
public sealed class HttpWebPageReader(HttpClient http) : IWebPageReader
{
    private const int MaxRedirects = 5;

    /// <summary>Counted after decompression, so a small file cannot unpack into a huge one.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>About two thousand tokens, sent again with each step of the turn.</summary>
    public const int MaxCharacters = 8_000;

    /// <summary>For the whole page, redirects included. Somebody is waiting.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

    public async Task<WebPage> ReadAsync(Uri address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);

        try
        {
            return await FollowAsync(address, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WebUnavailableException("That page took too long to answer.");
        }
        catch (Exception ex) when (ex is NotPublicException || ex.InnerException is NotPublicException)
        {
            throw new WebUnavailableException("That address is not on the public internet, so it was not opened.", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
        {
            throw new WebUnavailableException("That site could not be reached.", ex);
        }
    }

    private async Task<WebPage> FollowAsync(Uri address, CancellationToken cancellationToken)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            // Standard ports only. Anything else is far more likely to be somebody's
            // service than a page.
            if (address.Scheme is not ("http" or "https") || !address.IsDefaultPort || address.UserInfo.Length > 0)
            {
                throw new WebUnavailableException("That is not an ordinary web address, so it was not opened.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Add("Accept", "text/html, text/plain;q=0.9, application/json;q=0.8");
            request.Headers.Add("User-Agent", "Mozilla/5.0 (compatible; ADA/1.0)");

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
                && response.Headers.Location is { } location
                && Uri.TryCreate(address, location, out var next))
            {
                address = next;
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new WebUnavailableException(response.StatusCode switch
                {
                    HttpStatusCode.NotFound or HttpStatusCode.Gone => "There is no page at that address.",
                    HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden
                        or HttpStatusCode.TooManyRequests => "That site would not let ADA read the page.",
                    _ => $"That site answered with an error ({(int)response.StatusCode}).",
                });
            }

            return await ReadBodyAsync(address, response.Content, cancellationToken);
        }

        throw new WebUnavailableException("That address kept redirecting.");
    }

    private static async Task<WebPage> ReadBodyAsync(Uri address, HttpContent content, CancellationToken cancellationToken)
    {
        var type = content.Headers.ContentType;
        var isHtml = type?.MediaType is null or "text/html" or "application/xhtml+xml";

        if (!isHtml && type!.MediaType is not ("text/plain" or "text/markdown" or "application/json"))
        {
            throw new WebUnavailableException("That is a file, not a page ADA can read.");
        }

        var bytes = await ReadAtMostAsync(content, cancellationToken);
        var encoding = FindEncoding(type?.CharSet);

        var (title, text) = isHtml
            ? PageText.Extract(bytes, encoding)
            : (string.Empty, (encoding ?? Encoding.UTF8).GetString(bytes));

        text = text.Trim();

        if (text.Length == 0)
        {
            throw new WebUnavailableException("There was no text on that page. It may need a full browser.");
        }

        var isCut = text.Length > MaxCharacters || bytes.Length == MaxBytes;

        return new WebPage(
            title.Length > 0 ? title : address.Host,
            address,
            text[..Math.Min(text.Length, MaxCharacters)],
            isCut);
    }

    private static async Task<byte[]> ReadAtMostAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxBytes];
        var length = await stream.ReadAtLeastAsync(buffer, MaxBytes, throwOnEndOfStream: false, cancellationToken);
        return buffer[..length];
    }

    /// <summary>Null when the site named none, or one that does not exist.</summary>
    private static Encoding? FindEncoding(string? name)
    {
        try
        {
            return string.IsNullOrWhiteSpace(name)
                ? null
                : CodePagesEncodingProvider.Instance.GetEncoding(name.Trim('"')) ?? Encoding.GetEncoding(name.Trim('"'));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
