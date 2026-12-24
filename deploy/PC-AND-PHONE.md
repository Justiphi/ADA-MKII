# Setting up ADA on your PC and phone

One installer on your Windows PC sets everything up, then shows a code that puts the
app on your Android phone. You need no developer tools. Allow about 15 minutes.

```
phone (ADA app) -- private connection (Tailscale) --> your PC: ADA server --> database
                                                                  └--> the AI service you chose
```

## You need

- A 64-bit PC with Windows 10 or 11
- An Android phone with a 64-bit ARM processor, which nearly all recent ones have
- An account with an AI service. [Groq](https://console.groq.com/keys) has a free
  allowance and is quick to join.
- A free [Tailscale](https://tailscale.com) account, which setup helps you create

## 1. On the PC

1. Download [ADA-Setup.exe](https://github.com/Justiphi/ADA-MKII/releases/latest/download/ADA-Setup.exe)
   and run it. Windows says it does not recognise the app, because ADA is not signed
   with a paid certificate. Choose **More info**, then **Run anyway**.
2. ADA Setup opens and takes you through four steps:

| Step | What happens |
|---|---|
| **This PC** | Installs the database. Windows asks for permission once. |
| **Your account** | You choose the username and password for signing in to ADA. |
| **AI service** | You paste a key, and setup checks that it works. |
| **Your phone** | Installs Tailscale, opens its sign-in page, and then shows a code. |

You can close it at any point and carry on later from **ADA Setup** in the Start menu.

## 2. On the phone

1. Install **Tailscale** from the Play Store, sign in with the same account as on the
   PC, and switch it on.
2. Scan the code on the PC's screen with the phone's camera.
3. On the page that opens, press **Download ADA** and open the file. Android asks you
   to allow installing from your browser the first time.
4. Go back to the page and press **Open ADA**. Your PC's address is already filled in,
   so you only enter your username and password.

If the page does not open, check that Tailscale is switched on, on both.

## 3. Check it works

1. Ask something in chat. A reply beginning `[echo provider]` means no AI service is
   connected yet: open **ADA Setup** and choose **AI service**.
2. Say "take a note to buy milk", then look on the Notes page. If ADA only claims to
   have done it, that model does not use tools. Choose another in Settings.
3. Turn off Wi-Fi on the phone and ask again. That is the test that matters for using
   ADA away from home.
4. Turn on hands-free at the top of the page and say "hey ADA". The first time
   downloads a speech model of about 140 MB, so use Wi-Fi.
5. Allow notifications, add an event about half an hour ahead with a reminder, then
   leave the app. The reminder should arrive on time.

Next, if you want them: [let ADA look things up on the web](WEB-ANSWERS.md),
[let her use this PC](PC-COMPANION.md), and [Rokid glasses](ROKID-GLASSES.md).

---

## Good to know

- **ADA is there only while the PC is on, awake and signed in to Windows.** The last
  page of setup can keep it awake while plugged in.
- **Updating:** run the newest installer over the old one. It copies the database
  aside first, and keeps your account, notes and keys. To update the phone, scan the
  code again. If Android refuses, see the next section.
- **Other people:** add an account for each from **Your account** in ADA Setup. Each
  has its own notes, calendar and memories. **ADA accounts** in the Start menu resets
  passwords and removes accounts.
- **Your AI key** is kept in `%LOCALAPPDATA%\ADA\server.json`, readable by your Windows
  account and by administrators of the PC. It goes only to the service it belongs to,
  never to the phone.
- **Another AI service:** any that works like OpenAI's can be added to that file, under
  `Ada:Llm:Providers`. See [DEVELOPER-SETUP.md](DEVELOPER-SETUP.md) for the options.
- **A server of your own:** follow [README.md](README.md) and change the address on the
  phone's sign-in page. Nothing else about the phone changes.

## Making phone updates install over the old app

Android accepts an update only if it was signed with the same key as the app it
replaces. This project does not have a lasting key until you make one. Until then you
have to uninstall ADA on the phone before installing a newer version, which signs you
out but loses nothing else.

To fix that for good, on the PC:

1. Download [New-PhoneAppKey.ps1](https://github.com/Justiphi/ADA-MKII/releases/latest/download/New-PhoneAppKey.ps1), right-click it and choose
   **Run with PowerShell**.
2. On the GitHub page that opens, enter the name `ANDROID_SIGNING_KEY`, paste, and press
   **Add secret**.
3. The key applies to versions built from then on. To build one now, open
   [Downloads](https://github.com/Justiphi/ADA-MKII/actions/workflows/downloads.yml), choose **Run workflow**, and wait about
   25 minutes. Then run the new installer on the PC, since that is where the phone gets
   the app from.

Do this before you first install the app on the phone, if you can. Otherwise uninstall
the old one once more. The key is also saved in your Documents folder. Keep it private
and do not lose it.

## If something goes wrong

| What you see | What to do |
|---|---|
| Windows blocks the installer with no **Run anyway** | Smart App Control is on. It allows only signed apps, and Windows Security > App & browser control is where to turn it off. |
| "Your drive needs one Windows setting" | Many new PCs have drives that SQL Server cannot use as they are. Follow the page. It is [Microsoft's own fix](https://learn.microsoft.com/troubleshoot/sql/database-engine/database-file-operations/troubleshoot-os-4kb-disk-sector-size). |
| "Another copy of the ADA server is already using port 5100" | You have ADA running from source. Close it. |
| The phone says there is no response | Check Tailscale is on, on both, and that the PC is awake. |
| Anything else | The server's log is in `%LOCALAPPDATA%\ADA\logs`. |

## Removing ADA

Uninstall **ADA** in Windows Settings. Your conversations and notes stay, in case you
come back. To delete those as well, open PowerShell and run:

```powershell
$db = New-Object Data.SqlClient.SqlConnection 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True'; $db.Open(); $drop = $db.CreateCommand(); $drop.CommandText = 'DROP DATABASE Ada'; $drop.ExecuteNonQuery()
```

```powershell
Remove-Item "$env:LOCALAPPDATA\ADA" -Recurse
```

Then run `tailscale serve reset`, or uninstall Tailscale, to stop sharing the address.
