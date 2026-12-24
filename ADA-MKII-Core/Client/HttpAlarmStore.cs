using System.Net;
using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IAlarmStore"/>, mirroring SqlAlarmStore over HTTP.</summary>
public sealed class HttpAlarmStore(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IAlarmStore
{
    public async Task<AlarmDto> CreateAsync(CreateAlarmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await SendAsync(HttpMethod.Post, ApiRoutes.Alarms.Base, request, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<AlarmDto>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned no alarm.");
    }

    public async Task<IReadOnlyList<AlarmDto>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiRoutes.Alarms.Base, null, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<List<AlarmDto>>(cancellationToken) ?? [];
    }

    public Task<bool> DismissAsync(Guid id, DateTimeOffset dueUtc, CancellationToken cancellationToken) =>
        FoundAsync(HttpMethod.Post, ApiRoutes.Alarms.Dismiss(id), new DismissAlarmRequest(dueUtc), cancellationToken);

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        FoundAsync(HttpMethod.Delete, ApiRoutes.Alarms.ById(id), null, cancellationToken);

    private async Task<bool> FoundAsync(HttpMethod method, string route, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, route, body, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        return true;
    }
}
