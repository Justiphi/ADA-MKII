using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ADA_MKII_Core.Abstractions;
using Whisper.net;
using Whisper.net.Ggml;

namespace ADA_MKII_UI_Shared.Speech;

/// <summary>
/// Where the engine keeps its model, and which one to use.
///
/// The directory is supplied by the head because only the head knows where it
/// may write: MAUI has an app data directory, and a Linux service has whatever
/// its unit file grants it. Keeping it a parameter is what lets this class be
/// shared rather than duplicated per head.
/// </summary>
/// <param name="ModelDirectory">A writable directory for the downloaded model.</param>
/// <param name="Model">
/// Base is the smallest model that transcribes ordinary speech acceptably; Tiny
/// is noticeably worse on anything but clear, close speech. On a Raspberry Pi,
/// Tiny is the realistic choice for anything near real time - Base runs, but not
/// quickly.
/// </param>
public sealed record WhisperOptions(string ModelDirectory, GgmlType Model = GgmlType.Base);

/// <summary>
/// On-device speech recognition with Whisper.net.
///
/// Chosen because nothing else clears the bar: the toolkit's speech API is gone,
/// no MAUI plugin targets .NET 10, and Windows cannot reach
/// <c>Windows.Media.SpeechRecognition</c> while the app is unpackaged. Whisper
/// runs locally, needs no key, and keeps audio on the device - which is the
/// principle the architecture already commits to for speech.
///
/// It lives here rather than in a head because both UI heads now need it: the
/// MAUI app on Windows and Android, and the web head when it runs on a Raspberry
/// Pi driving a smart mirror, where the browser's speech API is unavailable.
/// It lives here rather than in Core because Core is not allowed a dependency
/// like Whisper.net.
///
/// The trade-off is that it transcribes a finished recording rather than
/// streaming, so <see cref="SupportsInterimResults"/> is false and the user sees
/// their words once, at the end.
/// </summary>
public sealed class WhisperRecognitionEngine(WhisperOptions options) : ISpeechRecognitionEngine, IAsyncDisposable
{
    private readonly SemaphoreSlim _prepareLock = new(1, 1);

    private WhisperFactory? _factory;

    public string Name => "whisper";

    /// <summary>
    /// The native binaries ship for arm64 and x86/x64 only. On anything else the
    /// UI must hide the microphone rather than fail at first use. This is what
    /// rules out a 32-bit Raspberry Pi OS: the runtime has a linux-arm64 build,
    /// but the process has to be 64-bit to load it.
    /// </summary>
    public bool IsSupported => RuntimeInformation.ProcessArchitecture
        is Architecture.X64
        or Architecture.Arm64
        or Architecture.X86;

    public bool SupportsInterimResults => false;

    public async Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (_factory is not null)
        {
            return;
        }

        await _prepareLock.WaitAsync(cancellationToken);

        try
        {
            if (_factory is not null)
            {
                return;
            }

            var path = ModelPath;

            if (!File.Exists(path))
            {
                // Downloaded rather than shipped: bundling ~140 MB in the app
                // package would dominate its size for a feature not everyone uses.
                progress?.Report("Downloading the speech model. This happens once.");

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                try
                {
                    await DownloadAsync(path, cancellationToken);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    throw new SpeechUnavailableException(
                        "ADA needs to download her speech model once, and could not. Check this device's internet connection and try again.", ex);
                }
            }

            _factory = WhisperFactory.FromPath(path);
        }
        finally
        {
            _prepareLock.Release();
        }
    }

    private async Task DownloadAsync(string path, CancellationToken cancellationToken)
    {
        // Write to a temporary name and move into place, so an interrupted
        // download cannot leave a truncated file that looks valid.
        var partial = path + ".partial";

        await using (var source = await WhisperGgmlDownloader.Default
            .GetGgmlModelAsync(options.Model, cancellationToken: cancellationToken))
        await using (var destination = File.Create(partial))
        {
            await source.CopyToAsync(destination, cancellationToken);
        }

        File.Move(partial, path, overwrite: true);
    }

    public async IAsyncEnumerable<SpeechPartial> TranscribeAsync(
        Stream wavPcm16k,
        CultureInfo culture,
        string? expecting,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wavPcm16k);
        ArgumentNullException.ThrowIfNull(culture);

        if (_factory is null)
        {
            throw new InvalidOperationException("PrepareAsync must succeed before transcribing.");
        }

        // A service without a locale runs in the invariant culture, whose language
        // code is "iv" - which Whisper rejects.
        var language = culture.Equals(CultureInfo.InvariantCulture) ? "en" : culture.TwoLetterISOLanguageName;

        var builder = _factory.CreateBuilder()
            .WithLanguage(language)
            .WithAudioContextSize(AudioContext(wavPcm16k.Length));

        // Keeps several candidate sentences open instead of the likeliest next word.
        // On the test recordings it cost about 100 ms and turned "the plea mad milk"
        // back into "please add milk".
        builder.WithBeamSearchSamplingStrategy();

        if (!string.IsNullOrWhiteSpace(expecting))
        {
            // Whisper takes this as what was said just before, and carries on in the
            // same vein. Written as it should be spelled: "Hey Ada."
            builder.WithPrompt(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(expecting.Trim()) + ".");
        }

        await using var processor = builder.Build();

        // Whisper emits one segment per utterance chunk. They are joined rather
        // than yielded individually: each is a piece of one sentence, not a
        // successively better guess at the whole, so showing them one at a time
        // would look like stuttering rather than progress.
        var text = new System.Text.StringBuilder();

        await foreach (var segment in processor.ProcessAsync(wavPcm16k, cancellationToken))
        {
            text.Append(segment.Text);
        }

        yield return new SpeechPartial(text.ToString().Trim(), IsFinal: true);
    }

    /// <summary>
    /// How much of Whisper's fixed 30-second window to compute. It normally encodes
    /// all of it however short the recording, so "hey ADA" would cost as much as
    /// half a minute of speech. The window is 1500 steps, 50 to the second; the
    /// margin and the minimum are there because a tight fit makes it repeat itself.
    /// </summary>
    private static int AudioContext(long wavBytes)
    {
        const int FullWindow = 1500;
        const int Minimum = 512;
        const int StepsPerSecond = 50;
        const int Margin = 128;

        var seconds = wavBytes / (double)(IMicrophone.SampleRate * sizeof(short));

        return Math.Clamp((int)(seconds * StepsPerSecond) + Margin, Minimum, FullWindow);
    }

    private string ModelPath => Path.Combine(
        options.ModelDirectory,
        $"ggml-{options.Model.ToString().ToLowerInvariant()}.bin");

    public ValueTask DisposeAsync()
    {
        // WhisperFactory is IDisposable, not IAsyncDisposable - it releases a
        // native handle, which needs no async work.
        _factory?.Dispose();
        _factory = null;

        _prepareLock.Dispose();

        return ValueTask.CompletedTask;
    }
}
