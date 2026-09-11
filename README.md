# Crono-Copy for Windows

Crono-Copy is a lightweight, background-running clipboard manager for Windows. It automatically keeps track of the texts you copy (using `Ctrl+C`) and stores them in a convenient history accessible from your system tray. 

This is the Windows counterpart to the [macOS version of Crono-Copy](https://github.com/tiadiff/Crono-Copy).

## Features

- **Unobtrusive**: Runs completely in the background. No main window to get in your way.
- **System Tray Integration**: Access your copied history by simply right-clicking the Crono-Copy icon in the system tray.
- **Smart History**: Keeps the last 15 copied text snippets. Long texts are cleanly truncated in the menu for readability.
- **Instant Paste Ready**: Click any item in the history to instantly copy it back to your clipboard, ready to be pasted.
- **Efficient**: Uses native Windows APIs (`AddClipboardFormatListener`) to monitor clipboard changes without polling, ensuring zero impact on your system's performance.

## Installation

1. Go to the [Releases](https://github.com/tiadiff/Crono-Copy-Windows/releases) page.
2. Download the latest `vX.X.X.zip` archive.
3. Extract the archive to a folder of your choice.
4. Run `CronoCopy.exe`.

The application will immediately start in the system tray.

## Usage

1. Select and copy any text as you normally would (e.g., `Ctrl+C`).
2. Right-click the Crono-Copy icon in the system tray (bottom right of your screen).
3. Click on any item in the history to copy it back to your clipboard.
4. Paste it wherever you need it!

Use the "Clear History" option in the context menu to empty your current clipboard history.

## Building from source

This project is built using .NET 10 Windows Forms. 

```bash
git clone https://github.com/tiadiff/Crono-Copy-Windows.git
cd Crono-Copy-Windows
dotnet build -c Release
```
The compiled executable will be located in `bin\Release\net10.0-windows\`.
