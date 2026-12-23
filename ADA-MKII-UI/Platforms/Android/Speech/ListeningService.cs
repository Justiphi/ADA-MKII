using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Speech;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace ADA_MKII_UI.Speech;

/// <summary>
/// Keeps hands-free listening alive with the screen off or another app in front.
///
/// Android silences the microphone of an app nobody is looking at, unless it runs
/// a foreground service of the microphone type, whose permanent notification is
/// the user's assurance that they can see what is listening and stop it. The
/// service does no listening itself: the session runs in the app's process, and
/// this is what entitles the process to keep going.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMicrophone)]
public sealed class ListeningService : Service
{
    private const string ChannelId = "ada_listening";
    private const string StopAction = "io.github.justiphi.ada.STOP_LISTENING";
    private const int NotificationId = 7100;

    private PowerManager.WakeLock? _awake;

    /// <summary>Raised when the user presses Stop on the notification.</summary>
    public static event Action? StopPressed;

    public static void Begin()
    {
        var context = global::Android.App.Application.Context;

        // Not StartForegroundService: that crashes the app if the service is
        // stopped before it gets going, and is only needed from the background,
        // where Android would refuse the microphone anyway.
        context.StartService(new Intent(context, typeof(ListeningService)));
    }

    public static void End()
    {
        var context = global::Android.App.Application.Context;
        context.StopService(new Intent(context, typeof(ListeningService)));
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction)
        {
            StopPressed?.Invoke();
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        ServiceCompat.StartForeground(
            this,
            NotificationId,
            BuildNotification(),
            // The type only exists from Android 11, and is required from 14.
            OperatingSystem.IsAndroidVersionAtLeast(30) ? (int)ForegroundService.TypeMicrophone : 0);

        // The screen being off otherwise lets the processor sleep between sounds.
        if (_awake is null && GetSystemService(PowerService) is PowerManager power)
        {
            _awake = power.NewWakeLock(WakeLockFlags.Partial, "ada:listening");
            _awake?.SetReferenceCounted(false);
            _awake?.Acquire();
        }

        // Not restarted by the system: the session it served died with the process.
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        _awake?.Release();
        _awake = null;

        base.OnDestroy();
    }

    private Notification BuildNotification()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26)
            && GetSystemService(NotificationService) is NotificationManager manager)
        {
            // Low importance: visible, silent, and separate from reminders so that
            // either can be turned down without the other.
            manager.CreateNotificationChannel(
                new NotificationChannel(ChannelId, "Hands-free listening", NotificationImportance.Low));
        }

        var open = PendingIntent.GetActivity(
            this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable);

        var stop = PendingIntent.GetService(
            this, 0, new Intent(this, typeof(ListeningService)).SetAction(StopAction), PendingIntentFlags.Immutable);

        return new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle("ADA is listening")!
            .SetContentText("Say the wake phrase, or press Stop.")!
            .SetSmallIcon(global::Android.Resource.Drawable.IcButtonSpeakNow)!
            .SetContentIntent(open)!
            .SetOngoing(true)!
            .AddAction(0, "Stop", stop)!
            .Build()!;
    }
}

/// <summary>Runs <see cref="ListeningService"/> for as long as hands-free listening is on.</summary>
public sealed class AndroidHandsFreeHost : IHandsFreeHost
{
    private const string StartKey = "ada.handsFree.startAutomatically";

    public bool StartAutomatically
    {
        get => Preferences.Default.Get(StartKey, false);
        set => Preferences.Default.Set(StartKey, value);
    }

    public bool CanEdit => true;

    public string DefaultPhrase => WakePhrase.Default;

    public event Action? StopRequested
    {
        add => ListeningService.StopPressed += value;
        remove => ListeningService.StopPressed -= value;
    }

    public void Began() => ListeningService.Begin();

    public void Ended() => ListeningService.End();
}
