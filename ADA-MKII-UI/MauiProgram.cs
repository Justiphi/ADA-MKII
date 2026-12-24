using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Glasses;
using ADA_MKII_Core.Speech;
using ADA_MKII_UI.Auth;
#if ROKID
using ADA_MKII_UI.Glasses;
#endif
using ADA_MKII_UI.Notifications;
using ADA_MKII_UI.Speech;
using ADA_MKII_UI_Shared;
using ADA_MKII_UI_Shared.Speech;
using Plugin.LocalNotification;
using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_UI;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .UseLocalNotification(notifications =>
                // Two channels, so Android's per-channel settings let the user
                // silence reminders without silencing timers and alarms.
                notifications.AddAndroid(android => android.AddChannel(
                    new Plugin.LocalNotification.Core.Models.AndroidOption.AndroidNotificationChannelRequest
                    {
                        Id = LocalNotificationReminderScheduler.ReminderChannelId,
                        Name = "Reminders",
                        Description = "Calendar events and reminders from ADA.",
                    }).AddChannel(
                    new Plugin.LocalNotification.Core.Models.AndroidOption.AndroidNotificationChannelRequest
                    {
                        Id = LocalNotificationReminderScheduler.AlarmChannelId,
                        Name = "Timers and alarms",
                        Description = "Timers and alarms set through ADA.",
                        Importance = Plugin.LocalNotification.Core.Models.AndroidOption.AndroidImportance.High,
                        EnableVibration = true,
                    })))
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                fonts.AddFont("SegoeUI-Semibold.ttf", "SegoeSemibold");
                fonts.AddFont("FluentSystemIcons-Regular.ttf", "FluentUI");
            });

        builder.Services.AddMauiBlazorWebView();

        // The same UI as the web head, over the same abstractions. This project
        // supplies only what is device-specific.
        builder.Services.AddSingleton<IServerAddressProvider, PreferencesServerAddressProvider>();
        builder.Services.AddAdaClient();
        builder.Services.AddSingleton<ISessionStore, SecureStorageSessionStore>();
        builder.Services.AddAdaSharedUi();

        // Reminders. Only this head can schedule anything the OS will deliver
        // while the app is closed; the web head composes NullReminderScheduler.
        builder.Services.AddSingleton<IReminderScheduler, LocalNotificationReminderScheduler>();

        // Voice. Synthesis uses MAUI Essentials and works today.
        builder.Services.AddSingleton<ITextToSpeechService, MauiTextToSpeechService>();

        // Recognition: microphone + engine, composed by Core. Swapping Whisper for
        // Azure Speech later means changing this one registration - nothing above
        // ISpeechRecognitionEngine knows which engine is in use.
#if ANDROID
        // Saving a 3D model. Registered after AddAdaSharedUi, so it wins.
        builder.Services.AddSingleton<IFileShare, ADA_MKII_UI.Files.AndroidFileShare>();
        builder.Services.AddSingleton<IPhotoCamera, AndroidPhotoCamera>();
#endif

#if ROKID
        // Rokid glasses, whose microphone takes over from the phone's while worn.
        builder.Services.AddSingleton<IGlasses, RokidGlasses>();
        builder.Services.AddSingleton<MauiMicrophone>();
        builder.Services.AddSingleton<IMicrophone>(provider => new RoutedMicrophone(
            provider.GetRequiredService<MauiMicrophone>(),
            provider.GetRequiredService<IGlasses>()));
#else
        builder.Services.AddSingleton<IMicrophone, MauiMicrophone>();
#endif
        builder.Services.AddSingleton(new SegmenterOptions());

        // The engine is shared with the web head; only the model location is
        // ours to decide, because only this head knows where it may write.
        builder.Services.AddSingleton(new WhisperOptions(
            Path.Combine(FileSystem.AppDataDirectory, "speech")));

        builder.Services.AddSingleton<ISpeechRecognitionEngine, WhisperRecognitionEngine>();
        builder.Services.AddSingleton<ISpeechToTextService, EngineSpeechToTextService>();

        // Hands-free. The session itself is shared UI state; the head says what it
        // takes to keep listening on this kind of device.
        builder.Services.AddSingleton<IUtteranceSource, MicrophoneUtteranceSource>();
#if ANDROID
        builder.Services.AddSingleton<IHandsFreeHost, AndroidHandsFreeHost>();
#else
        builder.Services.AddSingleton<IHandsFreeHost>(new PassiveHandsFreeHost());
#endif

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
