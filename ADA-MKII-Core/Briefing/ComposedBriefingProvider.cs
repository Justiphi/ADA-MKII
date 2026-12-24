using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Calendar;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Logging;
using ADA_MKII_Core.Pipeline;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_Core.Briefing;

/// <summary>
/// Server-side <see cref="IBriefingProvider"/>: gathers the account's day from
/// the stores and hands it to <see cref="BriefingComposer"/>.
/// </summary>
public sealed class ComposedBriefingProvider(
    ICalendarStore calendar,
    INoteStore notes,
    IMemoryStore memories,
    IWeatherProvider weather,
    ISettingsStore settings,
    IAccountStore accounts,
    IAccountContext account,
    TimeProvider clock,
    ILogger<ComposedBriefingProvider> logger) : IBriefingProvider
{
    private const int NotesConsidered = 20;
    private const int MemoriesConsidered = 200;

    public async Task<BriefingDto> GetAsync(string? timeZoneId, CancellationToken cancellationToken)
    {
        var zone = RecurrenceExpander.ResolveZone(timeZoneId);
        var now = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone);
        var today = DateTime.SpecifyKind(now.Date, DateTimeKind.Unspecified);

        // Midnight to midnight in the user's zone, two days on. The offset is
        // looked up per end, since a daylight saving change can fall between them.
        var from = new DateTimeOffset(today, zone.GetUtcOffset(today));
        var to = new DateTimeOffset(today.AddDays(2), zone.GetUtcOffset(today.AddDays(2)));

        // One at a time on purpose: the stores share a DbContext, which does not
        // allow concurrent queries.
        var persona = await Persona.LoadAsync(settings, cancellationToken);
        var address = persona.Address ?? (await accounts.GetAsync(account.AccountId, cancellationToken))?.DisplayName;

        return BriefingComposer.Compose(new BriefingInputs(
            now,
            zone,
            address,
            persona.DryWit,
            await calendar.ListOccurrencesAsync(from, to, cancellationToken),
            await GetWeatherAsync(cancellationToken),
            await notes.ListAsync(NotesConsidered, cancellationToken),
            await memories.ListRecentAsync(MemoriesConsidered, cancellationToken)));
    }

    /// <summary>
    /// A third-party outage costs the weather line and nothing else. Every
    /// failure is caught because the ways a resilient HTTP call can give up are
    /// not worth enumerating here; only the caller's own cancellation passes.
    /// </summary>
    private async Task<WeatherDto?> GetWeatherAsync(CancellationToken cancellationToken)
    {
        try
        {
            var location = await settings.GetAsync<string>(SettingKeys.WeatherLocation, cancellationToken);
            return await weather.GetForecastAsync(location, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            CoreLog.BriefingWithoutWeather(logger, ex);
            return null;
        }
    }
}
