# Project Plan — Regain for Windows

## Architecture Overview

`regain-windows` preserves a clean four-project **.NET 10 (`net10.0-windows`)** MVVM architecture:

1. **`Regain.Core` (Pure C# Domain, Timer & Blocking Policy)**
   - `FocusTimerEngine`: thread-safe wall-clock timer state machine with multi-step Pomodoro catch-up and snapshot export/restore.
   - `MascotGuidanceService`: maps timer phase, lock state, and daily focus minutes to **Rega** companion guidance.
   - `Blocking`: `BlockedAppRule`, `BlockedWebsiteRule`, `SystemProcessSafetyGuard`, `BlockingPolicyEvaluator`, `HostsBlockFormatter`, and contracts (`IForegroundAppDetector`, `IWebsiteBlockerDriver`, `IBlockedAppRepository`, `IBlockedWebsiteRepository`).
2. **`Regain.Data` (SQLite Persistence)**
   - `SqliteDatabase`: idempotent schema setup/upgrade for `Activities`, `FocusSessions`, `StudySchedules`, `UserSettings`, `ActiveTimerSnapshot`, `BlockedApps`, and `BlockedWebsites`.
   - `SqliteRepositories` & `SqliteBlockingRepositories`: full CRUD + safety guard validation.
3. **`Regain.Desktop` (WPF MVVM Presentation & Windows Integration)**
   - `MainViewModel`: coordinates 5 views (`Focus`, `Blocker`, `Schedules`, `History`, `Settings`), background ticks, synchronous exit snapshot flush, and blocker policy previews.
   - `StarfieldCanvas` & `CircularProgressRing`: custom WPF `DrawingContext` controls.
   - `Win32ForegroundAppDetector`, `HostsWebsiteBlockerService`, `WindowsTrayNotificationService`, and `BlockingOverlayWindow`.
4. **`Regain.Tests` (Automated Verification)**
   - xUnit tests covering timer accuracy, Pomodoro catch-up, strict lock, safety guard, policy evaluation, hosts formatting/restoration, and SQLite repositories.

## Milestone Roadmap

- **Milestone 1 (Completed):** Core timer engine, SQLite persistence, starry-night dashboard, Rega mascot, schedules, history, settings, and tray support.
- **Milestone 1.5 / Milestone 2 Preparation (Current):**
  - Bug fixes & regression tests from Milestone 1 code review.
  - Visual polish: prominent responsive ring, twinkling starfield + constellations, mood-reactive Rega eyes/aura, smooth tab animations, and active bottom navigation indicators.
  - Application Blocking architecture + live foreground detector + safety guard + blocking screen with emergency exit.
  - Website Blocking architecture + categories + explicit consent & UAC handling + clean hosts restoration.
- **Milestone 2 Enforcement (Next):**
  - Wire background `BlockingPolicyEvaluator` loop to automatically display `BlockingOverlayWindow` (with cooldown/emergency-exit tracking) when a blocked app takes foreground focus, and optionally sync hosts blocking during active focus/schedules when consented & elevated.
  - Per-app foreground screen-time analytics (`AppUsage` table).
- **Milestone 3:** Ambient focus audio mixer, weekly charts, and notification batching.
- **Milestone 4:** Optional cloud sync / live peer focus rooms.
