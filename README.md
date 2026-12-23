# AX310 Hub

A replacement app for the **AVerMedia Live Streamer AX310**: the USB audio mixer with six knobs, four buttons and a
5" touch screen.

We picked one of these up cheap. The hardware is lovely; the software wants an account and does little with the screen.
So this takes over the screen, knobs, buttons and lights, and makes it a small control deck for a Windows PC. No
account, no Creator Central, no custom driver, no admin rights.

| Mixer | Home | Lights |
| --- | --- | --- |
| ![Mixer page](docs/mixer.jpg) | ![Home page](docs/home.jpg) | ![Lights page](docs/lights.jpg) |

Unofficial and not affiliated with AVerMedia. Use it at your own risk.

## What it does

- **Mixer:** a slider for every app that plays sound, plus microphone and master. The knobs always work. Pick the output
  and input device, and set the deck's own headphone, line-out and microphone levels.
- **Video:** YouTube, any website, or a window of your PC on the deck, with touch controls. A small Chrome extension
  sends the video you are watching.
- **Hub:** weather, a market watchlist and news headlines.
- **Home:** Google Home or Home Assistant devices.
- **Security:** live cameras, locks, garage doors and floodlights from Google Home. Unlocking or opening needs a second
  tap; locks with a PIN get a number pad on the deck. PINs are never saved.
- **PC:** processor, memory, network and graphics card (NVIDIA, AMD or Intel), power plans, lock and screens off.
- **Lights:** colour themes, or follow Windows' Dynamic Lighting colour.
- When the PC sleeps or shuts down, the deck keeps a quiet night picture as long as it has power.

## Install

You need Windows 11 (24H2 or newer) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
git clone https://github.com/GreatManBear/ax310-hub
cd ax310-hub
dotnet publish src -c Release -o app
app\AX310Hub.exe
```

Everything else is on the tray icon: start with Windows, sign in to Google Home, connect Home Assistant, install the
Chrome button, edit the settings. To look around without a deck, run `app\AX310Hub.exe --sim`.

The app keeps off the deck while Creator Central runs, so you can switch back at any time by opening it. You can also
uninstall Creator Central. AVerMedia's separate audio driver is what splits the deck into System, Game and Chat outputs;
keep it if you use those.

## Controls

| Control | Tap | Hold |
| --- | --- | --- |
| Knobs | Turn: microphone, master, then the four apps on the mixer. Push: mute | |
| Top left | Mixer. Again: next four apps | Mute the microphone |
| Top right | Video. Again: back to the sources | Move the Chrome video to the deck |
| Bottom left | Hub, then Home, Security, PC | Clock |
| Bottom right | Play / pause | Next track |

Settings are in `%APPDATA%\AX310Hub\config.json` and apply when you save the file. Useful ones: `city` for the weather,
`watchlist` (Yahoo Finance symbols), `newsFeeds` (RSS), `pinnedApps`, `theme`, `lightStrip`, `homeFavourites`, and the
`hold...Button` actions.

## Google Home

Google has no public API for PCs, so the hub signs in to [home.google.com](https://home.google.com) in its own browser
and works with that page. The sign-in stays in that browser's folder on your PC. A redesign by Google can break this
part. Cameras from other makers work when Google can stream them over WebRTC (tried with a Nest and a Wyze camera).

## Privacy

There is no server and no telemetry. The app talks only to the services you use: Google Home, Home Assistant, the sites
you open, Yahoo Finance for prices, Open-Meteo for weather and the news feeds in your settings. The Home Assistant key
is encrypted with Windows' own protection for your account.

## State of the project

Early, built for one deck on one PC. Not tried yet: AMD and Intel graphics readings on real cards, other firmware
versions, Windows 10. Issues and pull requests are welcome.

## Technical notes

- The AX310 is a plain USB HID device (`07CA:1310`). The screen takes 800x480 JPEG pictures, about 30 a second.
- `src/Deck/Protocol.cs` has the messages. Never write register `0x16`: it is known to hang the deck until it is
  unplugged.
- Sensors and web pages run only while a page that needs them is on screen, to keep out of the way of games.

## Licence

MIT, see [LICENSE](LICENSE). Protocol work by Christian Parpart, see [NOTICE.md](NOTICE.md).
