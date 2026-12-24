using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IBriefingProvider"/>: asks ADA-MKII-Server for it.</summary>
public sealed class HttpBriefingProvider(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IBriefingProvider
{
    public async Task<BriefingDto> GetAsync(string? timeZoneId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            ApiRoutes.Briefing.For(timeZoneId),
            null,
            cancellationToken);

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<BriefingDto>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned no briefing.");
    }
}
