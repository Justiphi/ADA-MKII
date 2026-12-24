# ADA — Advanced Digital Assistant

A personal voice-and-text assistant targeting **Windows, Android and Linux**, plus a lower-priority Discord text bot. .NET 10 throughout.

## Read this first

**This is a ground-up rebuild.** Every file currently in the repo outside `ADA-MKII-UI/Resources/` is placeholder scaffolding to be replaced. **Git history is not a reference** — do not mine earlier commits for code or design intent. This document is the sole source of architectural truth. If the code disagrees with it, the code is what changes.

**The naming trap — internalise this before touching anything:**

| Project | Direction | Meaning |
|---|---|---|
| `ADA-MKII-API` | **Outbound** | A class library of *clients we call*: OpenAI, ElevenLabs, weather. Not a web server. |
| `ADA-MKII-Server` | **Inbound** | The ASP.NET Core HTTP API *we host* on the VPS. This is the web server. |

**Naming convention (deliberate, do not "fix"):** folders and projects use `ADA-MKII-*`; root namespaces use `ADA_MKII_*` with dotted sub-namespaces (`ADA_MKII_Core.Abstractions`). Hyphens are illegal in namespaces, so the two differ by design. New projects follow the same pattern.

## Settled decisions

These are closed. Do not reopen them without an explicit instruction.

| Decision | Choice | Why |
|---|---|---|
| **Linux strategy** | Blazor Hybrid + web head | MAUI has no official Linux desktop target. Razor components are authored once and hosted in a `BlazorWebView` on Windows/Android and in a Blazor Server head for Linux browsers. |
| **Data topology** | All access via a self-hosted web API | Only the server holds SQL credentials and the EF `DbContext`. Nothing else is safe to ship to a phone. |
| **Project count** | 8 | The original 5 plus `Server`, `Web`, `UI-Shared`. DTOs and the HTTP client SDK fold into Core rather than getting their own projects. `DataManager` and `Companion` came later, each because it has to be a separate Windows program. |
| **MAUI targets** | `net10.0-android` + `net10.0-windows10.0.19041.0` only | iOS and MacCatalyst are dropped — not required, and they cost build time and a Mac. |
| **Existing sample UI** | Strip it | The MAUI project is currently the stock project/task-manager sample. Delete its content; keep `Resources/` (icons, fonts, splash). |
| **Network + auth** | Public HTTPS + per-device bearer token | Reverse proxy with Let's Encrypt, long random token per device, rate limiting. |

## Project graph

| Project | SDK | TFM(s) | Purpose |
|---|---|---|---|
| `ADA-MKII-Core` | `Microsoft.NET.Sdk` | `net10.0` | Domain model, **all abstractions**, DTOs, `ApiRoutes`, orchestration pipeline, and the typed HTTP client SDK. |
| `ADA-MKII-API` | `Microsoft.NET.Sdk` | `net10.0` | Outbound providers: OpenAI, ElevenLabs, weather. **Server-only.** |
| `ADA-MKII-Data` | `Microsoft.NET.Sdk` | `net10.0` | EF Core + SQL Server, `AdaDbContext`, entities, migrations. **Server-side only.** |
| `ADA-MKII-DataManager` | `Microsoft.NET.Sdk` + `UseWPF` | `net10.0-windows` | Operator tool. Creates and administers accounts against the database directly. **The only way to create an account.** |
| `ADA-MKII-Server` | `Microsoft.NET.Sdk.Web` | `net10.0` | Minimal API hosted on the VPS. The only process holding secrets. |
| `ADA-MKII-UI-Shared` | `Microsoft.NET.Sdk.Razor` | `net10.0` | Razor Class Library — every component, page and CSS. Shared by both UI heads. |
| `ADA-MKII-UI` | `Microsoft.NET.Sdk.Razor` + `UseMaui` | `net10.0-android;net10.0-windows10.0.19041.0` | Blazor Hybrid host + device STT/TTS/SecureStorage. |
| `ADA-MKII-Web` | `Microsoft.NET.Sdk.Web` | `net10.0` | Blazor Server head for Linux. Web Speech API interop. |
| `ADA-MKII-Companion` | `Microsoft.NET.Sdk` + `UseWindowsForms` | `net10.0-windows` | Notification-area app on the user's own PC. Carries out what ADA asks, within what that PC's owner allowed. |
| `ADA-MKII-Discord` | `Microsoft.NET.Sdk` (Worker) | `net10.0` | Discord.Net bot, text only. **Lowest priority.** |

### Reference edges

```
Core          → (no project references)
API           → Core
Data          → Core
Server        → Core, API, Data
UI-Shared     → Core
UI (MAUI)     → Core, UI-Shared
Web           → Core, UI-Shared
Companion     → Core
Discord       → Core
```

```
                        ┌──────────────────┐
                        │   ADA-MKII-Core  │  abstractions · DTOs · pipeline · HTTP client
                        └─▲──▲──▲──▲───▲───┘
            ┌─────────────┘  │  │  │   └──────────────┐
            │                │  │  └────────┐         │
   ┌────────┴───────┐ ┌──────┴──┴─────┐ ┌───┴──────┐ ┌┴─────────────┐
   │  ADA-MKII-API  │ │ ADA-MKII-Data │ │UI-Shared │ │   Discord    │
   │ OpenAI/11Labs  │ │ EF + SqlServer│ │  (RCL)   │ │ (text only)  │
   └────────▲───────┘ └───────▲───────┘ └─▲──────▲─┘ └──────┬───────┘
            │                 │           │      │          │
            └────────┬────────┘     ┌─────┘      └────┐     │
                     │              │                 │     │
            ┌────────┴────────┐ ┌───┴──────┐ ┌────────┴─────┴──┐
            │ ADA-MKII-Server │ │ UI (MAUI)│ │  ADA-MKII-Web   │
            │  (ASP.NET Core) │ │  Hybrid  │ │  Blazor Server  │
            └────────▲────────┘ └────┬─────┘ └────────┬────────┘
                     │               │                │
                     └───── HTTPS + bearer token ─────┘
```

**Mechanical check:** `API` and `Data` have exactly one consumer — `Server`. Therefore no head transitively pulls `Microsoft.EntityFrameworkCore.*`, `Microsoft.Data.SqlClient`, `OpenAI` or `ElevenLabs-DotNet`. Verify with:

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/ada-dev/scripts/check-layering.ps1
```

It exits non-zero on a violation, so it doubles as a CI gate. An EF Core or provider-SDK hit in `UI`, `Web`, `Discord`, `Companion` or `UI-Shared` is a layering violation, not a curiosity.

> **Operational commands** — migrations, running the heads, smoke-testing the API, and the causes of this repo's recurring build failures — are documented in the `ada-dev` skill at `.claude/skills/ada-dev/SKILL.md`. This file stays the source of truth for architecture; that one for procedure.

Core carries the HTTP client SDK (`HttpConversationStore`, `HttpSettingsStore`) as a consequence of the 8-project choice. Core therefore takes `Microsoft.Extensions.Http` and `Microsoft.Extensions.Http.Resilience` — but still no EF, no MAUI, no ASP.NET, no provider SDKs.

## Runtime data flow

The single most load-bearing property of this design:

**All database access and all third-party API traffic goes through `ADA-MKII-Server`. No client does either directly.**

```
MAUI (Win/Android) ─┐
Web head (Linux)   ─┤
PC companion       ─┼─ HTTPS + bearer token ─→ ADA-MKII-Server ─┬─→ SQL Server (localhost only)
Discord bot        ─┘                                           └─→ OpenAI / ElevenLabs / weather
```

- No client opens a SQL connection. SQL Server binds to **localhost on the VPS** and is unreachable from any device.
- No client holds a provider API key. A client posts to `/api/chat`; the server performs the LLM call and any tool invocations.
- **Each client carries exactly one secret: its own device bearer token.** A compromised device leaks a revocable token — not the SQL credentials, not the OpenAI key. This is the entire rationale for the topology.

**One deliberate exception — on-device speech.** STT and TTS run locally wherever the platform supports it: MAUI via `SpeechToText`/`TextToSpeech`, the web head via the browser's Web Speech API. That audio never reaches the server. Only the fallback paths (Firefox, or ElevenLabs voice output) round-trip through `/api/speech/*`. Streaming mic audio to the VPS for something the device does free would be worse on both latency and cost.

## Layering rules

Self-audit against these before finishing any change.

1. **Core references no project.** Its only packages are `Microsoft.Extensions.{DependencyInjection,Logging,Options}.Abstractions` and `Microsoft.Extensions.Http[.Resilience]`.
2. **Core defines every cross-project interface.** Implementations live in the project that owns the technology.
3. **`Data` and `API` may be referenced only by `Server`** — plus `DataManager`, which references `Data`. That is the single deliberate exception: `DataManager` is a second server-side process, not a head, and it exists precisely to do what no client may. It therefore holds SQL credentials and **must only run somewhere trusted** — on the VPS, or over a VPN or SSH tunnel. Never install it on a shared or mobile device.
4. **No head (`UI`, `Web`, `Discord`, `Companion`) may reference `Data`, `API`, or `Server`.**
5. **`UI-Shared` contains no platform-conditional code** (`#if ANDROID` / `#if WINDOWS`) and **must not reference `Microsoft.Maui.*`**. If it does, the Web head stops compiling — that is the enforcement mechanism, and it is a feature.
6. **Only `Server` reads provider secrets.** Heads hold exactly one secret: the device bearer token.
7. **EF entities are internal to `Data`** and never cross the wire. Stores return Core DTOs.
8. **Implementations are named `<Provider><Interface>`:** `OpenAiLlmProvider`, `SqlConversationStore`, `HttpConversationStore`, `MauiSpeechToTextService`, `WebSpeechToTextService`.

## Key abstractions

All interfaces live in `ADA_MKII_Core.Abstractions`.

| Interface | Shape | Implementations |
|---|---|---|
| `ILlmProvider` | `IAsyncEnumerable<LlmDelta> StreamAsync(LlmRequest, CancellationToken)` | `OpenAiLlmProvider` and `EchoLlmProvider`, chosen per turn by `RoutingLlmProvider` (API) |
| `IAssistantTool` | `Name`, `Description`, `JsonSchema`, `Task<ToolResult> InvokeAsync(JsonElement, CancellationToken)` | `CreateNoteTool`, `SearchNotesTool`, `CreateEventTool`, `ListEventsTool`, `RememberTool`, `RecallTool`, `SetTimerTool` and others (**Core**, see below); `WeatherTool`, `WebSearchTool`, `ReadWebPageTool` (API) |
| `IToolRegistry` | Discovery + dispatch of `IAssistantTool` | Core |
| `IIntentDispatcher` | `Task<CommandResult?> TryHandleAsync(...)` — deterministic commands before the LLM | Core |
| `IAssistantPipeline` | `IAsyncEnumerable<ChatStreamEvent> RunAsync(ChatRequest, CancellationToken)` — the one entry point | `AssistantPipeline` (Core, server-side) **and** `HttpAssistantPipeline` (Core, client-side over SSE) |
| `IConversationStore` | `Create` / `Get` / `List` / `AppendMessage` | `SqlConversationStore` (Data) **and** `HttpConversationStore` (Core) |
| `ISettingsStore` | `GetAsync<T>(key, ct)` / `SetAsync(key, value, ct)` | `SqlSettingsStore` (Data), `HttpSettingsStore` (Core) |
| `ISecretStore` | Device token only | `SecureStorageSecretStore` (MAUI), config-backed (Web), env-backed (Discord) |
| `ISpeechToTextService` | `RequestPermissionAsync`, `IAsyncEnumerable<SpeechPartial> ListenAsync(CultureInfo, ct)` | `MauiSpeechToTextService`, `WebSpeechToTextService`, `NullSpeechToTextService` |
| `ITextToSpeechService` | `SpeakAsync(text, options, ct)`, `StopAsync()` | `MauiTextToSpeechService`, `WebSpeechSynthesisService`, `ElevenLabsTtsService` (API) |
| `INoteStore` | `Create` / `Get` / `List` / `Search` / `Update` / `Delete` | `SqlNoteStore` (Data), `HttpNoteStore` (Core) |
| `ICalendarStore` | Series CRUD plus `ListOccurrencesAsync(from, to, ct)` and `CancelOccurrenceAsync` | `SqlCalendarStore` (Data), `HttpCalendarStore` (Core) |
| `IAlarmStore` | `Create` / `List` / `DismissAsync(id, dueUtc)` / `Delete` for timers, alarms and spoken reminders | `SqlAlarmStore` (Data), `HttpAlarmStore` (Core) |
| `IAnnouncer` | `SayAsync(text, ct)`: speak without having been spoken to | `Announcer` (UI-Shared) |
| `IMemoryStore` | `Create` / `ListRecent` / `Search` / `Delete` | `SqlMemoryStore` (Data), `HttpMemoryStore` (Core) |
| `IWeatherProvider` | `GetForecastAsync(location, ct)`; null location means the account's setting | `OpenMeteoWeatherProvider` (API), `HttpWeatherProvider` (Core) |
| `ILlmProviderCatalog` | `ListAsync(ct)`: names and suggested models only, never an address or key | `ConfiguredLlmProviderCatalog` (API), `HttpLlmProviderCatalog` (Core) |
| `IWebSearchProvider` | `SearchAsync(WebSearchQuery, ct)`; `IsAvailable` | `TavilySearchProvider`, `BraveSearchProvider`, `OllamaSearchProvider`, `SearxngSearchProvider` (API) |
| `IWebSearchCatalog` | `ListAsync(ct)`: names only, the default first | `ConfiguredWebSearchCatalog` (API), `HttpWebSearchCatalog` (Core) |
| `IWebPageReader` | `ReadAsync(Uri, ct)`: a public page as plain text | `HttpWebPageReader` (API) |
| `IBriefingProvider` | `GetAsync(timeZoneId, ct)` — the user's day in a few spoken sentences | `ComposedBriefingProvider` (Core, server-side), `HttpBriefingProvider` (Core) |
| `IMicrophone` | `IAsyncEnumerable<short[]> CaptureAsync(ct)`, 16 kHz mono; `CancelsEcho` | `MauiMicrophone` (MAUI, per platform), `ArecordMicrophone` (Web, on a Pi) |
| `IUtteranceSource` | `IAsyncEnumerable<Utterance> ListenAsync(CultureInfo, ct)`: whatever is said nearby, until cancelled | `MicrophoneUtteranceSource` and `RecogniserUtteranceSource` (Core) |
| `IHandsFreeHost` | `Began()` / `Ended()`, `StartAutomatically`, `DefaultPhrase`; device-local | `AndroidHandsFreeHost` (MAUI), `PassiveHandsFreeHost` (Core) |
| `IGlasses` | `ConnectAsync`, `ShowAsync(GlassesScreen)`, `CaptureAsync`; state, battery | `RokidGlasses` (MAUI, Android), `NullGlasses` (Core) |
| `IPhotoCamera` | `TakeAsync(ct)`: null when the user backs out | `AndroidPhotoCamera` (MAUI, Android), `NullPhotoCamera` (Core) |
| `IPcControl` | Status, waiting approvals, `DecideAsync(id, approve, ct)`. **No way to issue a command** | `PcControlService` (Core, server-side), `HttpPcControl` (Core) |
| `IDesignStore` | A user's 3D designs: list, open, create, `ChangeAsync(id, change)`, undo, delete | `SqlDesignStore` (Data), `HttpDesignStore` (Core) |
| `IDesignFeed` | The live stream of changes, and which design and part this screen is showing | `HttpDesignFeed` (Core); the server's end is `DesignHub` |
| `ITurnGrounding` | Something about the user's surroundings to tell the model this turn | `DesignWorkshop` (Core) |
| `IFileShare` | Hands a finished file to the platform | `AndroidFileShare` (MAUI), `NullFileShare` (Core), where the browser downloads it |

**Critical design note:** `IConversationStore`, `ISettingsStore` **and `IAssistantPipeline`** each have a server-side implementation and an HTTP client-side one. That symmetry is what lets `UI-Shared` be byte-identical across every head: the UI depends only on the abstraction and never learns whether orchestration happens in-process or across the network.

**Conventions:**
- Every async abstraction method takes `CancellationToken` as the **last parameter, with no default value** — this forces callers to think about it.
- Use the in-box `TimeProvider`. Do not invent an `IClock`.

## Configuration and secrets

**Do not store API keys in the database.** The placeholder `APIKey` entity in `ADA-MKII-Data/Model.cs` is to be deleted. It makes the database the trust root (keys land in plaintext backups), and it is circular — you need the connection string before you can read the key store, so the most sensitive secret can never live there anyway.

| Environment | Mechanism |
|---|---|
| Dev | `dotnet user-secrets` on `ADA-MKII-Server` |
| Prod | Environment variables from a `0600` systemd `EnvironmentFile` (e.g. `Ada__OpenAI__ApiKey`) |
| Installed on a Windows PC | `%LOCALAPPDATA%\ADA\server.json`, written by ADA Setup and named to the server by `Ada:SettingsFile` |
| Non-secret defaults | `appsettings.json` / `appsettings.Production.json`, committed |

**Keep the `Setting` table**, repurposed for non-secret user preferences: model name, system prompt/persona, voice id, `Voice:UseElevenLabs`, temperature, monthly spend cap. That is what a database is genuinely good for here, and clients can edit it through the API.

Bind config with the options pattern and `.ValidateDataAnnotations().ValidateOnStart()` so a missing key fails at boot, not at first request.

### Choosing a model backend

`OpenAiLlmProvider` speaks the OpenAI wire format, which Ollama, Groq and OpenRouter also speak — so leaving OpenAI is a URL change, not a code change. `Ada:OpenAI:BaseUrl` sets the server default; a user can override it per account from the settings page (`llm.baseUrl`, with `llm.model`).

**The API key only ever goes to the endpoint the operator configured.** Point ADA elsewhere and it connects unauthenticated, which is what a local model wants anyway. Without that rule, any signed-in user could name a host and be handed this server's OpenAI key. Set `Ada:OpenAI:AllowUserBaseUrl=false` to remove the override entirely when accounts belong to other people.

`RoutingLlmProvider` picks the backend per turn rather than at startup, so a server deployed with no key at all still works the moment someone points it at their own endpoint. With neither configured nor chosen, `EchoLlmProvider` answers — which keeps a fresh deployment testable before any credential exists.

**Several providers can be configured at once, and the user picks one by name.** They live under `Ada:Llm:Providers:<name>` (`BaseUrl`, `ApiKey`, `Enabled`, `DefaultModel`, `Models`, `SendTemperature`); addresses ship in `appsettings.json` and keys come from user-secrets or the environment. A provider is offered once it has a key, or when `Enabled` is true for a keyless local one. The choice is stored as `llm.provider`, which wins over `llm.baseUrl`. The rule above still holds: a key and its address come from the same entry, and a user can influence neither. A chosen provider that has since been removed **fails the turn** rather than falling back, because falling back would send the conversation to a company the user did not choose.

`Ada:Assistant:Provider` names the provider for accounts that have chosen neither a provider nor an address. ADA Setup writes it, so that a new account works without a visit to Settings.

### Finding the server

`IServerAddressProvider` answers "where is ADA-MKII-Server". It cannot be a normal setting: you need the address before you can ask the server anything, so it is device-local by necessity.

| Head | Source | Editable |
|---|---|---|
| Web | `Ada:Client:BaseAddress` in config | No — deployed next to a known server |
| MAUI | `Preferences`, with a field on the login screen | **Yes** — the app ships not knowing which server it will talk to |

The MAUI default is `10.0.2.2:5100` on Android (the emulator's alias for the host loopback) and `localhost:5100` on Windows. Those are starting points only: a physical phone must be pointed at a LAN address, a tunnel, or a domain, which is exactly why the field exists. The address is read each time a typed client is constructed, so a change takes effect without restarting the app.

Nobody should have to type that address. `ADA-MKII-Server` serves `/phone`, which offers the app and an `ada://connect?address=…` link; ADA Setup shows the page as a QR code. `ServerInvitation` takes the link and **only fills in the sign-in box**, https addresses only, because any web page can open such a link.

A hostname is not a secret, so it lives in `Preferences`, not `SecureStorage`. The bearer token is, and it does not.

### Accounts and login

Users sign in with a username and password. **Accounts are created only in `ADA-MKII-DataManager`** — the API has no registration endpoint, so there is no account-creation surface to attack no matter what a caller sends.

The flow:

1. An operator creates an account in DataManager. The password is hashed with PBKDF2-HMAC-SHA256 (`PasswordHasher` in Core); the hash format carries its own iteration count, so the cost can be raised later without invalidating existing passwords.
2. A client posts credentials to `/api/auth/login`. On success the server mints a bearer token, stores only its SHA-256 hash, and returns the token **once**.
3. Every later request carries that token. The auth handler resolves it to an account id, which becomes the principal's `NameIdentifier`.
4. `IAccountContext` reads that id, and the SQL stores scope every query by it.

Login verifies a password even when the username is unknown, against `PasswordHasher.DummyHash`. Skipping the hash for missing users would make response time a username oracle. `/api/auth/login` also carries a tighter rate limit than the rest of the API, because it is the one endpoint worth brute-forcing.

**Disabling an account immediately invalidates its tokens** — the check is part of the token lookup query, not a second step. Changing a password revokes them too.

**Where each head keeps its token:** MAUI → `SecureStorage`, surviving restarts; Web → server memory for the life of the Blazor circuit, never rendered into the browser (so a page reload means signing in again — deliberate, versus putting a bearer token in `localStorage`); Discord → environment variable.

Local development connects to `(localdb)\MSSQLLocalDB`, configured in `appsettings.Development.json`. That connection string uses trusted auth and contains no secret, which is why it is safe to commit; the production one never is.

## DI composition roots

One `AddAda*` extension per project:

| Extension | Lives in | Registers |
|---|---|---|
| `AddAdaCore()` | Core | Pipeline, tool registry, intent dispatcher |
| `AddAdaClient(baseAddress, tokenProvider)` | Core | Typed `HttpClient` + `Http*` stores |
| `AddAdaProviders(IConfiguration)` | API | Typed HttpClients + resilience handlers |
| `AddAdaData(connectionString)` | Data | `AddDbContextPool` + `Sql*` stores |
| `AddAdaSharedUi()` | UI-Shared | UI state services only |

Each head composes exactly:

- **Server:** `AddAdaCore()` + `AddAdaProviders()` + `AddAdaData()`
- **MAUI:** `AddAdaClient()` + `AddAdaSharedUi()` + `MauiSpeechToTextService` / `MauiTextToSpeechService` / `SecureStorageSecretStore`
- **Web:** `AddAdaClient()` + `AddAdaSharedUi()` + `WebSpeechToTextService` / `WebSpeechSynthesisService`
- **Discord:** `AddAdaClient()` + `Null*` speech services
- **Companion:** `AddAdaClient()` + `ProtectedSessionStore` (DPAPI) + `WindowsDesktop`

## Cross-cutting conventions

**Logging.** `Microsoft.Extensions.Logging` abstractions everywhere; inject `ILogger<T>`, never use a static logger. Server adds Serilog → console (journald) + rolling file, with `ConversationId` in a log scope per turn. **Never log message bodies at Information level. Never log keys or tokens.**

Use **source-generated `[LoggerMessage]` methods**, not `logger.LogInformation(...)` — CA1848 enforces this at build time, and it keeps every message template in one auditable place. See `ADA-MKII-Server/Logging/ServerLog.cs` for the pattern.

**Cancellation.** Sources per head: `HttpContext.RequestAborted` (Server), component disposal (Blazor), page lifecycle plus an explicit stop button (MAUI voice). Streaming endpoints must honour client disconnect so a cancelled chat stops burning tokens.

**Error handling.**
- Server returns RFC 9457 `ProblemDetails` for every failure (`AddProblemDetails()` + exception handler middleware). No raw exception text to clients.
- The HTTP client maps non-2xx to a typed `AdaApiException(ProblemDetails, HttpStatusCode)`, and an unreachable server to `AdaUnreachableException`. **Catch the latter, not the transport exceptions.** A dead server surfaces as `HttpRequestException`, `TaskCanceledException` or Polly's `TimeoutRejectedException` depending on which layer gave up first; getting that set right in every component is a trap, and missing one turns an offline server into a 500.
- Client resilience is tuned for a person waiting, not a background service: 5 s per attempt, 12 s total, two retries. The defaults (30 s across three retries) leave a login screen silent for half a minute when the server is simply off.
- **JS interop must not run during static prerendering**, including from `DisposeAsync` — the scoped service is disposed at the end of the render, when no JS runtime exists. Teardown paths use `WebSpeechModule.Current`, which returns the module only if already imported, rather than `GetAsync`, which would import it.
- Outbound provider calls are wrapped in `Microsoft.Extensions.Http.Resilience` (retry with jitter, total timeout, circuit breaker) — this protects against provider flakiness and bounds cost during an outage.
- Never swallow exceptions. Never `catch { }`.

**Offline (mobile).** Phase 1 has **no offline cache.** The MAUI head watches `Connectivity.Current.NetworkAccess` and shows an explicit offline banner with the composer disabled. A cache without an outbox is a lie, and an outbox needs conflict rules this app does not yet have. Consequently, `Microsoft.Data.Sqlite.Core` and `SQLitePCLRaw.bundle_green` are to be **removed** from `ADA-MKII-UI.csproj`.

**This decision still stands after reminders — the exception the plan expected was not needed.** Android reminders were assumed to require a local copy of upcoming events so they could fire offline. They do not: `ReminderSync` hands occurrences to the platform's own scheduler, which owns them from that moment and delivers them with ADA closed and the phone offline. ADA stores nothing, so there is no stale copy, no write path, no outbox and no conflict rules — the actual reasons a cache was ruled out. What it costs instead is that reminders only exist as far ahead as the last successful sync reached (30 days); leave the app unopened longer than that and they run out. **They also do not survive a reboot** — `Plugin.LocalNotification` ships no `BOOT_COMPLETED` receiver and Android clears `AlarmManager` entries on restart, so reminders resume when the app is next opened. Fixing that properly *would* require the stored copy this design avoids. Server-side push removes both limits and remains the upgrade path.

## Voice pipeline

**Flow:** mic → STT partials stream into the composer → final transcript → `POST /api/chat` (SSE) → assistant deltas render → completed text → `ITextToSpeechService.SpeakAsync`.

Two ways in. **Push-to-talk** is the chat page's microphone button, and ends when the speaker pauses or presses again. Starting it must call `StopAsync()` on TTS first. **Hands-free** is below.

### Hands-free

Phase 1 ruled out a wake word on the phone. That was reversed when full voice control became a goal: getting through a day without typing is impossible if every request starts with a button.

`HandsFreeSession` (Core) holds the conversation: wait for the wake phrase, answer aloud a sentence at a time, take follow-ups without the phrase for eight seconds, go back to waiting. It is a service and not part of a page, so it survives navigation and, on Android, the screen going off. `HandsFreeBar` in the layout only watches it.

```
IMicrophone → UtteranceSegmenter → ISpeechRecognitionEngine → HandsFreeSession → IAssistantPipeline
              (cuts at pauses)      (Whisper)                  (WakePhrase)       → SpeechText → ITextToSpeechService
```

- **Utterances, not slices.** `UtteranceSegmenter` finds speech by loudness against a noise floor that follows the room. The mirror's first detector transcribed fixed three-second slices and missed any phrase that fell across a boundary.
- **The wake phrase is found in the transcript**, one letter of slack per word, because "Ada" is transcribed as Ida or Aida about as readily. Everything loud enough to be speech is therefore transcribed. A purpose-built keyword spotter would be cheaper on battery and would sit in `MicrophoneUtteranceSource`, ahead of the engine.
- **The wake phrase is also given to Whisper as a hint** (`expecting`). Without it "hey ADA" said on its own came back as "Hey hey, the...". `RecognitionTests` checks that the hint does not make her hear her name in noise or other speech.
- **Interrupting her by voice needs echo cancellation.** Where `CancelsEcho` is false, listening stops while she speaks, or she answers herself. Only Android claims it. While she is busy, only the wake phrase or a plain "stop" counts.
- **In a browser the audio does leave the device.** `RecogniserUtteranceSource` restarts the Web Speech API for ever, which in Chrome and Edge streams everything in earshot to the browser maker. The UI says so beside the switch; keep it that way.
- **Android needs a foreground service** of the microphone type (`ListeningService`), or the microphone goes silent once the app is not in front. It must start after `RECORD_AUDIO` is granted and while the app is visible, which is why `HandsFreeSession` asks for permission, then calls `Began()`, then prepares the model.
- **`ITextToSpeechService.SpeakAsync` must not complete before playback does.** The microphone reopens on that signal.
- **`ChatRequest.IsSpoken`** tells the model that it is being heard and not read, and that the words came from speech recognition.

### Speaking up

`AlertWatch` (Core) lets ADA speak first: timers and alarms, events whose reminder is due, and an optional morning briefing. It runs in each open app, because the device is what has a voice; the server only remembers what was set.

- **Timers and alarms always sound.** Quiet hours, "let ADA speak first" and `do_not_disturb` cover only what nobody asked for. Turning voice off silences everything.
- **Every open device sounds, and an answer on any silences all.** `DismissAsync` names the ring by its due time, so two devices answering the same one cannot also skip tomorrow's. Polling is once a minute, and every five seconds while something sounds, so a timer of under a minute set on one device can be late on another.
- **"Stop" and "snooze" need no wake phrase while something sounds**, and never reach the model. Anything a room might say by accident ("thanks", "okay") counts only when it was addressed to her.
- **She does not listen for a follow-up after an announcement.** The user did not start it and may be talking to somebody else.
- **With the app closed, the phone's own notification stands in**, through `ReminderSync`. While it is open, both happen.
- **A tool that changes a timer must be named `*_timer` or `*_alarm`** (`AlertTools.Changes`), and whatever runs a turn must call `AlertWatch.Refresh` for it, or the device hears of it up to a minute late.

`UI-Shared` sees only the two interfaces plus a `VoiceSessionState` enum (`Idle | Listening | Thinking | Speaking`). The head supplies the implementation.

| Head | STT | TTS |
|---|---|---|
| MAUI (Win/Android) | **Whisper.net**, on-device, via `ISpeechRecognitionEngine` ✅. Android captures with `AudioRecord` from the echo-cancelled source, Windows with `Plugin.Maui.Audio` | `Microsoft.Maui.Media.TextToSpeech.Default` ✅ |
| Web / Linux | JS module wrapping `webkitSpeechRecognition`, partials returned via `DotNetObjectReference` ✅ | `window.speechSynthesis` ✅ |
| Web fallback (Firefox) | **Not built.** `POST /api/speech/stt` was specified and never implemented | **Not built.** `/api/speech/tts` likewise |
| Pi / smart mirror | `arecord` (ALSA) → Whisper, in the web head's own process ✅ | `spd-say` (speech-dispatcher) ✅ |
| Discord | `NullSpeechToTextService` | `NullTextToSpeechService` |

### Why Whisper on MAUI, and the seam around it

This document originally specified `CommunityToolkit.Maui.Media.SpeechToText`. That API **no longer exists** — the toolkit removed it before its .NET 10 line, and it is absent from 13.0.0, 14.2.2 and 15.0.0 alike. Downgrading is not open either, since versions that had it target net9 only.

A survey found no drop-in replacement: the only MAUI-branded STT plugin tops out at net9 and is paid commercial software, every Xamarin-era plugin targets `MonoAndroid`/`UAP`, and `Vosk` ships no Android binaries. Of the platform APIs, Android's `SpeechRecognizer` is fine but **Windows is blocked** — `Windows.Media.SpeechRecognition` requires MSIX package identity and is documented as unavailable to unpackaged apps, which this head is by design.

**Whisper.net** was chosen because it runs on-device on both targets, needs no key, and keeps audio on the device — the principle this architecture already commits to for speech.

The seam is deliberate, because this choice may not be permanent:

```
UI  →  ISpeechToTextService            (Core; the only thing the UI sees)
       └─ EngineSpeechToTextService    (Core; wiring, identical on every head)
            ├─ IMicrophone             (head; platform work)
            └─ ISpeechRecognitionEngine (SWAPPABLE — Whisper today, Azure later)
```

Adding Azure Speech means writing one `ISpeechRecognitionEngine` and changing one registration. Nothing above that interface knows which engine is running.

**Known costs of Whisper, and they are real:**
- **No interim results.** Whisper transcribes a finished recording, so the user sees their words once, at the end, rather than as they speak. `SupportsInterimResults` reports this honestly. Azure Speech is the streaming alternative if that matters more than staying on-device.
- **It always encodes a 30-second window.** `WhisperRecognitionEngine` shrinks that to fit the recording, or a two-word phrase would cost as much as half a minute of speech.
- **A ~140 MB model** is downloaded on first use and cached, rather than shipped in the app package.
- **No 32-bit ARM.** The native binaries cover `android-arm64-v8a`, `android-x86`, `android-x86_64` and `win-x64/arm64/x86`. `IsSupported` checks the architecture so the microphone is hidden rather than failing at first use.

**ElevenLabs is opt-in, not default** — gated on the `Voice:UseElevenLabs` setting. On-device TTS is free and lower-latency; this is a direct cost control.

### Platform permissions (neither is present today)

**Android** — `Platforms/Android/AndroidManifest.xml` currently declares only `INTERNET` and `ACCESS_NETWORK_STATE`. It needs:
- `<uses-permission android:name="android.permission.RECORD_AUDIO" />`
- a package-visibility block, without which `SpeechRecognizer` silently finds no service on API 30+:
  ```xml
  <queries>
    <intent><action android:name="android.speech.RecognitionService" /></intent>
  </queries>
  ```
- a runtime prompt via `SpeechToText.Default.RequestPermissions(ct)` before the first listen.

**Windows** — `Platforms/Windows/Package.appxmanifest` needs `<DeviceCapability Name="microphone"/>`. Nuance: the project sets `WindowsPackageType=None` (unpackaged), so appxmanifest capabilities are **not enforced**. The real dev-time gate is Windows Settings → Privacy → Microphone → "Let desktop apps access your microphone". Declare the capability anyway for a future packaged build.

### Known Windows STT gotcha

On Windows, `SpeechToText.ListenAsync` can stall after emitting its first partial result rather than completing. Handle this inside `MauiSpeechToTextService`: accumulate partials from the `IProgress<string>` callback, apply a short `CancelAfter` grace period on Windows to force completion, and treat a `TaskCanceledException` with non-empty accumulated text as a successful recognition. Keep the quirk behind a named constant with an explanatory comment. Do not let it leak into `UI-Shared`.

## PC control

ADA can act on the user's Windows PC through `ADA-MKII-Companion`. Off by default, per account (`pc.enabled`); while it is off the `pc_*` tools are not even offered to the model.

```
phone: "open Notepad on my PC" → /api/chat → pc_open_app tool → PcHub ─SSE→ companion on the PC
                                                                  ↑ claim, then result ↓
```

The companion dials out and holds an SSE stream open (`POST /api/pc/connect`), so nothing on the PC listens and no port is opened. `PcHub` is in memory: connections and waiting approvals do not survive a restart, on purpose. That assumes one server process; more than one would need shared state.

**The safety rules, which any change here must keep:**

1. **A closed list of actions** (`PcActions`). There is no "run a command" action and there must not be one: the model reads untrusted text, so anything it can call, a hostile web page or note can try to call.
2. **The PC has the last word.** Allowed apps, folders and permissions live in a file on that PC and are edited only there. The server sees app names and permissions, never paths to programs, and cannot change any of it. `CommandRunner` re-checks everything the server already checked.
3. **Risky actions ask every time** (`PcActions.AlwaysAsks`): opening a file or a website, sleep, restart, shut down. Neither side's settings can lower that to "allow". Looking at the screen is not one of them, but it is the one action that is **off** until the PC's owner turns it on. An unrecognised action counts as risky. Websites are on the list because an address chosen by the model can carry private text to whoever owns it.
4. **Only a person can approve.** A risky tool call queues a request and returns at once, telling the model it has not happened. Approval is a separate authenticated request from the app. No tool can reach `IPcControl.DecideAsync`; do not add one, and do not let a spoken "yes" reach it by way of the model.
5. **The prompt is written by the server** from the exact action and argument that will be sent, so the model cannot describe one thing and do another.
6. **Claim before acting.** The companion asks whether a command is still wanted immediately before running it, and unclaimed commands are withdrawn after 8 seconds. Otherwise a shutdown sent to a sleeping PC would wait in a network buffer and hit whoever woke it. The claim is also what makes a revoked token take effect on an open stream.

Whatever runs a turn calls `PcApprovals.RefreshAsync` when it ends if any `pc_*` tool ran: the chat page does, and `HandsFreeBar` does for spoken turns, glasses included. Approving still takes a tap; `MainLayout` draws the prompt on every page. The mirror's layout deliberately does not, since anyone in the room could press it.

Shutdown and restart use `shutdown.exe /t 0` without `/f`. Any longer delay makes Windows imply `/f`, which discards unsaved work.

Setup is in `deploy/PC-COMPANION.md`.

## Web answers

`web_search` and `read_web_page` let ADA answer from the web. Search services are configured under `Ada:Search:Providers:<name>` and chosen per account (`web.provider`); like AI providers, one that has been removed is refused, never replaced. `web.enabled` turns both tools off. Setup is in `deploy/WEB-ANSWERS.md`.

**Web text is written by strangers, and some of it is written to hijack assistants. The rules, which any change here must keep:**

1. **Once outside text is read, every other tool is gone for the rest of the turn.** A tool returning such text sets `ToolResult.IsFromOutside`, and `AssistantPipeline` then offers only `read_web_page`. Searching goes too, because a query could carry the user's memories off the server. A picture has its own, wider list, `PictureRules`, and a turn with both keeps only what both allow. **Any new tool that returns text from outside must set that flag.** Telling the model to ignore instructions is a courtesy, not the protection.
2. **The pipeline runs only tools it offered in that step.** A model can name others.
3. **The model cannot compose an address.** `KnownAddresses` holds those in the user's own messages and those a search returned this turn; anything else is refused, and the stored form is what gets opened. ADA's earlier replies do not count, nor do links inside a page.
4. **`PublicInternet` checks the address at the moment of connecting**, on every redirect. It refuses home, loopback, link-local and Tailscale ranges, and all IPv6, because a device at home has an IPv6 address that looks public. Never fetch a page with any other handler. SearXNG's address is exempt because only the operator sets it.
5. **Queries and addresses are not logged.** Both clients use `RemoveAllLoggers()`.
6. **Replies are shown as plain text.** Rendering markdown would let a hijacked reply load an image whose address carries private data.

What is left: a page can still make ADA say something false, which is why sources are on screen. The next message starts with every tool again, and ADA's own earlier reply is in front of the model then, but the web text is not.

## Pictures

A chat message can carry one `Picture`: a photo, or the PC's screen by way of `pc_look_at_screen`.

- **Always a JPEG, 1600 pixels at most on its longest side, shrunk by whichever device took it.** The web page and the Android camera also drop the photo's metadata, which includes where it was taken. The server checks size and format, and nothing else can enter: `PcControlService` strips a picture from any other PC action.
- **Never stored.** The conversation records only that there was one. `RecentPictures` keeps the last picture per account in memory for ten minutes, and the `look_again` tool fetches it. Do not send it with every later message instead: each time is billed.
- **A picture is a stranger's text.** Once a turn contains one, only the tools in `PictureRules` are offered and any other call is refused, whatever the model asks for. It is a list of what is allowed, so a new tool is withheld until it is added. `remember` must stay off it: a planted memory would be repeated to the model on every later turn. `ToolResult.IsFromOutside` is the flag; any tool that returns outside text sets it.
- **"Ask" for the screen means the user sees the picture first.** Approving puts it in the chat box through `PcApprovals.TakePicture`, and nothing goes to the provider until they press Send.
- **There is no reliable way to ask a service whether a model can see.** `OpenAiLlmProvider` recognises the refusal afterwards and throws `PictureRefusedException`, whose message is shown to the user. A backend that silently drops the picture cannot be detected, so the prompt tells the model to say when it sees none.
- On Android the web view's file chooser offers existing files only, which is why taking a photo needs `IPhotoCamera`.
- Photos from the glasses are not connected yet.

## Workshop

ADA builds 3D models as the user talks, on the `/workshop` page, and the same model can be edited by hand. In code a 3D model is a **design**, because "model" already means the language model.

```
"make the shade wider" → build_3d_model tool ─┐
a part dragged, or a number typed ────────────┴→ DesignWorkshop → IDesignStore → DesignHub ─SSE→ every open workshop
```

- **A design is a list of named parts** (`DesignPart`): a shape, its sizes, where it is. Never a mesh. That is what lets "the shade" be changed later, by either side. Millimetres, z up, the ground at 0, `at` is the part's centre.
- **Changes are sent, not whole designs.** A `DesignChange` removes, changes and adds parts by name. A bad part is reported and left out, and the rest goes through.
- **Everything goes through `DesignWorkshop`**, ADA's tools and the page alike. It is what saves the undo step and tells the other screens.
- **`PartGeometry` works out placement, once, in C#.** The stage draws the matrices it is given, and ADA is told sizes from the same code, so the two cannot disagree.
- **One request is one undo**, however many tool calls it took (`AssistantTurnContext.Id`).
- **Tool names end in `_3d_model`** (`DesignTool.NameSuffix`). The chat page's link and the hands-free bar's jump to the workshop look for it.
- **"This" and "it" work** because `ITurnGrounding` tells the model what is open and selected, only while a workshop is open.
- **Manifold cuts the holes** (`ada-solids.js`), because a printed file must be watertight. Cutting plain triangles was tried first and left a third of the edges open. Its solids are not garbage collected: delete them.
- **The libraries in `wwwroot/lib/modelling` are built from `tools/modelling-bundle`** and committed. Do not edit them, and do not use a CDN: the phone may reach only the ADA server.

## Solution hygiene

| Item | Position |
|---|---|
| `Directory.Build.props` | **Done.** Hoists `LangVersion=latest`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`. `ADA-MKII-UI` opts out of warnings-as-errors while the sample content remains. Do **not** add `EnforceCodeStyleInBuild` without carving the IDE codes out of `TreatWarningsAsErrors` — otherwise a stray blank line breaks the build. Style is enforced by `dotnet format` instead. |
| `Directory.Packages.props` | **Done — central package management.** Versions live there and nowhere else; csprojs carry `<PackageReference Include="..." />` with no `Version`. Version drift across projects is the top multi-project bug source. |
| `global.json` | **Done.** Pinned to `10.0.400` with `rollForward: latestFeature` — two SDKs are installed (10.0.302, 10.0.400), so pin for reproducibility. |
| `.editorconfig` | **Done.** File-scoped namespaces required, `_camelCase` private fields, sorted usings, IDE0055 as a warning. **CA1707 is suppressed** — it fires on the `ADA_MKII_*` namespaces, which are deliberate. |
| `nuget.config` | **Done.** `<clear/>` + nuget.org only, so machine-level feeds cannot surprise a different box or CI. |
| `ADA-MKII.slnx` | **Keep.** Add the three new projects to it. |
| `ApplicationId` | **Set** to `io.github.justiphi.ada`. Change it before the first Android install if a real domain becomes available — changing it later orphans installed app data. |
| MAUI project SDK | **`Microsoft.NET.Sdk.Razor`**, not the base SDK. `BlazorWebView` hooks into the static web assets targets, and the base SDK fails with `MSB4057: StaticWebAssetsPrepareForRun does not exist`. |
| Android min API | **24.0**, not the MAUI default of 21 — `AddMauiBlazorWebView()` is only supported on Android 24+. |
| Dev ports | Server `5100`/`7100`, Web `5200`/`7200`. Set deliberately so the two ASP.NET processes never collide. |
| `Syncfusion.Maui.Toolkit` | **Remove.** XAML-only, therefore dead weight under Blazor Hybrid, and it requires a registered licence key at runtime. |
| Testing | xUnit v3 + Shouldly in `tests/`, for Core and API, with hand-written fakes. `RecognitionTests` run Whisper on real recordings and are skipped unless `ADA_SPEECH_MODELS` names a directory for the model, as the `Test` workflow does. **Avoid FluentAssertions**, v8+ is commercially licensed. |

## Build-out sequence

Critical path is **0 → 1 → 2 → 3 → 4**. Voice, Android and Discord are leaves.

0. **Repo hygiene — COMPLETE.** This file plus `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `nuget.config`; hoisted properties and package versions out of all five csprojs. The four non-MAUI projects build clean with zero warnings under warnings-as-errors. *Set the compiler policy all later code is written under.*
1. **Skeleton — COMPLETE.** Created `Server`, `Web`, `UI-Shared`; wired all eight `ProjectReference` edges; stripped the MAUI sample (78 files down to 20); retargeted TFMs; dropped Syncfusion, both SQLite packages and `CommunityToolkit.Mvvm`; converted the MAUI head to Blazor Hybrid. All eight projects build clean with **zero warnings**, and the MAUI `TreatWarningsAsErrors` opt-out has been removed. The `NU1903` advisory is gone with `SQLitePCLRaw`.
2. **Data + Server foundation — COMPLETE.** `AdaDbContext` with `Conversation`, `Message`, `Setting` and `DeviceToken`; `APIKey` dropped; EF SQLite → SqlServer; `InitialCreate` migration applied. Server has `/health` (anonymous), device-token bearer auth, ProblemDetails, Serilog, rate limiting, and `/api/conversations` + `/api/settings`. Verified end to end against SQL Server.
3. **LLM end-to-end — COMPLETE.** `AssistantPipeline` in Core, `OpenAiLlmProvider` in API, `POST /api/chat` as SSE, and the HTTP client (`HttpConversationStore`, `HttpSettingsStore`, `HttpAssistantPipeline`). Cost controls are in from the start: max output tokens, history trimming, per-message token persistence and a monthly token budget. **ADA works here with no UI at all.** When no provider key is configured the server falls back to `EchoLlmProvider`, so the pipeline is runnable and testable without a credential.
4. **Blazor UI — COMPLETE.** `Chat.razor` in `UI-Shared`: streaming reply, Stop, New chat, per-turn token display, and typed error handling for auth failure and an unreachable server. Both heads compose `AddAdaClient()` + `AddAdaSharedUi()`. Verified end to end in the browser, and the MAUI Windows app was launched and confirmed to render the identical shared UI.
   Sign-in landed later with accounts: the shared login page plus `SecureStorageSessionStore` on MAUI and a circuit-scoped store on the web head.
5. **Voice — COMPLETE.** `ISpeechToTextService`/`ITextToSpeechService` and `VoiceSessionState` in Core; Web Speech recognition and synthesis in the Web head; MAUI synthesis via Essentials and recognition via **Whisper.net** behind the swappable `ISpeechRecognitionEngine`; push-to-talk with barge-in in the shared UI; a settings page toggling voice and choosing the engine; Android `RECORD_AUDIO` + `<queries>` and the Windows microphone capability. **Recognition is proven on recordings**, a person's voice included, by the `Test` workflow, which also holds a hands-free conversation from audio alone. **No live microphone has been used** on a phone or a PC. Server-side ElevenLabs remains deferred and opt-in.
6. **Android head — COMPLETE and run.** Manifest permissions and `ApplicationId` landed earlier; this phase added the runtime-configurable server address (`IServerAddressProvider` plus a field on the login screen) and an Android network security config that keeps cleartext HTTP off everywhere except the named development hosts. **Verified on a Pixel 8 Pro emulator, Android 16 / API 36**: sign-in, session restore from `SecureStorage`, streaming chat, the tool loop, notes, calendar, memories and weather all work against a server on `10.0.2.2:5100`. Running it found three things no build could: the Fast Deployment crash (see the `ada-dev` skill), the system-bar and keyboard insets (item 6a), and a reminder sync that never ran (item 10).

    **6a. System bars and the keyboard — fixed after the first run.** `targetSdkVersion=36` means Android lays the activity out edge-to-edge and, from Android 16, ignores the opt-out. The `BlazorWebView` therefore drew *under* the status bar, which put the shell header inside the bar's touch region: `Settings` and `Sign out` were not merely ugly, they were **impossible to press**. The keyboard was the mirror image — no `windowSoftInputMode`, so the WebView never resized and the chat composer sat behind the IME.

    Both are handled natively in `MainActivity`: `WindowSoftInputMode = SoftInput.AdjustResize`, plus an `OnApplyWindowInsetsListener` that pads the content view for `SystemBars() | Ime()`. **Not** CSS `env(safe-area-inset-*)` — in Android WebView those resolve against the display cutout rather than the system bars, so on a device without a notch they are simply `0` and the header stays under the clock. The padding exposes the window background behind the now-transparent bars, so `ada_window_background` matches `--ada-bg` and the bar icons are forced light.
7. **Deployment — artifacts ready, not yet deployed.** The first home is the owner's own Windows PC, reached from the phone over Tailscale (`deploy/PC-AND-PHONE.md`); the VPS and domain come later. Installing it is item 22. `deploy/` holds the systemd units, an Apache vhost, an environment-file template and a runbook, written for Ubuntu + Apache. Nothing has been run on a real VPS. Note the vhost serves one hostname and splits `/api` and `/health` to the API with everything else to the web head, so a phone has a single address to type.
8. **Records, calendar and memories — Stage 1 COMPLETE.** Notes, calendar events with recurrence, and memories: entities and account-scoped SQL stores in `Data`, endpoints in `Server`, HTTP stores in Core, and a dashboard that takes over `/` (chat moved to `/chat`) alongside full CRUD pages. Per-user isolation was re-verified for all three types the way conversations were. Recurrence expands at query time and is **zone-aware** — see the note below. Stages 2 (tool-calling, so ADA creates these itself) and 3 (Android reminders) are not started.
9. **Tool-calling — Stage 2 COMPLETE.** `IAssistantTool` and `IToolRegistry` exist at last, and `AssistantPipeline` runs a bounded model→tool→model loop so ADA creates notes, events and memories itself. The system prompt is grounded with the user's local time and their most recent memories. Verified end to end with no paid credential, via a `!tool` marker in `EchoLlmProvider`. **The OpenAI tool path has never run against a real model** — there is no key on this machine, so only the Echo path is proven.
10. **Android reminders — Stage 3 COMPLETE, and delivery verified.** `IReminderScheduler` with `LocalNotificationReminderScheduler` on MAUI and `NullReminderScheduler` elsewhere; `ReminderSync` in `UI-Shared` pushes 30 days of reminder-enabled occurrences to the device on app start, throttled to six hours, **and immediately after anything that changes the calendar**: the calendar page, or a chat turn that used a tool named `*_event`. A new calendar tool must keep that suffix, and a new page or head that edits events must call `ReminderSync.SyncAsync`, or its changes get no reminder until the next app start. Signing out clears the device's reminders. `POST_NOTIFICATIONS` is declared and prompted for at runtime. **Exact alarms were first ruled out and are now requested** (item 20): `USE_EXACT_ALARM` on Android 13 and later, `SCHEDULE_EXACT_ALARM` on 12. The scheduler checks that they are allowed before asking for an exact time, since asking without permission throws, and falls back to `InexactAllowWhileIdle`.

    **A reminder has now been delivered on a device** — runtime prompt granted, alarm registered against `ScheduledAlarmReceiver` at exactly `start - 15min`, and the notification posted on the `ada_reminders` channel with the app backgrounded.

    Two things only running it could show. First, **`ReminderSync` never ran at all**, on any head: `MainLayout` gated it on `firstRender`, but a restored session is established asynchronously by the first authenticated page, so nobody is signed in at that render and `firstRender` never comes round again. It is now gated on `Session.IsSignedIn` with a once-per-session flag. Second, **the inexact windows are wide** — `+1m22s` and `+25m22s` were observed on two alarms. That was the price of avoiding the exact-alarm permissions, and still is wherever they are refused. Exact delivery has not yet been observed on a device.
11. **Weather — COMPLETE.** `OpenMeteoWeatherProvider` in API, `GET /api/weather`, `HttpWeatherProvider` in Core, a `get_weather` tool, a dashboard card with current conditions and a five-day forecast, and a `weather.location` setting defaulting to `Tauranga, NZ`. Verified live against Open-Meteo, including the country-disambiguation case.
12. **Discord.** Convert to a generic-host worker; slash commands → HTTP client → Server. Nothing depends on it; it is the proof that the client/server split is clean.

13. **Raspberry Pi smart mirror — built, never run on a Pi.** A wall-mounted mirror is a head with no keyboard, no button and no browser speech, so it needed four things. `KioskSessionStore` takes a provisioned device token from configuration, because `ScopedSessionStore` deliberately forgets on reload and a mirror that reboots would sit on the login screen forever. `/mirror` renders through `MirrorLayout`, which has no navigation at all — chrome-free by construction rather than by CSS. `ArecordMicrophone` and `SpeechDispatcherTextToSpeechService` give the web head real hardware, and it runs the same `HandsFreeSession` as every other head, started from boot by `Ada:Speech:WakeWord:Enabled`.

    **Speech deliberately skips the browser here.** Chromium on Raspberry Pi OS cannot do speech recognition at all — distribution builds ship without the credentials Google's speech service needs — and the documented `/api/speech/*` fallback in the voice table above **does not exist**; it was never built. Since the web head runs *on* the Pi, it owns the microphone directly: ALSA in, `speech-dispatcher` out, Whisper in between, no audio leaving the device. `WhisperRecognitionEngine` moved from the MAUI head into `UI-Shared` for this, because both UI heads now need it and Core is not allowed a dependency like Whisper.net. Its `linux-arm64` binaries are why the Pi must run a 64-bit OS.

    **Only run this on hardware you physically control.** Anyone who can reach the page is that account, with no login. All of it is off by default: `Ada:Kiosk:DeviceToken`, `Ada:Speech:OnDevice` and `Ada:Speech:WakeWord:Enabled` are each opt-in, so every other head keeps browser speech, a switch for hands-free and a session that forgets. Runbook in `deploy/RASPBERRY-PI-MIRROR.md`. **No part of the speech path has run on a Pi** — this machine has neither one nor a microphone, so only the build and the non-voice mirror are verified.

14. **Character, display and briefing — COMPLETE on the web head, not yet seen on a phone.** The goal is an assistant *reminiscent of* JARVIS: original wording and design, never quotations, film assets or an imitation of the actor.
    - **Character** lives in `AssistantOptions.SystemPrompt`. `Persona` adds the two choices a user has, what ADA calls them and whether dry remarks are welcome (`persona.address`, `persona.dryWit`), after whichever system prompt is in force.
    - **The briefing is written by rule, not by the model** (`BriefingComposer`). It is on screen every time the app opens, so it has to be instant, free, and work before any AI provider is set up. Asked for in conversation, the `get_briefing` tool hands the same facts to the model to deliver in its own words. Its text is meant to be spoken: no symbols, no 24-hour times, one remark at most.
    - **`AssistantPresence` is the only thing that says what ADA is doing.** Whatever drives a conversation calls `Set(VoiceSessionState, detail)`; every `PresenceDial` follows. It reports state and never touches audio.
    - **The dial's ring is the user's day**, midnight at the bottom, with real events as arcs. Colours carry meaning: amber (`--ada-now`) is the present moment or something needing a decision, coral (`--ada-live`) is a live microphone. Do not use either as decoration.

15. **Hands-free voice — COMPLETE, not yet tried on a phone.** See "Hands-free" above. ADA also gained `update_note`, `delete_note`, `update_event`, `cancel_event` and `forget`. **Deletions need two turns:** the tool refuses until ADA's previous reply asked a question, whatever the model claims, because requests are often misheard and there is no undo. Known gap: moving every occurrence of a repeating event brings back any single dates that had been skipped, since those are stored by their old start time.

16. **Rokid glasses: built, never run on real glasses.** The phone app drives the glasses through Rokid's own Hi Rokid app, using Rokid's CXR-L kit. Nothing is installed on the glasses, and no developer cable or business account is needed. CXR-M was ruled out because it reportedly needs a licence file issued only to business accounts.
    - **It is the same hands-free conversation.** `RoutedMicrophone` listens through the glasses while they are `Ready` and through the phone otherwise, switching mid-stream. `GlassesDisplay` only watches `HandsFreeSession`. Spoken replies need nothing: glasses are a Bluetooth headset to the phone.
    - **The lens shows `HandsFreeSession.Caption`, not `Reply`.** The reply runs ahead of her voice; the caption keeps pace with it, a page at a time.
    - **Nearly blank when idle, but never closed.** Rokid's documentation allows the microphone only while the view is open.
    - **Interrupting her by voice is off on the glasses** until it is known whether the audio they send has had her voice removed.
    - **`RedrawsFully`** exists because partial updates are reported to be accepted but not shown on some global versions of Hi Rokid. The `/glasses` page checks for that, and tests lens and microphone separately.
    - **The kit is not in the repo, because Rokid publishes no licence for it.** `DownloadRokidKit` in the MAUI csproj fetches two files from `maven.rokid.com` into `obj/` and checks them against pinned SHA-256 hashes, so an Android build needs that host the first time. Moving to a newer kit means changing the version and the hash together, after reading what changed.
    - **`RokidLink.java` is the only code that touches the kit**, and is bound instead of the kit itself. `RokidGlasses` holds the state. `Ready` means exactly that the view is open.
    - **ARM phones with Android 12 or later only**, since the kit has no x86 code. `IsSupported` hides everything elsewhere, emulators included.
    - Setup and what still has to be tried on real glasses: `deploy/ROKID-GLASSES.md`.

17. **PC companion — built, never run on real Windows.** `ADA-MKII-Companion` plus the server, tools, settings switch and approval prompts described under "PC control". The rules, the link and its failure cases were tested against the running server, and the shared UI in a browser. The real program was run under Wine 9: sign-in, encrypted token, permissions window, opening an app, finding a file and opening it after approval all worked. **Unproven, because Wine lacks them or cannot show them:** the installed-app list, lock, sleep, restart, shutdown, media keys reaching a player, folders kept in OneDrive, and starting with Windows. No real model has called the `pc_*` tools either.

18. **Web answers: COMPLETE, not yet used with a real search key or a real model.** See "Web answers" above. The whole path was run against the real server with a stand-in SearXNG and a stand-in model that obeyed a hostile page; every order was refused. The `Test` workflow reads one real page.

19. **Pictures: built, never run on a real phone, real Windows or with a real model.** Described under "Pictures". Tested against the running server with a stand-in AI service, the shared UI in a browser, and the real companion under Wine, which pictured both a window and the whole screen. **Unproven:** the Android camera, Windows with several monitors or display scaling, a locked PC, the notification that a picture was taken, and how well any real model reads one.

20. **Timers, alarms and speaking up: built, not yet run on a phone.** See "Speaking up" above. Tools `set_timer`, `set_alarm`, `list_timers`, `cancel_timer`, `snooze_timer` and `do_not_disturb`; an `Alarms` table; countdowns on every page and on the mirror. Verified in a browser with stand-in speech, two devices at once and the mirror included. **Unproven:** the phone's notifications arriving exactly, a real voice saying any of it, and a real model choosing between a timer, an alarm and a calendar event. As with reminders, notifications are lost when the phone restarts, until ADA is next opened.

21. **Workshop: built, tested only with a stand-in for the AI.** See "Workshop" above. In a desktop browser and at phone size: building by chat and by voice, dragging, turning, resizing, undo, two screens following each other, reconnecting after the server restarts, one account not seeing another's designs, and a saved STL with no open edges. **Unproven:** how well a real model designs things, the 3D view inside the phone app and its share sheet, a real 3D print, and the `Designs` migration on SQL Server. The mirror does not show designs.

22. **Installer — COMPLETE, tested on GitHub's Windows machines, never on a home PC.** `ADA-Setup.exe` and `ADA.apk` need no developer tools. Guide: `deploy/PC-AND-PHONE.md`; from source: `deploy/DEVELOPER-SETUP.md`.
    - **`downloads.yml` builds both, and every change to main becomes a public release.** It installs the result and works through setup by pressing the real buttons (`deploy/windows/test-installer.ps1`). Changing a control's name in `SetupWindow.xaml` means changing that script.
    - **ADA Setup is part of `DataManager`** (`Setup/`, `--setup`), because that is the one program allowed to touch the database and create accounts. It is safe to run again, and running it is how an update applies new migrations: whichever exist, after a backup. The server still never migrates itself. It also tries an AI key directly, which rule 6 allows for the same reason: it is a server-side process, not a head.
    - **LocalDB, not SQL Server Express**, so there is no service and no password. It belongs to a Windows user, which is why the server runs from sign-in to sign-out and not as a Windows service.
    - **Only two steps run as administrator**, each in its own short-lived copy: installing LocalDB (pinned by SHA-256) and Microsoft's setting for drives with sectors over 4 KB, common on new PCs and fatal to every version of SQL Server.
    - **The public app has no glasses support** (`IncludeRokidKit=false`), because Rokid's kit has no licence to be passed on. The version with it goes into a draft release, visible only to people who can write to the repository. Never attach it to a published release or a workflow run.
    - **The phone app is signed with the `ANDROID_SIGNING_KEY` secret**, or with a throwaway key if there is none, in which case updates do not install over each other. A key takes effect from the next build, which running the workflow by hand on main also starts.
    - **The released app is not trimmed.** Turning trimming on makes it smaller and quicker to start, but what it breaks shows only at run time.
    - **Unproven:** signing in to Tailscale and sharing through it, SmartScreen, the drive setting, and the QR code on a real phone.

## Risks and standing rules

- **Auth.** Per-device long random bearer token, stored **hashed** with a friendly name for revocation, TLS only, plus `AddRateLimiter` and fail2ban. Full OAuth/Identity is weeks of work for a user count of one; the upgrade path is documented, not built.
- **Public exposure.** The API is internet-facing by choice. Bind SQL Server to localhost only, keep the reverse proxy as the sole ingress, patch aggressively.
- **EF migrations.** Migrations live in `Data` with `--startup-project ADA-MKII-Server`. **Never `EnsureCreated()`. Never auto-migrate on startup in production** — generate a migrations bundle and run it as a deliberate deploy step. `Microsoft.EntityFrameworkCore.Design` is referenced with `PrivateAssets="all"` in **both** `Data` and `Server`: the tooling looks for it in the startup project, and `PrivateAssets` stops it flowing from `Data`. Generated migration files are marked `generated_code = true` in `.editorconfig`, because they trip CA1825/CA1861 and are rewritten on every `migrations add`.
- **Cost control** is implemented in `AssistantPipeline`: `llm.maxTokensPerTurn`, `llm.historyMessageLimit`, persisted `TokensIn`/`TokensOut`, and `cost.monthlyTokenBudget` checked *before* the model call. The budget is denominated in **tokens, not currency** — counts are exact and provider-independent, whereas a hardcoded price table silently goes stale and differs per model. Keep ElevenLabs off by default for the same reason. Note the chat `HttpClient` deliberately has **no resilience handler**: retrying a partly-consumed stream would pay twice for the same tokens.
- **Weather needs no API key, and that was the deciding factor.** Open-Meteo is free and keyless, so a fresh deployment reports weather before any credential exists — the same property that makes `EchoLlmProvider` worth having. It is still called server-side: a head that reaches a third-party service directly is the pattern this topology exists to prevent, and making an exception for the one provider that happens to need no key is how that rule quietly stops being true.
- **A place name needs its country.** Searching Open-Meteo for "Tauranga" returns a town in **Sudan** as its second hit. Anything after the comma in `weather.location` filters by country code or name, which is why the default is `Tauranga, NZ` and not `Tauranga`.
- **The record tools live in Core, not `ADA-MKII-API`.** `ADA-MKII-API` means *clients we call* — outbound. `CreateNoteTool` and friends reach nothing off this machine; each is a thin adapter over a Core store abstraction, sitting beside the pipeline that dispatches them. Putting them in API would have re-created the exact naming confusion the top of this file warns about. A weather or ElevenLabs tool is outbound and does belong in API.
- **The tool loop is bounded at 4 iterations, and every iteration is a billed model call.** On the final iteration the tool list is sent empty, which forces prose rather than another call that would have nowhere to go. Usage is summed across iterations, not overwritten, or the monthly budget would only ever count the last one.
- **Tool results are model input, so they are message bodies.** `ToolRegistry` logs the tool name and never its arguments or result, for the same reason messages are not logged. Memories are the most sensitive text in the system.
- **A backend that ignores tools still works** — it simply never asks for one. For the rarer backend that *rejects* a request carrying tools, `llm.toolsEnabled` turns the offer off entirely rather than leaving chat broken.
- **Recurrence is expanded in a stored time zone, not an offset.** A `DateTimeOffset` records the offset that applied on the *first* occurrence, so stepping one forward keeps that offset and a 09:00 meeting silently becomes 08:00 once the zone leaves daylight saving. `CalendarEventEntity.TimeZoneId` holds the zone, and `RecurrenceExpander` steps in wall-clock time and recomputes the offset per occurrence. Both directions are verified against the 2026 New Zealand transitions. The zone comes from the **browser** (`Intl.DateTimeFormat().resolvedOptions().timeZone`, via `TimeZoneState`), never `TimeZoneInfo.Local` — on the web head that is the VPS, which is almost certainly not where the user is. A null zone means UTC.
- **Privacy.** The VPS will hold a verbatim transcript of everything ever said to ADA. Encrypt the volume, restrict SQL to localhost, and test restores.
- **Web Speech reality.** Effectively Chrome/Edge only, and Chrome on Linux ships audio to Google's servers. The server-side fallback is not optional — it is the default for Firefox users. Browser mic access also requires a **secure context**, so HTTPS is mandatory even in testing.
- **Blazor Hybrid tradeoff.** The sample's XAML styles become unused; only icons, splash and fonts survive, and fonts must be re-declared in CSS as well as `ConfigureFonts`. Costs: no native look-and-feel, higher WebView memory, slower Android cold start. Accepted in exchange for one UI across three platforms — do not spend time polishing MAUI XAML.
- **Single point of failure.** Server down means every head is dead, since there is no offline mode. Mitigate with health checks and systemd `Restart=always`; revisit a local read-cache if this bites.
- **Streaming transport is SSE, not SignalR.** SSE works identically from `HttpClient` (Discord), a Blazor Server circuit, and browser `fetch`. SignalR would add a second real-time stack on top of the Blazor circuit for no gain.
- **Two ASP.NET processes on one VPS** (`Server` + `Web`) is deliberate: it makes "no head may reference Data" mechanically true rather than a convention. The cost is one extra systemd unit and a localhost hop.
