using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Speech;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class WakePhraseTests
{
    [Theory]
    [InlineData("Hey Ada, what's on today?", "what's on today?")]
    [InlineData("hey ADA. Add milk", "Add milk")]
    [InlineData("Hey, Ida! What's the weather?", "What's the weather?")]
    [InlineData("Hey Aida.", "")]
    [InlineData("So anyway. Hey Ada, stop", "stop")]
    public void Hears_her_name(string said, string expected)
    {
        new WakePhrase("hey ada").TryMatch(said, out var command).ShouldBeTrue();
        command.ShouldBe(expected);
    }

    [Theory]
    [InlineData("The train was late again.")]
    [InlineData("Ada")]
    [InlineData("Hey there, Dad.")]
    [InlineData("They added it up.")]
    [InlineData("")]
    public void Does_not_hear_it_elsewhere(string said) =>
        new WakePhrase("hey ada").TryMatch(said, out _).ShouldBeFalse();

    [Fact]
    public void A_blank_phrase_falls_back_to_the_default() =>
        new WakePhrase(" ").TryMatch("Hey Ada", out _).ShouldBeTrue();
}

public sealed class SpeechTextTests
{
    [Fact]
    public void Says_each_sentence_as_soon_as_it_is_complete()
    {
        var text = new SpeechText();

        text.Push("You have two meetings").ShouldBeEmpty();
        text.Push(" today. The first is at 3.").ShouldBe(["You have two meetings today."]);
        text.Push("30 with Sam").ShouldBeEmpty();
        text.Finish().ShouldBe("The first is at 3.30 with Sam");
    }

    [Theory]
    [InlineData("**Bold** and `code`", "Bold and code")]
    [InlineData("## Today\n- Milk\n- Eggs", "Today Milk Eggs")]
    [InlineData("See [the guide](https://example.com/a)", "See the guide")]
    [InlineData("Go to https://example.com/a?b=c now", "Go to a link now")]
    [InlineData("It is 21°C \u2600\uFE0F", "It is 21 degrees")]
    [InlineData("Open my_file_name, that costs $5", "Open my_file_name, that costs $5")]
    [InlineData("---", "")]
    public void Leaves_out_what_cannot_be_said(string written, string spoken) =>
        SpeechText.ForSpeaking(written).ShouldBe(spoken);
}

public sealed class UtteranceSegmenterTests
{
    [Fact]
    public void Finds_one_utterance_in_a_quiet_room()
    {
        var speech = Recording.Read("shopping");
        var found = Segment([.. Recording.Noise(2, 0.001), .. speech, .. Recording.Noise(2, 0.001)]);

        var seconds = found.ShouldHaveSingleItem().Samples.Length / (double)IMicrophone.SampleRate;
        seconds.ShouldBeInRange(speech.Length / 16000d - 0.5, speech.Length / 16000d + 1.5);
    }

    [Fact]
    public void Separates_two_utterances() =>
        Segment([.. Recording.Read("hey-ada"), .. Recording.Noise(1.5, 0.001), .. Recording.Read("calendar"), .. Recording.Noise(1.5, 0.001)])
            .Count.ShouldBe(2);

    [Fact]
    public void Ignores_silence_and_a_click()
    {
        Segment(new short[IMicrophone.SampleRate * 5]).ShouldBeEmpty();
        Segment([.. Recording.Noise(1, 0.001), .. Recording.Noise(0.1, 0.3), .. Recording.Noise(2, 0.001)]).ShouldBeEmpty();
    }

    [Fact]
    public void Gets_used_to_a_fan_and_still_hears_speech_over_it()
    {
        var segmenter = new UtteranceSegmenter(new SegmenterOptions());
        segmenter.Push(Recording.Noise(30, 0.02));

        segmenter.InSpeech.ShouldBeFalse();
        segmenter.Push(Recording.Noise(10, 0.02)).ShouldBeEmpty();

        var speech = Recording.Read("shopping").Zip(Recording.Noise(10, 0.02), (a, b) => (short)Math.Clamp(a + b, short.MinValue, short.MaxValue));
        segmenter.Push([.. speech, .. Recording.Noise(2, 0.02)]).Count.ShouldBe(1);
    }

    [Fact]
    public void Cuts_off_something_that_never_ends()
    {
        var length = Segment([.. Enumerable.Repeat(Recording.Read("shopping"), 12).SelectMany(s => s)])[0].Age;
        length.ShouldBe(new SegmenterOptions().MaximumLength);
    }

    private static List<SpeechSegment> Segment(short[] samples)
    {
        var segmenter = new UtteranceSegmenter(new SegmenterOptions());
        return [.. samples.Chunk(1600).SelectMany(c => segmenter.Push(c))];
    }
}
