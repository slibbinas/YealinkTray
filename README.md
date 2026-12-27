# YealinkTray

A small Windows tray app that switches audio presets (output + microphone) and shows the battery of a
Yealink headset connected through the Yealink BT51 USB dongle.

![Tray icons](docs/tray-icons.png)

## Features

- **Presets.** Each preset pairs an output device with a microphone, for example "headset for everything",
  "laptop mic + monitor speakers for Teams", "headset mic + monitor speakers". Switching sets the default
  and the communications device for both.
- **Tray icon per preset.** Pick an icon (single-ear headset, headset with mic, headphones, earbuds,
  speaker, laptop) and a color for each preset. The tray shows the active preset; a gray speaker means the
  current devices match no preset.
- **Double-click** the icon to cycle through the presets marked "Double-click cycle". A small popup shows
  the new preset, its devices and the headset battery.
- **Sound check** after a switch: a quiet beep plays through the new output, then the popup asks you to say
  something and shows whether the microphone hears you. Only the loudness is measured, nothing is recorded. Turn it off in the
  right-click menu.
- **Headset battery** (Yealink BT51 dongle, tested with a BH71 Pro) in the tooltip, refreshed every minute.
  Shown only while the headset is in use as the output or the microphone.
  When the headset is switched off or out of range, the icon turns gray and the tooltip and the popup say
  "Headset is off". Windows itself still shows the headset as connected, because it only sees the dongle.
  No Yealink software needs to be running.
- Right-click menu: presets, manual output and microphone choice, start with Windows, Windows sound
  settings, About.

![Tray menu](docs/menu.png)

After a double-click switch:

![Status popup](docs/popup.png)

Presets window (right-click the tray icon → **Presets…**):

![Presets window](docs/presets.png)

![About window](docs/about.png)

## Requirements

Windows 10 or 11 with .NET Framework 4.8 (included in current Windows versions).

## Build

```powershell
.\build.ps1
```

The script uses the C# compiler that ships with .NET Framework (`csc.exe`), so no SDK is needed.
The result is `bin\YealinkTray.exe`. Presets are saved to `settings.ini` next to the exe.
They keep both the device ID and its name, so a preset still works when Windows gives a device a new ID.

## Notes

- Setting the default audio device uses `IPolicyConfig`, an undocumented Windows interface that has been
  stable since Windows Vista and is used by other audio switchers as well.
- The battery is requested from the headset through the BT51 vendor HID collection (usage page `0xFF00`);
  the request and reply bytes are described in `src\Battery.cs`. Other Yealink dongles may differ.
- Not affiliated with or endorsed by Yealink. "Yealink" is a trademark of its owner.

## License

[MIT](LICENSE)
