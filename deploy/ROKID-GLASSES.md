# Using ADA through Rokid glasses

ADA stays on your phone. She reaches the glasses through Rokid's own phone app,
**Hi Rokid**: the lens shows her answers and the glasses' microphone hears you.
Nothing is installed on the glasses, and no cable is needed.

This has been built but **not yet tried on real glasses**. The checks below are in
an order that shows which part is at fault if something does not work.

## You need

- ADA working on the phone, as in [PC-AND-PHONE.md](PC-AND-PHONE.md)
- Rokid glasses with a display
- A phone with Android 12 or later and a 64-bit ARM processor. An emulator on a PC
  cannot run Rokid's code.
- The Hi Rokid app, updated, signed in, and showing the glasses as connected

## Get the version of the app that includes glasses

The app that setup puts on your phone leaves glasses out. It can be downloaded by
anyone, and Rokid gives nobody a licence to pass its kit on. The version with glasses
is kept in a draft release that only the owner of this repository can see:

1. On the phone, sign in to GitHub in the browser and open the
   [releases page](https://github.com/Justiphi/ADA-MKII/releases).
2. Under **ADA for Rokid glasses (private)**, download `ADA-with-glasses.apk` and open
   it. It replaces the app you have, and keeps you signed in, once this project
   [has a lasting key](PC-AND-PHONE.md#making-phone-updates-install-over-the-old-app).
   Until then, uninstall ADA first.

Take later updates from the same place, or the glasses page disappears again. Do not
publish that draft.

Building the app from source includes glasses by default. It downloads Rokid's kit from
`maven.rokid.com` the first time, and stops if the files are not exactly the ones ADA
was written against.

## 1. Connect

1. In ADA, open **Settings > Glasses** and press **Connect**.
2. Hi Rokid opens and asks whether ADA may use the glasses. Allow the microphone.
3. Put the glasses on. The page should say **Connected**, and the lens should show
   ADA's name.

## 2. Check the lens

Press **Show the numbers**. The lens shows a 1, then a 2 two seconds later. If it
stays at 1, tick **The number stayed at 1** and try again.

## 3. Check the microphone

Press **Listen for five seconds** and say something. The page shows the words ADA
heard. The first time also downloads the speech model, about 140 MB, so use Wi-Fi.

## 4. Talk to her

1. Turn on hands-free at the top of the page.
2. Say "hey ADA, what's on today?"
3. The lens follows along as she speaks. Her voice comes from the glasses if the
   phone is using them for sound, which you can choose in its Bluetooth settings.

## What only real glasses can show

Worth noting as you go, because each may need a change:

| Try | Why |
|---|---|
| Leave ADA waiting for five to ten minutes, then say "hey ADA" | The lens may go to sleep and take the microphone with it |
| Lock the phone and speak to her | Android may restrict her in the background |
| Use Rokid's own assistant, then ADA | ADA steps aside for it and should come back by herself |
| Take the glasses off and put them on again | She should switch to the phone's microphone and back |
| Wear them for an hour | An open microphone uses battery on both |

While ADA is speaking she cannot be interrupted by voice through the glasses. It is
not yet known whether they remove her voice from what they record, and if they do
not, she would answer herself.

## If it does not connect

- **"Install or update the Hi Rokid app"**: ADA needs a recent version of it.
- **"Hi Rokid did not give ADA permission"**: sign in to Hi Rokid first, then try
  again.
- **It worked before and now does not**: open Hi Rokid, check the glasses there, then
  press **Disconnect** and **Connect** in ADA.

Rokid's kit writes ADA's approval for the glasses to the phone's debug log. Only
someone with a debugging connection to your unlocked phone can read that log, but
look through one before you send it to anybody.
