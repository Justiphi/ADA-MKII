using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// The device's own camera, where a head can open it directly. Choosing an
/// existing photo needs no abstraction: a file input does that on every head.
/// </summary>
public interface IPhotoCamera
{
    bool IsSupported { get; }

    /// <summary>Opens the camera. Null when the user backs out without taking a photo.</summary>
    /// <exception cref="InvalidOperationException">The camera could not be used. The message can be shown.</exception>
    Task<Picture?> TakeAsync(CancellationToken cancellationToken);
}
