# Let ADA look things up

With a search service set up, ADA can answer questions about news, scores, prices
and anything else that changes, and shows the pages she looked at under the reply.
Without one she can still read a page whose address you give her.

## 1. Pick a search service

Any of them works with any AI provider, including a local Ollama. Prices were
checked on 24 December 2026.

| Service | Cost | Needs |
|---|---|---|
| [Tavily](https://app.tavily.com) | 1,000 searches a month free, then $0.008 each if you turn on pay-as-you-go | An account, no card |
| [Brave](https://api-dashboard.search.brave.com) | $5 per 1,000, with $5 of free credit a month | An account and a card |
| [Ollama](https://ollama.com/settings/keys) | Needs only a free account; the limit is not published | An account, even if your models run at home |
| [SearXNG](https://docs.searxng.org) | Free | Running it yourself |

Tavily is the simplest to start with. SearXNG is the most private: your searches
go out from your own machine with no account attached to them.

## 2. Add it to the server

**If you installed ADA with ADA-Setup.exe:** open PowerShell and paste this, with
your key in place of `<key>`. For another service, change `Tavily` to `Brave` or `Ollama`.

```powershell
$file = "$env:LOCALAPPDATA\ADA\server.json"
$settings = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
$settings.Ada | Add-Member -Force Search @{ Providers = @{ Tavily = @{ ApiKey = '<key>' } } }
[IO.File]::WriteAllText($file, ($settings | ConvertTo-Json -Depth 20))
```

Then sign out of Windows and back in, which restarts the server. Running it again
replaces the search service.

**If you run ADA from source,** use one of these from the repo root:

```powershell
dotnet user-secrets set "Ada:Search:Providers:Tavily:ApiKey" "<key>" --project ADA-MKII-Server
```

```powershell
dotnet user-secrets set "Ada:Search:Providers:Brave:ApiKey" "<key>" --project ADA-MKII-Server
```

```powershell
dotnet user-secrets set "Ada:Search:Providers:Ollama:ApiKey" "<key>" --project ADA-MKII-Server
```

```powershell
dotnet user-secrets set "Ada:Search:Providers:SearXNG:BaseUrl" "http://localhost:8888" --project ADA-MKII-Server
```

SearXNG refuses until `json` is added to `formats` under `search` in its
`settings.yml`.

Then restart the server. On a VPS, put the same settings in `ada.env` instead; the
template lists them. With several set up, choose between them in
**Settings > Web**.

## 3. Try it

1. Ask "What is in the news today?" Links should appear under the reply.
2. Ask "What does example.com say?"
3. If ADA answers without looking, the model may not support tools. Choose another
   under **Settings > Language model**.
4. With a local Ollama, vague or forgetful answers usually mean its context length
   is too small. Web text needs several thousand tokens; raise it in Ollama's
   settings.

## What to expect

- **After reading the web, ADA cannot use her other tools until your next message.**
  A web page can contain text written to trick an assistant, and this way there is
  nothing for it to trick her into. Ask for something to be looked up and saved, and
  she answers first, then asks whether to go ahead.
- She opens only addresses you gave her or that a search returned. She does not
  follow links from a page.
- She never opens anything on your home network, over Tailscale or on the server
  itself, even if you ask.
- Pages that need a sign-in or a full browser, and PDFs, cannot be read.
- What she searches for goes to the search service, and what she reads goes to your
  AI provider. The server's log records neither.
