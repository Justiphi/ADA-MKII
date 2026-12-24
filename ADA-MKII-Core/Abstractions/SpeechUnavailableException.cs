namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// Listening cannot happen: permission refused, no microphone, no speech model.
/// The message is written for the user and is shown to them as it stands.
/// </summary>
public sealed class SpeechUnavailableException : InvalidOperationException
{
    public SpeechUnavailableException()
    {
    }

    public SpeechUnavailableException(string message)
        : base(message)
    {
    }

    public SpeechUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
