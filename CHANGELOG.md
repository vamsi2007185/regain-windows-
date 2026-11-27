# Changelog

## [0.3.0] - 2026-11-27 — Milestone 2 Functional App & Website Blocking
### Added
- Implemented continuous event-driven foreground monitoring via `Win32ForegroundWindowWatcher` (`SetWinEventHook`) and `Win32ProcessPresenceChecker`.
- Implemented `AppBlockingCoordinator` with automatic overlay activation during focus sessions and active schedules, duplicate-overlay guard, live remaining-time updates, and **Emergency Exit (Allow Once)** 5-minute cooldown + automatic re-arming when the allowed app closes.
- Expanded `SystemProcessSafetyGuard` to explicitly protect Windows security and accessibility tools (`narrator`, `magnify`, `osk`, `tabtip`, `atbroker`, `msmpeng`, `smartscreen`, `securityhealthservice`, etc.).
- Implemented `WebsiteBlockingCoordinator` for automatic focus & scheduled website blocking, restart-recovery cleanup, pause/resume reconciliation, and automatic restoration on completion/exit.
- Added safe DNS cache flushing (`ipconfig /flushdns`) and resilient error handling to `HostsWebsiteBlockerService`.
- Added 8 comprehensive automated tests in `EnforcementCoordinatorTests` (total 30 tests across the solution).

## [0.2.0] - 2026-11-27 — Review Fixes, Dashboard Polish & Blocker Preparation
### Fixed
- Synchronous exit snapshot flush, atomic Pomodoro catch-up, mid-session Strict Lock sync, and periodic schedule summary refresh.

### Improved
- Twinkling starfield, orbital progress ring, mood-reactive Rega mascot, tab transitions, and Blocker UI tab.

## [0.1.0] - 2026-11-27 — Milestone 1
### Added
- Created `.NET 10` WPF MVVM solution (`Regain.Core`, `Regain.Data`, `Regain.Desktop`, `Regain.Tests`) with wall-clock `FocusTimerEngine` and SQLite persistence.
