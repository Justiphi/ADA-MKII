using Microsoft.Extensions.Logging;

namespace ADA_MKII_Core.Logging;

/// <summary>
/// Source-generated log messages for Core. Note what is absent: no message
/// content is ever logged, only shapes and counts.
/// </summary>
internal static partial class CoreLog
{
    [LoggerMessage(
        EventId = 2000,
        Level = LogLevel.Warning,
        Message = "Monthly token budget exhausted: {Used} of {Budget} tokens used. Refusing the turn.")]
    public static partial void BudgetExhausted(ILogger logger, long used, long budget);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Information,
        Message = "Tool {Tool} invoked.")]
    public static partial void ToolInvoked(ILogger logger, string tool);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Warning,
        Message = "Tool loop hit its ceiling of {Limit} iterations; answering with what the model had.")]
    public static partial void ToolLoopExhausted(ILogger logger, int limit);

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Warning,
        Message = "The weather could not be fetched; the briefing leaves it out.")]
    public static partial void BriefingWithoutWeather(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "Turn complete on {Provider}/{Model}: {TokensIn} in, {TokensOut} out, {HistoryCount} history messages.")]
    public static partial void TurnComplete(
        ILogger logger,
        string provider,
        string model,
        int tokensIn,
        int tokensOut,
        int historyCount);

    [LoggerMessage(
        EventId = 2010,
        Level = LogLevel.Error,
        Message = "Hands-free listening failed.")]
    public static partial void HandsFreeFailed(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 2011,
        Level = LogLevel.Warning,
        Message = "Listening was interrupted; attempt {Attempt} to resume.")]
    public static partial void ListeningRetried(ILogger logger, Exception exception, int attempt);

    [LoggerMessage(
        EventId = 2020,
        Level = LogLevel.Warning,
        Message = "The glasses could not be drawn on.")]
    public static partial void GlassesNotDrawn(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 2030,
        Level = LogLevel.Warning,
        Message = "Watching for timers and events hit a problem; carrying on.")]
    public static partial void AlertWatchFailed(ILogger logger, Exception exception);
}
