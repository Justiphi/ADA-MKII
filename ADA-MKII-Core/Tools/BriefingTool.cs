using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>Gives the model the facts of the user's day in one call instead of four.</summary>
public sealed class BriefingTool(IBriefingProvider briefing, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "get_briefing";

    public string Description =>
        "The user's day at a glance: what is left on today's calendar, clashes, relevant things "
        + "you remember, the weather, recent notes, and how tomorrow starts. Use this when they "
        + "ask for a briefing, how their day looks, or what they have missed, and when they greet "
        + "you with nothing else to go on. Deliver it conversationally and keep every fact.";

    public string JsonSchema => """{ "type": "object", "properties": {} }""";

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var today = await briefing.GetAsync(turn.Zone.Id, cancellationToken);

        return ToolResult.Success(today.ToSpeech());
    }
}
