using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_UI_Shared.Services;

/// <summary>
/// PC requests waiting for the user's yes. A page that runs a turn calls
/// <see cref="RefreshAsync"/> when it ends; the shell shows whatever turns up, so
/// no page has to draw the prompt itself.
/// </summary>
public sealed class PcApprovals(IPcControl pc)
{
    public event Action? Changed;

    public IReadOnlyList<PcApprovalDto> Waiting { get; private set; } = [];

    /// <summary>What came of the last decision, until dismissed.</summary>
    public PcResult? LastResult { get; private set; }

    /// <summary>
    /// A picture of the PC's screen that the user approved, waiting for the chat
    /// page. It has not been sent to the AI provider: they get to see it first.
    /// </summary>
    public Picture? Picture { get; private set; }

    /// <summary>True while an approved request is being carried out.</summary>
    public bool Busy { get; private set; }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            Waiting = await pc.ListApprovalsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is AdaUnreachableException or AdaApiException)
        {
            // The page that asked has already reported the server problem, and a
            // request that is not shown simply lapses.
            Waiting = [];
        }

        Changed?.Invoke();
    }

    public async Task DecideAsync(Guid id, bool approve, CancellationToken cancellationToken)
    {
        if (Busy)
        {
            return;
        }

        Busy = true;
        LastResult = null;
        Changed?.Invoke();

        try
        {
            var result = await pc.DecideAsync(id, approve, cancellationToken);

            if (result.Picture is not null)
            {
                Picture = result.Picture;
                result = PcResult.Success("Your screen is ready in Chat. Nothing is sent until you press Send.");
            }

            LastResult = result;
        }
        catch (AdaUnreachableException)
        {
            LastResult = PcResult.Failure("Lost contact with ADA, so it is not certain whether that was done.");
        }
        catch (AdaApiException)
        {
            LastResult = PcResult.Failure("ADA could not do that.");
        }
        finally
        {
            Busy = false;
        }

        await RefreshAsync(cancellationToken);
    }

    /// <summary>Hands the waiting picture over, once, and with it the notice that it was waiting.</summary>
    public Picture? TakePicture()
    {
        if (Picture is not { } picture)
        {
            return null;
        }

        Picture = null;
        DismissResult();
        return picture;
    }

    public void DismissResult()
    {
        LastResult = null;
        Changed?.Invoke();
    }

    /// <summary>Forgets everything, so the next person to sign in sees none of it.</summary>
    public void Clear()
    {
        Waiting = [];
        Picture = null;
        DismissResult();
    }
}
