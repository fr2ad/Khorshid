# Repository Guidelines

## Project Structure

Khorshid is a Windows WinForms tray app for the Persian (Solar Hijri) calendar. `Khorshid.cs` contains the Persian calendar, tray, popup, and desktop widget. `GoogleCalendar.cs` handles Google sign-in and event fetching. `CalendarAgenda.cs` coordinates sync, agenda controls, and reminders. `tools/AssetGen.cs` renders screenshots in `docs/` and artwork in `assets/` and `packaging/Assets/`. The `packaging/` directory contains the MSIX manifest and Store listing.

## Build and Development

Run these commands from the repository root in PowerShell. Exit any running copy from the tray menu before rebuilding and launching. A running copy can lock the output or prevent a second instance from opening.

- `.\build.ps1` compiles `Khorshid.exe` with the Windows .NET Framework 4.x compiler. Run `.\Khorshid.exe` to launch it.
- `.\tools\make-assets.ps1` compiles the asset generator with the app source and refreshes the checked-in images. Run it after visual changes.
- `.\packaging\build-msix.ps1` builds an MSIX in `dist/`. For SDK setup, Store identity, and local signed testing, see [packaging/README.md](packaging/README.md).

## Coding Style

Use C# 5 syntax, four-space indentation, and braces on their own lines for multiline C# blocks. Use PascalCase for types and methods and camelCase for parameters and locals. Keep source UTF-8 and preserve Persian text, digits, and right-to-left layout. Reuse the calendar and drawing helpers so the tray, popup, widget, and generated assets stay consistent. The repository has no configured formatter or linter.

## Testing

Run `.\tests\run-calendar-tests.ps1` for Google Calendar fixtures and popup checks. For live sign-in and package tests, follow [Google Calendar setup](packaging/README.md#google-calendar-setup). After building, smoke-test the tray date, month navigation, and widget pinning. For visual changes, check light and dark modes. For Persian calendar changes, compare affected dates with Iran's official calendar.

## Commits and Pull Requests

Follow Git history with short, imperative subjects such as `Fix tray date not updating after sleep`. In pull requests, summarize the behavior change and manual checks, link related issues when available, and include screenshots for visible changes.
