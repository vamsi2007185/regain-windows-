# Changelog

## [0.2.0] - 2026-11-27 — Review Fixes, Dashboard Polish & Blocker Preparation
### Fixed
- Fixed asynchronous `OnExit` snapshot flush race by flushing active timer snapshots synchronously on `MainWindow.Closing` and `App.OnExit`.
- Fixed Pomodoro snapshot restore catch-up when both focus and break durations have already elapsed while the app was closed.
- Fixed `IsStrictLockChecked` checkbox mid-session synchronization so checking Strict Lock while running immediately locks `FocusTimerEngine`.
- Added periodic 30-second schedule banner refresh in background ticks and visual Enabled/Auto-Lock badges on schedule items.

### Improved
- Upgraded `StarfieldCanvas` with subtle twinkling stars, dual celestial radial glows, and constellation lines.
- Upgraded `CircularProgressRing` with orbital dial ticks, `Viewbox` responsive scaling, and live focused/break sub-status readout.
- Added mood-reactive Rega mascot eyes/aura states, smooth tab entrance transitions, and active-tab bottom navigation indicators.

### Added (Prepared Modules)
- **Application Blocking Module:** `BlockedAppRule`, `SystemProcessSafetyGuard`, `BlockingPolicyEvaluator`, `Win32ForegroundAppDetector`, `SqliteBlockedAppRepository`, `BlockingOverlayWindow` (with Emergency Exit), and Blocker UI tab.
- **Website Blocking Module:** `BlockedWebsiteRule`, `WebsiteCategory`, `HostsBlockFormatter`, `HostsWebsiteBlockerService` (requiring explicit user consent + Administrator elevation + clean hosts backup/restore), and `SqliteBlockedWebsiteRepository`.
- Added 13 new unit test assertions (`BlockingAndRegressionTests`) covering Pomodoro catch-up, mid-session lock, system-process safety guard, policy evaluation, hosts formatting/restoration, and SQLite blocking repositories.

## [0.1.0] - 2026-11-27 — Milestone 1
### Added
- Created `.NET 10` multi-project WPF MVVM solution (`Regain.Core`, `Regain.Data`, `Regain.Desktop`, `Regain.Tests`).
- Implemented wall-clock `FocusTimerEngine`, SQLite persistence, dark starry-night dashboard, Rega mascot, tray alerts, and 9 xUnit tests.
