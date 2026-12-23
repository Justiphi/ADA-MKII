using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>How speech is told apart from the room.</summary>
public sealed record SegmenterOptions
{
    /// <summary>
    /// Loudness, as RMS from 0 to 1, that never counts as speech however quiet the
    /// room. Raise it for a microphone with a noisy preamplifier.
    /// </summary>
    public double MinimumLevel { get; init; } = 0.006;

    /// <summary>
    /// Silence that ends an utterance. Shorter answers sooner, but cuts people off
    /// when they pause to think.
    /// </summary>
    public TimeSpan EndSilence { get; init; } = TimeSpan.FromMilliseconds(900);

    /// <summary>Speech shorter than this is a cough or a door, not a word.</summary>
    public TimeSpan MinimumSpeech { get; init; } = TimeSpan.FromMilliseconds(240);

    /// <summary>
    /// Where an utterance is cut even if the sound continues, so that a television
    /// does not record for ever.
    /// </summary>
    public TimeSpan MaximumLength { get; init; } = TimeSpan.FromSeconds(20);
}

/// <summary>One stretch of speech.</summary>
/// <param name="Samples">16 kHz mono samples, with a little lead-in and tail.</param>
/// <param name="Age">How long ago the speech started, measured in audio received.</param>
public sealed record SpeechSegment(short[] Samples, TimeSpan Age);

/// <summary>
/// Cuts a live stream of samples into utterances, by loudness.
///
/// The threshold follows the room: it is a multiple of a noise floor that drops at
/// once when things go quiet and creeps up when they do not, so a fan stops
/// counting as speech after a few seconds while somebody talking, who pauses for
/// breath, keeps counting.
///
/// Loudness cannot tell speech from other sounds of similar volume. That is
/// acceptable because what follows is a transcript check: a slammed door costs one
/// wasted transcription, not a false answer.
///
/// Not thread-safe; one per listening session.
/// </summary>
public sealed class UtteranceSegmenter(SegmenterOptions options)
{
    private const int FrameSize = IMicrophone.SampleRate / 50;
    private const int FrameMilliseconds = 20;

    /// <summary>Kept from before speech was noticed, because the first consonant is always quieter than the trigger.</summary>
    private const int LeadInFrames = 300 / FrameMilliseconds;

    /// <summary>Loud frames in a row before it counts, so a click does not start an utterance.</summary>
    private const int FramesToStart = 3;

    /// <summary>Starting needs to be this far above the room; continuing needs less.</summary>
    private const double StartRatio = 3.0;
    private const double ContinueRatio = 1.8;

    /// <summary>Per frame. Roughly doubles in seven seconds of unbroken sound.</summary>
    private const double FloorRise = 1.002;

    private readonly short[] _frame = new short[FrameSize];
    private readonly Queue<short[]> _leadIn = new();
    private readonly List<short> _speech = [];
    private readonly int _endFrames = Frames(options.EndSilence);
    private readonly int _minimumFrames = Frames(options.MinimumSpeech);
    private readonly int _maximumFrames = Frames(options.MaximumLength);

    private double _floor = options.MinimumLevel / StartRatio;
    private int _filled;
    private int _loudRun;
    private int _quietRun;
    private int _loudFrames;
    private int _frames;

    /// <summary>True from the moment speech is noticed until it is handed over.</summary>
    public bool InSpeech { get; private set; }

    /// <summary>Takes the next samples and returns any utterances they completed.</summary>
    public IReadOnlyList<SpeechSegment> Push(ReadOnlySpan<short> samples)
    {
        List<SpeechSegment>? completed = null;

        while (!samples.IsEmpty)
        {
            var take = Math.Min(FrameSize - _filled, samples.Length);

            samples[..take].CopyTo(_frame.AsSpan(_filled));
            samples = samples[take..];
            _filled += take;

            if (_filled < FrameSize)
            {
                break;
            }

            _filled = 0;

            if (PushFrame() is { } segment)
            {
                (completed ??= []).Add(segment);
            }
        }

        return completed ?? (IReadOnlyList<SpeechSegment>)[];
    }

    /// <summary>Hands over whatever is in progress, for when the user says they are done.</summary>
    public SpeechSegment? Flush() => InSpeech ? Finish() : null;

    private SpeechSegment? PushFrame()
    {
        var level = Level(_frame);

        _floor = Math.Max(options.MinimumLevel / 10, Math.Min(level, _floor * FloorRise));

        var threshold = Math.Max(options.MinimumLevel, _floor * (InSpeech ? ContinueRatio : StartRatio));
        var loud = level >= threshold;

        if (!InSpeech)
        {
            _leadIn.Enqueue([.. _frame]);

            if (_leadIn.Count > LeadInFrames)
            {
                _leadIn.Dequeue();
            }

            _loudRun = loud ? _loudRun + 1 : 0;

            if (_loudRun < FramesToStart)
            {
                return null;
            }

            InSpeech = true;
            _frames = _leadIn.Count;
            _loudFrames = _loudRun;
            _quietRun = 0;

            foreach (var earlier in _leadIn)
            {
                _speech.AddRange(earlier);
            }

            _leadIn.Clear();
            return null;
        }

        _speech.AddRange(_frame);
        _frames++;

        if (loud)
        {
            _loudFrames++;
            _quietRun = 0;
        }
        else
        {
            _quietRun++;
        }

        return _quietRun >= _endFrames || _frames >= _maximumFrames ? Finish() : null;
    }

    private SpeechSegment? Finish()
    {
        var segment = _loudFrames >= _minimumFrames
            ? new SpeechSegment([.. _speech], TimeSpan.FromMilliseconds(_frames * FrameMilliseconds))
            : null;

        _speech.Clear();
        _loudRun = 0;
        InSpeech = false;

        return segment;
    }

    private static double Level(ReadOnlySpan<short> frame)
    {
        double sum = 0;

        foreach (var sample in frame)
        {
            var value = sample / 32768d;
            sum += value * value;
        }

        return Math.Sqrt(sum / frame.Length);
    }

    private static int Frames(TimeSpan duration) => (int)(duration.TotalMilliseconds / FrameMilliseconds);
}
