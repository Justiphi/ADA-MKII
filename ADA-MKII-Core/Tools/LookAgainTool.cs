using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Pictures;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>
/// Fetches the picture from a moment ago. The alternative, sending it with every
/// later message, would be billed each time whether or not it was needed.
/// </summary>
public sealed class LookAgainTool(RecentPictures pictures, IAccountContext account, AssistantTurnContext turn) : IAssistantTool
{
    public const string ToolName = "look_again";

    public string Name => ToolName;

    public string Description =>
        "Look again at the last picture in this conversation, when the user asks something about it that "
        + "your earlier description does not answer.";

    public string JsonSchema => """{ "type": "object", "properties": {} }""";

    public Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        Task.FromResult(pictures.Find(account.AccountId, turn.ConversationId) is { } picture
            ? ToolResult.Seen("The picture follows.", picture)
            : ToolResult.Failure("The picture is no longer available. The user can send it again."));
}
