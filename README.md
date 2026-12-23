# Knobwave - AX310 Hub

A new app for the **AVerMedia Live Streamer AX310**. It turns the screen, knobs, buttons and lights into a small control
deck for your Windows PC. No account, no Creator Central, no driver.

![Knobwave's pages](docs/screens.jpg)

- **Mixer:** a slider and a knob for every app, plus microphone and master.
- **Video:** YouTube, any website, or a window of your PC, with touch.
  **Watch here** shows the video from your PC on the deck too, in step with it.
  Keep it on both, only on the deck, or only on the PC.
- **Hub:** weather, the newest headlines, and markets with pre-market and after-hours prices.
- **Home:** whatever you have in Google Home or Home Assistant.
- **Security:** live cameras with sound, talk and spoken replies; locks, doors, alarms and detectors.
- **PC:** load, temperatures, power plans.
- **Apps:** programs, shortcuts, sounds, timers and more, on tiles you choose. The four buttons can do the same.
- **Lights:** a rainbow snake that crawls from knob to knob, or waves and other effects. Turn a knob and its ring shows the volume.
- **Screen saver:** time, weather, markets and headlines after a minute without a touch, or with a tap on the time.
- **Rests when you do:** dims after 5 minutes without PC or deck, never over a video, and goes dark with your PC's screens.
  Follows Good night in
  [LumaGuard Desktop](https://github.com/GreatManBear/lumaguard-desktop).

## Install

Needs Windows 11 24H2.

Download and run **Knobwave-Setup.exe** from the [latest release](https://github.com/GreatManBear/Knobwave-AX310-Hub/releases/latest). It
starts with Windows if you like, and you can remove it under Settings > Apps. Prefer no installer? Unzip
**Knobwave-win-x64.zip** and start `Knobwave.exe`.

Neither is signed, so Windows may warn the first time: **More info > Run anyway**. GitHub builds both from the code you
see here.

To build it yourself, get the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run:

```
git clone https://github.com/GreatManBear/knobwave
cd knobwave
dotnet publish src -c Release -o app
app\Knobwave.exe
```

Right-click the tray icon to sign in to Google Home, connect Home Assistant, choose buttons and apps, show a clock on the
sign-in screen, add the Chrome button or edit the settings.
No deck at hand? Try `app\Knobwave.exe --sim`.

## Buttons

| | Tap | Hold |
| --- | --- | --- |
| Knobs | Turn for volume, push to mute | |
| Top left | Mixer, next apps | Mute microphone |
| Top right | Video | Watch your PC's video here |
| Bottom left | Hub, then the next tab | Clock |
| Bottom right | Play / pause | Next track |

## Good to know

- Google has no public API for PCs, so Knobwave works through [home.google.com](https://home.google.com) in its own
  browser. A change by Google can break it.
- A lock shows as unlocked only when the lock itself reports it. PINs are never saved.
- Nothing is collected. Knobwave only talks to the services you use.
- Weather is for where your PC is, if Windows allows it: rounded to about 10 km and sent only to Open-Meteo. Or set `city` in
  `config.json`; `"off"` turns it off.
- Early days: built and tested with one deck on one PC.

MIT licence. Protocol work by Christian Parpart, see [NOTICE.md](NOTICE.md). Not affiliated with AVerMedia.
