# Mew Browser — User Guide

## Installing & Updating
1. Download **`MewBrowserSetup-Standalone-win-x64.exe`** (recommended — zero prerequisites beyond Windows 10/11 built-in WebView2 Runtime) from the [latest GitHub Release](https://github.com/Panav-Payappagoudar/mew/releases/latest).
2. Run the installer. Your bookmarks, history, spaces, and settings are stored in `%LOCALAPPDATA%\MewBrowser\` and preserved cleanly across upgrades.
3. To check or install updates from inside Mew, open **Settings (`Ctrl+,`) → Windows Default, Updates & Reset → Check for Updates**.

## Core Features
- **Vertical Tabs & Tab Groups**: Collapse/expand the sidebar (`Ctrl+B`), drag tabs to reorder, pin important tabs, mute audio indicators, and right-click tabs for **Duplicate**, **Add to Group**, or **Move Tab to Window**.
- **Command Palette (`Ctrl+Shift+P`)**: Fast launcher to switch tabs across open windows, search bookmarks/history, jump Spaces, or trigger commands.
- **Address Bar Scopes (`Ctrl+L` / `Ctrl+K`)**: Type `@tabs`, `@bookmarks`, or `@history` to filter suggestions; use `Ctrl+K` or `Ctrl+E` for web search.
- **Split View (`Ctrl+\`)**: View two pages side-by-side horizontally or vertically with an adjustable divider.
- **Spaces**: Separate tab sets and pinned tabs by task (Work, Research, Personal) via the workspace switcher in the sidebar.
- **Reader Mode (`Ctrl+Alt+R`)**: Clean distraction-free article view with adjustable font size and light/dark reader backgrounds.
- **Bookmarks, History & Downloads**: Bookmarks Bar (`Ctrl+Shift+B`), Library (`Ctrl+Shift+O`, `Ctrl+H`, `Ctrl+J`), Netscape `bookmarks.html` export/import, Chrome/Edge profile bookmark & history importer, plus Pause/Resume/Retry download controls.
- **Privacy & Site Shield**: Click the address-bar shield/lock icon to view TLS certificate issuer/expiry, blocked tracker count, per-site permissions (`Camera`, `Mic`, `Location`, `Clipboard`, `Pop-ups`), or wipe origin cookies & storage. Use `Ctrl+Shift+N` for isolated Private Windows and `Ctrl+Shift+Delete` to clear browsing data.

## Keyboard Shortcuts
- `Ctrl+T` / `Ctrl+W` / `Ctrl+Shift+T` — New tab / Close tab / Reopen closed tab
- `Ctrl+Tab` / `Ctrl+Shift+Tab` / `Ctrl+1..9` — Switch tabs
- `Ctrl+N` / `Ctrl+Shift+N` / `Ctrl+Shift+W` — New window / Private window / Close window
- `Ctrl+R` (`F5`) / `Ctrl+Shift+R` (`Ctrl+F5`) / `Esc` — Reload / Hard reload / Stop loading
- `Alt+Left` / `Alt+Right` / `Alt+Home` — Back / Forward / Homepage
- `F12` or `Ctrl+Shift+I` / `Ctrl+U` — Developer Tools / View Page Source
- `Ctrl+P` / `Ctrl+S` / `Ctrl+O` — Print / Save Page As / Open Local File
- `Ctrl+F` / `Ctrl++` / `Ctrl+-` / `Ctrl+0` / `F11` — Find / Zoom / Reset Zoom / Fullscreen

## Uninstalling
Open **Windows Settings → Apps → Installed apps → Mew Browser → Uninstall**. During interactive uninstall, Mew keeps your bookmarks/history safe by default and asks if you want to remove `%LOCALAPPDATA%\MewBrowser` completely.
