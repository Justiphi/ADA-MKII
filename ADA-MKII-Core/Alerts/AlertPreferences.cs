using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Alerts;

/// <summary>
/// When ADA may speak without being spoken to. Timers and alarms are not covered:
/// the user asked for each of those, so they always sound.
/// </summary>
public sealed record AlertPreferences
{
    /// <summary>Whether she speaks up by herself at all.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Whether the day's briefing is read out in the morning. Off until asked for.</summary>
    public bool Briefing { get; init; }

    public TimeOnly BriefingAt { get; init; } = new(7, 30);

    public bool QuietHours { get; init; } = true;

    public TimeOnly QuietFrom { get; init; } = new(22, 0);

    public TimeOnly QuietTo { get; init; } = new(7, 0);

    /// <summary>Asked for by "don't disturb me for an hour".</summary>
    public DateTimeOffset? MutedUntilUtc { get; init; }

    /// <summary>Whether she may speak up by herself at this moment.</summary>
    public bool MaySpeakAt(DateTimeOffset localNow)
    {
        if (!Enabled || localNow < MutedUntilUtc)
        {
            return false;
        }

        // IsBetween understands a range that passes midnight, and calls one that
        // starts and ends together empty.
        return !QuietHours || !TimeOnly.FromTimeSpan(localNow.TimeOfDay).IsBetween(QuietFrom, QuietTo);
    }

    public static async Task<AlertPreferences> LoadAsync(ISettingsStore settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var raw = await settings.GetAsync<string>(SettingKeys.Alerts, cancellationToken);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new AlertPreferences();
        }

        try
        {
            return JsonSerializer.Deserialize<AlertPreferences>(raw) ?? new AlertPreferences();
        }
        catch (JsonException)
        {
            // Settings can be written through the API by hand. A bad value must not
            // stop the timers.
            return new AlertPreferences();
        }
    }

    public Task SaveAsync(ISettingsStore settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.SetAsync(SettingKeys.Alerts, JsonSerializer.Serialize(this), cancellationToken);
    }
}
