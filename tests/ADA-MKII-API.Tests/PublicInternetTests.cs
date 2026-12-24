using System.Net;
using System.Net.Sockets;
using ADA_MKII_API.Web;
using ADA_MKII_Core.Abstractions;
using Shouldly;
using Xunit;

namespace ADA_MKII_API.Tests;

public sealed class PublicInternetTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.100.100.100")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("fd00::1")]
    [InlineData("2606:4700:4700::1111")]
    public void Excludes(string address) => PublicInternet.Contains(IPAddress.Parse(address)).ShouldBeFalse();

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.167.1.1")]
    [InlineData("100.128.0.1")]
    public void Includes(string address) => PublicInternet.Contains(IPAddress.Parse(address)).ShouldBeTrue();

    /// <summary>However loopback is spelled, against something really listening there.</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("2130706433")]
    [InlineData("0x7f.1")]
    [InlineData("[::1]")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task Never_connects_to_this_machine(string host)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new HttpClient(PublicInternet.CreateHandler());
        var failure = await Should.ThrowAsync<HttpRequestException>(
            () => client.GetAsync(new Uri($"http://{host}:{port}/"), TestContext.Current.CancellationToken));

        // Refused by the check, or by there being no IPv4 address to check.
        (failure.InnerException is NotPublicException or SocketException).ShouldBeTrue();
        listener.Pending().ShouldBeFalse();
    }

    [Fact]
    public async Task Says_so_plainly()
    {
        var failure = await Should.ThrowAsync<WebUnavailableException>(() => Read("http://localhost/"));
        failure.Message.ShouldContain("not on the public internet");
    }

    /// <summary>Proves that the check lets real pages through, encryption included.</summary>
    [Fact]
    public async Task Reads_a_real_page()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("ADA_LIVE_WEB") is null, "Set ADA_LIVE_WEB to use the internet.");

        var page = await Read("https://example.com/");
        page.Title.ShouldBe("Example Domain");
        page.Text.ShouldContain("domain");
    }

    private static async Task<ADA_MKII_Core.Contracts.WebPage> Read(string address)
    {
        using var client = new HttpClient(PublicInternet.CreateHandler());
        return await new HttpWebPageReader(client).ReadAsync(new Uri(address), TestContext.Current.CancellationToken);
    }
}
