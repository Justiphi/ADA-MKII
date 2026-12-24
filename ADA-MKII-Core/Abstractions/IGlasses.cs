using ADA_MKII_Core.Glasses;

namespace ADA_MKII_Core.Abstractions;

public enum GlassesState
{
    Off = 0,
    Connecting = 1,

    /// <summary>Everything on this device is in place, but the glasses themselves are out of reach or asleep.</summary>
    Waiting = 2,

    /// <summary>The lens can be drawn on and the microphone opened.</summary>
    Ready = 3,
}

/// <summary>
/// Smart glasses worn by the user and reached through this device: a small lens
/// to draw on, and a microphone near their mouth. The voice needs nothing here,
/// because glasses are an ordinary Bluetooth headset to the phone.
///
/// Members may be used from any thread, and <see cref="Changed"/> raised on any.
/// </summary>
public interface IGlasses
{
    /// <summary>False on a head that cannot reach glasses at all, where the UI does not mention them.</summary>
    bool IsSupported { get; }

    GlassesState State { get; }

    /// <summary>What went wrong, or what the user has to do, in their terms. Null when there is nothing to say.</summary>
    string? Problem { get; }

    /// <summary>Charge from 0 to 100, or null when unknown.</summary>
    int? Battery { get; }

    /// <summary>
    /// Whether to replace the whole view for every change. Some versions of the
    /// glasses' software accept a partial update and do not show it.
    /// </summary>
    bool RedrawsFully { get; set; }

    event Action? Changed;

    /// <summary>
    /// Connects, or once connected reopens ADA on the lens, asking the user for approval if they have not given it. Returns
    /// once that is settled; <see cref="State"/> says how it is going after that.
    /// The connection is restored by itself when the glasses come back, and the
    /// next time ADA opens, until <see cref="DisconnectAsync"/>.
    /// </summary>
    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reconnects if the user connected before and never disconnected. Asks again
    /// only if their approval has been withdrawn.
    /// </summary>
    Task RestoreAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    /// <summary>Replaces what is on the lens. Does nothing unless <see cref="GlassesState.Ready"/>.</summary>
    Task ShowAsync(GlassesScreen screen, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the glasses' microphone, on the terms of <see cref="IMicrophone.CaptureAsync"/>.
    /// One listener at a time.
    /// </summary>
    IAsyncEnumerable<short[]> CaptureAsync(CancellationToken cancellationToken);
}
