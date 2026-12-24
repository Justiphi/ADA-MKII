using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_UI.Files;

/// <summary>
/// Android's share sheet. Its WebView ignores downloads, so a saved model would
/// otherwise go nowhere.
/// </summary>
public sealed class AndroidFileShare : IFileShare
{
    public bool IsSupported => true;

    public async Task ShareAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        // The cache, because the receiving app takes its own copy and Android
        // clears this one away in time.
        var path = Path.Combine(FileSystem.CacheDirectory, fileName);

        await using (var file = File.Create(path))
        {
            await content.CopyToAsync(file, cancellationToken);
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
            Share.Default.RequestAsync(new ShareFileRequest(fileName, new ShareFile(path, contentType))));
    }
}
