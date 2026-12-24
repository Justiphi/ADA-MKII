namespace ADA_MKII_Core.Contracts;

/// <summary>
/// A user-tweakable, NON-SECRET preference. API keys never live here - they come
/// from environment variables on the server. See CLAUDE.md, "Configuration and secrets".
/// </summary>
public sealed record SettingDto(string Key, string Value);

/// <summary>Well-known <see cref="SettingDto.Key"/> values.</summary>
public static class SettingKeys
{
    public const string Model = "llm.model";

    /// <summary>
    /// Name of one of the providers the operator has set up. Blank means the
    /// server default, or <see cref="BaseUrl"/> if that is set. When this is set
    /// it wins and <see cref="BaseUrl"/> is ignored.
    /// </summary>
    public const string Provider = "llm.provider";

    /// <summary>
    /// OpenAI-compatible endpoint to talk to, e.g. an Ollama server. Blank uses
    /// whatever the server was configured with.
    /// </summary>
    public const string BaseUrl = "llm.baseUrl";
    public const string SystemPrompt = "llm.systemPrompt";
    public const string Temperature = "llm.temperature";
    public const string MaxTokensPerTurn = "llm.maxTokensPerTurn";
    public const string HistoryMessageLimit = "llm.historyMessageLimit";

    /// <summary>
    /// Whether to offer tools to the model. On by default.
    ///
    /// An escape hatch, not a feature: most OpenAI-compatible servers ignore
    /// tools they cannot honour, but some reject the request outright, which
    /// would break chat entirely rather than just losing tool calls. Turning this
    /// off keeps ADA usable on such a backend.
    /// </summary>
    public const string ToolsEnabled = "llm.toolsEnabled";

    /// <summary>
    /// Tokens permitted per calendar month; 0 disables the guard. Tokens rather
    /// than currency: counts are exact and provider-independent, while a price
    /// table goes stale and varies per model.
    /// </summary>
    public const string MonthlyTokenBudget = "cost.monthlyTokenBudget";
    /// <summary>
    /// Free-text place name for weather, e.g. "Tauranga, NZ". Blank uses the
    /// server's configured default.
    ///
    /// Per-account rather than server config because it is a preference, not a
    /// secret, and because the server is on a VPS that is nowhere near the user -
    /// the same reason the calendar takes its zone from the browser.
    /// </summary>
    public const string WeatherLocation = "weather.location";

    /// <summary>What ADA calls the user, e.g. "boss". Blank uses the account's display name.</summary>
    public const string PersonaAddress = "persona.address";

    /// <summary>Whether ADA may make dry remarks. On by default.</summary>
    public const string PersonaDryWit = "persona.dryWit";

    /// <summary>
    /// Whether ADA may act on the user's PC at all. Off unless set to true. What
    /// it may then do is decided on the PC itself, in the companion.
    /// </summary>
    public const string PcControlEnabled = "pc.enabled";

    /// <summary>Whether ADA may look things up on the web. On by default.</summary>
    public const string WebEnabled = "web.enabled";

    /// <summary>Name of the search service to use. Blank means the server's first.</summary>
    public const string WebProvider = "web.provider";

    /// <summary>When ADA may speak up by herself, as JSON. See <c>AlertPreferences</c>.</summary>
    public const string Alerts = "alerts";

    /// <summary>The local date of the last morning briefing, so that it is read on one device only.</summary>
    public const string LastBriefing = "alerts.lastBriefing";

    public const string UseElevenLabs = "voice.useElevenLabs";
    public const string VoiceId = "voice.voiceId";

    /// <summary>Master switch for voice input and spoken replies.</summary>
    public const string VoiceEnabled = "voice.enabled";

    /// <summary>What wakes ADA when listening hands-free. Blank uses the device's default.</summary>
    public const string WakePhrase = "voice.wakePhrase";

    /// <summary>
    /// Which engine handles speech. See <see cref="SpeechProviders"/>. Defaults to
    /// the platform's own: it is free, lower latency, and keeps audio on the device.
    /// </summary>
    public const string SpeechProvider = "voice.speechProvider";
}

/// <summary>Values for <see cref="SettingKeys.SpeechProvider"/>.</summary>
public static class SpeechProviders
{
    /// <summary>The platform's built-in speech. Default: free, on-device, no key.</summary>
    public const string Native = "native";

    /// <summary>
    /// Route audio through ADA-MKII-Server. Works where a platform has no usable
    /// speech engine, at the cost of sending audio off the device and paying a
    /// provider per minute.
    /// </summary>
    public const string Server = "server";

    public const string Default = Native;
}
