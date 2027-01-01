# Crono-Copy for Windows · Privacy policy

**Version 2.0.0 · January 1, 2027**

This page covers the Windows app. [Earlier Windows releases](https://github.com/tiadiff/Crono-Copy-Windows/releases/tag/v1.0.1) kept a short, text-only list in memory. **Starting with 2.0.0, text and images are saved locally and can still be there after a restart.**

## What the app reads

While Crono-Copy is running, it listens for changes to the Windows clipboard. It reads non-empty text or, when no text is available, a supported image such as a screenshot. A copy operation with several formats may therefore appear as text. The app also registers the Ctrl+Shift+V shortcut if it is available.

> **The app does not filter secrets.** Passwords, one-time codes, private messages and screenshots may be saved and shown in previews. Exit the app before copying sensitive information. Do not use it on a shared account if others should not see your history.

## Where the data goes

Crono-Copy does not send clipboard contents to the developer or a remote service. It has no account, advertising or analytics component. The data is stored under `%LOCALAPPDATA%\CronoCopy` for the current Windows user:

- `history.json` contains copied text, timestamps, pin status and image metadata. A previous copy can remain in `history.json.bak` for recovery.
- `images` contains PNG files for copied images. When an entry is removed, the app attempts to remove its unreferenced image file.
- `settings.json` stores the selected theme. Temporary files may also be created while saving.

These files are **not encrypted by Crono-Copy**. Anyone with access to the folder or its backups may be able to read them. The app keeps up to 200 items in total. Pinned items occupy slots but are protected from normal eviction. Older unpinned items make room for new entries.

Choosing an item puts it back on the Windows clipboard. Other applications and Windows clipboard history or sync can then process that copy independently. Images explicitly exported with **Save** are separate files at the location you choose.

## Your controls

- Delete individual items in the history window. **Clear Unpinned History** retains pins. When only pins remain, the clear command asks separately before removing them.
- **Exit** stops the listener; it does not erase saved entries. Clearing the in-app list does not clear Windows clipboard history, the recovery copy, files exported by you or system backups.
- To remove all local application data, exit Crono-Copy first, then delete its `%LOCALAPPDATA%\CronoCopy` folder. This also removes the theme preference. Deletion is not guaranteed secure erasure.
- **Start with Windows** is optional. It sets a startup entry for the current Windows user. Turn it off in the tray menu before removing the application. If enabled, Crono-Copy updates that entry to its current location when launched.

## Questions

Use the [Windows project issue tracker](https://github.com/tiadiff/Crono-Copy-Windows/issues) for general questions. Issues are public. Do not include copied content, credentials, private screenshots or history files.
