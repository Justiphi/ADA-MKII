using System.Globalization;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Briefing;

/// <summary>Everything a briefing is made from.</summary>
/// <param name="LocalNow">Now, carrying the offset of <paramref name="Zone"/>.</param>
/// <param name="Zone">The user's zone.</param>
/// <param name="Address">What to call the user, or blank for no name at all.</param>
/// <param name="DryWit">Whether remarks are allowed alongside the facts.</param>
/// <param name="Occurrences">Events from the start of today to the end of tomorrow.</param>
/// <param name="Weather">Null when unavailable; the briefing then says nothing about it.</param>
/// <param name="Notes">Recent notes, newest first.</param>
/// <param name="Memories">What ADA knows about the user.</param>
public sealed record BriefingInputs(
    DateTimeOffset LocalNow,
    TimeZoneInfo Zone,
    string? Address,
    bool DryWit,
    IReadOnlyList<EventOccurrenceDto> Occurrences,
    WeatherDto? Weather,
    IReadOnlyList<NoteDto> Notes,
    IReadOnlyList<MemoryDto> Memories);

/// <summary>
/// Turns a day into a few spoken sentences.
///
/// Written by rule rather than by the model, for three reasons: it is on screen
/// every time the app opens, so it must be instant; it must not spend the
/// month's token budget on being opened; and it works before any AI provider is
/// set up. Asking ADA for a briefing in conversation still goes through the
/// model, which gets this text from a tool and delivers it in its own words.
///
/// Pure, so the wording can be checked at any hour without waiting for it.
/// </summary>
public static class BriefingComposer
{
    /// <summary>From this hour, what matters is tomorrow.</summary>
    private const int EveningHour = 17;

    /// <summary>Close enough that "in 25 minutes" is more useful than a clock time.</summary>
    private static readonly TimeSpan Imminent = TimeSpan.FromHours(1);

    /// <summary>A note older than this is no longer news.</summary>
    private static readonly TimeSpan RecentNote = TimeSpan.FromHours(24);

    private const int RainWorthMentioning = 50;
    private const int EventsNamedInFull = 3;
    private const int MemoriesMentioned = 2;

    /// <summary>
    /// Words that turn up in event titles without identifying anything, so a
    /// memory sharing one of them is a coincidence rather than a connection.
    /// </summary>
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "about", "their", "they", "user", "has", "have", "are", "was",
        "not", "his", "her", "him", "she", "you", "your", "our", "who", "when", "that", "this", "into", "over",
        "meeting", "meet", "call", "lunch", "dinner", "breakfast", "coffee", "drinks", "appointment", "visit",
        "catch", "catchup", "session", "review", "work", "home", "office", "online", "room", "street", "road",
        "new", "day", "week", "weekly", "daily", "monthly", "morning", "afternoon", "evening", "night", "time",
        "pick", "drop", "get", "see", "off", "out", "all", "one", "two",
    };

    public static BriefingDto Compose(BriefingInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var now = inputs.LocalNow;
        var today = now.Date;

        var events = inputs.Occurrences
            .Select(o => new LocalEvent(o, Local(o.StartsUtc, inputs.Zone), Local(o.EndsUtc, inputs.Zone)))
            .OrderBy(e => e.Start)
            .ToList();

        var todays = events.Where(e => e.CoversDay(today)).ToList();
        var tomorrows = events.Where(e => e.Start.Date == today.AddDays(1)).ToList();
        var ahead = todays.Where(e => !e.IsAllDay && e.Start > now).ToList();

        var lines = new List<BriefingLineDto>();

        AddSchedule(lines, inputs, todays, ahead);
        AddConflict(lines, inputs, todays);
        AddMemories(lines, inputs, [.. ahead, .. todays.Where(e => e.IsAllDay)]);
        AddWeather(lines, inputs);
        AddNotes(lines, inputs);

        if (now.Hour >= EveningHour || ahead.Count == 0)
        {
            AddTomorrow(lines, tomorrows);
        }

        return new BriefingDto(Greeting(now, inputs.Address), lines, now.ToUniversalTime());
    }

    private static string Greeting(DateTimeOffset now, string? address)
    {
        var greeting = now.Hour switch
        {
            < 5 => "You are up late",
            < 12 => "Good morning",
            < 18 => "Good afternoon",
            _ => "Good evening",
        };

        return string.IsNullOrWhiteSpace(address) ? $"{greeting}." : $"{greeting}, {address.Trim()}.";
    }

    private static void AddSchedule(
        List<BriefingLineDto> lines,
        BriefingInputs inputs,
        List<LocalEvent> todays,
        List<LocalEvent> ahead)
    {
        var now = inputs.LocalNow;

        foreach (var current in todays.Where(e => !e.IsAllDay && e.Start <= now && e.End > now))
        {
            lines.Add(new(BriefingTopic.Schedule, $"{current.Title} is under way until {Clock(current.End)}."));
        }

        var allDay = todays.Where(e => e.IsAllDay).Select(e => e.Title).ToList();

        if (allDay.Count > 0)
        {
            lines.Add(new(BriefingTopic.Schedule, $"Today is marked for {Join(allDay)}."));
        }

        if (ahead.Count == 0)
        {
            if (lines.Count == 0)
            {
                lines.Add(new(BriefingTopic.Schedule, todays.Count > 0
                    ? "That is everything on today's calendar."
                    : "Nothing is scheduled today." + Remark(lines, inputs, FreeDayRemarks)));
            }

            return;
        }

        var first = ahead[0];

        if (first.Start - now <= Imminent)
        {
            var minutes = Math.Max(1, (int)Math.Round((first.Start - now).TotalMinutes));

            lines.Add(new(BriefingTopic.Attention, string.Create(
                CultureInfo.InvariantCulture,
                $"{first.Title} starts in {Count(minutes, "minute")}{Place(first)}.")));

            var rest = ahead.Skip(1).ToList();

            if (rest.Count > 0)
            {
                lines.Add(new(BriefingTopic.Schedule, $"After that, {Listing(rest)}."));
            }

            return;
        }

        var things = ahead.Count == 1 ? "One thing" : $"{Number(ahead.Count)} things";
        var when = ahead.Count == todays.Count(e => !e.IsAllDay) ? "on the calendar today" : "still to come today";

        lines.Add(new(BriefingTopic.Schedule, $"{things} {when}: {Listing(ahead)}."));
    }

    /// <summary>
    /// Two timed events that overlap, the first such pair only. One collision is
    /// worth interrupting for; a list of them is the calendar page's job.
    /// </summary>
    private static void AddConflict(List<BriefingLineDto> lines, BriefingInputs inputs, List<LocalEvent> todays)
    {
        var timed = todays.Where(e => !e.IsAllDay && e.End > inputs.LocalNow).ToList();

        for (var i = 0; i < timed.Count; i++)
        {
            for (var j = i + 1; j < timed.Count; j++)
            {
                if (timed[j].Start < timed[i].End && timed[i].Start < timed[j].End)
                {
                    lines.Add(new(
                        BriefingTopic.Attention,
                        $"{timed[i].Title} and {timed[j].Title} overlap at {Clock(timed[j].Start)}."
                            + Remark(lines, inputs, ConflictRemarks)));

                    return;
                }
            }
        }
    }

    /// <summary>
    /// Connects what ADA knows to what is coming up: a memory that names the same
    /// person or place as an event. This is the part a calendar cannot do.
    /// </summary>
    private static void AddMemories(List<BriefingLineDto> lines, BriefingInputs inputs, List<LocalEvent> relevant)
    {
        var used = new HashSet<Guid>();

        foreach (var upcoming in relevant)
        {
            if (used.Count >= MemoriesMentioned)
            {
                return;
            }

            var words = Words($"{upcoming.Title} {upcoming.Location}");
            var match = inputs.Memories.FirstOrDefault(m => !used.Contains(m.Id) && Words(m.Content).Overlaps(words));

            if (match is null)
            {
                continue;
            }

            used.Add(match.Id);
            lines.Add(new(BriefingTopic.Memory, $"Worth remembering before {upcoming.Title}: {Sentence(match.Content)}"));
        }
    }

    private static void AddWeather(List<BriefingLineDto> lines, BriefingInputs inputs)
    {
        if (inputs.Weather is not { } weather)
        {
            return;
        }

        var now = inputs.LocalNow;
        var today = DateOnly.FromDateTime(now.Date);
        var current = Degrees(weather.Current.TemperatureC);

        // The town alone: "Tauranga, New Zealand" is a label, not how anyone
        // refers to where they live.
        var town = weather.Location.Split(',')[0].Trim();
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"It is {Count(current, "degree")} and {weather.Current.Summary} in {town}");

        var evening = now.Hour >= EveningHour;
        var day = weather.Forecast.FirstOrDefault(f => f.Date == (evening ? today.AddDays(1) : today));

        if (day is null)
        {
            lines.Add(new(BriefingTopic.Weather, $"{text}."));
            return;
        }

        var high = Degrees(day.MaxC);

        if (evening)
        {
            text += string.Create(CultureInfo.InvariantCulture, $". Tomorrow should reach {high}");
        }
        else if (high > current)
        {
            text += string.Create(CultureInfo.InvariantCulture, $", heading for {high}");
        }

        if (day.PrecipitationChancePercent >= RainWorthMentioning)
        {
            text += string.Create(
                CultureInfo.InvariantCulture,
                $", with a {day.PrecipitationChancePercent} percent chance of rain.");
            text += Remark(lines, inputs, RainRemarks);
        }
        else
        {
            text += ".";
        }

        lines.Add(new(BriefingTopic.Weather, text));
    }

    private static void AddNotes(List<BriefingLineDto> lines, BriefingInputs inputs)
    {
        var recent = inputs.Notes.Where(n => inputs.LocalNow - n.UpdatedUtc <= RecentNote).ToList();

        if (recent.Count == 0)
        {
            return;
        }

        var latest = string.IsNullOrWhiteSpace(recent[0].Title) ? recent[0].Content : recent[0].Title;

        lines.Add(new(BriefingTopic.Note, recent.Count == 1
            ? $"You left yourself a note: {Sentence(Shorten(latest))}"
            : $"You have {Number(recent.Count).ToLowerInvariant()} notes from the last day. The latest: {Sentence(Shorten(latest))}"));
    }

    private static void AddTomorrow(List<BriefingLineDto> lines, List<LocalEvent> tomorrows)
    {
        if (tomorrows.Count == 0)
        {
            lines.Add(new(BriefingTopic.Schedule, "Tomorrow is clear."));
            return;
        }

        var timed = tomorrows.Where(e => !e.IsAllDay).ToList();

        lines.Add(new(BriefingTopic.Schedule, timed.Count == 0
            ? $"Tomorrow is marked for {Join([.. tomorrows.Select(e => e.Title)])}."
            : $"Tomorrow starts with {timed[0].Title} at {Clock(timed[0].Start)}{Place(timed[0])}."));
    }

    // ---- Remarks -----------------------------------------------------------
    //
    // At most one per briefing, always after the fact and never instead of it, and
    // chosen by date so the same day reads the same however often it is opened.

    private static readonly string[] FreeDayRemarks =
    [
        "I would enjoy it before someone notices.",
        "A rare thing. I shall say nothing to anyone.",
        "I trust you will find something to fill it.",
    ];

    private static readonly string[] ConflictRemarks =
    [
        "Even you cannot attend both.",
        "One of them will have to be disappointed.",
        "I would settle that before they do.",
    ];

    private static readonly string[] RainRemarks =
    [
        "A coat would be the wiser choice.",
        "I would not trust that sky.",
        "The umbrella finally has a purpose.",
    ];

    private static string Remark(List<BriefingLineDto> lines, BriefingInputs inputs, string[] remarks)
    {
        var made = FreeDayRemarks.Concat(ConflictRemarks).Concat(RainRemarks);

        return !inputs.DryWit || lines.Any(l => made.Any(m => l.Text.EndsWith(m, StringComparison.Ordinal)))
            ? string.Empty
            : " " + remarks[inputs.LocalNow.DayOfYear % remarks.Length];
    }

    // ---- Wording -----------------------------------------------------------

    private static string Listing(List<LocalEvent> events)
    {
        // A place reads as another item once there is a list for it to sit in.
        if (events.Count == 1)
        {
            return $"{events[0].Title} at {Clock(events[0].Start)}{Place(events[0])}";
        }

        var named = events.Take(EventsNamedInFull)
            .Select(e => $"{e.Title} at {Clock(e.Start)}")
            .ToList();

        var more = events.Count - named.Count;

        if (more > 0)
        {
            named.Add($"{Number(more).ToLowerInvariant()} more after that");
        }

        return Join(named);
    }

    private static string Join(List<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}",
    };

    private static string Place(LocalEvent e) =>
        string.IsNullOrWhiteSpace(e.Location) ? string.Empty : $", {e.Location.Trim()}";

    /// <summary>"9 am", "9:30 am". A speech engine reads both correctly; "09:00" it does not.</summary>
    internal static string Clock(DateTimeOffset time)
    {
        if (time is { Minute: 0, Hour: 0 or 12 })
        {
            return time.Hour == 0 ? "midnight" : "noon";
        }

        var suffix = time.Hour < 12 ? "am" : "pm";
        var hour = time.Hour % 12 == 0 ? 12 : time.Hour % 12;

        return time.Minute == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hour} {suffix}")
            : string.Create(CultureInfo.InvariantCulture, $"{hour}:{time.Minute:00} {suffix}");
    }

    internal static string Count(int value, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $"{value} {unit}{(Math.Abs(value) == 1 ? string.Empty : "s")}");

    private static string Number(int value) => value switch
    {
        1 => "One",
        2 => "Two",
        3 => "Three",
        4 => "Four",
        5 => "Five",
        6 => "Six",
        7 => "Seven",
        8 => "Eight",
        9 => "Nine",
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    private static int Degrees(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static string Sentence(string text)
    {
        var trimmed = text.Trim();

        return trimmed.Length > 0 && ".!?…".Contains(trimmed[^1], StringComparison.Ordinal) ? trimmed : $"{trimmed}.";
    }

    /// <summary>First line only, and bounded: a note can be any length, a briefing cannot.</summary>
    private static string Shorten(string text)
    {
        const int limit = 90;

        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length <= limit ? line : string.Concat(line.AsSpan(0, limit).TrimEnd(), "…");
    }

    private static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var start = -1;

        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetter(text[i]))
            {
                start = start < 0 ? i : start;
                continue;
            }

            if (start >= 0 && i - start >= 3 && !CommonWords.Contains(text[start..i]))
            {
                words.Add(text[start..i]);
            }

            start = -1;
        }

        return words;
    }

    private static DateTimeOffset Local(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(instant, zone);

    private sealed record LocalEvent(EventOccurrenceDto Source, DateTimeOffset Start, DateTimeOffset End)
    {
        public string Title => Source.Title.Trim();

        public string? Location => Source.Location;

        public bool IsAllDay => Source.IsAllDay;

        /// <summary>
        /// Whether any of the event falls on this day. An event ending exactly at
        /// midnight belongs to the day before.
        /// </summary>
        public bool CoversDay(DateTime day) =>
            Start.Date == day || (Start.Date < day && End.DateTime > day);
    }
}
