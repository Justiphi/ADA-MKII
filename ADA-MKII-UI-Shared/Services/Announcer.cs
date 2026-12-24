using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Speech;

namespace ADA_MKII_UI_Shared.Services;

/// <summary>
/// Speaks up through the hands-free conversation when that is on, so that ADA can be
/// answered and interrupted as usual, and directly when it is not.
/// </summary>
public sealed class Announcer(
    HandsFreeSession session,
    ITextToSpeechService voice,
    AssistantPresence presence,
    VoicePreferences preferences,
    TimeProvider clock) : IAnnouncer
{
    /// <summary>How long a reply or a dictation on the chat page is given to finish.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public bool CanSpeak => voice.IsSupported && preferences.Enabled;

    public void AnswerWith(AlertAnswer? answer) => session.Alerts = answer;

    public async Task SayAsync(string text, CancellationToken cancellationToken)
    {
        if (await session.AnnounceAsync(text, cancellationToken))
        {
            return;
        }

        await UntilIdleAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        presence.Set(VoiceSessionState.Speaking);

        try
        {
            await voice.SpeakAsync(SpeechText.ForSpeaking(text), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            // Unless something else has started since.
            if (presence.State == VoiceSessionState.Speaking)
            {
                presence.Set(VoiceSessionState.Idle);
            }
        }
    }

    private async Task UntilIdleAsync(CancellationToken cancellationToken)
    {
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (presence.State == VoiceSessionState.Idle)
            {
                idle.TrySetResult();
            }
        }

        presence.Changed += Check;

        try
        {
            Check();
            await idle.Task.WaitAsync(Patience, clock, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            presence.Changed -= Check;
        }
    }
}
