using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Glasses;

/// <summary>For heads that cannot reach any glasses.</summary>
public sealed class NullGlasses : IGlasses
{
    public bool IsSupported => false;

    public GlassesState State => GlassesState.Off;

    public string? Problem => null;

    public int? Battery => null;

    public bool RedrawsFully { get; set; }

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RestoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ShowAsync(GlassesScreen screen, CancellationToken cancellationToken) => Task.CompletedTask;

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        throw new SpeechUnavailableException("This device cannot reach any glasses.");
#pragma warning disable CS0162 // An iterator has to yield somewhere.
        yield break;
#pragma warning restore CS0162
    }
}
