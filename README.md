# Crono-Copy for Windows

[![Windows build](https://github.com/tiadiff/Crono-Copy-Windows/actions/workflows/windows.yml/badge.svg)](https://github.com/tiadiff/Crono-Copy-Windows/actions/workflows/windows.yml)
[![Latest release](https://img.shields.io/github/v/release/tiadiff/Crono-Copy-Windows)](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest)
[![MIT license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

Find a copied paragraph or screenshot without leaving your keyboard. Press **Ctrl+Shift+V**, search the last **200 text and image entries**, preview the result and press **Enter** to put it back on the clipboard.

**[Download for Windows x64](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest)** · [Install](#install) · [Shortcuts](#shortcuts) · [Privacy policy](PRIVACY.md) · [Code signing policy](#code-signing-policy)

> [!IMPORTANT]
> **Upgrading from 1.x?** Version 2 saves text and images on your PC across restarts. It does not filter passwords, private messages or sensitive screenshots. [Read how storage and deletion work](PRIVACY.md) before you start it.

![Crono-Copy in dark mode: pinned items and recent clips on the left, a selected mountain illustration on the right](docs/images/crono-copy-windows.png)

*The Windows app with a separate demonstration history. All text and artwork in this screenshot are synthetic.*

## Install

1. Install the [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0) if it is not already installed.
2. Exit any older instance from the tray menu. Download the Windows ZIP from [Releases](https://github.com/tiadiff/Crono-Copy-Windows/releases/latest), not the source archive. Extract the entire ZIP into a folder you control.
3. Open `CronoCopy.exe`. Keep `icon.ico` and the other files beside it. The app runs in the notification area near the clock.

To launch it at sign-in, **Ctrl+click** the tray icon and select **Start with Windows**. To uninstall, turn this option off, choose **Exit**, and remove the extracted folder. [Saved history is separate](PRIVACY.md#your-controls).

## Using the history

- **Find a clip.** Click either mouse button on the tray icon or press **Ctrl+Shift+V**. Type to search text, or look for images using `image`, `png` or a resolution such as `1200x1080`.
- **Check before copying.** The right pane shows the selected text or image. Expand it for a larger view, format JSON for reading or save an image as a PNG.
- **Keep favorites.** Pin an item to keep it at the top. Pinned items count toward the 200 slots but survive normal eviction and clearing unpinned items.
- **Choose a theme.** Use the theme control for light, dark or system mode. If another app has the global shortcut, use the tray icon instead.

## Shortcuts

| Action | Shortcut |
| --- | --- |
| Open or hide history | `Ctrl+Shift+V` or click the tray icon |
| Focus search | `Ctrl+F` |
| Move through results | `↑` / `↓` or `Page Up` / `Page Down` |
| Copy the selected item again | `Enter` or click a row |
| Copy one of the first nine results | `Alt+1` through `Alt+9` |
| Pin or unpin | `Ctrl+P` or right-click a row |
| Open the full viewer | `Ctrl+Enter` or `Ctrl+click` a row |
| Remove the selected entry | `Shift+Delete` |
| Open startup, theme, clear and exit controls | `Ctrl+click` the tray icon |

## Build from source

Use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows. No third-party NuGet packages are required.

```powershell
git clone https://github.com/tiadiff/Crono-Copy-Windows.git
cd Crono-Copy-Windows
dotnet build CronoCopy.csproj -c Release
```

The [GitHub Actions workflow](.github/workflows/windows.yml) builds the Windows x64 package and verifies its version, product metadata and required files. See the [changelog](CHANGELOG.md) for release history.

## Code signing policy

**Version 2.0.0 and earlier releases are unsigned.** The project is preparing an application to the [SignPath Foundation](https://signpath.org/). A successful Windows build is not a digital signature.

If the project is accepted, the following policy will apply:

- Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).
- **Author, committer and reviewer:** [tiadiff](https://github.com/tiadiff). Changes from other contributors require review before merging.
- **Release approver:** [tiadiff](https://github.com/tiadiff). Each signing request requires manual approval. Team members must use multi-factor authentication on GitHub and SignPath.
- Only the project's own Windows binaries built from this repository on GitHub-hosted runners may be signed. Third-party binaries are excluded. Product names and versions must match across the submitted binaries.
- [Privacy policy](PRIVACY.md): what the app reads, where history is saved and how to remove it.

## License

[MIT](LICENSE) · [Windows issues](https://github.com/tiadiff/Crono-Copy-Windows/issues) · [Separate macOS project](https://github.com/tiadiff/Crono-Copy)
