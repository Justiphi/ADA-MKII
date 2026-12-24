namespace ADA_MKII_Core.Contracts;

/// <summary>
/// A picture for ADA to look at: a photo, or the screen of the user's PC. Always
/// a JPEG, already shrunk by whichever device took it, so that nothing large
/// crosses the network and the model is not billed for detail it would discard.
/// </summary>
public sealed record Picture(byte[] Jpeg)
{
    public const string MediaType = "image/jpeg";

    /// <summary>Longest side, in pixels. Enough to read ordinary text on a 1080p screen.</summary>
    public const int MaxEdge = 1600;

    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Whether this is what it claims to be. Checked by the server, which cannot trust a client's word.</summary>
    public static bool IsAcceptable(Picture? picture) =>
        picture?.Jpeg is { Length: > 3 and <= MaxBytes } data && data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);

    /// <summary>For showing it in a page without storing it anywhere.</summary>
    public string ToDataUrl() => $"data:{MediaType};base64,{Convert.ToBase64String(Jpeg)}";
}
