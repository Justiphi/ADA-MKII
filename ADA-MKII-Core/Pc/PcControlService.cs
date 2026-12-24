using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Pc;

/// <summary>
/// Server-side <see cref="IPcControl"/>, plus the entry point ADA's tools use.
/// Decides whether a request may go to the PC now, has to wait for the user, or
/// is refused.
/// </summary>
public sealed class PcControlService(PcHub hub, ISettingsStore settings, IAccountContext account) : IPcControl
{
    private const string SwitchedOff = "PC control is switched off. The user can turn it on under Settings, PC control.";

    /// <summary>Apps the connected PC's owner allowed, for the tool description.</summary>
    public IReadOnlyList<string> AllowedApps => hub.Find(account.AccountId)?.Hello.Apps ?? [];

    public async Task<PcStatusDto> GetStatusAsync(CancellationToken cancellationToken) =>
        new(await IsEnabledAsync(cancellationToken), hub.Find(account.AccountId)?.Hello.MachineName);

    public Task<IReadOnlyList<PcApprovalDto>> ListApprovalsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PcApprovalDto>>([.. hub.ListApprovals(account.AccountId).Select(a => a.Dto)]);

    /// <summary>Called by tools. Returns text for the model to relay.</summary>
    public async Task<PcResult> RequestAsync(string action, string? argument, CancellationToken cancellationToken)
    {
        if (!await IsEnabledAsync(cancellationToken))
        {
            return PcResult.Failure(SwitchedOff);
        }

        if (hub.Find(account.AccountId) is not { } pc)
        {
            return PcResult.Failure("No PC is connected. It has to be on, awake, and running the ADA companion.");
        }

        var permission = pc.Hello.Permissions.GetValueOrDefault(action);

        if (permission == PcAccess.Off)
        {
            return PcResult.Failure($"That is not allowed on {pc.Hello.MachineName}. It can be changed in the ADA companion on that PC.");
        }

        if (permission == PcAccess.Allow && !PcActions.AlwaysAsks(action))
        {
            return await SendAsync(pc, action, argument, approved: false, cancellationToken);
        }

        var prompt = Describe(action, argument, pc.Hello.MachineName);

        return hub.AddApproval(account.AccountId, pc.Hello.MachineId, prompt, action, argument) is null
            ? PcResult.Failure("Several requests are already waiting for the user. They need to answer those first.")
            : PcResult.Success(
                $"NOT DONE YET. This needs the user's approval, and a prompt is on their screen now: \"{prompt}\" "
                + "Tell them briefly that it is waiting for them. Do not say it has happened, and do not ask again."
                + (action == PcActions.LookAtScreen
                    ? " Once they approve, the picture appears in their chat for them to check and send to you."
                    : string.Empty));
    }

    public async Task<PcResult> DecideAsync(Guid approvalId, bool approve, CancellationToken cancellationToken)
    {
        // Taken before anything else, so a double tap cannot act twice.
        if (hub.TakeApproval(account.AccountId, approvalId) is not { } approval)
        {
            return PcResult.Failure("That request has expired or was already answered.");
        }

        if (!approve)
        {
            return PcResult.Success("Declined. Nothing was done.");
        }

        if (!await IsEnabledAsync(cancellationToken))
        {
            return PcResult.Failure("PC control is switched off, so nothing was done.");
        }

        // The user approved this for a particular PC, by name.
        if (hub.Find(account.AccountId) is not { } pc || pc.Hello.MachineId != approval.MachineId)
        {
            return PcResult.Failure("That PC is no longer connected, so nothing was done.");
        }

        return await SendAsync(pc, approval.Action, approval.Argument, approved: true, cancellationToken);
    }

    /// <summary>
    /// Sends a command, and lets a picture through only from the one action that
    /// is meant to return one.
    /// </summary>
    private static async Task<PcResult> SendAsync(
        PcConnection pc,
        string action,
        string? argument,
        bool approved,
        CancellationToken cancellationToken)
    {
        var result = await pc.SendAsync(action, argument, approved, cancellationToken);

        if (action != PcActions.LookAtScreen || !result.Ok)
        {
            return result with { Picture = null };
        }

        return Picture.IsAcceptable(result.Picture)
            ? result
            : PcResult.Failure($"{pc.Hello.MachineName} did not send back a usable picture.");
    }

    /// <summary>Absent means off: this is something the user opts in to.</summary>
    private async Task<bool> IsEnabledAsync(CancellationToken cancellationToken) =>
        bool.TryParse(await settings.GetAsync<string>(SettingKeys.PcControlEnabled, cancellationToken), out var enabled) && enabled;

    /// <summary>
    /// What the user is asked to approve. Built from the exact action and argument
    /// that will be sent, so the model cannot describe one thing and do another.
    /// </summary>
    private static string Describe(string action, string? argument, string machine) => action switch
    {
        PcActions.OpenApp => $"Open {argument} on {machine}?",
        PcActions.Media => $"Press {argument?.Replace('_', ' ')} on {machine}?",
        PcActions.FindFiles => $"Search for files named \"{argument}\" on {machine}?",
        PcActions.Lock => $"Lock {machine}?",
        PcActions.LookAtScreen when argument == PcScreenAreas.Window =>
            $"Take a picture of the window in use on {machine}? You can check it before it is sent.",
        PcActions.LookAtScreen => $"Take a picture of the screen on {machine}? You can check it before it is sent.",
        PcActions.OpenFile => $"Open the file {argument} on {machine}?",
        PcActions.OpenWebsite => $"Open {argument} on {machine}?",
        PcActions.Sleep => $"Put {machine} to sleep? ADA cannot wake it again.",
        PcActions.Restart => $"Restart {machine}? Unsaved work could be lost.",
        PcActions.ShutDown => $"Shut down {machine}? Unsaved work could be lost, and ADA cannot turn it back on.",
        _ => $"Do \"{action}\" ({argument}) on {machine}?",
    };
}
