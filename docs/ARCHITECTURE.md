# How Dockhaven is built

A short map for contributors. Dockhaven is one WPF application (`Dockhaven.csproj`, C# on .NET 10, `net10.0-windows`) with no separate server or database. Settings are JSON files in `%LOCALAPPDATA%\Dockhaven`.

## Windows you see

| Piece | Files | What it is |
| --- | --- | --- |
| The dock | `MainWindow*.cs`, `MainWindow.xaml`, `DockWindow*.cs`, `DockGlass`/`Overlays.cs` | The main window. It is split into many `MainWindow.<Topic>.cs` partial files (Alt+Tab, top bar, island, keyboard, notifications, shortcuts, glass look...). |
| Top bar and island | `TopBarWindow.cs`, `IslandWindow.cs`, `MainWindow.TopBar.cs`, `MainWindow.Island.cs` | Widgets in a bar at the screen edge, and the pill with clock and player. |
| Start launcher | `StartMenuWindow.xaml(.cs)`, `AppGrid.cs`, `Services/AppCatalog.cs` | The Start menu: search, pinned grid, all apps, recent apps. |
| Alt+Tab switcher | `AltTabSwitcher.cs`, `FlipOverlay.cs`, `AltTabGrid.cs`, `MainWindow.AltTab.cs` | Low-level keyboard hook plus the Flip 3D, Cover Flow, Carousel and Grid overlays. `AltTabSwitcher.Enumerate/Order` decide which windows are listed. |
| Settings | `SettingsWindow.xaml(.cs)`, `SettingsWindow.DockFeatures.cs`, `AppOptionsPanel.cs` | Appearance, widgets, Alt+Tab, language and more. |
| Files | `Files/` | The built-in file browser with preview (`FilePreviewWindow.cs`). |

## Widgets

- **Dock widgets** live in `Widgets/` (one class per widget: clock, weather, battery, media, USB eject, network drives...). `WidgetBar.cs` hosts them next to the icons. Their ids are in `Models/WidgetSettings.cs` (`WidgetIds`).
- **Desktop widgets** (cards on the wallpaper) live in `DesktopWidgets/`. `DeskCatalog.cs` lists every kind with its names (Turkish, English, Arabic) and sizes; the visuals are in `DesktopWidgets/Kinds/`.
- To add a widget: create the class, give it an id, register it in the catalog or widget list, add its texts to every language file.

## Services

`Services/` holds the logic that has no window of its own: theme and glass (`ThemeManager.cs`, `ThemeStyles.cs`), weather, prayer times, lyrics (`Lyrics.cs`, LRCLIB), settings storage and backup (`DockSettingsStore.cs`, `SettingsBackup.cs`), live wallpaper (`LiveWallpaper.cs`, WebView2), the phone link (`PhoneShare.cs`), the updater (`ReleaseUpdate.cs`), power saving, shortcut safety (`ShortcutPolicy.cs`) and Windows notifications (`Notifications/`).

Win32 and COM calls are written with P/Invoke next to the feature that needs them.

## Text and languages

`Services/UiText.cs` and `UiText.Arabic.cs` hold English, Turkish and Arabic. Other languages are `Assets/Lang/<code>.json`, which fall back to English. Arabic mirrors the layout right-to-left. `tools/translate.py` makes machine-translated drafts.

## Tests

The app tests itself: `Dockhaven.exe --check report.txt` runs the `Checks.*.cs` files against the real windows, keyboard hook, display changes and settings, then writes `PASS ...` lines and ends with `PASS all checks`. There is no separate test project yet (a good first contribution: unit tests for pure logic such as `AltTabSwitcher.Order`, `Lyrics`, `CalcEngine`).

## Packaging and releases

- `Properties/PublishProfiles/` has `WindowsPortable` (self-contained single file) and `WindowsLightweight` (needs the .NET 10 runtime).
- `Recovery/Recovery.cs` is a tiny separate program that puts the Windows taskbar back.
- `installer/Dockhaven.iss` builds the Inno Setup installer.
- `.github/workflows/` builds on every push (`build.yml`), scans code with CodeQL, and publishes the installer to GitHub Releases when a `v*` tag is pushed (`release.yml`).
