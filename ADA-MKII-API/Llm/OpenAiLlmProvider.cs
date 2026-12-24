using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Text;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace ADA_MKII_API.Llm;

/// <summary>
/// Streaming completions over the OpenAI wire format. Lives here rather than in
/// Core because this is the only place allowed to know which vendor is behind
/// <see cref="ILlmProvider"/>.
///
/// The same protocol is spoken by Ollama, Groq, OpenRouter and others, so
/// pointing <see cref="OpenAiOptions.BaseUrl"/> elsewhere is all that is needed
/// to leave OpenAI entirely.
/// </summary>
public sealed class OpenAiLlmProvider(IOptions<OpenAiOptions> options, IOptions<LlmCatalogOptions> catalog) : ILlmProvider
{
    private readonly OpenAiOptions _options = options.Value;
    private readonly LlmCatalogOptions _catalog = catalog.Value;

    public string Name => "openai";

    public async IAsyncEnumerable<LlmDelta> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var named = request.Provider is null ? null : FindProvider(request.Provider);

        var client = named is null
            ? CreateClient(request.Model, request.Endpoint)
            : CreateClient(request.Model, named);

        var messages = request.Messages.Select(ToChatMessage).ToList();
        var chatOptions = new ChatCompletionOptions
        {
            MaxOutputTokenCount = request.MaxOutputTokens,
        };

        if (named?.SendTemperature ?? true)
        {
            chatOptions.Temperature = (float)request.Temperature;
        }

        foreach (var tool in request.Tools)
        {
            chatOptions.Tools.Add(ChatTool.CreateFunctionTool(
                tool.Name,
                tool.Description,
                BinaryData.FromString(tool.JsonSchema)));
        }

        var updates = client.CompleteChatStreamingAsync(messages, chatOptions, cancellationToken);
        var stream = request.Messages.Any(m => m.Picture is not null)
            ? ReportingRefusedPictures(updates, request.Model, cancellationToken)
            : updates;

        // Tool call arguments arrive in fragments across many updates, keyed by
        // index rather than id - the id itself only turns up on the first
        // fragment. So both are accumulated by index until the stream ends.
        var pending = new SortedDictionary<int, ToolCallBuilder>();

        await foreach (var update in stream.WithCancellation(cancellationToken))
        {
            foreach (var part in update.ContentUpdate)
            {
                if (!string.IsNullOrEmpty(part.Text))
                {
                    yield return new LlmDelta(part.Text);
                }
            }

            foreach (var call in update.ToolCallUpdates)
            {
                if (!pending.TryGetValue(call.Index, out var builder))
                {
                    builder = new ToolCallBuilder();
                    pending[call.Index] = builder;
                }

                builder.Append(call);
            }

            // Usage arrives on the final update, and only when the service
            // chooses to report it - callers must tolerate it being absent.
            // A local backend often omits it, which quietly starves the spend
            // guard; that is acceptable because a local backend costs nothing.
            if (update.Usage is { } usage)
            {
                yield return new LlmDelta(
                    null,
                    new LlmUsage(usage.InputTokenCount, usage.OutputTokenCount));
            }
        }

        // Emitted once the stream is finished rather than on FinishReason: a
        // fragment can still arrive in the same update that reports the reason,
        // and a call cut off halfway would be unparseable JSON.
        if (pending.Count > 0)
        {
            yield return new LlmDelta(null, ToolCalls: [.. pending.Values.Select(b => b.Build())]);
        }
    }

    /// <summary>
    /// Turns "this model does not take images" into something that can be shown.
    ///
    /// There is no common way to ask beforehand, and each service words and
    /// numbers the refusal differently. So this looks for a complaint about
    /// images, or about content that is not a plain string, which is how
    /// text-only services put it. Anything else is left to fail as usual.
    /// </summary>
    private static async IAsyncEnumerable<StreamingChatCompletionUpdate> ReportingRefusedPictures(
        AsyncCollectionResult<StreamingChatCompletionUpdate> updates,
        string model,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var source = updates.GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            try
            {
                if (!await source.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (ClientResultException ex) when (IsAboutPictures(ex))
            {
                throw new PictureRefusedException(
                    $"The AI model '{model}' did not accept the picture. It probably cannot see images. "
                    + "Choose one that can in Settings.",
                    ex);
            }

            yield return source.Current;
        }
    }

    private static bool IsAboutPictures(ClientResultException ex)
    {
        // Sign-in, credit and rate-limit failures are never about the picture,
        // whatever their wording.
        if (ex.Status is 401 or 402 or 403 or 429)
        {
            return false;
        }

        var said = ex.Message + ex.GetRawResponse()?.Content;
        string[] signs = ["image", "vision", "multimodal", "must be a string", "expected a string", "expected string"];

        return signs.Any(s => said.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Reassembles one streamed tool call from its fragments.</summary>
    private sealed class ToolCallBuilder
    {
        private readonly StringBuilder _arguments = new();

        private string? _id;
        private string? _name;

        public void Append(StreamingChatToolCallUpdate update)
        {
            // Each of these is set on whichever fragment happens to carry it, so
            // never overwrite something already known with a later blank.
            if (!string.IsNullOrEmpty(update.ToolCallId))
            {
                _id ??= update.ToolCallId;
            }

            if (!string.IsNullOrEmpty(update.FunctionName))
            {
                _name ??= update.FunctionName;
            }

            var chunk = update.FunctionArgumentsUpdate?.ToString();

            if (!string.IsNullOrEmpty(chunk))
            {
                _arguments.Append(chunk);
            }
        }

        public LlmToolCall Build() =>
            new(_id ?? string.Empty, _name ?? string.Empty, _arguments.ToString());
    }

    private LlmProviderOptions FindProvider(string name) =>
        _catalog.Providers.TryGetValue(name, out var provider) && provider.IsOffered
            ? provider
            : throw new InvalidOperationException($"No provider named '{name}' is configured.");

    /// <summary>
    /// A provider the operator set up. Its key goes to its own address and only
    /// there, because both come from the same configuration entry - a user picks
    /// the name and can influence neither.
    /// </summary>
    private static ChatClient CreateClient(string model, LlmProviderOptions provider) => new(
        model,
        new ApiKeyCredential(string.IsNullOrWhiteSpace(provider.ApiKey) ? "not-required" : provider.ApiKey),
        new OpenAIClientOptions { Endpoint = provider.Endpoint });

    private ChatClient CreateClient(string model, Uri? requested)
    {
        var configured = ParseConfiguredBaseUrl();

        // An operator running accounts for other people can switch this off; the
        // check belongs here rather than in the UI, because the UI is not what
        // makes the outbound request.
        if (!_options.AllowUserBaseUrl)
        {
            requested = null;
        }

        var endpoint = requested ?? configured;

        // The API key goes ONLY to the endpoint the operator configured. A user
        // who points ADA at their own address gets an unauthenticated client,
        // because the alternative is handing this server's OpenAI key to any
        // host a signed-in user cares to name.
        var isConfiguredEndpoint = requested is null || (configured is not null && SameHost(requested, configured));
        var key = isConfiguredEndpoint ? _options.ApiKey : null;

        if (endpoint is null)
        {
            // Default OpenAI, which is useless without a key.
            var credential = new ApiKeyCredential(_options.ApiKey
                ?? throw new InvalidOperationException(
                    "Ada:OpenAI:ApiKey is not configured, and no endpoint was selected. Set the key, "
                    + "or point Ada:OpenAI:BaseUrl at an OpenAI-compatible server."));

            return new ChatClient(model, credential);
        }

        // Local backends such as Ollama ignore the credential, but the client
        // requires one, so send a placeholder rather than nothing.
        return new ChatClient(
            model,
            new ApiKeyCredential(key ?? "not-required"),
            new OpenAIClientOptions { Endpoint = endpoint });
    }

    private Uri? ParseConfiguredBaseUrl() =>
        Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var parsed) ? parsed : null;

    /// <summary>Scheme, host and port - the parts that decide where bytes actually go.</summary>
    private static bool SameHost(Uri left, Uri right) =>
        Uri.Compare(left, right, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;

    private static ChatMessage ToChatMessage(LlmMessage message) => message.Role switch
    {
        ChatRole.System => new SystemChatMessage(message.Content),
        ChatRole.Assistant => ToAssistantMessage(message),

        // A tool result must name the call it answers, or the model cannot pair
        // the two and the request is rejected outright.
        ChatRole.Tool => new ToolChatMessage(message.ToolCallId, message.Content),
        _ when message.Picture is { } picture => new UserChatMessage(
            ChatMessageContentPart.CreateTextPart(message.Content),
            ChatMessageContentPart.CreateImagePart(BinaryData.FromBytes(picture.Jpeg), Picture.MediaType)),
        _ => new UserChatMessage(message.Content),
    };

    private static AssistantChatMessage ToAssistantMessage(LlmMessage message)
    {
        if (message.ToolCalls is not { Count: > 0 } calls)
        {
            return new AssistantChatMessage(message.Content);
        }

        var replayed = calls.Select(c => ChatToolCall.CreateFunctionToolCall(
            c.Id,
            c.Name,
            BinaryData.FromString(string.IsNullOrWhiteSpace(c.ArgumentsJson) ? "{}" : c.ArgumentsJson)));

        var assistant = new AssistantChatMessage(replayed);

        // Anything the model said before reaching for a tool. Skipped when
        // blank: an empty content part is not valid alongside tool calls.
        if (!string.IsNullOrWhiteSpace(message.Content))
        {
            assistant.Content.Add(ChatMessageContentPart.CreateTextPart(message.Content));
        }

        return assistant;
    }
}
