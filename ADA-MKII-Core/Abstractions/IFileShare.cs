namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// Hands a finished file to the device: its share sheet, where the user picks an
/// app or a place to keep it. For heads whose web view cannot download.
/// </summary>
public interface IFileShare
{
    /// <summary>False where the browser's own download works, which is then used.</summary>
    bool IsSupported { get; }

    Task ShareAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken);
}
