# Project Plan — Regain for Windows

## Architecture Overview

`regain-windows` maintains a four-project **.NET 10 (`net10.0-windows`)** MVVM solution:

1. **`Regain.Core` (Pure C# Domain, Timer & Blocking Coordinators)**
   - `FocusTimerEngine`: wall-clock UTC timer state machine with strict-lock enforcement against Pause/Break/Reset/Early-Stop bypasses and atomic snapshot recovery.
   - `AppBlockingCoordinator`: deterministic foreground policy evaluator, duplicate-overlay guard & reactivation, and Allow Once cooldown / process-close tracker.
   - `WebsiteBlockingCoordinator`: reconciles active website rules against `IWebsiteBlockerDriver` on timer transitions, schedules, and restart recovery.
   - `SystemProcessSafetyGuard` & `HostsBlockFormatter`: protects OS/security/accessibility tools and safely scopes hosts entries.
2. **`Regain.Data` (SQLite Persistence)**
   - `SqliteDatabase`, `SqliteRepositories`, and `SqliteBlockingRepositories` for activities, sessions, schedules, settings, snapshots, blocked apps, and blocked websites.
3. **`Regain.Desktop` (WPF MVVM Presentation & Win32 Services)**
   - `MainViewModel`: orchestrates 1Hz-throttled UI refreshes, event-driven foreground monitoring (`Win32ForegroundWindowWatcher`), `BlockingOverlayWindow` lifecycle, `WpfConfirmationService`, UAC elevated restart (`TryLaunchElevatedRestart`), and website reconciliation.
   - `StarfieldCanvas`: pauses twinkle rendering automatically when minimized or hidden to tray.
   - `Win32ForegroundAppDetector`, `Win32ProcessPresenceChecker`, `HostsWebsiteBlockerService`, and `WindowsTrayNotificationService`.
4. **`Regain.Tests` (Automated & Windows Implementation Tests)**
   - xUnit suite (`net10.0-windows`) verifying timer engine, SQLite repositories, app/website blocking coordinators, real `HostsWebsiteBlockerService` file backup/restoration/error handling, `Win32ProcessPresenceChecker`, and STA `BlockingOverlayWindow`.

## Milestone Roadmap

- **Milestone 1 (Completed — v0.1.0):** Core timer engine, SQLite persistence, starry-night dashboard, Rega mascot, tray support.
- **Milestone 1.5 (Completed — v0.2.0):** Bug fixes, dashboard visual polish, blocking architecture & safety guards.
- **Milestone 2 (Completed — v0.3.0):** Event-driven Win32 foreground blocking, shield overlay, Allow Once cooldown & close detection, consent/admin-gated hosts blocking & DNS flush.
- **Milestone 2.5 Reliability & Hardening (Completed — v0.4.0 – v0.4.2):** Strict Lock Pause/Break bypass fixes, early-exit confirmation, UAC elevated restart preserving consent/snapshot, minimized starfield/UI idle optimizations, unconditional cleanup on consent revocation, explicit `HostsInspectionResult` distinguishing `Clean` vs `ReadFailed`, staged temp-file flush/replace with recovery copy, post-restoration verification, and comprehensive fault-injection Windows tests.
- **Milestone 3 (Next):** Per-app foreground usage analytics (`AppUsage` SQLite table), built-in focus sounds mixer, weekly analytics charts, and notification batching.
- **Milestone 4 (Future):** Optional cloud sync / live peer focus rooms.
