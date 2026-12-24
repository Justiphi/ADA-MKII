# Running ADA on your own PC, and using it from your phone

The setup for daily use without a VPS. ADA-MKII-Server runs on a Windows PC with
the database beside it, and an Android phone reaches it over a private network.

```
phone (ADA app) -- HTTPS over Tailscale --> PC: tailscale serve --> ADA-MKII-Server :5100 --> LocalDB
                                                                          └--> the AI provider you chose
```

**Why Tailscale and not the home Wi-Fi address.** The Android app refuses plain
HTTP except to an emulator, on purpose: the sign-in token would otherwise cross
the network readable. Tailscale gives the PC an HTTPS address with a real
certificate, works away from home, and opens nothing to the internet. When you
move to a server with your own domain, follow [README.md](README.md) and change
the address on the phone's login screen; nothing else about the phone changes.

ADA is available only while the PC is on and awake. Turn off sleep in Windows
power settings if you want to reach it while you are out.

Run every command from the repo root, in PowerShell.

---

## 1. Database

Needs the .NET SDK named in `global.json` and SQL Server LocalDB, which Visual
Studio installs.

```powershell
dotnet tool install --global dotnet-ef
```

```powershell
dotnet ef database update --project ADA-MKII-Data --startup-project ADA-MKII-Server
```

---

## 2. Your account

Accounts are created only in the operator tool, never through the app:

```powershell
dotnet run --project ADA-MKII-DataManager
```

Fill in a username and password and press **Create account**.

---

## 3. AI providers

Set up as many as you like, then switch between them in ADA's Settings. Adding a
key is what makes a hosted provider appear there.

```powershell
dotnet user-secrets set "Ada:Llm:Providers:OpenAI:ApiKey" "<key>" --project ADA-MKII-Server
```

```powershell
dotnet user-secrets set "Ada:Llm:Providers:Groq:ApiKey" "<key>" --project ADA-MKII-Server
```

```powershell
dotnet user-secrets set "Ada:Llm:Providers:OpenRouter:ApiKey" "<key>" --project ADA-MKII-Server
```

Ollama runs on the PC itself and has no key, so it is switched on by name. Pull a
model that supports tools, or ADA can talk but not take notes or add events:

```powershell
dotnet user-secrets set "Ada:Llm:Providers:Ollama:Enabled" "true" --project ADA-MKII-Server
```

Any other OpenAI-compatible service works the same way: pick a name, then set its
`BaseUrl` and `ApiKey` under `Ada:Llm:Providers:<name>`. Two optional values:

- `DefaultModel` is used when the model box in Settings is empty.
- `SendTemperature` set to `false` fixes models that reject a request carrying a
  temperature, as some reasoning models do.

Keys stay in user-secrets on the PC. They are never stored in the database or
sent to the phone, and each goes only to its own provider's address.

ADA's per-reply length limit does not reach Ollama, which ignores the field that
carries it. That costs nothing, but a local reply can run long.

---

## 4. Start the server

```powershell
dotnet run --project ADA-MKII-Server --launch-profile http
```

Restart it after changing a provider. To check it, in a second window:

```powershell
curl.exe http://localhost:5100/health
```

---

## 5. Give the phone a way in

Install [Tailscale](https://tailscale.com/download) on the PC and on the phone,
and sign in to the same account on both. Then, on the PC:

```powershell
tailscale serve --bg 5100
```

The first time, it may print a link to switch on HTTPS for your account. Open it,
follow the prompts and run the command again. It then prints the address, which
looks like `https://your-pc.your-tailnet.ts.net`. This setting survives a restart.

To keep it reachable when nobody is signed in to Windows:

```powershell
tailscale set --unattended=true
```

The ADA server itself still has to be started after a reboot.

**Check it from the phone's browser first:** open that address followed by
`/health`. It should show `{"status":"ok"}`. If it does not, fix that before
installing the app. Use `serve`, never `tailscale funnel`: funnel publishes ADA to
the whole internet.

---

## 6. Install the app

Turn on Developer options and USB debugging on the phone, connect it by USB, and
accept the prompt on its screen.

```powershell
dotnet build ADA-MKII-UI/ADA-MKII-UI.csproj -f net10.0-android -c Debug -p:EmbedAssembliesIntoApk=true
```

```powershell
& "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r ADA-MKII-UI\bin\Debug\net10.0-android\io.github.justiphi.ada-Signed.apk
```

Leaving out `EmbedAssembliesIntoApk` produces an app that closes as soon as it
opens.

On ADA's login screen, enter the `https://` address from step 5, then your
username and password.

---

## 7. Check it works

1. Choose a provider and a model under **Settings > Language model**, and save.
2. Ask something in chat. A reply beginning `[echo provider]` means no provider is
   selected or set up yet.
3. Say "take a note to buy milk", then look on the Notes page. If ADA only claims
   to have done it, that model does not use tools; choose another.
4. Turn off Wi-Fi on the phone and ask again. That is the test that matters for
   using ADA away from home.
5. Allow notifications, add an event about half an hour ahead with a reminder,
   then leave the app. Android may deliver the reminder late, because ADA does not
   ask for exact alarms. An event added somewhere other than the phone reaches it
   the next time ADA starts there.

To let ADA look things up on the web, see [WEB-ANSWERS.md](WEB-ANSWERS.md). To let
her open things on this PC, see [PC-COMPANION.md](PC-COMPANION.md). If you
have Rokid glasses, see [ROKID-GLASSES.md](ROKID-GLASSES.md).
