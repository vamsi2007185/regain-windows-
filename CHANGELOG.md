# Changelog

## [0.1.0] - 2026-11-27 — Milestone 1
### Added
- Created `.NET 10` multi-project WPF MVVM solution (`Regain.Core`, `Regain.Data`, `Regain.Desktop`, `Regain.Tests`).
- Implemented wall-clock-accurate `FocusTimerEngine` supporting Countdown, Pomodoro, and Stopwatch modes, Pause/Resume, Break countdown & early return, Strict Lock enforcement, and crash/restart snapshot recovery.
- Implemented SQLite persistence (`Microsoft.Data.Sqlite`) for Activities, Focus Sessions, Study Schedules, User Settings, and Active Timer Snapshots.
- Built dark starry-night WPF dashboard featuring circular progress ring, activity dropdown + custom add, active schedule summary, Rega companion card, top room/streak header, bottom navigation, and full History/Schedules/Settings tabs.
- Added Windows System Tray `NotifyIcon`, minimize-to-tray option, and completion sound + balloon notifications.
- Added 9 xUnit tests verifying timer engine state transitions, wall-clock accuracy, strict lock, and SQLite persistence.
