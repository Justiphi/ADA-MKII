using System.Collections.Concurrent;
using System.Threading.Channels;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Pc;

/// <summary>
/// Which PCs are connected right now, and what is waiting for approval.
///
/// Singleton and in memory: a connection cannot outlive the process anyway, and
/// a request nobody answered should not survive a restart and surprise someone.
/// Everything is keyed by account, and every method takes the account id, so one
/// user can never reach another's PC.
/// </summary>
public sealed class PcHub(TimeProvider clock)
{
    /// <summary>How long a request waits for the user before it lapses.</summary>
    public static readonly TimeSpan ApprovalLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Stops a looping model from burying the user in prompts.</summary>
    private const int MaxPendingApprovals = 5;

    private readonly ConcurrentDictionary<Guid, PcConnection> _connections = new();
    private readonly ConcurrentDictionary<Guid, PendingApproval> _approvals = new();
    private readonly Lock _connectLock = new();

    public PcConnection? Find(Guid accountId) => _connections.GetValueOrDefault(accountId);

    /// <summary>
    /// Registers a PC. The same PC reconnecting replaces its old connection, which
    /// is what a dropped network looks like from here. A different PC is refused
    /// (null) while one is connected, or the two would keep evicting each other.
    /// </summary>
    public PcConnection? Connect(Guid accountId, PcHello hello)
    {
        ArgumentNullException.ThrowIfNull(hello);

        lock (_connectLock)
        {
            if (_connections.TryGetValue(accountId, out var existing))
            {
                if (existing.Hello.MachineId != hello.MachineId)
                {
                    return null;
                }

                existing.Close();
            }

            var connection = new PcConnection(hello);
            _connections[accountId] = connection;
            return connection;
        }
    }

    /// <summary>Removes this exact connection, leaving a newer one that replaced it alone.</summary>
    public void Disconnect(Guid accountId, PcConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _connections.TryRemove(new KeyValuePair<Guid, PcConnection>(accountId, connection));
        connection.Close();
    }

    /// <summary>Queues a request for the user. Null when too many are already waiting.</summary>
    public PcApprovalDto? AddApproval(Guid accountId, Guid machineId, string prompt, string action, string? argument)
    {
        var waiting = ListApprovals(accountId);

        // Asking twice for the same thing should not produce two prompts, or
        // approving both would do it twice.
        if (waiting.FirstOrDefault(a => a.MachineId == machineId && a.Action == action && a.Argument == argument) is { } same)
        {
            return same.Dto;
        }

        if (waiting.Count >= MaxPendingApprovals)
        {
            return null;
        }

        var dto = new PcApprovalDto(Guid.NewGuid(), prompt, clock.GetUtcNow() + ApprovalLifetime);
        _approvals[dto.Id] = new PendingApproval(accountId, machineId, action, argument, dto);
        return dto;
    }

    internal IReadOnlyList<PendingApproval> ListApprovals(Guid accountId)
    {
        var now = clock.GetUtcNow();

        foreach (var lapsed in _approvals.Values.Where(a => a.Dto.ExpiresUtc <= now))
        {
            _approvals.TryRemove(lapsed.Dto.Id, out _);
        }

        return [.. _approvals.Values.Where(a => a.AccountId == accountId).OrderBy(a => a.Dto.ExpiresUtc)];
    }

    /// <summary>Takes a request out of the queue. Succeeds once per request.</summary>
    internal PendingApproval? TakeApproval(Guid accountId, Guid approvalId) =>
        ListApprovals(accountId).FirstOrDefault(a => a.Dto.Id == approvalId) is { } found
        && _approvals.TryRemove(approvalId, out _)
            ? found
            : null;
}

internal sealed record PendingApproval(
    Guid AccountId,
    Guid MachineId,
    string Action,
    string? Argument,
    PcApprovalDto Dto);

/// <summary>One connected companion, for as long as its stream is open.</summary>
public sealed class PcConnection(PcHello hello)
{
    /// <summary>How long the PC has to say it received a command.</summary>
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromSeconds(8);

    /// <summary>How long it then has to finish. Longer than the companion's own search limit.</summary>
    private static readonly TimeSpan ResultTimeout = TimeSpan.FromSeconds(15);

    private readonly Channel<PcCommand> _outgoing = Channel.CreateUnbounded<PcCommand>();
    private readonly ConcurrentDictionary<Guid, InFlight> _inFlight = new();

    public PcHello Hello { get; } = hello;

    /// <summary>Commands for the companion. Completes when the connection is closed or replaced.</summary>
    public ChannelReader<PcCommand> Commands => _outgoing.Reader;

    /// <summary>
    /// Sends a command and waits for its result.
    ///
    /// A command the PC does not claim in time is withdrawn, and a later claim is
    /// refused. Without that, a "shut down" sent to a sleeping PC would sit in a
    /// network buffer and take effect when someone next woke it.
    /// </summary>
    internal async Task<PcResult> SendAsync(string action, string? argument, bool approved, CancellationToken cancellationToken)
    {
        var command = new PcCommand(Guid.NewGuid(), action, argument, approved);
        var inFlight = new InFlight();
        _inFlight[command.Id] = inFlight;

        try
        {
            if (!_outgoing.Writer.TryWrite(command))
            {
                return PcResult.Failure($"{Hello.MachineName} just disconnected, so nothing was done.");
            }

            try
            {
                await inFlight.Claimed.Task.WaitAsync(ClaimTimeout, cancellationToken);
            }
            catch (TimeoutException) when (inFlight.TryWithdraw())
            {
                return PcResult.Failure($"{Hello.MachineName} did not respond, so nothing was done. It may be asleep or offline.");
            }
            catch (TimeoutException)
            {
                // Claimed in the instant the wait gave up. It is running.
            }

            return await inFlight.Result.Task.WaitAsync(ResultTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return PcResult.Failure($"{Hello.MachineName} started on that but has not reported back, so it may or may not have worked.");
        }
        finally
        {
            inFlight.TryWithdraw();
            _inFlight.TryRemove(command.Id, out _);
        }
    }

    /// <summary>The companion is about to act. False means the command was withdrawn and must be dropped.</summary>
    public bool Claim(Guid commandId) =>
        _inFlight.TryGetValue(commandId, out var inFlight) && inFlight.TryClaim();

    public bool Complete(Guid commandId, PcResult result) =>
        _inFlight.TryGetValue(commandId, out var inFlight) && inFlight.Result.TrySetResult(result);

    internal void Close()
    {
        _outgoing.Writer.TryComplete();

        // A command that was never claimed cannot run now. One that was claimed
        // may still finish, and its report arrives on a separate request.
        foreach (var inFlight in _inFlight.Values.Where(c => c.TryWithdraw()))
        {
            inFlight.Result.TrySetResult(
                PcResult.Failure($"{Hello.MachineName} disconnected before it could do that."));
            inFlight.Claimed.TrySetResult();
        }
    }

    private sealed class InFlight
    {
        private int _state;

        public TaskCompletionSource Claimed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<PcResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryClaim()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
            {
                return false;
            }

            Claimed.TrySetResult();
            return true;
        }

        public bool TryWithdraw() => Interlocked.CompareExchange(ref _state, 2, 0) == 0;
    }
}
