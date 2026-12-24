namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// What a device contributes to hands-free listening beyond a microphone:
/// permission to keep going in the background, and whether to start by itself.
///
/// Device-local on purpose. Settings follow the account, and a phone that listens
/// should not make every browser the user signs in to start listening too.
/// </summary>
public interface IHandsFreeHost
{
    /// <summary>Whether listening begins as soon as ADA opens on this device.</summary>
    bool StartAutomatically { get; set; }

    /// <summary>False where <see cref="StartAutomatically"/> is not the user's to change.</summary>
    bool CanEdit { get; }

    /// <summary>The wake phrase when the account has not chosen one.</summary>
    string DefaultPhrase { get; }

    /// <summary>
    /// Raised when the user ended listening from outside the app, such as from
    /// the Android notification.
    /// </summary>
    event Action? StopRequested;

    /// <summary>Called once the microphone is permitted, before it opens. Android starts its foreground service here.</summary>
    void Began();

    /// <summary>Called once listening has ended, however it ended, even if it never <see cref="Began"/>.</summary>
    void Ended();
}
