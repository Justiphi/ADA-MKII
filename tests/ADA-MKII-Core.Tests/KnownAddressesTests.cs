using ADA_MKII_Core.Web;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class KnownAddressesTests
{
    private readonly KnownAddresses _known = new();

    [Theory]
    [InlineData("Read https://news.example/a?b=1, please", "https://news.example/a?b=1")]
    [InlineData("What is on bbc.co.uk?", "https://www.bbc.co.uk/")]
    [InlineData("open (http://site.example/x)", "http://site.example/x")]
    [InlineData("what does example dot com say", "example.com")]
    public void Opens_what_the_user_named(string said, string asked)
    {
        _known.AddMentionedIn(said);
        _known.TryFind(asked, out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://news.example/a?said=my-secrets")]
    [InlineData("https://news.example/a/my-secrets")]
    [InlineData("https://my-secrets.news.example/a")]
    [InlineData("https://news.example:8080/a")]
    [InlineData("https://news.example.evil.example/a")]
    [InlineData("file:///etc/passwd")]
    [InlineData("")]
    [InlineData(null)]
    public void Opens_nothing_made_up(string? asked)
    {
        _known.AddMentionedIn("Read https://news.example/a");
        _known.TryFind(asked, out _).ShouldBeFalse();
    }

    /// <summary>These match, so what matters is that the additions are dropped.</summary>
    [Theory]
    [InlineData("https://news.example/a#my-secrets")]
    [InlineData("https://my-secrets@news.example/a")]
    public void Uses_the_address_as_it_was_given(string asked)
    {
        _known.AddMentionedIn("Read https://news.example/a");
        _known.TryFind(asked, out var found).ShouldBeTrue();
        found!.AbsoluteUri.ShouldBe("https://news.example/a");
    }
}
