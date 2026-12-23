using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>Adds to, rewrites or renames a note.</summary>
public sealed class UpdateNoteTool(INoteStore notes) : IAssistantTool
{
    public string Name => "update_note";

    public string Description =>
        "Change a note the user already has: add to it, rewrite it or rename it. Use append for "
        + "anything like \"add milk to my shopping list\". Use content only to replace the whole "
        + "note, after reading it with search_notes so that nothing they wrote is lost.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "note": { "type": "string", "description": "Which note: its title, or words from it." },
            "append": { "type": "string", "description": "Text to add on a new line at the end." },
            "content": { "type": "string", "description": "Replaces everything in the note." },
            "new_title": { "type": "string" }
          },
          "required": ["note"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var append = ToolArgs.String(arguments, "append");
        var content = ToolArgs.String(arguments, "content");
        var title = ToolArgs.String(arguments, "new_title");

        if (append is null && content is null && title is null)
        {
            return ToolResult.Failure("Say what to change: append, content or new_title.");
        }

        var (note, problem) = await NoteLookup.FindAsync(notes, arguments, cancellationToken);

        if (note is null)
        {
            return problem!;
        }

        var body = content ?? note.Content;

        if (append is not null)
        {
            body = body.Length == 0 ? append : body.TrimEnd() + "\n" + append;
        }

        var updated = await notes.UpdateAsync(note.Id, new UpdateNoteRequest(title ?? note.Title, body), cancellationToken);

        return updated is null
            ? ToolResult.Failure("That note no longer exists.")
            : ToolResult.Success($"Updated the note \"{updated.Title}\". It now says:\n{updated.Content}");
    }
}

/// <summary>Deletes a note, once the user has confirmed.</summary>
public sealed class DeleteNoteTool(INoteStore notes, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "delete_note";

    public string Description =>
        "Delete one of the user's notes for good. The first call only finds the note and tells you "
        + "what to ask; call again with confirmed once they have said yes.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "note": { "type": "string", "description": "Which note: its title, or words from it." },
            "confirmed": { "type": "boolean", "description": "True only if the user has just said yes to deleting this note." }
          },
          "required": ["note"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (note, problem) = await NoteLookup.FindAsync(notes, arguments, cancellationToken);

        if (note is null)
        {
            return problem!;
        }

        if (RecordMatch.NeedsConfirmation(arguments, turn, $"the note \"{note.Title}\"") is { } ask)
        {
            return ask;
        }

        return await notes.DeleteAsync(note.Id, cancellationToken)
            ? ToolResult.Success($"Deleted the note \"{note.Title}\".")
            : ToolResult.Failure("That note no longer exists.");
    }
}

internal static class NoteLookup
{
    /// <summary>As many as a store will return, so that an old note can still be found.</summary>
    private const int Everything = 500;

    /// <summary>The one note meant by the "note" argument, or what to tell the model instead.</summary>
    public static async Task<(NoteDto? Note, ToolResult? Problem)> FindAsync(
        INoteStore notes,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        if (ToolArgs.String(arguments, "note") is not { } description)
        {
            return (null, ToolResult.Failure("Say which note."));
        }

        var all = await notes.ListAsync(Everything, cancellationToken);
        var found = RecordMatch.Find(all, description, n => n.Title, n => n.Content);

        return found switch
        {
            [var only] => (only, null),
            [] => (null, ToolResult.Failure($"No note matches \"{description}\".")),
            _ => (null, ToolResult.Failure(
                "Several notes match. Ask which one they mean: "
                + string.Join("; ", found.Take(6).Select(n => n.Title)) + ".")),
        };
    }
}
