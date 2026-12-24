namespace ADA_MKII_Core;

/// <summary>
/// Every route string, consumed by BOTH ADA-MKII-Server (endpoint mapping) and
/// the HTTP client in this assembly (URL building). Having one definition is
/// what stops the two from drifting apart.
/// </summary>
public static class ApiRoutes
{
    public const string Health = "/health";

    /// <summary>Streams a conversational turn as server-sent events.</summary>
    public const string Chat = "/api/chat";

    /// <summary>
    /// Where a phone gets the ADA app and this server's address. Present only on a
    /// server that was given an app to hand out.
    /// </summary>
    public static class Phone
    {
        public const string Page = "/phone";

        public const string App = "/phone/ADA.apk";
    }

    public static class Auth
    {
        /// <summary>Exchanges a username and password for a bearer token. Anonymous.</summary>
        public const string Login = "/api/auth/login";

        /// <summary>Revokes the token used to make the call.</summary>
        public const string Logout = "/api/auth/logout";

        /// <summary>Returns the account the current token belongs to.</summary>
        public const string Me = "/api/auth/me";
    }

    public static class Conversations
    {
        public const string Base = "/api/conversations";

        public static string ById(Guid id) => $"{Base}/{id}";

        public static string Messages(Guid id) => $"{Base}/{id}/messages";
    }

    public static class Notes
    {
        public const string Base = "/api/notes";

        public static string ById(Guid id) => $"{Base}/{id}";

        public static string Search(string query) => $"{Base}/search?q={Uri.EscapeDataString(query)}";
    }

    public static class Memories
    {
        public const string Base = "/api/memories";

        public static string ById(Guid id) => $"{Base}/{id}";

        public static string Search(string query) => $"{Base}/search?q={Uri.EscapeDataString(query)}";
    }

    public static class Calendar
    {
        public const string Base = "/api/calendar";

        public static string ById(Guid id) => $"{Base}/{id}";

        /// <summary>Expanded occurrences in a window - what a calendar view asks for.</summary>
        public static string Occurrences(DateTimeOffset fromUtc, DateTimeOffset toUtc) =>
            $"{Base}/occurrences?from={Uri.EscapeDataString(fromUtc.ToString("o"))}&to={Uri.EscapeDataString(toUtc.ToString("o"))}";

        public static string CancelOccurrence(Guid id) => $"{Base}/{id}/cancel";
    }

    public static class Alarms
    {
        public const string Base = "/api/alarms";

        public static string ById(Guid id) => $"{Base}/{id}";

        public static string Dismiss(Guid id) => $"{Base}/{id}/dismiss";
    }

    /// <summary>3D models. Called designs in code, where "model" means the language model.</summary>
    public static class Designs
    {
        public const string Base = "/api/designs";

        /// <summary>How often the server proves the feed is alive. Both ends depend on it.</summary>
        public const int HeartbeatSeconds = 20;

        public const string Selection = $"{Base}/selection";

        public static string ById(Guid id) => $"{Base}/{id}";

        public static string Changes(Guid id) => $"{Base}/{id}/changes";

        public static string Undo(Guid id) => $"{Base}/{id}/undo";

        /// <summary>Changes as they happen (server-sent events).</summary>
        public static string Feed(Guid? open) => open is null ? $"{Base}/feed" : $"{Base}/feed?open={open}";
    }

    public static class Weather
    {
        public const string Base = "/api/weather";

        /// <summary>A named place, or the account's own setting when omitted.</summary>
        public static string For(string? location) =>
            string.IsNullOrWhiteSpace(location)
                ? Base
                : $"{Base}?location={Uri.EscapeDataString(location)}";
    }

    public static class Briefing
    {
        public const string Base = "/api/briefing";

        /// <summary>The day as seen from a zone, or from UTC when it is not known.</summary>
        public static string For(string? timeZoneId) =>
            string.IsNullOrWhiteSpace(timeZoneId)
                ? Base
                : $"{Base}?timeZone={Uri.EscapeDataString(timeZoneId)}";
    }

    public static class Llm
    {
        /// <summary>The model providers this server offers, by name.</summary>
        public const string Providers = "/api/llm/providers";
    }

    public static class Web
    {
        /// <summary>The search services this server offers, by name.</summary>
        public const string SearchProviders = "/api/web/search-providers";
    }

    public static class Pc
    {
        public const string Base = "/api/pc";

        /// <summary>How often the server proves the link is alive. Both ends depend on it.</summary>
        public const int HeartbeatSeconds = 20;

        public const string Status = $"{Base}/status";

        public const string Approvals = $"{Base}/approvals";

        public static string Approval(Guid id) => $"{Approvals}/{id}";

        /// <summary>The companion's command stream (server-sent events).</summary>
        public const string Connect = $"{Base}/connect";

        public static string Claim(Guid commandId) => $"{Base}/commands/{commandId}/claim";

        public static string Result(Guid commandId) => $"{Base}/commands/{commandId}/result";
    }

    public static class Settings
    {
        public const string Base = "/api/settings";

        public static string ByKey(string key) => $"{Base}/{Uri.EscapeDataString(key)}";
    }
}
