<div align="center">

<img src="assets/logo.png" width="112" alt="Khorshid logo">

# Khorshid · خورشید

**The Persian (Solar Hijri) calendar, right in your Windows taskbar.**
<br>
تقویم شمسی، همیشه جلوی چشم شما در نوار وظیفه ویندوز

[![Latest release](https://img.shields.io/github/v/release/fr2ad/Khorshid?label=download&color=e2402f)](https://github.com/fr2ad/Khorshid/releases/latest)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0067c0)
[![License: MIT](https://img.shields.io/badge/license-MIT-555)](LICENSE)

<img src="docs/screenshot-light.png" alt="Khorshid calendar opened from the Windows taskbar" width="900">

</div>

## Features

- **Today's Persian date in the tray.** The icon shows the day of the month (۲, ۱۵, ۳۰…); hover for the full date and the day's occasion. The icon turns red on Fridays and holidays.
- **Month calendar, one click away.** Saturday-first weeks, Gregorian day numbers under every Persian date, Fridays and all official holidays (including the lunar religious ones) tinted red, the occasions of Iran's official calendar, and today's Hijri (lunar) date at the top.
- **Desktop widget.** An optional card with the weekday, date and the day's occasion. It sits on the desktop behind your windows; drag it anywhere, pin it above other windows, or double-click it to open the calendar.
- **Feels native.** Follows Windows light and dark mode, sharp on high-DPI screens, rounded corners on Windows 11, and RTL throughout.
- **Google Calendar, if you connect it.** See today's remaining events in the tray popup and the next event starting within 30 minutes on the desktop widget. The widget keeps the Meet button for up to 10 minutes after the meeting starts. Expand either view to see today's agenda and get Windows notifications at event start.
- **Local by default.** The Persian calendar works offline, and Khorshid has no telemetry.

<table>
  <tr>
    <td><img src="docs/calendar-light.png" alt="Calendar, light mode" width="340"></td>
    <td><img src="docs/calendar-dark.png" alt="Calendar, dark mode" width="340"></td>
  </tr>
  <tr>
    <td><img src="docs/widget-light.png" alt="Desktop widget, light mode" width="340"></td>
    <td><img src="docs/widget-dark.png" alt="Desktop widget, dark mode" width="340"></td>
  </tr>
</table>

## Install

### Option 1: one command (recommended)

Open **PowerShell** and paste:

```powershell
irm https://raw.githubusercontent.com/fr2ad/Khorshid/main/install.ps1 | iex
```

This downloads the latest release into `%LOCALAPPDATA%\Programs\Khorshid`, adds a Start Menu shortcut, sets Khorshid to start when you sign in and launches it. No admin rights needed.

### Option 2: download the exe

1. Download **`Khorshid.exe`** from the [latest release](https://github.com/fr2ad/Khorshid/releases/latest).
2. Move it to a permanent folder, for example `%LOCALAPPDATA%\Programs\Khorshid`.
3. Double-click it. The sun icon with today's date appears in the tray (check behind the **^** arrow if you don't see it, and drag it onto the taskbar to keep it visible).
4. To start it automatically, right-click the tray icon and tick **اجرا هنگام ورود به ویندوز** (start with Windows).

> **"Windows protected your PC"?** The exe isn't code-signed yet, so SmartScreen may warn about an unrecognized app. Click **More info → Run anyway**. The [Microsoft Store](#microsoft-store) version won't show this warning.

### Microsoft Store

A Store version is in preparation; see [`packaging/`](packaging/README.md).

### Uninstall

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/fr2ad/Khorshid/main/install.ps1))) -Uninstall
```

Or exit Khorshid from its tray menu and delete its folder and `Khorshid` Start Menu shortcut. Settings live in `%APPDATA%\Khorshid`.

## Using Khorshid

| Action | What happens |
| --- | --- |
| Left-click the tray icon | Open or close the month calendar |
| `‹` `›`, mouse wheel, `←` `→` | Previous / next month |
| **امروز** button or `Home` | Back to today |
| Hover a day | See its full date and occasions in the footer |
| `Esc` or click elsewhere | Close the calendar |
| Right-click the tray icon | Desktop widget, start with Windows, exit |
| Right-click the widget | Keep on top, hide widget |

## Google Calendar

Right-click the tray icon and choose **اتصال به تقویم گوگل** (Connect Google Calendar), then grant read-only access in your browser. Khorshid opens today's agenda after sign-in and refreshes events every 30 minutes while running. Open **رویدادها** (Events) on the popup or widget to return to the agenda, or click a date in the month grid. The tray menu lets you refresh on demand, turn timed event reminders off, or disconnect. See the [privacy policy](docs/privacy.md).

## Holidays and Hijri dates

Khorshid marks all of Iran's official holidays, both the fixed Solar Hijri ones (Nowruz, 12 and 13 Farvardin, 14 and 15 Khordad, 22 Bahman, 29 Esfand) and the religious ones that follow the lunar calendar (Tasua and Ashura, Arbaeen, Eid al-Fitr, Eid al-Adha, Ghadir and the rest). Fridays and holidays are tinted red in the calendar, and the tray icon turns red on those days. It also lists the main occasions of the official calendar; days that have one show a small dot, and hovering a day shows its occasions in the footer.

Iran starts each lunar month by moon sighting, so Khorshid carries the official start dates of the lunar months (currently through 1405). Outside that range it falls back to Windows' built-in Hijri calendar, which can differ from Iran's official date by a day.

## Build from source

Nothing to install: Windows already includes the C# compiler for .NET Framework 4.x.

```powershell
git clone https://github.com/fr2ad/Khorshid.git
cd Khorshid
.\build.ps1          # produces Khorshid.exe
```

| Path | Contents |
| --- | --- |
| `Khorshid.cs` | Tray icon, calendar popup, desktop widget, and Persian calendar |
| `GoogleCalendar.cs`, `CalendarAgenda.cs` | Google sign-in, event sync, agenda controls, and reminders |
| `build.ps1` | Builds `Khorshid.exe` |
| `install.ps1` | Per-user installer used by the one-line install |
| `tools/` | `make-assets.ps1` regenerates screenshots, icon and Store logos |
| `packaging/` | MSIX manifest and script for the Microsoft Store |

Khorshid uses the [Vazirmatn](https://github.com/rastikerdar/vazirmatn) font when it's installed and falls back to Segoe UI.

Run `.\tests\run-calendar-tests.ps1` for the Google Calendar fixtures. Builds without a bundled Desktop OAuth client require a local client file to connect. See [Google Calendar setup](packaging/README.md#google-calendar-setup).

## فارسی

**خورشید** تاریخ شمسی امروز را در نوار وظیفه ویندوز نشان می‌دهد. با یک کلیک تقویم ماه باز می‌شود، با تاریخ میلادی زیر هر روز و تعطیلات رسمی به رنگ قرمز. یک ویجت کوچک هم برای دسکتاپ دارد. تقویم شمسی آفلاین کار می‌کند. در صورت اتصال به تقویم گوگل، برنامه رویدادهای روز، پیوند ورود به Google Meet و یادآوری زمان شروع رویداد را نشان می‌دهد.

برای نصب، PowerShell را باز کنید و این دستور را اجرا کنید:

```powershell
irm https://raw.githubusercontent.com/fr2ad/Khorshid/main/install.ps1 | iex
```

## License

[MIT](LICENSE) © 2026 Farzad Farazmand
