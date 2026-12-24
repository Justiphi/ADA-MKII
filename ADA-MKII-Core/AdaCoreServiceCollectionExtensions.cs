using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Briefing;
using ADA_MKII_Core.Pc;
using ADA_MKII_Core.Pictures;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Tools;
using ADA_MKII_Core.Workshop;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ADA_MKII_Core;

/// <summary>Core composition root. Composed by ADA-MKII-Server.</summary>
public static class AdaCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the assistant pipeline, the tool registry and the tools
    /// themselves. The intent dispatcher still slots in alongside these.
    /// </summary>
    public static IServiceCollection AddAdaCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);

        services.AddOptions<AssistantOptions>()
            .Bind(configuration.GetSection(AssistantOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IAssistantPipeline, AssistantPipeline>();

        // Scoped, because one HTTP request is one turn: the zone set at the top
        // of a turn must not leak into anyone else's.
        services.AddScoped<AssistantTurnContext>();
        services.AddScoped<IToolRegistry, ToolRegistry>();

        // The record tools live in Core, not in ADA-MKII-API, because they are
        // not outbound: each one is a thin adapter over a Core store abstraction
        // and reaches nothing off this machine. API stays what its name promises
        // - clients we call - and is where a weather or ElevenLabs tool belongs.
        services.AddScoped<IAssistantTool, CreateNoteTool>();
        services.AddScoped<IAssistantTool, SearchNotesTool>();
        services.AddScoped<IAssistantTool, CreateEventTool>();
        services.AddScoped<IAssistantTool, ListEventsTool>();
        services.AddScoped<IAssistantTool, RememberTool>();
        services.AddScoped<IAssistantTool, RecallTool>();
        services.AddScoped<IAssistantTool, UpdateNoteTool>();
        services.AddScoped<IAssistantTool, DeleteNoteTool>();
        services.AddScoped<IAssistantTool, UpdateEventTool>();
        services.AddScoped<IAssistantTool, CancelEventTool>();
        services.AddScoped<IAssistantTool, ForgetTool>();
        services.AddScoped<IAssistantTool, BriefingTool>();

        // Pictures are held here for a few minutes and stored nowhere.
        services.AddSingleton<RecentPictures>();
        services.AddScoped<IAssistantTool, LookAgainTool>();

        // Timers, alarms and speaking up. The server only keeps them: each device
        // watches the clock for itself. See AlertWatch.
        services.AddScoped<IAssistantTool, SetTimerTool>();
        services.AddScoped<IAssistantTool, SetAlarmTool>();
        services.AddScoped<IAssistantTool, ListTimersTool>();
        services.AddScoped<IAssistantTool, CancelTimerTool>();
        services.AddScoped<IAssistantTool, SnoozeTimerTool>();
        services.AddScoped<IAssistantTool, DoNotDisturbTool>();

        services.AddScoped<IBriefingProvider, ComposedBriefingProvider>();

        // 3D modelling. The hub is the open workshops and is shared; the workshop
        // acts as whoever is signed in.
        services.AddSingleton<DesignHub>();
        services.AddScoped<DesignWorkshop>();
        services.AddScoped<ITurnGrounding>(provider => provider.GetRequiredService<DesignWorkshop>());
        services.AddScoped<IAssistantTool, BuildDesignTool>();
        services.AddScoped<IAssistantTool, ViewDesignTool>();
        services.AddScoped<IAssistantTool, UndoDesignTool>();
        services.AddScoped<IAssistantTool, DeleteDesignTool>();

        // PC control. The hub is the live connections and is shared; the service
        // is per request, because it acts as whoever is signed in.
        services.AddSingleton<PcHub>();
        services.AddScoped<PcControlService>();
        services.AddScoped<IPcControl>(provider => provider.GetRequiredService<PcControlService>());
        services.AddScoped<IAssistantTool, PcOpenAppTool>();
        services.AddScoped<IAssistantTool, PcMediaTool>();
        services.AddScoped<IAssistantTool, PcFindFilesTool>();
        services.AddScoped<IAssistantTool, PcLookTool>();
        services.AddScoped<IAssistantTool, PcOpenFileTool>();
        services.AddScoped<IAssistantTool, PcOpenWebsiteTool>();
        services.AddScoped<IAssistantTool, PcPowerTool>();

        return services;
    }
}
