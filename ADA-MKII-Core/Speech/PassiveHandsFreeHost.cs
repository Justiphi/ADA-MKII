using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// A host with nothing to do in the background: a browser tab or a desktop
/// window. Whether to start by itself is fixed by whoever deployed it, which is
/// how a smart mirror listens from boot.
/// </summary>
public sealed class PassiveHandsFreeHost(bool startAutomatically = false, string? phrase = null) : IHandsFreeHost
{
    public bool StartAutomatically
    {
        get => startAutomatically;
        set => throw new NotSupportedException("This host is configured by its operator.");
    }

    public bool CanEdit => false;

    public string DefaultPhrase { get; } = string.IsNullOrWhiteSpace(phrase) ? WakePhrase.Default : phrase;

    public event Action? StopRequested
    {
        add { }
        remove { }
    }

    public void Began()
    {
    }

    public void Ended()
    {
    }
}
