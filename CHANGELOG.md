# Changelog

## [0.4.0] - 2026-11-27 — Reliability, Strict Lock, UAC & Performance Hardening
### Fixed
- Hardened Strict Lock in `FocusTimerEngine` and `MainViewModel` so `Pause` and manual `Take a Break` cannot be used to bypass an active locked focus session.
- Fixed `BlockingOverlayWindow` resource loading (`DynamicResource`) so the overlay can instantiate standalone outside `App.xaml`.
- Fixed `AppBlockingCoordinator` + `MainViewModel` so switching back onto a blocked app while the shield is open reactivates the existing single overlay instead of letting it sit behind the target app or creating duplicates.
- Fixed `RefreshDisplayState` so switching timer modes/presets from `Completed` refreshes properly while active session ticks only rebind UI when formatted seconds or phase state changes.

### Added
- Added `WpfConfirmationService` (`IConfirmationService`) to guard against accidental early session termination when Strict Lock is off.
- Added **Restart as Admin (UAC)** (`HostsWebsiteBlockerService.TryLaunchElevatedRestart`) preserving active timer snapshot and website consent across UAC elevation, plus clear Admin/DoH guidance in the Blocker tab.
- Added `WindowsImplementationTests` testing real `HostsWebsiteBlockerService` file backup/restoration/read-only/DNS-failure handling, live `Win32ProcessPresenceChecker` process lifecycle, `Win32ForegroundAppDetector`, and STA `BlockingOverlayWindow`.

### Improved
- Paused `StarfieldCanvas` twinkle timer whenever the window is minimized or hidden to tray and throttled idle `MainViewModel` ticks to minimize background CPU.

## [0.3.0] - 2026-11-27 — Milestone 2 Functional App & Website Blocking
### Added
- Implemented `Win32ForegroundWindowWatcher` (`SetWinEventHook`), `AppBlockingCoordinator`, `WebsiteBlockingCoordinator`, and DNS cache flushing.

## [0.2.0] - 2026-11-27 — Review Fixes, Dashboard Polish & Blocker Preparation
### Fixed & Improved
- Synchronous exit flush, atomic Pomodoro catch-up, twinkling starfield, orbital progress ring, mood-reactive Rega, and Blocker UI tab.

## [0.1.0] - 2026-11-27 — Milestone 1
### Added
- Created `.NET 10` WPF MVVM solution (`Regain.Core`, `Regain.Data`, `Regain.Desktop`, `Regain.Tests`) with `FocusTimerEngine` and SQLite persistence.
