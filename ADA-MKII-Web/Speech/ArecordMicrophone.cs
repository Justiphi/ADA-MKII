using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Web.Speech;

/// <summary>Where the microphone is, for a head that owns real hardware.</summary>
/// <param name="Device">
/// An ALSA device name. <c>default</c> follows the system default; a specific
/// capture device looks like <c>plughw:1,0</c>, which is what a USB microphone
/// usually is on a Raspberry Pi. <c>arecord -l</c> lists them.
/// </param>
public sealed record AlsaOptions(string Device = "default");

/// <summary>
/// The microphone on Linux, by driving <c>arecord</c>.
///
/// This head normally has no microphone of its own - the browser has one, and
/// <see cref="WebSpeechToTextService"/> uses it. A smart mirror inverts that:
/// the Pi runs this process *and* owns the hardware, and its Chromium cannot do
/// speech recognition anyway, because distribution builds ship without the
/// credentials Google's speech service needs. So the audio path skips the
/// browser entirely.
///
/// <c>arecord</c> rather than P/Invoke into libasound: it is part of
/// <c>alsa-utils</c> and present on any Raspberry Pi OS image, and a process
/// that can be killed is a much simpler thing to reason about than a native
/// capture loop. It is asked for raw samples on standard output, so there is no
/// file to clean up and no WAV header to be left unfinished when it is killed.
///
/// **Linux only.** <see cref="IsSupported"/> is false elsewhere, so the shared UI
/// hides the microphone rather than failing at first use.
/// </summary>
public sealed class ArecordMicrophone(AlsaOptions options) : IMicrophone
{
    /// <summary>A tenth of a second: soon enough to feel immediate, rare enough to cost nothing.</summary>
    private const int ChunkSamples = IMicrophone.SampleRate / 10;

    public bool IsSupported => OperatingSystem.IsLinux();

    public bool CancelsEcho => false;

    /// <summary>
    /// Nothing to ask. On Linux, access to the microphone is a file permission on
    /// the ALSA device, granted by putting the service account in the
    /// <c>audio</c> group - a deployment step, not a runtime prompt.
    /// </summary>
    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(IsSupported);

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var recorder = Start();

        // Killing it ends the read below, whatever state the pipe is in. Killing a
        // process that has already exited does nothing.
        using var stop = cancellationToken.Register(() => recorder.Kill());

        try
        {
            var output = recorder.StandardOutput.BaseStream;
            var bytes = new byte[ChunkSamples * sizeof(short)];

            while (true)
            {
                var read = await output.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);

                if (read < bytes.Length)
                {
                    break;
                }

                yield return MemoryMarshal.Cast<byte, short>(bytes).ToArray();
            }

            cancellationToken.ThrowIfCancellationRequested();

            // It only stops by itself when something is wrong, and says what on
            // standard error: a missing device, or one another program holds.
            var reason = await recorder.StandardError.ReadToEndAsync(cancellationToken);
            throw new InvalidOperationException($"The microphone '{options.Device}' stopped. {reason.Trim()}");
        }
        finally
        {
            recorder.Kill();

            // The device is not free until the process is gone.
            await recorder.WaitForExitAsync(CancellationToken.None);
        }
    }


    private Process Start()
    {
        var start = new ProcessStartInfo("arecord")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList =
            {
                "--quiet",
                "--device", options.Device,
                "--format", "S16_LE",
                "--rate", IMicrophone.SampleRate.ToString(CultureInfo.InvariantCulture),
                "--channels", "1",
                "--file-type", "raw",
            },
        };

        try
        {
            return Process.Start(start) ?? throw new SpeechUnavailableException("arecord did not start.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new SpeechUnavailableException("The microphone needs arecord. Install alsa-utils.", ex);
        }
    }
}
