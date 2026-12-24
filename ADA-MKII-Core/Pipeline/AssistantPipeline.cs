using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Logging;
using ADA_MKII_Core.Pictures;
using ADA_MKII_Core.Tools;
using ADA_MKII_Core.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ADA_MKII_Core.Pipeline;

/// <summary>
/// One conversational turn end to end: resolve settings, check spend, load and
/// trim history, call the model, stream deltas out, persist the result.
/// </summary>
public sealed class AssistantPipeline(
    ILlmProvider llm,
    ILlmProviderCatalog providers,
    IConversationStore conversations,
    ISettingsStore settings,
    IUsageStore usage,
    IToolRegistry tools,
    IWebSearchCatalog searches,
    IMemoryStore memories,
    IEnumerable<ITurnGrounding> surroundings,
    AssistantTurnContext turn,
    RecentPictures pictures,
    IAccountContext account,
    IOptions<AssistantOptions> options,
    TimeProvider clock,
    ILogger<AssistantPipeline> logger) : IAssistantPipeline
{
    private readonly AssistantOptions _defaults = options.Value;

    /// <summary>
    /// How many times the model may call tools and be asked again within one
    /// turn. Every iteration is a billed model call, and a confused model will
    /// happily loop, so this is deliberately small: enough for "look it up, then
    /// act on what you found, then answer", not enough to run away.
    /// </summary>
    private const int MaxToolIterations = 4;

    /// <summary>
    /// How many memories to put in front of the model unprompted. Enough to feel
    /// like it knows the user, few enough that it is not paying to re-read its
    /// whole memory every turn - recall exists for the rest.
    /// </summary>
    private const int AmbientMemoryCount = 8;

    private const string SpokenGuidance =
        "The user is speaking to you and may not be able to see a screen, so everything in your reply is "
        + "read aloud, lists included. Their words come from speech recognition: allow for misheard words, "
        + "and check before acting on one that matters.";

    public async IAsyncEnumerable<ChatStreamEvent> RunAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Picture is not null && !Picture.IsAcceptable(request.Picture))
        {
            yield return ChatStreamEvent.Failed("That picture could not be used. It has to be a JPEG of 2 MB or less.");
            yield break;
        }

        var message = request.Message;

        if (string.IsNullOrWhiteSpace(message))
        {
            if (request.Picture is null)
            {
                yield return ChatStreamEvent.Failed("Message is required.");
                yield break;
            }

            message = "What is this?";
        }

        // Everything time-related in this turn - the prompt's "now", and any date
        // a tool has to resolve - hangs off the caller's zone.
        turn.SetZone(request.TimeZoneId);

        var systemPrompt = await ResolveAsync(SettingKeys.SystemPrompt, _defaults.SystemPrompt, cancellationToken);
        var persona = await Persona.LoadAsync(settings, cancellationToken);
        var temperature = await ResolveDoubleAsync(SettingKeys.Temperature, _defaults.Temperature, cancellationToken);
        var maxTokens = await ResolveIntAsync(SettingKeys.MaxTokensPerTurn, _defaults.MaxOutputTokens, cancellationToken);
        var historyLimit = await ResolveIntAsync(SettingKeys.HistoryMessageLimit, _defaults.HistoryMessageLimit, cancellationToken);
        var budget = await ResolveLongAsync(SettingKeys.MonthlyTokenBudget, _defaults.MonthlyTokenBudget, cancellationToken);
        var endpoint = await ResolveEndpointAsync(cancellationToken);
        var toolsEnabled = await ResolveBoolAsync(SettingKeys.ToolsEnabled, true, cancellationToken);

        // Withheld rather than offered and refused, so an account that never
        // turned PC control on does not pay to describe it on every turn.
        var pcEnabled = await ResolveBoolAsync(SettingKeys.PcControlEnabled, false, cancellationToken);
        var webEnabled = await ResolveBoolAsync(SettingKeys.WebEnabled, true, cancellationToken);
        var canSearch = webEnabled && (await searches.ListAsync(cancellationToken)).Count > 0;

        var offeredTools = tools.Definitions
            .Where(t => t.Name switch
            {
                WebTools.Search => canSearch,
                WebTools.Read => webEnabled,
                _ => pcEnabled || !t.Name.StartsWith(PcTool.NamePrefix, StringComparison.Ordinal),
            })
            .ToList();

        // A provider the operator has since removed is refused rather than quietly
        // replaced: falling back would send this conversation to a company the
        // user did not choose.
        //
        // An address the user typed is a choice too, so the server's default
        // provider only applies when there is neither.
        var chosen = await ResolveAsync(
            SettingKeys.Provider,
            endpoint is null ? _defaults.Provider?.Trim() ?? string.Empty : string.Empty,
            cancellationToken);
        LlmProviderDto? provider = null;

        if (chosen.Length > 0)
        {
            var offered = await providers.ListAsync(cancellationToken);
            provider = offered.FirstOrDefault(p => string.Equals(p.Name, chosen, StringComparison.OrdinalIgnoreCase));

            if (provider is null)
            {
                yield return ChatStreamEvent.Failed(
                    $"The AI provider '{chosen}' is no longer set up on this server. Choose another in Settings.");
                yield break;
            }
        }

        // The server's own default model only means something to its own default
        // backend, so it is not offered to a named provider.
        var model = await ResolveAsync(
            SettingKeys.Model,
            provider is null ? _defaults.Model : provider.DefaultModel ?? string.Empty,
            cancellationToken);

        if (model.Length == 0)
        {
            yield return ChatStreamEvent.Failed($"Choose a model for {provider?.Name} in Settings.");
            yield break;
        }

        // Spend guard first: refusing before the model call is the only way it
        // actually saves money.
        if (budget > 0)
        {
            var now = clock.GetUtcNow();
            var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var used = await usage.GetTokensSinceAsync(monthStart, cancellationToken);

            if (used >= budget)
            {
                CoreLog.BudgetExhausted(logger, used, budget);
                yield return ChatStreamEvent.Failed(
                    $"Monthly token budget reached ({used:N0} of {budget:N0}). Raise '{SettingKeys.MonthlyTokenBudget}' to continue.");
                yield break;
            }
        }

        var conversation = request.ConversationId is { } id
            ? await conversations.GetAsync(id, cancellationToken)
            : await conversations.CreateAsync(Summarise(message), cancellationToken);

        if (conversation is null)
        {
            yield return ChatStreamEvent.Failed("Conversation not found.");
            yield break;
        }

        // Persist the user's message before calling the model, so a failure or a
        // disconnect mid-stream cannot lose what they said. Of a picture, only the
        // fact that there was one is kept.
        await conversations.AppendMessageAsync(
            conversation.Id,
            new AppendMessageRequest(ChatRole.User, request.Picture is null ? message : $"{message}\n(A picture was attached.)"),
            cancellationToken);

        turn.ConversationId = conversation.Id;

        // Whether the model has been shown a picture, which may have a stranger's
        // writing in it. From then on, only the tools in PictureRules may run.
        var pictureSeen = request.Picture is not null;

        if (request.Picture is { } attached)
        {
            pictures.Keep(account.AccountId, conversation.Id, attached);
        }
        else if (pictures.Find(account.AccountId, conversation.Id) is null)
        {
            offeredTools.RemoveAll(t => t.Name == LookAgainTool.ToolName);
        }

        turn.PreviousReply = conversation.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant)?.Content;

        // Only the user's own words. ADA's earlier replies may repeat what a web
        // page said, so an address in one of those is not the user's choice.
        foreach (var said in conversation.Messages.Where(m => m.Role == ChatRole.User))
        {
            turn.Addresses.AddMentionedIn(said.Content);
        }

        turn.Addresses.AddMentionedIn(message);

        var grounding = await BuildGroundingAsync(cancellationToken);

        if (request.IsSpoken)
        {
            grounding = SpokenGuidance + Environment.NewLine + Environment.NewLine + grounding;
        }

        if (request.Picture is not null)
        {
            grounding += $"{Environment.NewLine}{Environment.NewLine}The user's message comes with a picture. {PictureRules.Guidance}";
        }

        foreach (var surrounding in surroundings)
        {
            if (await surrounding.DescribeAsync(cancellationToken) is { } description)
            {
                grounding += Environment.NewLine + Environment.NewLine + description;
            }
        }

        var history = BuildPrompt($"{systemPrompt.TrimEnd()}\n\n{persona.ToInstructions()}", grounding, conversation.Messages, historyLimit, new LlmMessage(ChatRole.User, message) { Picture = request.Picture });

        var buffer = new StringBuilder();
        var tokensIn = 0;
        var tokensOut = 0;

        // The same for text from the web, after which it may only read pages.
        var outsideTextRead = false;

        // The tool loop: stream a reply, and if the model asked for tools instead
        // of answering, run them, append what they said, and ask again. Text and
        // tool calls are not exclusive - a model may narrate before acting - so
        // anything it says along the way is streamed through and kept.
        for (var iteration = 0; ; iteration++)
        {
            // Two separate limits, so a turn that has met both keeps only what
            // both allow.
            if (pictureSeen)
            {
                offeredTools.RemoveAll(t => !PictureRules.Allows(t.Name));
            }

            if (outsideTextRead)
            {
                offeredTools.RemoveAll(t => t.Name != WebTools.Read);
            }

            // Stop offering tools on the final iteration, which forces the model
            // to produce prose rather than asking for a call that would have
            // nowhere to go.
            var offeredNow = toolsEnabled && iteration < MaxToolIterations ? [.. offeredTools] : new List<LlmToolDefinition>();

            var llmRequest = new LlmRequest(model, history, maxTokens, temperature)
            {
                Endpoint = provider is null ? endpoint : null,
                Provider = provider?.Name,
                Tools = offeredNow,
            };

            var calls = new List<LlmToolCall>();
            var spoken = new StringBuilder();

            await foreach (var delta in llm.StreamAsync(llmRequest, cancellationToken))
            {
                if (delta.Usage is { } u)
                {
                    // Summed, not replaced: every iteration is separately billed,
                    // and the budget only means anything if it counts all of them.
                    tokensIn += u.TokensIn;
                    tokensOut += u.TokensOut;
                }

                if (!string.IsNullOrEmpty(delta.Text))
                {
                    spoken.Append(delta.Text);
                    buffer.Append(delta.Text);
                    yield return ChatStreamEvent.Delta(delta.Text);
                }

                if (delta.ToolCalls is { Count: > 0 } requested)
                {
                    calls.AddRange(requested);
                }
            }

            if (calls.Count == 0)
            {
                break;
            }

            if (iteration >= MaxToolIterations)
            {
                // Belt and braces: Tools was already emptied above, so a model
                // that still asks is one ignoring the request.
                CoreLog.ToolLoopExhausted(logger, MaxToolIterations);
                break;
            }

            // The model has to see its own request replayed, or the results
            // below pair with nothing.
            history.Add(new LlmMessage(ChatRole.Assistant, spoken.ToString()) { ToolCalls = calls });

            Picture? shown = null;

            foreach (var call in calls)
            {
                // A model can name a tool it was not offered, and text from a web
                // page or a picture can tell it to, so what was offered is
                // enforced here.
                if (!offeredNow.Any(t => string.Equals(t.Name, call.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var refusal = pictureSeen ? PictureRules.Refusal : $"The tool '{call.Name}' is not available right now.";
                    history.Add(new LlmMessage(ChatRole.Tool, refusal) { ToolCallId = call.Id });
                    continue;
                }

                yield return ChatStreamEvent.Tool(call.Name);

                var result = await tools.InvokeAsync(call.Name, call.ArgumentsJson, cancellationToken);

                history.Add(new LlmMessage(ChatRole.Tool, result.Content) { ToolCallId = call.Id });

                if (result.Sources.Count > 0)
                {
                    yield return ChatStreamEvent.Consulted(result.Sources);
                }

                // From here the model may be following a stranger's orders, so it
                // loses everything that could carry them out: changing records,
                // the PC, and new searches, which could carry the user's own notes
                // off this server. Calls made alongside this one still run; the
                // model chose those before it had read anything.
                if (result.Picture is not null)
                {
                    shown = result.Picture;
                    pictureSeen = true;
                }
                else
                {
                    outsideTextRead |= result.IsFromOutside;
                }
            }

            // After every result, because results have to directly follow the
            // calls they answer, and cannot carry a picture themselves.
            if (shown is not null)
            {
                pictures.Keep(account.AccountId, conversation.Id, shown);
                history.Add(new LlmMessage(ChatRole.User, $"(The picture you asked to see. {PictureRules.Guidance})") { Picture = shown });
            }
        }

        // Reached only on a completed stream. If the client disconnects, the
        // enumerator is cancelled and we never get here - the partial reply is
        // discarded, which is the point: the turn stops burning tokens.
        var finalUsage = new LlmUsage(tokensIn, tokensOut);
        var text = buffer.ToString().Trim();

        var saved = await conversations.AppendMessageAsync(
            conversation.Id,
            new AppendMessageRequest(ChatRole.Assistant, text, finalUsage.TokensIn, finalUsage.TokensOut),
            cancellationToken);

        CoreLog.TurnComplete(logger, provider?.Name ?? llm.Name, model, finalUsage.TokensIn, finalUsage.TokensOut, history.Count);

        yield return ChatStreamEvent.Done(conversation.Id, saved?.Id ?? Guid.Empty, finalUsage);
    }

    /// <summary>
    /// System prompt, then the tail of the conversation, then the new message.
    /// Trimming keeps the oldest turns out rather than the newest: recent context
    /// is what the model actually needs.
    /// </summary>
    private static List<LlmMessage> BuildPrompt(
        string systemPrompt,
        string grounding,
        IReadOnlyList<ChatMessageDto> history,
        int limit,
        LlmMessage newMessage)
    {
        var messages = new List<LlmMessage>(capacity: limit + 3)
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.System, grounding),
        };

        // Only user and assistant turns are replayed. Tool traffic belongs to the
        // turn that produced it: replaying a stored tool result without the call
        // it answered is malformed, and the assistant's prose already says what
        // came of it.
        var conversational = history.Where(m => m.Role is ChatRole.User or ChatRole.Assistant).ToList();
        var recent = conversational.Count > limit ? conversational.Skip(conversational.Count - limit) : conversational;

        messages.AddRange(recent.Select(m => new LlmMessage(m.Role, m.Content)));
        messages.Add(newMessage);

        return messages;
    }

    /// <summary>
    /// The two things the model cannot work out for itself: what time it is where
    /// the user is, and what it already knows about them.
    ///
    /// Without the first, "remind me tomorrow at 3" is unanswerable. The second
    /// is here rather than left to the recall tool because the common case is
    /// wanting one fact in passing, and spending a whole billed iteration on a
    /// tool call to get it is worse than sending eight short lines.
    /// </summary>
    private async Task<string> BuildGroundingAsync(CancellationToken cancellationToken)
    {
        var local = turn.LocalNow;

        var grounding = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"The user's local time is {local:dddd d MMMM yyyy, HH:mm} ({turn.Zone.Id}). ")
            .Append("Interpret and answer with times in that zone, and never convert them to UTC yourself.");

        // A failure to read memories must not take the turn down with it - the
        // model can still be useful without them, and recall remains available.
        IReadOnlyList<MemoryDto> recent;

        try
        {
            recent = await memories.ListRecentAsync(AmbientMemoryCount, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return grounding.ToString();
        }

        if (recent.Count == 0)
        {
            return grounding.ToString();
        }

        grounding.AppendLine().AppendLine().Append("What you already know about the user:");

        foreach (var memory in recent)
        {
            grounding.AppendLine().Append(CultureInfo.InvariantCulture, $"- {memory.Content}");
        }

        return grounding.ToString();
    }

    private static string Summarise(string message) =>
        message.Length <= 60 ? message : message[..57] + "...";

    /// <summary>
    /// The endpoint the user chose, if any. Rejected unless it is an absolute
    /// http/https URL: the server is what makes this call, so an address that
    /// arrives from a settings page is a request this server will issue on
    /// someone else's say-so. A bad value falls back to the server's own
    /// configuration rather than failing the turn.
    /// </summary>
    private async Task<Uri?> ResolveEndpointAsync(CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(SettingKeys.BaseUrl, ct);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme is "http" or "https" ? uri : null;
    }

    private async Task<string> ResolveAsync(string key, string fallback, CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(key, ct);
        return string.IsNullOrWhiteSpace(raw) ? fallback : raw;
    }

    private async Task<int> ResolveIntAsync(string key, int fallback, CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(key, ct);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private async Task<long> ResolveLongAsync(string key, long fallback, CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(key, ct);
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private async Task<bool> ResolveBoolAsync(string key, bool fallback, CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(key, ct);
        return bool.TryParse(raw, out var value) ? value : fallback;
    }

    private async Task<double> ResolveDoubleAsync(string key, double fallback, CancellationToken ct)
    {
        var raw = await settings.GetAsync<string>(key, ct);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
