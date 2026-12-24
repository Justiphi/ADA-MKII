using System.Net.Http.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Client;

/// <summary>Client-side <see cref="IPcControl"/>: shows what is waiting and sends the user's answer.</summary>
public sealed class HttpPcControl(HttpClient http, ISessionStore session)
    : AuthenticatedHttpClient(http, session), IPcControl
{
    public async Task<PcStatusDto> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiRoutes.Pc.Status, null, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<PcStatusDto>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned no PC status.");
    }

    public async Task<IReadOnlyList<PcApprovalDto>> ListApprovalsAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiRoutes.Pc.Approvals, null, cancellationToken);
        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<List<PcApprovalDto>>(cancellationToken) ?? [];
    }

    public async Task<PcResult> DecideAsync(Guid approvalId, bool approve, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            ApiRoutes.Pc.Approval(approvalId),
            new PcDecisionRequest(approve),
            cancellationToken);

        await HttpConversationStore.EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<PcResult>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned no result.");
    }
}
