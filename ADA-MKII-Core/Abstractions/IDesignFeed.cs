using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// Changes to designs as they happen, whichever device or voice made them. This is
/// what lets someone talk to ADA on a phone and watch the model grow on a PC.
/// </summary>
public interface IDesignFeed
{
    /// <summary>
    /// Yields null once connected, then every change until cancelled. Being
    /// connected also tells ADA which design "it" is.
    /// </summary>
    /// <param name="open">The design on screen, if any.</param>
    IAsyncEnumerable<DesignEvent?> WatchAsync(Guid? open, CancellationToken cancellationToken);

    /// <summary>Tells ADA what "this" means.</summary>
    Task SelectAsync(DesignSelection selection, CancellationToken cancellationToken);
}
