using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="ILlmProviderCatalog"/>: asks the server what it has been set up with.</summary>
public sealed class HttpLlmProviderCatalog(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), ILlmProviderCatalog
{
    public async Task<IReadOnlyList<LlmProviderDto>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiRoutes.Llm.Providers, null, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<List<LlmProviderDto>>(cancellationToken) ?? [];
    }
}
