using System.Text.Json;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Speech;

namespace ADA_MKII_Core.Tools;

/// <summary>
/// Works out which record the user means from the words they used, and makes sure
/// they meant it before anything is destroyed.
///
/// Records are found by description rather than by id: an id would have to be
/// listed to the model first, costing a billed round trip, and a model that has ids
/// in front of it reads them out.
/// </summary>
internal static class RecordMatch
{
    /// <summary>Words that say what kind of thing it is rather than which one.</summary>
    private static readonly HashSet<string> Filler =
        ["the", "my", "a", "an", "about", "note", "notes", "list", "event", "reminder", "that", "with", "for", "to", "on"];

    /// <summary>
    /// Whatever matches best: an exact title beats a title containing the words,
    /// which beats a body containing them. More than one result means it is unclear.
    /// </summary>
    public static IReadOnlyList<T> Find<T>(
        IEnumerable<T> records,
        string description,
        Func<T, string> title,
        Func<T, string?> body)
    {
        var all = records.ToList();
        var exact = WakePhrase.Normalise(description);
        var titled = all.Where(r => WakePhrase.Normalise(title(r)) == exact).ToList();

        if (titled.Count > 0)
        {
            return titled;
        }

        var wanted = exact.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Filler.Contains(w)).ToList();

        if (wanted.Count == 0)
        {
            return [];
        }

        titled = all.Where(r => Contains(title(r), wanted)).ToList();

        return titled.Count > 0
            ? titled
            : [.. all.Where(r => Contains(title(r) + " " + body(r), wanted))];
    }

    /// <summary>
    /// Null when the user has agreed to delete <paramref name="what"/>, otherwise
    /// what the model should do about it.
    ///
    /// The model's word that they agreed is not enough on its own. ADA must have
    /// asked something in her last reply, which stops a deletion happening in the
    /// same breath as the request - and requests are often misheard.
    /// </summary>
    public static Abstractions.ToolResult? NeedsConfirmation(JsonElement arguments, AssistantTurnContext turn, string what) =>
        ToolArgs.Bool(arguments, "confirmed") is true && turn.PreviousReply?.Contains('?', StringComparison.Ordinal) is true
            ? null
            : Abstractions.ToolResult.Failure(
                $"Nothing has been deleted yet. Ask the user \"Delete {what}?\" and stop there. "
                + "If they say yes in their next message, call this again with confirmed set to true.");

    private static bool Contains(string text, List<string> wanted)
    {
        var words = WakePhrase.Normalise(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // Either may be the longer: "dentist" should find "Dentists", and
        // "meetings" should find "Meeting".
        return wanted.All(w => words.Any(x => x == w
            || (w.Length >= 4 && x.StartsWith(w, StringComparison.Ordinal))
            || (x.Length >= 4 && w.StartsWith(x, StringComparison.Ordinal))));
    }
}
