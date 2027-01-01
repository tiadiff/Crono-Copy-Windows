# Changelog

## [2.0.0](https://github.com/tiadiff/Crono-Copy-Windows/releases/tag/v2.0.0) · 2027-01-01

### Important change

- Text and images are now saved locally across restarts, instead of keeping 15 text entries in memory. The files are not encrypted by the app. Review the [privacy policy](PRIVACY.md) before upgrading.

### Windows

- Search and preview up to 200 entries in a split view. Pin entries to keep them when clearing unpinned history.
- Copy screenshots and other images back to the clipboard, open a full-size viewer or save a PNG.
- Use Ctrl+Shift+V, tray controls, keyboard navigation, system/light/dark themes and optional launch at sign-in.
- Preserve the launch-from-any-folder icon fix. Add a Windows x64 build check and product metadata.

## [1.0.1](https://github.com/tiadiff/Crono-Copy-Windows/releases/tag/v1.0.1) · 2026-12-30

- Fixed startup when launched from a different working directory.

## Development notes for 2.0.0

The following dated entries describe intermediate builds. The single split view supersedes the earlier multi-column layout.

### 2026-12-27

#### Added
- Added clipboard image and screenshot history support (local PNG cache with SHA-256 deduplication, automatic orphan cleanup, list thumbnails, live preview, PNG export, and full-size viewer) and upgraded high-contrast monochrome type icons.
- Expanded dynamic text classification to 12 categories (URL, Email, Path, Command, SQL, JSON, HTML/XML/SVG, Code, Key/UUID/JWT/Hash, Network IP/MAC, Notes, Text, plus rgb/hex Color) with dedicated vector icons and contrast-calibrated hover-only colors.

#### Changed
- Refactored the UI into a pure monochrome matte-charcoal and grayscale split-view command palette with a single scrollable list, live full-text preview pane, custom vector icons, inline search match highlighting, and unified tray click behavior.

### 2026-12-22

#### Added
- Added permanent entry pinning (via card pin icon, card right-click, Ctrl+P, or full-text dialog) that highlights pinned items at the top and protects them from eviction and bulk clearing.

#### Changed
- Expanded clipboard history to 200 persistent items with a full-width multi-column Windows 11 flyout UI, instant search, dark/light themes, Windows startup option, and Ctrl+Shift+V global shortcut.
- Switched to a monochrome grayscale palette with a single orange accent, added dynamic X/Y flyout sizing that hides empty slots and columns, and added a Ctrl+Click full-text formatted dialog.
- Changed system tray right-click to open a quick flyout of the latest 30 items and moved the utility settings menu to Ctrl+Click on the tray icon.
- Anchored the full 200-item flyout opened via tray left-click to the system tray corner instead of screen center.
- Unified row-per-column count (25 rows per column) across both the 30-item right-click view and 200-item left-click view for consistent layout.
