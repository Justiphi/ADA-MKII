using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// The user's side of PC control: is it connected, and what is waiting for a yes.
///
/// There is deliberately no way to issue a command from here. Commands come only
/// from ADA's tools on the server, and the model behind those tools has no way to
/// reach <see cref="DecideAsync"/> - so it can ask for approval but never give it.
/// </summary>
public interface IPcControl
{
    Task<PcStatusDto> GetStatusAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<PcApprovalDto>> ListApprovalsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Approves or declines one request, and carries it out when approved. Each
    /// request can be decided once; a late or repeated decision is a failure
    /// result, not an exception.
    /// </summary>
    Task<PcResult> DecideAsync(Guid approvalId, bool approve, CancellationToken cancellationToken);
}
