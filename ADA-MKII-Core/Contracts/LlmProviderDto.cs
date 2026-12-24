namespace ADA_MKII_Core.Contracts;

/// <summary>
/// A model provider the operator has set up, as offered to a user choosing one.
///
/// Deliberately says nothing about where the provider lives or whether it has a
/// key: a client picks by name, and the server alone knows what that name means.
/// </summary>
/// <param name="Name">What the user picks, and what <see cref="SettingKeys.Provider"/> stores.</param>
/// <param name="DefaultModel">Used when the user names no model. Null means they must name one.</param>
/// <param name="Models">Suggestions for the model box. Not a restriction.</param>
public sealed record LlmProviderDto(string Name, string? DefaultModel, IReadOnlyList<string> Models);
