# Mew Browser (`v1.2.0`) — Historical UX, Interaction & Windows Native Experience Overhaul Report

> **Historical Baseline Notice**: This report covers the `v1.2.0` UX overhaul milestone. For current `v1.4.x` verification coverage, see [QA_MATRIX.md](QA_MATRIX.md).

**Date:** 2026-12-28  
**Target Build:** `1.2.0` (`Release | x64`, `.NET 10.0.16`, `Microsoft.WindowsAppSDK.WinUI 2.7.2`, WebView2 Runtime `159.0.4402.78`)  
**Test Rig:** Windows `10.0.26300.0` (`x64`, `96 DPI` / 100% scale, `1920x1200`), Intel Core Ultra 7 155H, `15.4 GB` RAM.

*(Prioritized initial findings recorded in [UX Overhaul Audit](UX_OVERHAUL_AUDIT.md).)*

---

## 1. Complete UX Audit Summary

Inspected the complete `Browser.Core`, `Browser`, `Tests/Browser.Tests`, and `app.manifest` codebase across navigation, shortcuts, focus routing, multi-window teardown, multi-monitor restoration, sidebar container updates, XAML design tokens, modal dialog serialization, and overlay transitions.

Key UX transformations delivered in `v1.2.0`:
- Eliminated the `Ctrl+K` Command Palette collision with browser omnibox search (`Ctrl+K` / `Ctrl+E` now enter omnibox search mode `? `, matching Chromium/Edge; Command Palette moved to configurable `Ctrl+Shift+P` default).
- Unified all XAML and WebView2 shortcut routing through a single `ShortcutRegistry` (`RootGrid_PreviewKeyDown` + `WebView2TabHost.OnWebViewPreviewKeyDown`) and disabled competing WebView2 built-in popup Find/Print/Zoom interceptors (`AreBrowserAcceleratorKeysEnabled = false`) while preserving text editing and deferring `Ctrl+B` inside web rich-text fields.
- Fixed multi-window (`Ctrl+N`) shared-singleton corruption and single-instance pipe teardown, added SQLite `window_placement_v1` bounds/maximize persistence with Win32 `EnumDisplayMonitors` disconnected-monitor clamping, enforced DPI-scaled `WM_GETMINMAXINFO` (`520x400` DIPs), aligned Windows 11 `Tall` caption height, and preserved maximized state across `F11` FullScreen.
- Fixed sidebar `.Clear()` flicker via in-place `ObservableCollection` diffing, implemented reduced-motion-aware `MotionSystem`, serialized ALL modal dialogs (including sidebar prompts) with focus save/restore, replaced `Task.Delay(120)` omnibox closing hack, eliminated generic WinUI button/textbox inner-border leaks, and made overlays and dialogs responsive on narrow windows.

---

## 2. Keyboard Shortcut Compatibility Report

All shortcuts resolve cleanly through `Browser.Core/Navigation/ShortcutRegistry.cs` with strict focus-context gating (`ModalDialogOpen`, `PopupMenuOpen`, `ShellTextInput`, `FindBarInput`, `WebPageEditable`, `WebPage`):

| Action | Assigned Keys | WebPage | WebEditable | Omnibox / Shell Input | Modal Dialog / Popup |
|---|---|---|---|---|---|
| **New Tab** | `Ctrl+T` | Browser | Browser | Browser | Suppressed |
| **Close Tab** | `Ctrl+W`, `Ctrl+F4` | Browser | Browser | Browser | Suppressed |
| **Reopen Closed Tab** | `Ctrl+Shift+T` | Browser | Browser | Browser | Suppressed |
| **Next Tab** | `Ctrl+Tab`, `Ctrl+PageDown` | Browser | Browser | Browser | Suppressed |
| **Previous Tab** | `Ctrl+Shift+Tab`, `Ctrl+PageUp` | Browser | Browser | Browser | Suppressed |
| **Tab `1..8` / Last (`9`)** | `Ctrl+1..9`, `Ctrl+NumPad1..9` | Browser | Browser | Browser | Suppressed |
| **Focus Address Bar** | `Ctrl+L`, `Alt+D` | Browser | Browser | Browser | Suppressed |
| **Focus Search Bar (`? `)** | `Ctrl+K`, `Ctrl+E` | Browser | Browser | Browser | Suppressed |
| **Reload** | `Ctrl+R`, `F5` | Browser | Browser | Browser | Suppressed |
| **Hard Reload** | `Ctrl+Shift+R`, `Ctrl+F5` | Browser | Browser | Browser | Suppressed |
| **Find on Page / Next / Prev** | `Ctrl+F`, `F3`, `Shift+F3` (`Enter`/`Shift+Enter`) | Browser | Browser | Browser | Suppressed |
| **Bookmark Page** | `Ctrl+D` | Browser | Browser | Browser | Suppressed |
| **Bookmarks / History / Downloads** | `Ctrl+Shift+O`, `Ctrl+H`, `Ctrl+J` | Browser | Browser | Browser | Suppressed |
| **New Window / Private Window** | `Ctrl+N`, `Ctrl+Shift+N` | Browser | Browser | Browser | Suppressed |
| **Full Screen** | `F11` | Browser | Browser | Browser | Suppressed |
| **Zoom In / Out / Reset** | `Ctrl++`/`Ctrl+Shift+=`, `Ctrl+-`, `Ctrl+0`/`NumPad0` | Browser | Browser | Browser | Suppressed |
| **Print / Save Page / Open File** | `Ctrl+P`, `Ctrl+S`, `Ctrl+O` | Browser | Browser | Browser | Suppressed |
| **Clear Browsing Data** | `Ctrl+Shift+Delete` | Browser | Browser | Browser | Suppressed |
| **Back / Forward** | `Alt+Left`/`BrowserBack`, `Alt+Right`/`BrowserForward` | Browser | Browser | Browser | Suppressed |
| **Toggle Sidebar** | `Ctrl+B` | Browser | **Deferred to Web** | Deferred to Input | Suppressed |
| **Split View / Reader / Settings** | `Ctrl+\`, `Ctrl+Alt+R`, `Ctrl+,` | Browser | Browser | Browser | Suppressed |
| **Command Palette** | **`Ctrl+Shift+P`** *(Configurable: `Ctrl+Shift+Space`, `Ctrl+Alt+K`, `F2`)* | Browser | Browser | Browser | Suppressed |

---

## 3. Windows Window-Management Test Report

- **Minimize / Maximize / Restore & `F11` Full Screen**: Verified natively via WinUI 3 `OverlappedPresenter` + `SetWindowFullScreen`. Entering `F11` while maximized hides chrome cleanly (`TitleBarRow = 0`) and pressing `F11` again restores `OverlappedPresenterState.Maximized` (`MaximizeAndFullScreenRestoreVerified = true`).
- **Windows 11 Title Bar, Caption Height, & Snap Layouts**: Set `AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall`, aligned `TitleBarRow` (`46`), recalculated `RightCaptionInsetColumn` & `SetRegionRects` on `Loaded`, `SizeChanged`, `XamlRoot.Changed`, and `WM_DPICHANGED`.
- **Minimum Window Dimensions**: Verified Win32 `comctl32.dll` `SetWindowSubclass` handling `WM_GETMINMAXINFO` clamps `220x180` programmatic resize attempts to `520x400` (`MinWindowSizeEnforced = true`).
- **Position, Size & Maximize Persistence + Disconnected Monitor Recovery**:
  - Installed `MewBrowser.exe` persisted `{"X":290,"Y":170,"Width":1340,"Height":860,"IsMaximized":false}` in SQLite `window_placement_v1`.
  - Simulated disconnected external monitor (`X=4600, Y=260, 1100x720`): next launch clamped cleanly via Win32 `EnumDisplayMonitors`/`GetMonitorInfo` to `(410, 240, 1100x720)` inside active work area (`CLAMPED_OK=True`).
  - Math verified in `Browser.Tests` at `1.5x` and `2.0x` rasterization scales (`1040x800` min bounds).
- **Multiple Independent Normal Windows (`Ctrl+N`) & Shutdown**: Verified isolated `TabManager`/`WorkspaceManager`/`SplitViewState` across windows (`MultiWindowIsolationVerified = true`); closing secondary/private windows keeps app mutex, IPC pipe, and other open windows intact (`MULTIWIN_EXITED=True`, `CRASH_LOG=False`, `LOCK=False`).

---

## 4. Animation & Interaction Audit

- **`MotionSystem` (`Browser/UI/MotionSystem.cs`)**: Centralizes subtle `CubicEase` GPU-friendly `Opacity` + `TranslateTransform.Y` transitions (`100 ms` hover/dismiss, `140 ms` overlays) backed by `ConditionalWeakTable` to cancel rapid overlapping animations and strictly honoring `Windows.UI.ViewManagement.UISettings.AnimationsEnabled` (`0 ms` when Windows reduced motion is active).
- **Flicker & Allocation Fixes (`SidebarViewModel.cs` & `VerticalSidebarView.xaml.cs`)**: Replaced `RegularRows.Clear()` / `PinnedTabs.Clear()` with minimal `RemoveAt`/`Move`/`Insert` collection diffing (keeping scroll position and `<RepositionThemeTransition />` fluid), eliminated per-hover `new SolidColorBrush(Colors.Transparent)`, and smoothed close button hover fades (`100 ms`).
- **Visual Design System (`ThemeResources.xaml` & Overlays)**: Styled `ToolbarIconButtonStyle`, `TransparentInputTextBoxStyle` (eliminated nested WinUI textbox focus underlines inside `AddressBarBorder`/`StartSearchBox`/`CommandPaletteInput`), `SubtleStripButtonStyle`, dialog theme brushes (`ContentDialogBackground`/`BorderBrush`), fluid responsive overlays/dialogs without clipping down to `640px` width, and explicit empty states in `LibraryDialog` and `CommandPalette`.
- **Focus & Modal Hierarchy**: `MainWindow.ShowModalDialogAsync` serializes ALL dialogs (including `VerticalSidebarView` space/group prompts), suppresses background shortcuts while open, restores focus cleanly on dismissal (`Esc` hierarchy: Dialog -> Popup/Flyout -> Command Palette -> Suggestions -> Find Bar -> Reader Mode -> Stop Load), replaces the `120 ms` omnibox delay timer with real `FocusManager` descendant detection, and auto-focuses switched tabs or `StartSearchBox`.

---

## 5. Bug List & Resolution Status

| ID | Summary | Status |
|---|---|---|
| `P0-1` | `Ctrl+K` Command Palette conflict with Chromium/Edge address search | **Fixed** (`Ctrl+K`/`Ctrl+E` = `? ` Search; `Ctrl+Shift+P` configurable) |
| `P0-2` | Missing `Ctrl+N`, `Ctrl+Shift+R`/`Ctrl+F5`, `Ctrl+P`, `Ctrl+S`, `Ctrl+O`, `Ctrl+NumPad0..9`, `Ctrl+Shift+=`, `F3`/`Shift+F3` | **Fixed** |
| `P0-3` | Desynced WebView2 vs XAML key handling; WinUI `KeyboardAccelerators` missed `Ctrl+N`/`Ctrl+Tab` on child controls or fired under modals/popups; internal WV2 accelerators clashed | **Fixed** (`ShortcutRegistry` + `RootGrid_PreviewKeyDown` + `AreBrowserAcceleratorKeysEnabled=false` + `mew:edit:1`) |
| `P0-4` | Shared singleton `TabManager`/`WorkspaceManager` across multi-window & premature mutex/lock teardown | **Fixed** (Per-window contexts + `App`-managed last-window shutdown) |
| `P0-5` | Missing window placement persistence, min size enforcement, and offline monitor clamping; `DisplayArea.FindAll()` WinRT `InvalidCastException` in unpackaged mode | **Fixed** (Win32 `EnumDisplayMonitors`/`GetMonitorInfo` + `WM_GETMINMAXINFO` + `window_placement_v1`) |
| `P1-1` | Sidebar `.Clear()` container rebuild flicker & per-hover brush allocation | **Fixed** (In-place `SyncObservableDiff` + static cached brushes + `MotionSystem`) |
| `P1-2` | Unserialized sidebar dialogs (`COMException` hazard) & stranded focus on overlay/tab changes | **Fixed** (`ShowModalDialogAsync` + focus save/restore stack) |
| `P1-3` | Caption bar height mismatch & `RightCaptionInset` null `XamlRoot` on startup; `F11` lost Maximized state | **Fixed** (`TitleBarHeightOption.Tall`, `46`px bar, `_wasMaximizedBeforeFullScreen`) |
| `P1-4` | Missing unified motion resources & Windows `AnimationsEnabled` reduced-motion support | **Fixed** (`MotionSystem`) |
| `P1-5` | Fragile `Task.Delay(120)` omnibox loss of focus & missing `ScrollIntoView` on keyboard arrows | **Fixed** (Real descendant check + `ScrollIntoView`) |
| `P1-6` | Horizontal clipping of fixed-width overlays/dialogs on narrow/high-DPI viewports | **Fixed** (Fluid `MaxWidth` + clamped dialog `MaxWidth`) |
| `P2-1` / `P2-2` | Default WinUI button/textbox/dialog chrome leaks, empty states, dynamic menu shortcut hints | **Fixed** |

---

## 6. Performance & UX Measurements (`v1.2.0` Post-Final-Edit)

All post-final-edit measurements on isolated temp profiles (`Release | x64`):

### UI Responsiveness & Window Latencies (`--ux-audit`)
- **Startup Activation**: `1,034 ms` (`--ux-audit`) / `1,142 ms` (`--audit-suite`) *(vs `699 ms` on warm pre-load run)*
- **Sidebar Toggle Latency (`10` cycles)**: **32.39 ms avg** / **64.44 ms max** *(first run `5.64 ms avg`)*
- **Tab-Switching Latency (`20` switches, 4 live sites)**: **41.58 ms avg** (`276.84 ms` max across `WebView2` reveal); **6.10 ms avg / 24.93 ms max** in `--audit-suite`
- **Command Palette Open Latency (`10` cycles)**: **24.43 ms avg** / **101.67 ms max**
- **Menu Flyout Open Latency (`10` cycles)**: **51.20 ms avg** / **75.72 ms max** *(includes 35 ms render wait)*
- **Rapid Window Resize Latency (`10` steps across `1536x960`..`640x480`)**: **241.16 ms avg** (`1,945.53 ms` max)
- **Idle CPU (`1` active Wikipedia tab after 30-tab churn + multi-window)**: **0.14%** | **Aggregate Memory Post-Churn**: **134.3 MiB (`128.6 MiB`) Host Priv**, **519.0 MiB Aggregate Priv / 687.3 MiB WS**

### Full 10-Site `--audit-suite` Memory & Compatibility (`v1.2.0` vs Clean Edge `159.0.4402.78`)
All **10/10** test sites (`Wikipedia`, `GitHub`, `Google Search`, `YouTube`, `MDN Web Docs`, `Reddit`, `Gmail`, `Google Docs`, `Stack Overflow`, `Microsoft Learn`) passed + all 13 feature/reliability gates `True`:
- **Idle Shell (`0` WV2)**: `92.5 MB Priv / 182.6 MB WS` (`0` WV2 procs)
- **1 Blank Tab**: `93.4 MB Priv / 183.9 MB WS` vs Edge `378.4 MB Priv / 774.7 MB WS` (**-75.3% Priv / -76.3% WS**)
- **5 Active Real Sites**: `1,128.5 MB Priv / 1,722.2 MB WS` (`11` WV2 procs) vs Edge `1,101.6 MB Priv / 1,611.1 MB WS`
- **10 Active Real Sites**: `1,537.6 MB Priv / 2,380.5 MB WS` (`16` WV2 procs) vs Edge `1,722.6 MB Priv / 2,679.8 MB WS` (**-10.7% Priv / -11.2% WS**)
- **10 Tabs (`8` Suspended + EcoQoS)**: `1,752.9 MB Priv / 1,542.6 MB WS` (**-35.2% WS** vs 10 active; Idle CPU **3.60%** vs Edge **6.06%**)
- **After Closing 9 Tabs**: `719.5 MB Priv / 909.2 MB WS` (`7` WV2 procs) vs Edge `1,134.7 MB Priv / 1,722.2 MB WS` (**-36.6% Priv / -47.2% WS**)

*(Note: MB values above follow standard binary megabytes `bytes / 1048576` across all project reports.)*

---

## 7. Remaining Issues & Environment Limitations

1. **Physical Windows Display Scaling (`125%`, `150%`, `200%`)**: Live tests ran on a single `1920x1200` `96 DPI` (`100%`) display. Changing Windows OS DPI scaling requires user sign-out/reboot or multi-DPI monitors unavailable in this environment; `125%` (`1536x960`), `150%` (`1280x800`), `200%` (`960x600`) logical viewport layouts and `WindowPlacementCalculator` scaling (`1.5x`, `2.0x`) were tested instead, while physical multi-DPI external monitor transitions remain unverified live.
2. **Win32 Automation Foreground Lock**: Synthetic `SetForegroundWindow`/`SetCursorPos` from non-interactive background shells is blocked by Windows Foreground Lock Timeout (`FG_MATCH=False`), though interactive WinUI keyboard routing (`Ctrl+N`, `Ctrl+Shift+N`) opened additional windows cleanly when Mew held focus and full Command execution passed in `--ux-audit`.
3. **Code Signing & ARM64**: Binaries, installers, and `.msix` remain unsigned (`ARM64` target hardware untested).

---

## 8. Updated Build & Release (`v1.2.0`)

- **Tag / Release**: `v1.2.0` (`https://github.com/Panav-Payappagoudar/mew/releases/tag/v1.2.0`)
- **Local Package Outputs**:
  - `MewBrowserSetup-Standalone-win-x64.exe` (**44.57 MB** / `46,737,554` bytes — **Recommended**)
  - `MewBrowserSetup-win-x64.exe` (**8.59 MB** / `9,003,312` bytes)
  - `MewBrowser-win-x64.msix` (**11.25 MB** / `11,797,183` bytes)
