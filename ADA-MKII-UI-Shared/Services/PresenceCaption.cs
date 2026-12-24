using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_UI_Shared.Services;

/// <summary>The words that go with each state, in one place so every display agrees.</summary>
public static class PresenceCaption
{
    /// <summary>Null when idle: there is nothing to announce.</summary>
    public static string? For(AssistantPresence presence)
    {
        ArgumentNullException.ThrowIfNull(presence);

        return presence.Detail ?? presence.State switch
        {
            VoiceSessionState.Listening => "Listening",
            VoiceSessionState.Thinking => "Thinking",
            VoiceSessionState.Speaking => "Speaking",
            _ => null,
        };
    }
}
