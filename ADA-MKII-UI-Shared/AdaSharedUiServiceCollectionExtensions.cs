using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Alerts;
using ADA_MKII_Core.Files;
using ADA_MKII_Core.Glasses;
using ADA_MKII_Core.Pictures;
using ADA_MKII_Core.Speech;
using ADA_MKII_UI_Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_UI_Shared;

/// <summary>
/// Shared UI composition root, composed by both heads. Registers only UI-level
/// services: the data, auth and pipeline abstractions come from AddAdaClient,
/// which is what keeps this project free of any knowledge of transport or storage.
/// </summary>
public static class AdaSharedUiServiceCollectionExtensions
{
    public static IServiceCollection AddAdaSharedUi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Scoped, not singleton: on the web head one Blazor circuit is one user,
        // and a singleton would leak an account across browser sessions.
        services.AddScoped<SessionState>();
        services.AddScoped<VoicePreferences>();
        services.AddScoped<AssistantPresence>();

        // Scoped for the same reason: the zone belongs to whoever is looking at
        // this circuit, not to the process.
        services.AddScoped<TimeZoneState>();

        // Fetches upcoming reminders and hands them to whatever the head
        // registered as IReminderScheduler - the real one on MAUI, a no-op
        // elsewhere. Scoped, because it reads the signed-in account's calendar.
        services.AddScoped<ReminderSync>();

        // A server address handed to the app from outside, such as by a link.
        services.TryAddSingleton<ServerInvitation>();

        // PC requests waiting for approval, shown by the shell on every page.
        services.AddScoped<PcApprovals>();

        // Pages date things against this rather than DateTimeOffset.UtcNow, per
        // the in-box TimeProvider convention. A head may already have registered
        // one, so do not displace it.
        services.TryAddSingleton(TimeProvider.System);

        // Hands-free conversation. Speech implementations themselves are supplied
        // by each head, never by this project. The pipeline is resolved per turn
        // because a typed client keeps the server address it was created with, and
        // this session outlives a change of address.
        services.AddScoped(provider => new HandsFreeSession(
            provider.GetRequiredService<IUtteranceSource>(),
            provider.GetRequiredService<ITextToSpeechService>(),
            provider.GetRequiredService<IAssistantPipeline>,
            provider.GetRequiredService<IHandsFreeHost>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<HandsFreeSession>>()));
        services.AddScoped<HandsFree>();

        // A head that can open the camera itself registers its own.
        services.TryAddSingleton<IPhotoCamera, NullPhotoCamera>();

        // Speaking up unasked. Resolved per use for the same reason as the pipeline.
        services.AddScoped<IAnnouncer, Announcer>();
        services.AddScoped(provider => new AlertWatch(
            () => new AlertSources(
                provider.GetRequiredService<IAlarmStore>(),
                provider.GetRequiredService<ICalendarStore>(),
                provider.GetRequiredService<IBriefingProvider>(),
                provider.GetRequiredService<ISettingsStore>()),
            provider.GetRequiredService<IAnnouncer>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<AlertWatch>>()));

        // Heads whose web view cannot download files register their own.
        services.TryAddSingleton<IFileShare, NullFileShare>();

        // Smart glasses. Heads that can reach a pair register their own IGlasses.
        services.TryAddSingleton<IGlasses, NullGlasses>();
        services.AddScoped<GlassesDisplay>();

        // The engine is absent on a head whose recognition is the browser's.
        services.AddScoped(provider => new GlassesCheck(
            provider.GetRequiredService<IGlasses>(),
            provider.GetService<ISpeechRecognitionEngine>(),
            provider.GetRequiredService<TimeProvider>()));

        return services;
    }
}
