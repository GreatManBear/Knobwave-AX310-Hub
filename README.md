# Sixdeck

A new app for the **AVerMedia Live Streamer AX310**. It turns the screen, knobs, buttons and lights into a small control
deck for your Windows PC. No account, no Creator Central, no driver, no admin rights.

![Sixdeck's pages](docs/screens.jpg)

- **Mixer:** a slider and a knob for every app, plus microphone and master.
- **Video:** YouTube, any website, or a window of your PC, with touch.
- **Hub:** weather, markets and headlines.
- **Home:** whatever you have in Google Home or Home Assistant.
- **Security:** live cameras with sound, talk and spoken replies; locks, doors, alarms and detectors.
- **PC:** load, temperatures, power plans.
- **Lights:** themes, or follow Windows' Dynamic Lighting.

## Install

Needs Windows 11 24H2.

1. Download **Sixdeck-win-x64.zip** from the [latest release](https://github.com/GreatManBear/sixdeck/releases/latest).
2. Unzip it and start `Sixdeck.exe`.

The app is not signed, so Windows may warn the first time: **More info > Run anyway**. GitHub builds the download from
the code you see here.

To build it yourself, get the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run:

```
git clone https://github.com/GreatManBear/sixdeck
cd sixdeck
dotnet publish src -c Release -o app
app\Sixdeck.exe
```

Right-click the tray icon to sign in to Google Home, connect Home Assistant, add the Chrome button or edit the settings.
No deck at hand? Try `app\Sixdeck.exe --sim`.

## Buttons

| | Tap | Hold |
| --- | --- | --- |
| Knobs | Turn for volume, push to mute | |
| Top left | Mixer, next apps | Mute microphone |
| Top right | Video | Bring over the video from Chrome |
| Bottom left | Hub, Home, Security, PC | Clock |
| Bottom right | Play / pause | Next track |

## Good to know

- Google has no public API for PCs, so Sixdeck works through [home.google.com](https://home.google.com) in its own
  browser. A change by Google can break it.
- A lock shows as unlocked only when the lock itself reports it. PINs are never saved.
- Nothing is collected. Sixdeck only talks to the services you use.
- Early days: built and tested with one deck on one PC.

MIT licence. Protocol work by Christian Parpart, see [NOTICE.md](NOTICE.md). Not affiliated with AVerMedia.
