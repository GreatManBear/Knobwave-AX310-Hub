# Knobwave - AX310 Hub

An unofficial Windows app for the **AVerMedia Live Streamer AX310**. It replaces Creator Central and needs no account.

![Knobwave's pages](docs/screens.jpg)

## Why

The original app, Creator Central, requires a login and is slow. The hardware is good, and you can find it cheap now. This
app makes it usable without the original one.

## What it does

- **Mixer:** volume and mute per app, plus microphone and master. Apps can be pinned to a knob; games go to knob 5.
- **Audio presets:** sets of volumes for a button, a tile or while a game runs. Also an output per app, and the deck's
  own sockets and inputs.
- **Video:** YouTube, any website or a PC window on the deck, with touch. A YouTube video playing on the PC can be shown on
  the deck too.
- **Hub:** weather, headlines, market prices, and your own RSS feeds and websites.
- **Home and Security:** devices, cameras and locks from Google Home or Home Assistant. A doorbell in Home
  Assistant opens its camera on the deck.
- **Inbox:** new mail from Outlook, Thunderbird and others, messages and alerts. It shows what Windows' notifications
  show, so no account is needed. Off until you turn it on.
- **PC:** load, temperatures, power plans.
- **Apps:** tiles for programs, shortcuts, sounds and timers.
- **Macros:** several keys, texts, waits and actions in a row, once or repeated, on a button or a tile. Keys are sent
  through Windows like any program does; repeating macros do not run while a game is in front.
- **Discord:** buttons to rejoin the last voice channel, leave, mute or deafen.
- **Lights:** effects for the knob rings, buttons and strip. What the lights and the screen do while Knobwave is
  closed: nothing, a picture, one colour, or carry on. With the PC off or asleep the deck shows its maker's logo and goes dark by itself.
- **Display:** brightness, when and how far to dim, and a 20 second touch lock for cleaning. After a minute a
  clock, or your own photos and GIFs. Off when the PC's screens are off.

## Install

Needs Windows 11 24H2. Download **Knobwave-Setup.exe** from the [latest release](https://github.com/GreatManBear/Knobwave-AX310-Hub/releases/latest),
or unzip **Knobwave-win-x64.zip** and start `Knobwave.exe`. Close Creator Central first: only one app can use the deck.

The files are not signed, so Windows may warn: **More info > Run anyway**. GitHub builds them from this code.

Click the tray icon for the settings: buttons, macros, apps, audio, lights, display and accounts. The picture shows what the deck
shows; click a button or knob in it to set it.

![The settings window](docs/settings.png)

Hold a tab on the deck to move or hide it. Tap the clock for music, brightness, timers and the screen saver.

For YouTube in Chrome or Edge, add the browser extension: tray menu > **Install the Chrome button**. It lets the deck show
the video that is already playing. Reload it in `chrome://extensions` after an update.
**Up next**, on the video's own controls, lists YouTube's queue and suggestions: tap one to play it, or + to play it next.

## Buttons

| | Tap | Hold |
| --- | --- | --- |
| Knobs | Turn for volume, push to mute | |
| Top left | Mixer, next apps | Mute microphone |
| Top right | Video | Watch your PC's video here |
| Bottom left | Hub, then the next tab | Quick panel |
| Bottom right | Play / pause | Next track |

## How it works

The deck is a USB HID device (`07CA:1310`), so Windows needs no extra driver.

- **Screen:** 800x480. Each picture is a JPEG, sent in 1024-byte reports with a checksum. A picture is only sent when
  something changed, and only the changed parts are compressed again.
- **Input:** the deck reports touch, knobs and buttons.
- **Lights:** 96 of them, set through registers. The wave and snake are loaded once and then run on the deck itself.
- **Audio:** the deck is a normal sound card. App volumes and outputs are set through Windows, not on the deck.
  Line in, console and mic monitoring are mixed by the deck. Turning a knob slowly
  changes a volume by 1 to 2%, faster turning by more.
- **Video and websites:** pages run in a hidden WebView2 browser, and its picture goes to the deck. With the extension, a
  YouTube tab sends its own picture, so the video is not played twice.
- **Google Home:** there is no public API for PCs, so the app uses [home.google.com](https://home.google.com) in that
  browser. A change by Google can break it.

## How it was made

Written in C# / .NET 10 with Claude Code. The USB protocol comes from
[christianparpart/ax310](https://github.com/christianparpart/ax310); the light patterns were worked out by testing on a real
deck. Nothing from AVerMedia is included. Tested with one deck on one PC.

## Build

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```
git clone https://github.com/GreatManBear/Knobwave-AX310-Hub
cd Knobwave-AX310-Hub
dotnet publish src -c Release -o app
app\Knobwave.exe
```

`app\Knobwave.exe --sim` runs it without a deck. [tests/](tests/README.md) has the test scripts and [tools/](tools/README.md) the
debugging tools.

## Privacy

- No data is collected. The app only talks to the services you use, and once a day asks GitHub for the newest version
  number. Settings > General switches that off.
- Notifications are read only while the Inbox is on. They are not saved or sent anywhere.
- Lock PINs are not saved. A lock shows as unlocked only after the lock reports it.
- Weather uses the PC's location if Windows allows it, rounded to about 10 km and sent only to Open-Meteo. Set your city in the
  settings under Hub to change it, or type `off` to turn it off.

MIT licence, see [NOTICE.md](NOTICE.md) for credits. Not affiliated with AVerMedia.
