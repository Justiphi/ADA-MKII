using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Glasses;

/// <summary>
/// The glasses' microphone while they are being worn, and the device's own the
/// rest of the time. Whoever is listening never learns which: putting the glasses
/// on or taking them off mid-conversation changes the source underneath.
/// </summary>
public sealed class RoutedMicrophone(IMicrophone device, IGlasses glasses) : IMicrophone
{
    public bool IsSupported => device.IsSupported;

    /// <summary>
    /// Not claimed for the glasses. They do cancel echo themselves, but whether the
    /// audio they send on has been through that is undocumented, and wrongly
    /// claiming it would have ADA answering herself.
    /// </summary>
    public bool CancelsEcho => !UseGlasses && device.CancelsEcho;

    private bool UseGlasses => glasses.State == GlassesState.Ready;

    /// <remarks>
    /// The device's permission even when the glasses will be used: listening falls
    /// back to it, and Android will not let ADA listen in the background without it.
    /// </remarks>
    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        device.RequestPermissionAsync(cancellationToken);

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            var worn = UseGlasses;

            using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            void OnChanged()
            {
                if (UseGlasses != worn)
                {
                    turn.Cancel();
                }
            }

            glasses.Changed += OnChanged;

            try
            {
                // They may have come or gone before the line above took effect.
                OnChanged();

                var source = worn ? glasses.CaptureAsync(turn.Token) : device.CaptureAsync(turn.Token);
                await using var chunks = source.GetAsyncEnumerator(turn.Token);

                while (await NextAsync(chunks, worn, turn.Token))
                {
                    yield return chunks.Current;
                }
            }
            finally
            {
                glasses.Changed -= OnChanged;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (UseGlasses == worn)
            {
                yield break;
            }
        }
    }

    /// <summary>False when this source is finished with, including because the other one should take over.</summary>
    private async Task<bool> NextAsync(IAsyncEnumerator<short[]> chunks, bool worn, CancellationToken turn)
    {
        try
        {
            return await chunks.MoveNextAsync();
        }
        catch (OperationCanceledException) when (turn.IsCancellationRequested)
        {
            return false;
        }
#pragma warning disable CA1031 // The glasses going out of range shows up as whatever the
        // transport throws, and is only a failure if they are supposedly still there.
        catch (Exception) when (UseGlasses != worn)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
