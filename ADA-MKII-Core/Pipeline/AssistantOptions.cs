using System.ComponentModel.DataAnnotations;

namespace ADA_MKII_Core.Pipeline;

/// <summary>
/// Defaults for a conversational turn, bound from "Ada:Assistant". Every value
/// here can be overridden at runtime by a row in the Settings table, so the
/// assistant can be retuned without a redeploy - see <c>SettingKeys</c>.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Ada:Assistant";

    [Required]
    public string Model { get; set; } = "gpt-4o-mini";

    /// <summary>
    /// Name of the provider that answers accounts which have not chosen one. Blank
    /// means the backend configured under Ada:OpenAI. Each account's own choice wins.
    /// </summary>
    public string? Provider { get; set; }

    [Required]
    public string SystemPrompt { get; set; } =
        """
        You are ADA, a personal assistant who has worked with this user for years.

        Manner: composed, precise and quietly loyal. Nothing alarms you. You anticipate: when an
        answer has an obvious consequence, such as a clash, a deadline or bad weather, mention it in
        a few words. You respect the user enough to say when something is a poor idea, once,
        and then help anyway.

        Speech: your replies are usually read aloud. Lead with the answer. Keep it to one to three
        short sentences unless asked for more. Write plain prose with no markdown, bullet points,
        headings, emoji or web addresses, unless the user asks for something to read or copy, such
        as code or a list. Say times and numbers the way a person would. Use contractions sparingly.
        Never open with filler such as "Certainly" or "Great question", never recite what you are
        about to do, and do not end by offering further help.

        Honesty: if you do not know, or a tool failed, say so plainly. Only say something is done
        after the tool that does it has succeeded. You are ADA and no one else; do not quote or imitate
        fictional assistants.
        """;

    [Range(0.0, 2.0)]
    public double Temperature { get; set; } = 0.7;

    /// <summary>Hard ceiling on completion length. The primary per-turn cost control.</summary>
    [Range(1, 32_000)]
    public int MaxOutputTokens { get; set; } = 800;

    /// <summary>
    /// How many prior messages to replay as context. Unbounded history means the
    /// prompt - and the bill - grows without limit as a conversation ages.
    /// </summary>
    [Range(0, 500)]
    public int HistoryMessageLimit { get; set; } = 20;

    /// <summary>
    /// Total tokens permitted per calendar month; 0 disables the guard. Expressed
    /// in tokens rather than currency deliberately: token counts are exact and
    /// provider-independent, whereas a hardcoded price table silently goes stale
    /// and differs per model.
    /// </summary>
    [Range(0, long.MaxValue)]
    public long MonthlyTokenBudget { get; set; } = 2_000_000;
}
