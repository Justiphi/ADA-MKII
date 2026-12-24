using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Pictures;

/// <summary>For heads with no camera of their own.</summary>
public sealed class NullPhotoCamera : IPhotoCamera
{
    public bool IsSupported => false;

    public Task<Picture?> TakeAsync(CancellationToken cancellationToken) => Task.FromResult<Picture?>(null);
}
