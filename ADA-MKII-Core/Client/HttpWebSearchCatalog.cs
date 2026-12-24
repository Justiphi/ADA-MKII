using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IWebSearchCatalog"/>: asks the server what it has been set up with.</summary>
public sealed class HttpWebSearchCatalog(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IWebSearchCatalog
{
    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiRoutes.Web.SearchProviders, null, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<List<string>>(cancellationToken) ?? [];
    }
}
