# Project Plan — Regain for Windows

## Architecture Overview

`regain-windows` maintains a four-project **.NET 10 (`net10.0-windows`)** MVVM solution:

1. **`Regain.Core` (Pure C# Domain, Timer & Blocking Coordinators)**
   - `FocusTimerEngine`: wall-clock UTC timer state machine with snapshot persistence/recovery.
   - `AppBlockingCoordinator`: deterministic foreground policy evaluator, duplicate-overlay guard, and Allow Once cooldown / process-close tracker.
   - `WebsiteBlockingCoordinator`: reconciles active website rules against `IWebsiteBlockerDriver` on timer transitions, schedules, and restart recovery.
   - `SystemProcessSafetyGuard` & `HostsBlockFormatter`: protects OS/security/accessibility tools and safely scopes hosts entries.
2. **`Regain.Data` (SQLite Persistence)**
   - `SqliteDatabase`, `SqliteRepositories`, and `SqliteBlockingRepositories` for activities, sessions, schedules, settings, snapshots, blocked apps, and blocked websites.
3. **`Regain.Desktop` (WPF MVVM Presentation & Win32 Services)**
   - `MainViewModel`: orchestrates background timer ticks, event-driven foreground monitoring (`Win32ForegroundWindowWatcher`), `BlockingOverlayWindow` lifecycle, and website reconciliation.
   - `Win32ForegroundAppDetector`, `Win32ProcessPresenceChecker`, `HostsWebsiteBlockerService`, and `WindowsTrayNotificationService`.
4. **`Regain.Tests` (Automated Verification)**
   - xUnit suite verifying timer engine, SQLite repositories, app blocking, emergency exit cooldowns, website blocking/restoration, and restart recovery.

## Milestone Roadmap

- **Milestone 1 (Completed — v0.1.0):** Core timer engine, SQLite persistence, starry-night dashboard, Rega mascot, tray support.
- **Milestone 1.5 (Completed — v0.2.0):** Bug fixes, dashboard visual polish, blocking architecture & safety guards.
- **Milestone 2 (Completed — v0.3.0):** Functional foreground application blocking (event-driven Win32 hook, shield overlay, Allow Once cooldown & close detection) and automatic consent/admin-gated website blocking with DNS flush & clean restoration.
- **Milestone 3 (Next):** Per-app foreground usage analytics (`AppUsage` SQLite table), built-in focus sounds mixer, weekly analytics charts, and notification batching.
- **Milestone 4 (Future):** Optional cloud sync / live peer focus rooms.
