using System.Globalization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Pipeline;

/// <summary>
/// The parts of ADA's manner a user can choose. The rest of the character lives
/// in <see cref="AssistantOptions.SystemPrompt"/>.
/// </summary>
/// <param name="Address">What ADA calls the user, or null when they have not said.</param>
/// <param name="DryWit">Whether the occasional dry remark is welcome.</param>
public sealed record Persona(string? Address, bool DryWit)
{
    /// <summary>
    /// Long enough for any name or title, short enough that this stays a form of
    /// address and not a second system prompt.
    /// </summary>
    public const int MaxAddressLength = 40;

    public static async Task<Persona> LoadAsync(ISettingsStore settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var address = (await settings.GetAsync<string>(SettingKeys.PersonaAddress, cancellationToken))?.Trim();
        var wit = await settings.GetAsync<string>(SettingKeys.PersonaDryWit, cancellationToken);

        return new Persona(
            string.IsNullOrEmpty(address) ? null : address[..Math.Min(address.Length, MaxAddressLength)],
            !bool.TryParse(wit, out var parsed) || parsed);
    }

    /// <summary>These choices as instructions, to follow the system prompt.</summary>
    public string ToInstructions()
    {
        var wit = DryWit
            ? "A brief dry remark is welcome now and then, at most one in a reply and never in place of the answer. "
                + "Drop the humour entirely when the subject is serious or the user is upset."
            : "Do not joke or make wry remarks.";

        return Address is null
            ? wit
            : string.Create(CultureInfo.InvariantCulture, $"Address the user as \"{Address}\", sparingly: once in a reply at most. {wit}");
    }
}
