using System.Runtime.CompilerServices;
using System.Text.Json;

namespace ADA_MKII_Core.Client;

/// <summary>Reads a server-sent event stream that stays open and proves it is alive with heartbeats.</summary>
internal static class EventStream
{
    private const string DataPrefix = "data:";

    /// <summary>
    /// Yields each event until the server ends the stream.
    /// </summary>
    /// <param name="silenceLimit">Hearing nothing at all for this long means the link is dead.</param>
    public static async IAsyncEnumerable<T> ReadAsync<T>(
        HttpResponseMessage response,
        TimeSpan silenceLimit,
        Uri? server,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where T : class
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);

        while (await ReadLineAsync(reader, silenceLimit, server, cancellationToken) is { } line)
        {
            // Anything else is a heartbeat or the blank line between events.
            if (line.StartsWith(DataPrefix, StringComparison.Ordinal)
                && JsonSerializer.Deserialize<T>(line[DataPrefix.Length..], JsonSerializerOptions.Web) is { } item)
            {
                yield return item;
            }
        }
    }

    private static async Task<string?> ReadLineAsync(
        StreamReader reader,
        TimeSpan silenceLimit,
        Uri? server,
        CancellationToken cancellationToken)
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        silence.CancelAfter(silenceLimit);

        try
        {
            return await reader.ReadLineAsync(silence.Token);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            throw new AdaUnreachableException(server, ex);
        }
    }
}
