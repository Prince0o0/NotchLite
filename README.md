# NotchLite

A small, free "notch" / Dynamic Island for the top of your Windows screen. Hover (or click) to expand it; it collapses back into a slim pill when you are not using it.

> Personal project, made for fun and shared as-is. It targets Windows 10 (1903+) and Windows 11. The interface is Thai/English: it follows your Windows display language. Thai notes are in "ภาษาไทย" below.

## What it does

- **Music** – shows what is playing (any app that reports to Windows media controls, e.g. YouTube Music in a browser), album art, seek bar, play/pause/skip, and time-synced lyrics.
- **Files** – a drag-and-drop shelf: drop files on the notch, drag them out into another app later.
- **Clipboard** – history with pinning and search, plus screen-area OCR.
- **Today** – weather (with air quality), to-do list, reminders.
- **Ask** – chat with an AI from the notch: either the local Claude Code CLI, or any provider you add yourself (OpenAI, Anthropic, Gemini, OpenRouter, Ollama, or any OpenAI-compatible endpoint) with your own API key.
- **Calendar** – monthly view; import `.ics` files or follow `.ics` links (e.g. a Google Calendar secret address). Local, read-only.
- **Notes**, **System** (CPU / RAM / temperature / GPU / network speed), **Tools** (Pomodoro, countdown, stopwatch, world clocks, shortcut buttons), **Calc** (calculator, unit converter, colour picker, screen capture).
- Pop-ups and HUDs for volume, brightness, Caps Lock, input language, battery, Wi-Fi, Bluetooth (with battery level), USB, finished downloads, microphone/camera in use. The notch can hide itself in full-screen games.
- Fully optional: every tab and pop-up can be switched off in Settings.

## Install

1. Download `NotchLite.exe` from the [Releases page](../../releases/latest) (or `NotchLite-win-x64.zip`, which also holds the license and this README).
2. Double-click `NotchLite.exe`. It lives in the system tray; double-click the tray icon (or right-click > Settings) to configure it.
3. Optional: Settings > General > "Open with Windows".

The release build already contains the .NET runtime, so nothing else needs to be installed. The app is not code-signed yet, so Windows SmartScreen may show "Windows protected your PC" the first time: click **More info** > **Run anyway** if you trust it. If you use the zip, right-click it > Properties > **Unblock** before unzipping. You can compare the file with `SHA256SUMS.txt` on the release page.

To uninstall: exit from the tray menu, turn off "Open with Windows", delete the folder, and (optionally) delete `%LocalAppData%\NotchLite`.

## Privacy: what leaves your PC

NotchLite has no account, no analytics and no telemetry. Everything it stores stays in `%LocalAppData%\NotchLite` (settings, shelf, notes, calendar, clipboard history if you enable remembering it). API keys you add are encrypted with Windows DPAPI (tied to your Windows account) and never written in plain text.

It does contact these services, and only for the feature named:

| Feature | Service | What is sent |
|---|---|---|
| Lyrics | [lrclib.net](https://lrclib.net) | Track title, artist, album, duration of the song that is playing |
| Weather and air quality | [open-meteo.com](https://open-meteo.com) | Coordinates of your location (or the city you picked) |
| Weather, automatic location | Windows Location if you allow it; otherwise [ipwho.is](https://ipwho.is) | Your IP address (as for any web request) to get an approximate position |
| Weather, place name | [bigdatacloud.net](https://www.bigdatacloud.net) | The coordinates, to get a province/city name |
| Ask AI (your own provider) | The provider you configured | The conversation you type, plus your API key as the provider requires |
| Ask AI (Claude Code) | Runs the `claude` CLI installed on your PC | Whatever that tool normally sends; NotchLite itself sends nothing |
| Calendar links | The `.ics` URL you add | A normal GET request to that URL |

Turn off weather (Settings > Weather) and lyrics (Settings > Music) and NotchLite makes no network requests at all unless you use Ask or calendar links.

Things it reads locally on your PC: media sessions (for Music), Windows notification database (for the notification badge, if enabled), the Windows microphone/camera permission records (for the in-use dots), battery/Bluetooth/USB/network state, and clipboard contents (for clipboard history, if enabled).

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```
dotnet run -c Release          # run from source
publish.bat                    # app\NotchLite.exe  (small, needs .NET 10 Desktop Runtime)
publish-share.bat              # share\NotchLite-win-x64.zip  (runtime included, for giving to others)
```

## ภาษาไทย

NotchLite คือ "notch / Dynamic Island" เล็ก ๆ บนขอบบนของจอ Windows ชี้เมาส์เพื่อขยาย ใช้ดูเพลง+เนื้อเพลง ที่พักไฟล์ คลิปบอร์ด อากาศ ปฏิทิน ถาม AI ตัวจับเวลา และอื่น ๆ

- ติดตั้ง: โหลด `NotchLite.exe` จากหน้า Releases แล้วดับเบิลคลิก (ไม่ต้องลง .NET เพิ่ม) ตั้งค่าได้ที่ไอคอนใน system tray ถ้า Windows ขึ้น "Windows protected your PC" ให้กด More info แล้ว Run anyway (แอปยังไม่ได้เซ็นลายเซ็นดิจิทัล)
- คู่มือภาษาไทยละเอียดอยู่ในไฟล์ [`README.txt`](README.txt)
- ความเป็นส่วนตัว: ไม่มีบัญชี ไม่เก็บสถิติ ข้อมูลอยู่ในเครื่องที่ `%LocalAppData%\NotchLite` แอปยิงเน็ตเฉพาะตามตารางด้านบน (เนื้อเพลง อากาศ AI ที่คุณตั้งเอง และลิงก์ปฏิทินที่คุณใส่)

## License

[MIT](LICENSE). Bundled Thai fonts are under the SIL Open Font License; see `Fonts/FONT-LICENSES.txt`.

## Project layout

Code is grouped by feature (one namespace, `NotchLite`):

| Folder | What is in it |
|---|---|
| `Core/` | settings, language (`Loc`), app icon, shared helpers |
| `Appearance/` | theme, fonts, cat mascot |
| `Windows/Main`, `Windows/Settings` | the notch window and the settings window |
| `Music/` | now-playing and synced lyrics |
| `Ask/` | Ask AI (Claude Code and your own providers) |
| `Notifications/` | Windows notification badges |
| `Privacy/` | camera / microphone indicator |
| `Calendar/`, `Weather/` | calendar (.ics) and weather |
| `Device/` | system stats, battery/USB/Bluetooth, volume HUD, hide-for-games |
| `Shelf/` | file shelf, clipboard history, OCR |
| `Tools/` | calculator, timers, notes, hotkeys, colour picker |

