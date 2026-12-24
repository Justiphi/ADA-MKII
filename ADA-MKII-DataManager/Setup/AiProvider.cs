using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ADA_MKII_DataManager.Setup;

/// <summary>A model that was tried and works, and whether it takes a temperature.</summary>
public sealed record AiCheck(string Model, bool AcceptsTemperature);

/// <summary>
/// An AI service setup knows how to connect. The names match the entries in the
/// server's appsettings.json, which holds their addresses.
/// </summary>
/// <param name="Name">The server's name for it.</param>
/// <param name="Description">What to tell somebody choosing.</param>
/// <param name="BaseAddress">Must equal the server's own address for it, and end in a slash.</param>
/// <param name="KeyPage">Where to get a key. Null for a provider that has none.</param>
/// <param name="PreferredModels">The first of these on offer is suggested.</param>
public sealed record AiProvider(
    string Name,
    string Description,
    Uri BaseAddress,
    Uri? KeyPage,
    IReadOnlyList<string> PreferredModels)
{
    private const string ProbeTool =
        """
        [{"type":"function","function":{"name":"get_time","description":"The current time.",
          "parameters":{"type":"object","properties":{}}}}]
        """;

    public static IReadOnlyList<AiProvider> All { get; } =
    [
        new(
            "Groq",
            "Fast replies, with a free allowance. A good place to start.",
            new Uri("https://api.groq.com/openai/v1/"),
            new Uri("https://console.groq.com/keys"),
            ["openai/gpt-oss-120b", "llama-3.3-70b-versatile"]),
        new(
            "OpenAI",
            "The company behind ChatGPT. Paid by use, separately from a ChatGPT subscription.",
            new Uri("https://api.openai.com/v1/"),
            new Uri("https://platform.openai.com/api-keys"),
            ["gpt-4o-mini"]),
        new(
            "OpenRouter",
            "One key for models from many companies. Paid by use.",
            new Uri("https://openrouter.ai/api/v1/"),
            new Uri("https://openrouter.ai/keys"),
            ["openai/gpt-4o-mini"]),
        new(
            "Ollama",
            "Runs on this PC, private and free. Needs Ollama installed, and a strong graphics card.",
            new Uri("http://localhost:11434/v1/"),
            null,
            []),
    ];

    public bool NeedsKey => KeyPage is not null;

    /// <summary>The names of the models on offer, in order.</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(HttpClient http, string? apiKey, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(http, HttpMethod.Get, "models", apiKey, content: null, cancellationToken);
        await ThrowIfRefusedAsync(response, cancellationToken);

        var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);

        return
        [
            .. (body?["data"] as JsonArray ?? [])
                .Select(model => model?["id"]?.GetValue<string>())
                .OfType<string>()
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    public string? Suggest(IReadOnlyList<string> models) =>
        PreferredModels.FirstOrDefault(models.Contains) ?? (models.Count == 1 ? models[0] : null);

    /// <summary>
    /// Asks the model one short question the way ADA will, tools included. A key
    /// can be valid while the model is not usable, and finding that out here beats
    /// finding out in the first conversation.
    /// </summary>
    public async Task<AiCheck> CheckAsync(HttpClient http, string? apiKey, string model, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        // Some reasoning models refuse any request that carries a temperature.
        foreach (var temperature in new[] { true, false })
        {
            var request = new JsonObject
            {
                ["model"] = model,
                ["max_completion_tokens"] = 200,
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Reply with the word hello." }),
                ["tools"] = JsonNode.Parse(ProbeTool),
            };

            if (temperature)
            {
                request["temperature"] = 0.7;
            }

            using var response = await SendAsync(
                http, HttpMethod.Post, "chat/completions", apiKey, JsonContent.Create(request), cancellationToken);

            if (temperature
                && response.StatusCode == HttpStatusCode.BadRequest
                && (await ReasonAsync(response, cancellationToken)).Contains("temperature", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            await ThrowIfRefusedAsync(response, cancellationToken);
            return new AiCheck(model, temperature);
        }

        throw new SetupException($"{Name} would not accept a request for {model}. Choose another model.");
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpClient http,
        HttpMethod method,
        string path,
        string? apiKey,
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(BaseAddress, path)) { Content = content };

        if (NeedsKey)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new SetupException(
                NeedsKey
                    ? $"{Name} did not answer. Check this PC's internet connection."
                    : $"{Name} is not running on this PC. Start it, or choose another service.",
                ex);
        }
    }

    private async Task ThrowIfRefusedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        throw new SetupException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"{Name} did not accept that key. Copy it again, all of it, and paste it here.",
            HttpStatusCode.PaymentRequired =>
                $"{Name} says the account has no credit left.",
            _ => $"{Name} said: {await ReasonAsync(response, cancellationToken)}",
        });
    }

    private static async Task<string> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        try
        {
            if (JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() is { Length: > 0 } message)
            {
                return message;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not every service words its errors the same way. The status will do.
        }

        return $"error {(int)response.StatusCode}";
    }
}
