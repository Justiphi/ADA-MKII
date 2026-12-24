# Letting ADA use your PC

The ADA companion is a small program that sits by the clock on your Windows PC.
With it, you can ask ADA from your phone to open apps, find files, and control
music and volume on the PC. If you allow it, you can also ask about what is on the
PC's screen.

It needs the ADA server from [PC-AND-PHONE.md](PC-AND-PHONE.md) already working,
with an AI provider and model that support tools. The PC has to be on, awake and
signed in to Windows.

---

## 1. Open it

It was installed with ADA. Press **Let ADA use this PC** on the last page of ADA
Setup, or open **ADA companion** from the Start menu.

If ADA runs on a different PC, run
[ADA-Setup.exe](https://github.com/Justiphi/ADA-MKII/releases/latest/download/ADA-Setup.exe)
on this one too, close ADA Setup without doing anything in it, and open **ADA
companion**. If you tick **Start when I sign in to Windows** below, that is all this
PC will run.

## 2. Sign in

Use the same username and password as on your phone.

- If the ADA server runs on this same PC, the address is `http://localhost:5100`.
- Otherwise use the `https://` address from your phone. Plain `http` to another
  computer is refused, because your password would cross the network readable.

## 3. Choose what ADA can do

A window opens the first time, and any time from **What ADA can do…** on the icon.

- **Apps:** tick the ones ADA may open. Use **Add a program…** for anything missing.
- **Folders:** where ADA may look for files. It searches names, not contents, and
  the names it finds are sent to your AI provider.
- **Actions:** set each one to Never, Ask me first or Allow. Opening files and
  websites, sleep, restart and shut down cannot be set to Allow.
- **Look at the screen** starts as Never. See [Asking about your screen](#6-asking-about-your-screen-optional)
  before changing it.
- Tick **Start when I sign in to Windows** if you want it always available.

These choices are stored on the PC and can only be changed there.

## 4. Turn it on

In ADA, on any device: **Settings > PC control > Let ADA control my PC**. It should
show your PC's name as connected.

## 5. Check it works

From your phone, ask ADA to:

1. "Open Notepad on my PC."
2. "Turn my PC's volume down."
3. "Find my files called …", then "open the first one". A prompt appears in ADA.
   Nothing opens until you press **Yes, do it**.
4. "Lock my PC."
5. Save your work, then "restart my PC", and press **Yes, do it**.

If ADA only claims to have done something, that model does not use tools. Choose
another in Settings.

## 6. Asking about your screen (optional)

This lets you ask "what does this error on my screen mean?" from your phone. It needs
an AI model that can see images. ADA tells you if the one you chose refuses pictures.

**The picture goes to your AI provider**, with whatever is in that window: messages,
email, bank details. A model running on your own PC, such as Ollama, keeps it there.

On the PC, open **What ADA can do…** and set **Look at the screen** to one of these:

- **Ask me first:** you approve each picture, see it in Chat, and press Send yourself.
- **Allow:** ADA looks as soon as you ask. This is the one to choose for hands-free use.

Then, with a window open, ask ADA "what is on my screen?" ADA pictures the window you
are using. Say "my whole screen" for everything on that monitor.

- Windows shows a notification on the PC each time a picture is taken.
- Pictures are not saved. ADA keeps the last one in memory for ten minutes, so that you
  can ask more about it.
- While looking at a picture, ADA cannot use the PC, change or delete anything, or
  save a memory, in case the picture contains instructions from someone else. It can
  still add a note or a calendar event. Ask for anything else in your next message.
- Nothing can be pictured while the PC is locked.

---

## Good to know

- **Stopping it:** choose **Pause** or **Exit** on the icon, or turn the setting off
  in ADA. **Sign out** also cancels this PC's access on the server.
- **After sleep or shut down** ADA cannot wake the PC. If the ADA server runs on
  that same PC, ADA itself is unavailable until you turn it back on.
- **One PC per account** at a time.
- **ADA cannot** close apps, type, click, watch the screen, delete or change files, or
  run commands. That is by design.
- A request you do not answer lapses after five minutes.
