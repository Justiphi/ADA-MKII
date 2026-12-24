using System.Net;
using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>
/// The companion's end of the link. The PC dials out and holds a stream open, so
/// nothing on the PC listens for connections and no port has to be opened.
/// </summary>
public sealed class PcLinkClient(HttpClient http, ISessionStore session) : AuthenticatedHttpClient(http, session)
{
    /// <summary>
    /// Silence longer than this means the link is dead. The server sends
    /// something at least every <see cref="ApiRoutes.Pc.HeartbeatSeconds"/>.
    /// </summary>
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(ApiRoutes.Pc.HeartbeatSeconds * 3);

    /// <summary>
    /// Introduces this PC and yields commands until the link drops. Yields null
    /// once, first, when the server has accepted the connection.
    /// </summary>
    public async IAsyncEnumerable<PcCommand?> ConnectAsync(
        PcHello hello,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            ApiRoutes.Pc.Connect,
            hello,
            cancellationToken,
            HttpCompletionOption.ResponseHeadersRead);

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        yield return null;

        await foreach (var command in EventStream.ReadAsync<PcCommand>(response, SilenceLimit, Http.BaseAddress, cancellationToken))
        {
            yield return command;
        }
    }

    /// <summary>
    /// Asks whether a command is still wanted, immediately before acting on it.
    /// False means it was withdrawn and must not run.
    /// </summary>
    public async Task<bool> ClaimAsync(Guid commandId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, ApiRoutes.Pc.Claim(commandId), null, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        return true;
    }

    public async Task ReportAsync(Guid commandId, PcResult result, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, ApiRoutes.Pc.Result(commandId), result, cancellationToken);

        // Not found means the server stopped waiting. There is nobody left to tell.
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);
        }
    }
}
