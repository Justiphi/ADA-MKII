using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_UI_Shared.Services;

/// <summary>
/// What ADA is doing right now, as far as the person looking at the screen is
/// concerned.
///
/// One place, so that whatever drives the conversation - the chat page, a
/// hands-free voice loop, the briefing - only has to say which state it is in,
/// and every presence dial on screen follows. Nothing here plays or records
/// audio: this reports state, it does not cause it.
///
/// Scoped like the rest of the UI state: one circuit is one user.
/// </summary>
public sealed class AssistantPresence
{
    public event Action? Changed;

    public VoiceSessionState State { get; private set; } = VoiceSessionState.Idle;

    /// <summary>
    /// Words for the state, or null for the standard ones. Lets a tool call read
    /// "Checking your calendar" rather than a generic "Thinking".
    /// </summary>
    public string? Detail { get; private set; }

    /// <summary>Safe to call from any thread and as often as convenient; a repeat is ignored.</summary>
    public void Set(VoiceSessionState state, string? detail = null)
    {
        if (State == state && Detail == detail)
        {
            return;
        }

        State = state;
        Detail = detail;
        Changed?.Invoke();
    }
}
