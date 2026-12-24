using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IDesignFeed"/>, over server-sent events.</summary>
public sealed class HttpDesignFeed(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IDesignFeed
{
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(ApiRoutes.Designs.HeartbeatSeconds * 3);

    public async IAsyncEnumerable<DesignEvent?> WatchAsync(
        Guid? open,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            ApiRoutes.Designs.Feed(open),
            null,
            cancellationToken,
            HttpCompletionOption.ResponseHeadersRead);

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        yield return null;

        await foreach (var change in EventStream.ReadAsync<DesignEvent>(response, SilenceLimit, Http.BaseAddress, cancellationToken))
        {
            yield return change;
        }
    }

    public async Task SelectAsync(DesignSelection selection, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Put, ApiRoutes.Designs.Selection, selection, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
    }
}
