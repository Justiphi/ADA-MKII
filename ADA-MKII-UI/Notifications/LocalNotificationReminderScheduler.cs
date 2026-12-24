using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Alerts;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Logging;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AndroidOption;

namespace ADA_MKII_UI.Notifications;

/// <summary>
/// Device reminders via Plugin.LocalNotification.
///
/// Once handed over, the OS owns these: they fire with ADA closed and the phone
/// offline, which is the whole reason reminders are scheduled locally rather
/// than pushed. See <c>ReminderSync</c> for why that needs no cache of our own.
///
/// **Known limit: alarms do not survive a reboot.** The package ships no
/// BOOT_COMPLETED receiver, and Android clears AlarmManager entries when the
/// device restarts. Reminders resume as soon as the app is next opened. Fixing
/// it properly means a boot receiver that re-schedules from a stored copy - and
/// that *would* be the local cache this design has so far avoided, so it is a
/// deliberate trade rather than an oversight.
/// </summary>
public sealed class LocalNotificationReminderScheduler(ILogger<LocalNotificationReminderScheduler> logger)
    : IReminderScheduler
{
    /// <summary>
    /// A ceiling on pending alarms. Android starts dropping them well before
    /// this, and a daily series over the sync horizon is the realistic way to
    /// approach it.
    /// </summary>
    private const int MaxPending = 200;

    public bool IsSupported => LocalNotificationCenter.Current.IsSupported;

    public async Task<bool> RequestPermissionAsync(CancellationToken cancellationToken)
    {
        if (!IsSupported)
        {
            return false;
        }

        var permission = new NotificationPermission { AskPermission = true };

        // Already granted is the common case, and re-asking would be rude; the
        // package returns true without prompting when it can.
        return await LocalNotificationCenter.Current.AreNotificationsEnabled(permission)
            || await LocalNotificationCenter.Current.RequestNotificationPermission(permission);
    }

    public async Task<int> SyncAsync(
        IReadOnlyList<EventOccurrenceDto> occurrences,
        IReadOnlyList<AlarmDto> alarms,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occurrences);
        ArgumentNullException.ThrowIfNull(alarms);

        if (!IsSupported)
        {
            return 0;
        }

        // Cleared and rebuilt wholesale. An occurrence has no id of its own - it
        // is derived from a series and a start - so anything cancelled or moved
        // could not be found again to remove individually.
        LocalNotificationCenter.Current.CancelAll();

        var exact = CanBeExact();
        var now = DateTimeOffset.UtcNow;

        // A reminder whose lead time has already passed would fire instantly and
        // look like a bug. The event itself is still ahead, so this is ordinary for
        // anything starting within the next few minutes.
        var pending = occurrences.Select(o => (At: o.StartsUtc.AddMinutes(-o.ReminderMinutesBefore), Request: For(o, exact)))
            .Concat(alarms.Select(a => (At: a.DueUtc, Request: For(a, exact))))
            .Where(p => p.At > now)
            .OrderBy(p => p.At)
            .Take(MaxPending)
            .ToList();

        foreach (var (at, request) in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Local time, because that is what the scheduler expects and what the
            // device's own clock is set to.
            request.Schedule.NotifyTime = at.LocalDateTime;

            await LocalNotificationCenter.Current.Show(request);
        }

        ReminderLog.RemindersScheduled(logger, pending.Count, occurrences.Count + alarms.Count);

        return pending.Count;
    }

    private static NotificationRequest For(EventOccurrenceDto occurrence, bool exact) => new()
    {
        NotificationId = IdFor(occurrence.EventId, occurrence.StartsUtc),
        Title = occurrence.Title,
        Description = DescribeWhen(occurrence),
        Schedule = new NotificationRequestSchedule
        {
            Android = new AndroidScheduleOptions
            {
                ScheduleMode = exact ? AndroidScheduleMode.ExactAllowWhileIdle : AndroidScheduleMode.InexactAllowWhileIdle,
            },
        },
        Android = new AndroidOptions
        {
            ChannelId = ReminderChannelId,
            LaunchAppWhenTapped = true,
        },
    };

    private static NotificationRequest For(AlarmDto alarm, bool exact) => new()
    {
        NotificationId = IdFor(alarm.Id, alarm.DueUtc),
        Title = AlertText.Name(alarm, TimeZoneInfo.Local),
        Description = alarm.Kind == AlarmKind.Timer ? "Time is up." : alarm.DueUtc.ToLocalTime().ToString("HH:mm", null),
        CategoryType = NotificationCategoryType.Alarm,
        Schedule = new NotificationRequestSchedule
        {
            Android = new AndroidScheduleOptions
            {
                // The one kind that is never held back to save battery, however long
                // the phone has been lying still.
                ScheduleMode = exact ? AndroidScheduleMode.AlarmClock : AndroidScheduleMode.InexactAllowWhileIdle,
            },
        },
        Android = new AndroidOptions
        {
            ChannelId = AlarmChannelId,
            LaunchAppWhenTapped = true,
        },
    };

    /// <summary>
    /// Whether Android will honour an exact time. Checked, because asking for one
    /// without permission throws, and Android 12 lets the user take it away. Late
    /// is better than never.
    /// </summary>
    private static bool CanBeExact()
    {
#if ANDROID
        return !OperatingSystem.IsAndroidVersionAtLeast(31)
            || (Android.App.Application.Context.GetSystemService(Android.Content.Context.AlarmService)
                as Android.App.AlarmManager)?.CanScheduleExactAlarms() == true;
#else
        return true;
#endif
    }

    /// <summary>The channel reminders are delivered on. Created at startup.</summary>
    public const string ReminderChannelId = "ada_reminders";

    /// <summary>Timers and alarms, apart so that they can be made louder than reminders, or left on alone.</summary>
    public const string AlarmChannelId = "ada_alarms";

    /// <summary>
    /// A stable id per occurrence, so a re-sync that produces the same reminder
    /// replaces it rather than stacking a duplicate. Series id and start
    /// together are what identify an occurrence; the mask keeps it inside the
    /// positive int range the platform requires.
    /// </summary>
    private static int IdFor(Guid series, DateTimeOffset at) => HashCode.Combine(series, at) & int.MaxValue;

    private static string DescribeWhen(EventOccurrenceDto occurrence)
    {
        var local = occurrence.StartsUtc.ToLocalTime();

        var when = occurrence.IsAllDay
            ? local.ToString("dddd d MMMM", null)
            : local.ToString("HH:mm", null);

        return string.IsNullOrWhiteSpace(occurrence.Location)
            ? when
            : $"{when} — {occurrence.Location}";
    }
}

/// <summary>Source-generated logging, per the CA1848 policy.</summary>
internal static partial class ReminderLog
{
    [LoggerMessage(
        EventId = 5000,
        Level = LogLevel.Information,
        Message = "Scheduled {Scheduled} of {Candidates} upcoming reminders.")]
    public static partial void RemindersScheduled(ILogger logger, int scheduled, int candidates);
}
