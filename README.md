# Regain for Windows (`regain-windows`)

A native Windows desktop productivity, focus timer, and digital wellbeing application built with **C#**, **.NET 10**, **WPF (MVVM)**, and **SQLite**, inspired by the Android app **Regain** (EpowerX Labs).

## Current Features

### Focus & Dashboard (Verified & Active)
- **Polished Starry-Night Dashboard:** Multi-layered twinkling `StarfieldCanvas` with subtle constellations, prominent `Viewbox`-scaled `CircularProgressRing` with orbital dial ticks, smooth tab transitions, active bottom navigation highlights, and mood-reactive **Rega** mascot companion.
- **Wall-Clock Resilient Focus Timer Engine (`Regain.Core`):**
  - Supports **Countdown**, **Pomodoro** (atomic focus -> break -> completion catch-up), and **Stopwatch** modes.
  - Uses UTC wall-clock deadline math (`ITimeProvider`) so elapsed and remaining time stay accurate even when minimized or hidden to the system tray.
  - **Pause & Resume**, **Take a Break**, **End Break & Resume**, and **Strict Lock** (enforceable at start or mid-session, locking `Reset` and `Finish & Save` until completion).
  - Synchronous active-timer snapshot flush on window closing/exit for reliable restart recovery.
- **Activities, Schedules, History & Persistent Settings (`Regain.Data`):**
  - SQLite storage at `%LocalAppData%\RegainWindows\regain.db` with seeded activities, study schedules, session logs, streak calculation, and persistent user preferences.
- **Windows Tray & Completion Alerts:** Optional minimize-to-tray behavior and balloon + audio notifications on completion.

### Application & Website Blocking Preparation (Milestone 2 Foundation)
- **Application Blocking Module:**
  - Live non-destructive foreground window detection (`Win32ForegroundAppDetector` via `GetForegroundWindow` / `GetWindowThreadProcessId`).
  - `SystemProcessSafetyGuard` blocks adding or targeting system-critical Windows processes (`csrss`, `svchost`, `lsass`, `explorer`, `regain`, etc.).
  - SQLite-persisted distracting app list (`BlockedApps`), focus-session & schedule policy evaluator (`BlockingPolicyEvaluator`), and previewable `BlockingOverlayWindow` with an **Emergency Exit (Allow Once)** button.
  - *Note:* Automatic background killing/suspending of running processes is intentionally not enabled yet until full enforcement UI/UX is finalized.
- **Website Blocking Module:**
  - SQLite-persisted custom domain blacklist (`BlockedWebsites`) with categories (`SocialMedia`, `ShortFormVideo`, `Entertainment`, `Gaming`, `News`, `AdultContent`, `Custom`).
  - Dry-run hosts-block preview (`HostsBlockFormatter`) and `HostsWebsiteBlockerService` enforcing **explicit user consent**, **Administrator UAC check**, backup creation (`%LocalAppData%\RegainWindows\backups\hosts.pre-regain.bak`), and clean restoration removing only Regain-managed entries.

## Prerequisites & Running

- **.NET 10 SDK** (`10.0.404` or newer, Windows x64)

```powershell
dotnet build Regain.slnx --configuration Release
dotnet test Regain.slnx --configuration Release
dotnet run --project src/Regain.Desktop/Regain.Desktop.csproj --configuration Release
```
