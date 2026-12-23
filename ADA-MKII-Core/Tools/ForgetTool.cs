using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>Removes something ADA remembered, once the user has confirmed.</summary>
public sealed class ForgetTool(IMemoryStore memories, AssistantTurnContext turn) : IAssistantTool
{
    private const int Everything = 500;

    public string Name => "forget";

    public string Description =>
        "Forget something you have remembered about the user, when they ask you to or when it is no "
        + "longer true. To correct a memory, forget the old one and remember the new one. The first call "
        + "only finds it and tells you what to ask; call again with confirmed once they have said yes.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "memory": { "type": "string", "description": "Words from the memory." },
            "confirmed": { "type": "boolean", "description": "True only if the user has just said yes to forgetting this." }
          },
          "required": ["memory"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (ToolArgs.String(arguments, "memory") is not { } description)
        {
            return ToolResult.Failure("Say what to forget.");
        }

        var all = await memories.ListRecentAsync(Everything, cancellationToken);
        var found = RecordMatch.Find(all, description, m => m.Content, _ => null);

        if (found is not [var memory])
        {
            return ToolResult.Failure(found.Count == 0
                ? $"Nothing remembered matches \"{description}\"."
                : "Several memories match. Ask which one they mean: "
                    + string.Join("; ", found.Take(6).Select(m => m.Content)));
        }

        if (RecordMatch.NeedsConfirmation(arguments, turn, $"the memory \"{memory.Content}\"") is { } ask)
        {
            return ask;
        }

        return await memories.DeleteAsync(memory.Id, cancellationToken)
            ? ToolResult.Success("Forgotten.")
            : ToolResult.Failure("That was already forgotten.");
    }
}
