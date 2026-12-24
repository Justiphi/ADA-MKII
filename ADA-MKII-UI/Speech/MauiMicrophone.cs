using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_UI.Speech;

/// <summary>
/// The device's microphone. Permission is asked for the same way everywhere;
/// capture is per platform, in <c>MauiMicrophone.Android.cs</c> and
/// <c>MauiMicrophone.Windows.cs</c>.
/// </summary>
public sealed partial class MauiMicrophone : IMicrophone
{
    public bool IsSupported => true;

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        // Hands-free listening asks from a background thread, and the prompt can
        // only be shown from the main one.
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var status = await Permissions.CheckStatusAsync<Permissions.Microphone>();

            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<Permissions.Microphone>();
            }

            return status == PermissionStatus.Granted;
        });

    public partial IAsyncEnumerable<short[]> CaptureAsync(CancellationToken cancellationToken);
}
