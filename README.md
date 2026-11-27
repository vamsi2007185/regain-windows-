# Regain for Windows (`regain-windows`)

A native Windows desktop productivity, focus timer, and digital wellbeing application built with **C#**, **.NET 10**, **WPF (MVVM)**, and **SQLite**, inspired by the Android app **Regain** (EpowerX Labs).

## Current Status — Version 0.3.0 (Milestone 2 Functional Blocking)

### Core Focus & Dashboard
- **Starry-Night WPF Dashboard:** Twinkling `StarfieldCanvas`, responsive `CircularProgressRing`, mood-reactive **Rega** companion, smooth tab transitions, and active bottom navigation across `Focus`, `Blocker`, `Schedules`, `History`, and `Settings`.
- **Wall-Clock Resilient Timer Engine (`Regain.Core`):** Countdown, Pomodoro (atomic focus -> break catch-up), Stopwatch, Pause/Resume, Break countdown & early return, Strict Lock (pre-start or mid-session), and synchronous snapshot persistence on exit.
- **SQLite Persistence (`Regain.Data`):** Activities, Focus Sessions, Study Schedules, User Settings, Active Timer Snapshots, Blocked Apps, and Blocked Websites stored at `%LocalAppData%\RegainWindows\regain.db`.

### Functional Application Blocking
- **Event-Driven Foreground Monitoring:** `Win32ForegroundWindowWatcher` (`SetWinEventHook`) continuously monitors foreground window switches regardless of the active tab or minimized/tray state, paired with a lightweight 1s cooldown/process-exit check.
- **Non-Destructive Enforcement:** Displays `BlockingOverlayWindow` (Regain Shield) showing the blocked app, remaining focus time, **Return to Focus**, and **Emergency Exit (Allow Once • 5m)**.
- **Allow Once Lifecycle:** Allows the chosen app temporarily for 5 minutes OR until the allowed process exits, then resumes enforcement automatically. Prevents duplicate overlay windows.
- **Safety Guarantees:** `SystemProcessSafetyGuard` protects Windows system-critical, security (`msmpeng`, `smartscreen`, `securityhealthservice`), and accessibility (`narrator`, `magnify`, `osk`, `tabtip`) processes, and never aggressively terminates processes.

### Functional Website Blocking
- **Focus & Scheduled Hosts Enforcement:** `WebsiteBlockingCoordinator` reconciles active website rules with `HostsWebsiteBlockerService` across focus sessions, pauses, breaks, completions, schedules, and restart recovery.
- **Safety & Consent Guards:** Requires explicit user consent (`WebsiteBlockingConsentGranted`) and Administrator privileges before touching `%SystemRoot%\System32\drivers\etc\hosts`.
- **Clean Restoration & DNS Flush:** Creates a baseline backup (`%LocalAppData%\RegainWindows\backups\hosts.pre-regain.bak`), modifies only `# BEGIN REGAIN MANAGED BLOCKS ... # END REGAIN MANAGED BLOCKS` (preserving unrelated entries), and runs `ipconfig /flushdns` after successful updates.

## Prerequisites & Running

- **.NET 10 SDK** (`10.0.404` or newer, Windows x64)
- *(Optional for local hosts-file website blocking)* Run elevated as Administrator after enabling explicit consent in the Blocker tab.

```powershell
dotnet build Regain.slnx --configuration Release
dotnet test Regain.slnx --configuration Release
dotnet run --project src/Regain.Desktop/Regain.Desktop.csproj --configuration Release
```
