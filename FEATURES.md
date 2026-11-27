# Feature Verification & Windows Mapping (`FEATURES.md`)

## 1. Status Legend

- **Implemented:** Built, wired, and verified in the current app.
- **Prepared (Non-Destructive / Architecture Ready):** Models, SQLite storage, policy evaluator, safety guards, Win32 detection/hosts driver, and UI configuration/preview exist; automatic background enforcement is scheduled for the next enforcement step.
- **Planned:** Future milestone item.

## 2. Feature Matrix

| Feature | Windows Implementation | Status | Security / Permission Notes |
| --- | --- | --- | --- |
| **Focus Timer (Countdown / Pomodoro / Stopwatch)** | `FocusTimerEngine` (UTC wall-clock + atomic catch-up) | **Implemented** | Accurate when minimized or hidden to tray; flushes snapshot synchronously on exit. |
| **Pause, Resume & Break Management** | Pause/Resume, Take a Break, End Break & Resume | **Implemented** | Separates focused seconds from break seconds in history. |
| **Strict Focus Lock** | Pre-start or mid-session lock (`EnableStrictLock`) | **Implemented** | Disables Reset & Finish Early until timer finishes. |
| **Starry-Night Dashboard & Rega Mascot** | Twinkling `StarfieldCanvas`, scaled `CircularProgressRing`, mood-reactive Rega SVG/XAML, smooth tab animations | **Implemented** | Responsive layout from `820x640` upward. |
| **Activities, Schedules, History & Settings** | SQLite (`regain.db`) with live schedule status updates | **Implemented** | Automatic schema migration preserves existing user data. |
| **Foreground App Detection** | `Win32ForegroundAppDetector` (`GetForegroundWindow` + `GetWindowThreadProcessId`) | **Implemented (Read-Only)** | Handles elevated processes gracefully when `MainModule` is restricted by Windows UIPI. |
| **Application Blocking Rules & Shield Screen** | `BlockedAppRule`, `SystemProcessSafetyGuard`, `BlockingPolicyEvaluator`, `BlockingOverlayWindow` (with Emergency Exit) | **Prepared (Enforcement Next)** | Never terminates or adds system-critical processes (`csrss`, `svchost`, `lsass`, `explorer`, etc.). Background auto-interception loop is next. |
| **Website Blacklist & Categories** | `BlockedWebsiteRule`, `WebsiteCategory`, `HostsBlockFormatter`, `HostsWebsiteBlockerService` | **Prepared (Consent & Admin Gated)** | **Never modifies `hosts` without explicit user consent.** Requires Administrator UAC elevation to write `%SystemRoot%\System32\drivers\etc\hosts`; creates backup and strips only Regain-managed blocks on restore. |
| **App Usage Time Tracking** | Foreground polling aggregator | **Planned (M2)** | Will log per-app foreground durations locally in SQLite. |
| **Focus Sounds & Weekly Charts** | Audio mixer + analytics charts | **Planned (M3)** | — |
| **Live Community Rooms** | Local room selector currently | **Partial (Local Mode)** | Cloud sync planned for M4. |
