using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_DataManager.Setup;
using ADA_MKII_UI_Shared.Services;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class SetupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ada-setup-").FullName;

    private string SettingsPath => Path.Combine(_folder, "server.json");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("ada://connect?address=https%3A%2F%2Fmy-pc.tail1234.ts.net", "https://my-pc.tail1234.ts.net/")]
    [InlineData("ada://connect?address=https%3A%2F%2Fada.example.com%3A8443%2Fphone%3Fx%3D1", "https://ada.example.com:8443/")]
    public void A_link_offers_the_server_address(string link, string expected)
    {
        var invitation = new ServerInvitation();
        var told = 0;
        invitation.Changed += () => told++;

        invitation.TryAccept(link).ShouldBeTrue();
        invitation.Address.ShouldBe(new Uri(expected));
        told.ShouldBe(1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ada://connect")]
    [InlineData("ada://other?address=https%3A%2F%2Fmy-pc.ts.net")]
    [InlineData("https://connect?address=https%3A%2F%2Fmy-pc.ts.net")]
    [InlineData("ada://connect?address=http%3A%2F%2Fmy-pc.ts.net")]
    [InlineData("ada://connect?address=https%3A%2F%2Fmy-pc.ts.net%40evil.example")]
    [InlineData("ada://connect?address=javascript%3Aalert(1)")]
    public void Other_links_are_ignored(string? link)
    {
        var invitation = new ServerInvitation();

        invitation.TryAccept(link).ShouldBeFalse();
        invitation.Address.ShouldBeNull();
    }

    [Fact]
    public async Task A_new_phone_reaches_the_sign_in_page_without_asking_a_server()
    {
        using var http = new HttpClient(new Answer(_ => throw new InvalidOperationException("The server was asked.")))
        {
            BaseAddress = new Uri("http://localhost:5100"),
        };

        (await new HttpAuthClient(http, new NobodyYet()).GetCurrentAsync(Ct)).ShouldBeNull();
    }

    [Fact]
    public void Setting_up_again_keeps_the_keys_and_anything_added_by_hand()
    {
        var first = ServerSettings.Load(SettingsPath);
        first.ApplyInstallation(_folder, "old.apk");
        first.SetProvider(AiProvider.All[0], "secret", new AiCheck("a-model", AcceptsTemperature: false));
        first.Save();

        var edited = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        edited["ConnectionStrings"]!["Ada"] = "Server=elsewhere";
        edited["Ada"]!["Weather"] = new JsonObject { ["DefaultLocation"] = "Napier, NZ" };
        File.WriteAllText(SettingsPath, edited.ToJsonString());

        var again = ServerSettings.Load(SettingsPath);
        again.ApplyInstallation(_folder, "new.apk");
        again.Save();

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        again.ConnectionString.ShouldBe("Server=elsewhere");
        again.DefaultProvider.ShouldBe("Groq");
        saved["Ada"]!["Phone"]!["AppPath"]!.GetValue<string>().ShouldBe("new.apk");
        saved["Ada"]!["Weather"]!["DefaultLocation"]!.GetValue<string>().ShouldBe("Napier, NZ");
        saved["Ada"]!["Llm"]!["Providers"]!["Groq"]!["ApiKey"]!.GetValue<string>().ShouldBe("secret");
        saved["Ada"]!["Llm"]!["Providers"]!["Groq"]!["SendTemperature"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public void Damaged_settings_are_reported_and_not_replaced()
    {
        File.WriteAllText(SettingsPath, "{ \"Ada\": ");

        Should.Throw<JsonException>(() => ServerSettings.Load(SettingsPath));
        File.ReadAllText(SettingsPath).ShouldBe("{ \"Ada\": ");
    }

    [Fact]
    public void Setup_and_the_server_agree_on_every_provider()
    {
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "server-appsettings.json")))!;
        var configured = file["Ada"]!["Llm"]!["Providers"]!.AsObject();

        foreach (var provider in AiProvider.All)
        {
            configured[provider.Name].ShouldNotBeNull(provider.Name);
            configured[provider.Name]!["BaseUrl"]!.GetValue<string>().ShouldBe(provider.BaseAddress.AbsoluteUri.TrimEnd('/'));
        }
    }

    [Fact]
    public async Task A_model_that_refuses_a_temperature_is_tried_without_one()
    {
        var asked = new List<JsonNode>();
        using var http = Answering(request =>
        {
            asked.Add(request!);
            return request!["temperature"] is null
                ? (HttpStatusCode.OK, "{}")
                : (HttpStatusCode.BadRequest, """{"error":{"message":"Unsupported parameter: 'temperature'"}}""");
        });

        var check = await AiProvider.All[1].CheckAsync(http, "key", "some-model", Ct);

        check.ShouldBe(new AiCheck("some-model", AcceptsTemperature: false));
        asked.Count.ShouldBe(2);
        asked[1]["tools"].ShouldNotBeNull();
    }

    [Fact]
    public async Task A_refused_key_is_explained()
    {
        using var http = Answering(_ => (HttpStatusCode.Unauthorized, "{}"));

        var refused = await Should.ThrowAsync<SetupException>(() => AiProvider.All[0].ListModelsAsync(http, "wrong", Ct));

        refused.Message.ShouldContain("did not accept that key");
    }

    [Fact]
    public async Task The_reason_for_any_other_refusal_is_passed_on()
    {
        using var http = Answering(_ => (HttpStatusCode.NotFound, """{"error":{"message":"No such model."}}"""));

        var refused = await Should.ThrowAsync<SetupException>(() => AiProvider.All[0].CheckAsync(http, "key", "nope", Ct));

        refused.Message.ShouldBe("Groq said: No such model.");
    }

    [Fact]
    public async Task Models_are_listed_and_one_is_suggested()
    {
        using var http = Answering(_ => (HttpStatusCode.OK, """{"data":[{"id":"whisper"},{"id":"openai/gpt-oss-120b"}]}"""));

        var models = await AiProvider.All[0].ListModelsAsync(http, "key", Ct);

        models.ShouldBe(["openai/gpt-oss-120b", "whisper"]);
        AiProvider.All[0].Suggest(models).ShouldBe("openai/gpt-oss-120b");
        AiProvider.All[0].Suggest(["unknown", "other"]).ShouldBeNull();
    }

    [Fact]
    public void Tailscale_status_says_whether_this_pc_is_connected()
    {
        // As printed by Tailscale 1.106 before signing in.
        TailscaleStatus.Parse("""{"BackendState":"NeedsLogin","Self":{"DNSName":""}}""")
            .ShouldSatisfyAllConditions(
                status => status.IsConnected.ShouldBeFalse(),
                status => status.Address.ShouldBeNull());

        TailscaleStatus.Parse("""{"BackendState":"Running","Self":{"DNSName":"my-pc.tail1234.ts.net."}}""")
            .ShouldSatisfyAllConditions(
                status => status.IsConnected.ShouldBeTrue(),
                status => status.Address.ShouldBe(new Uri("https://my-pc.tail1234.ts.net")));
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("No serve config", false)]
    [InlineData("""{"Web":{"my-pc.ts.net:443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:5100"}}}}}""", false)]
    [InlineData("""{"Web":{"my-pc.ts.net:443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:3000"}}}}}""", true)]
    [InlineData("""{"Web":{"my-pc.ts.net:443":{"Handlers":{"/":{"Path":"C:\\files"}}}}}""", true)]
    [InlineData("""{"Web":{"my-pc.ts.net:8443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:3000"}}}}}""", false)]
    public void Something_else_shared_through_Tailscale_is_noticed(string status, bool expected) =>
        Tailscale.SharesSomethingElse(status, 5100).ShouldBe(expected);

    [Theory]
    [InlineData("\thttps://login.tailscale.com/a/1a2b3c", "https://login.tailscale.com/a/1a2b3c")]
    [InlineData("https://login.tailscale.com.evil.example/a/1", null)]
    [InlineData("To authenticate, visit:", null)]
    public void Only_Tailscales_own_pages_are_opened(string line, string? expected) =>
        (Tailscale.PageIn(line)?.AbsoluteUri).ShouldBe(expected);

    [Fact]
    public void Large_sectors_are_found_in_what_Windows_prints()
    {
        DriveSectors.LargestIn(
            """
            LogicalBytesPerSector :                                 512
            PhysicalBytesPerSectorForAtomicity :                    4096
            PhysicalBytesPerSectorForPerformance :                  16384
            FileSystemEffectivePhysicalBytesPerSectorForAtomicity : 4096
            """).ShouldBe(16384);
        DriveSectors.LargestIn("Access is denied.").ShouldBe(0);
    }

    private static HttpClient Answering(Func<JsonNode?, (HttpStatusCode Status, string Body)> answer) => new(new Answer(answer));

    private sealed class NobodyYet : ISessionStore
    {
        public Task<string?> GetTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SetTokenAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ClearAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class Answer(Func<JsonNode?, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            var (status, body) = answer(sent);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
