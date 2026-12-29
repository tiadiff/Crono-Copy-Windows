# Crono-Copy for Windows: clipboard history in the system tray

[![Latest release](https://img.shields.io/github/v/release/tiadiff/Crono-Copy-Windows)](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6)
[![MIT license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

A clipboard manager that stays out of the way. Copy as you always do with `Ctrl+C`: Crono-Copy keeps the last 15 texts, and a right-click on its icon near the clock brings any of them back.

**[Download](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest)** · [How to use it](#how-to-use-it) · [Good to know](#good-to-know) · [Build from source](#build-from-source)

## Features

- **Always at hand.** The history is one right-click away. There is no window to manage.
- **No duplicates.** A text copied again moves to the top of the list.
- **Light.** Windows tells the app when the clipboard changes, so it does nothing the rest of the time.
- **Private.** The history is kept in memory and never written to disk.

## How to use it

1. Download the ZIP from the [latest release](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest), extract it and start `CronoCopy.exe`. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Copy some texts.
3. Right-click the icon in the system tray and choose the text you need. It is on the clipboard again, ready for `Ctrl+V`.

*Clear History* empties the list, *Exit* closes the app.

**To start it with Windows,** press `Win+R`, type `shell:startup` and put a shortcut to `CronoCopy.exe` in the folder that opens.

## Good to know

- Only texts are kept, not images or files.
- The menu shows the first 50 characters of each text. The whole text is copied.
- The history is lost when the app is closed or the PC is turned off.
- Passwords that you copy are in the list too, until they are pushed out or you clear it.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/tiadiff/Crono-Copy-Windows.git
cd Crono-Copy-Windows
dotnet build -c Release
```

The program is in `bin\Release\net10.0-windows`. Written in C# with Windows Forms, without other libraries.

## On a Mac?

[Crono-Copy for macOS](https://github.com/tiadiff/Crono-Copy) does the same in the menu bar.

## License

[MIT](LICENSE)
