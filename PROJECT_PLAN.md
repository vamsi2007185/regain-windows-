# Project Plan — Regain for Windows

## Architecture Overview

`regain-windows` follows a clean layered MVVM architecture on **.NET 10 (`net10.0-windows`)**:

1. **`Regain.Core` (Pure C# Domain & Engine)**
   - Zero UI or database dependencies.
   - `FocusTimerEngine`: thread-safe wall-clock timer state machine (`Idle`, `Focusing`, `PausedFocus`, `OnBreak`, `PausedBreak`, `Completed`) with UTC deadline tracking (`ITimeProvider`) and snapshot export/restore.
   - `MascotGuidanceService`: maps timer phase, lock status, activity, and daily progress to **Rega** companion states.
2. **`Regain.Data` (SQLite Persistence)**
   - `SqliteDatabase`: initializes `%LocalAppData%\RegainWindows\regain.db` with `Activities`, `FocusSessions`, `StudySchedules`, `UserSettings`, and `ActiveTimerSnapshot`.
   - Implements `IActivityRepository`, `ISessionRepository`, `IScheduleRepository`, `ISettingsRepository`, and `ISnapshotRepository`.
3. **`Regain.Desktop` (WPF MVVM Presentation & Windows Integration)**
   - `MainViewModel`: coordinates navigation, timer commands, background `System.Timers.Timer` ticks (minimized-safe), snapshot checkpointing, schedule evaluation, and settings.
   - `CircularProgressRing` & `StarfieldCanvas`: custom WPF `DrawingContext` controls.
   - `WindowsTrayNotificationService`: Windows `NotifyIcon` tray integration and completion alerts.
4. **`Regain.Tests` (Automated Verification)**
   - xUnit test suite covering wall-clock timer behavior, breaks, Strict Lock enforcement, Pomodoro transitions, snapshot recovery, and SQLite CRUD/aggregation.

## Milestone Roadmap

- **Milestone 1 (Completed):**
  - Static check of supplied APK + public Regain feature verification.
  - `.NET 10` WPF MVVM + SQLite solution setup.
  - Dashboard UI with starry-night sky, circular progress ring, Rega mascot, activity dropdown, schedule display, community room indicator, and bottom navigation.
  - Functional Countdown / Pomodoro / Stopwatch timer, Pause/Resume, Break management, Strict Lock, History & Stats, Persistent Settings, and Minimize/Tray resilience.
- **Milestone 2 (Application & Website Blocking on Windows):**
  - Windows foreground process monitor (`User32` / `Process`) to enforce distraction app blocking during active focus/schedules.
  - App usage time tracking (per-process foreground time analytics equivalent to Android `PACKAGE_USAGE_STATS`).
  - Website blocking engine (hosts-file / local DNS or browser policy integration, with clear UAC elevation handling).
- **Milestone 3 (Focus Audio, Notifications & Advanced Analytics):**
  - Built-in ambient focus audio player (Lo-Fi, Rain, White Noise, Binaural).
  - Weekly/monthly charts, subject breakdown, and scheduled notification batching (Windows Focus Assist integration).
- **Milestone 4 (Optional Cloud Sync / Multiplayer Focus Rooms):**
  - Optional backend API or Firebase/SignalR room sync for real-time peer study rooms and leaderboards.
