using System.Net;
using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IDesignStore"/>, mirroring SqlDesignStore over HTTP.</summary>
public sealed class HttpDesignStore(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IDesignStore
{
    public async Task<DesignDto> CreateAsync(string? title, CancellationToken cancellationToken) =>
        await AskAsync<DesignDto>(HttpMethod.Post, ApiRoutes.Designs.Base, new CreateDesignRequest(title), cancellationToken)
            ?? throw new InvalidOperationException("The server returned no design.");

    public Task<DesignDto?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        AskAsync<DesignDto>(HttpMethod.Get, ApiRoutes.Designs.ById(id), null, cancellationToken);

    public async Task<IReadOnlyList<DesignSummaryDto>> ListAsync(int limit, CancellationToken cancellationToken) =>
        await AskAsync<List<DesignSummaryDto>>(HttpMethod.Get, $"{ApiRoutes.Designs.Base}?limit={limit}", null, cancellationToken) ?? [];

    public Task<DesignChangeResult?> ChangeAsync(Guid id, DesignChange change, CancellationToken cancellationToken) =>
        AskAsync<DesignChangeResult>(HttpMethod.Post, ApiRoutes.Designs.Changes(id), change, cancellationToken);

    public Task<DesignDto?> UndoAsync(Guid id, CancellationToken cancellationToken) =>
        AskAsync<DesignDto>(HttpMethod.Post, ApiRoutes.Designs.Undo(id), null, cancellationToken);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Delete, ApiRoutes.Designs.ById(id), null, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        return true;
    }

    /// <summary>Null means there is no such design.</summary>
    private async Task<T?> AskAsync<T>(HttpMethod method, string uri, object? payload, CancellationToken cancellationToken)
        where T : class
    {
        using var response = await SendAsync(method, uri, payload, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}
