using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Files;

/// <summary>For heads where the browser saves files by itself.</summary>
public sealed class NullFileShare : IFileShare
{
    public bool IsSupported => false;

    public Task ShareAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken) =>
        throw new NotSupportedException("This device saves files through the browser.");
}
