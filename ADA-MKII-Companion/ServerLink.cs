using System.ComponentModel;
using System.Net;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ADA_MKII_Companion;

public enum LinkState
{
    SignedOut,
    Paused,
    Connecting,
    Connected,
    Problem,
}

/// <summary>Keeps this PC connected to ADA, and runs what arrives.</summary>
public sealed class ServerLink(IServiceProvider services, CompanionSettingsFile settings, CommandRunner runner) : IDisposable
{
    private const int MaxAppsSent = 200;
    private const int MaxNameLength = 100;

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(1);

    private CancellationTokenSource? _running;

    /// <summary>Raised on whatever thread noticed the change.</summary>
    public event Action<LinkState, string>? Changed;

    /// <summary>Connects, or reconnects so the server hears about changed permissions.</summary>
    public void Start()
    {
        Stop();
        _running = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_running.Token));
    }

    public void Stop()
    {
        _running?.Cancel();
        _running?.Dispose();
        _running = null;
    }

    public void Dispose() => Stop();

    /// <summary>Runs until cancelled or the token stops being accepted.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var delay = FirstRetry;

        while (!cancellationToken.IsCancellationRequested)
        {
            Report(LinkState.Connecting, "Connecting to ADA", cancellationToken);

            try
            {
                // Resolved per attempt so that a changed server address takes effect.
                await ServeAsync(services.GetRequiredService<PcLinkClient>(), () => delay = FirstRetry, cancellationToken);
                Report(LinkState.Problem, "ADA closed the connection. Reconnecting", cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (AdaApiException ex) when (ex.IsAuthFailure)
            {
                Report(LinkState.SignedOut, "Sign in again", cancellationToken);
                return;
            }
            catch (AdaApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                Report(LinkState.Problem, "Another PC is already connected to this account", cancellationToken);
                delay = LongestRetry;
            }
            catch (AdaApiException)
            {
                Report(LinkState.Problem, "The ADA server had a problem. Retrying", cancellationToken);
            }
            catch (AdaUnreachableException)
            {
                Report(LinkState.Problem, "Cannot reach the ADA server. Retrying", cancellationToken);
            }

            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = delay * 2 < LongestRetry ? delay * 2 : LongestRetry;
        }
    }

    private async Task ServeAsync(PcLinkClient client, Action onConnected, CancellationToken cancellationToken)
    {
        await foreach (var command in client.ConnectAsync(Describe(), cancellationToken))
        {
            if (command is null)
            {
                onConnected();
                Report(LinkState.Connected, "Connected to ADA", cancellationToken);
                continue;
            }

            // The server may have given up waiting while this sat in a buffer, for
            // example across a night asleep. Ask before acting, never after.
            if (!await client.ClaimAsync(command.Id, cancellationToken))
            {
                continue;
            }

            var outcome = runner.Run(command, cancellationToken);

            try
            {
                await client.ReportAsync(command.Id, outcome.Result, cancellationToken);
            }
            finally
            {
                // Approved and claimed, so it goes ahead even if the report was lost.
                RunAfterwards(outcome.Afterwards, cancellationToken);
            }
        }
    }

    private void RunAfterwards(Action? action, CancellationToken cancellationToken)
    {
        try
        {
            action?.Invoke();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Too late to tell ADA, but it must not take the link down with it.
            Report(LinkState.Connected, $"Connected. Windows refused the last request: {ex.Message}", cancellationToken);
        }
    }

    private PcHello Describe()
    {
        var current = settings.Current;
        var machine = Environment.MachineName;

        return new PcHello(
            current.MachineId,
            machine.Length <= MaxNameLength ? machine : machine[..MaxNameLength],
            PcActions.All.ToDictionary(a => a, current.Effective),
            [.. current.Apps.Keys.Where(k => k.Length is > 0 and <= MaxNameLength).Take(MaxAppsSent)]);
    }

    /// <summary>A run that was replaced must not overwrite the status of its successor.</summary>
    private void Report(LinkState state, string message, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            Changed?.Invoke(state, message);
        }
    }
}
