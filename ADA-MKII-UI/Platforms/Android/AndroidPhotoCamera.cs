using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_UI;

/// <summary>
/// Takes a photo with the phone's own camera app. Needed because the file input
/// inside the app's web view offers existing files only.
/// </summary>
public sealed class AndroidPhotoCamera : IPhotoCamera
{
    public bool IsSupported => MediaPicker.Default.IsCaptureSupported;

    public async Task<Picture?> TakeAsync(CancellationToken cancellationToken)
    {
        FileResult? photo;

        try
        {
            photo = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                MaximumWidth = Picture.MaxEdge,
                MaximumHeight = Picture.MaxEdge,
                CompressionQuality = 85,
                RotateImage = true,

                // Includes where the photo was taken.
                PreserveMetaData = false,
            }));
        }
        catch (PermissionException ex)
        {
            throw new InvalidOperationException("ADA is not allowed to use the camera. You can allow it in Android's settings for ADA.", ex);
        }
        catch (FeatureNotSupportedException ex)
        {
            throw new InvalidOperationException("This device has no camera ADA can use.", ex);
        }

        if (photo is null)
        {
            return null;
        }

        using var copy = new MemoryStream();

        await using (var stream = await photo.OpenReadAsync())
        {
            await stream.CopyToAsync(copy, cancellationToken);
        }

        // The camera app writes to ADA's cache. Not left lying there.
        if (photo.FullPath.StartsWith(FileSystem.CacheDirectory, StringComparison.Ordinal))
        {
            File.Delete(photo.FullPath);
        }

        return new Picture(copy.ToArray());
    }
}
