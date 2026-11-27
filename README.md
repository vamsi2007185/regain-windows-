# Regain for Windows (`regain-windows`)

A native Windows desktop productivity, focus timer, and digital wellbeing application built with **C#**, **.NET 10**, **WPF (MVVM)**, and **SQLite**, inspired by the Android app **Regain** (EpowerX Labs).

## Current Status — Version 0.4.2 (Atomic Hosts Writes, Read-Error Safety & Post-Restore Verification)

### Core Focus & Dashboard
- **Starry-Night WPF Dashboard:** Twinkling `StarfieldCanvas` (automatically pauses animation when minimized/hidden), responsive `CircularProgressRing`, mood-reactive **Rega** companion, smooth tab transitions, and active bottom navigation across `Focus`, `Blocker`, `Schedules`, `History`, and `Settings`.
- **Wall-Clock Resilient Timer Engine (`Regain.Core`):** Countdown, Pomodoro (atomic focus -> break catch-up), Stopwatch, Pause/Resume, Break countdown & early return, early-finish confirmation (`WpfConfirmationService`), and synchronous snapshot persistence on exit.
- **Hardened Strict Lock:** Prevents Pause, manual Break, Reset, and Finish Early bypasses inside Regain until the active timer finishes, without disabling Windows Task Manager, Security, or Accessibility tools.
- **SQLite Persistence (`Regain.Data`):** Activities, Focus Sessions, Study Schedules, User Settings, Active Timer Snapshots, Blocked Apps, and Blocked Websites stored at `%LocalAppData%\RegainWindows\regain.db`.

### Application & Website Blocking
- **Event-Driven Foreground Monitoring:** `Win32ForegroundWindowWatcher` (`SetWinEventHook`) continuously monitors foreground window switches even when minimized or hidden in the system tray, reactivating an existing `BlockingOverlayWindow` without creating duplicate overlays.
- **Emergency Exit & Allow Once:** Grants a 5-minute temporary pass or re-arms immediately when the allowed process closes (`Win32ProcessPresenceChecker`).
- **Protected Processes:** `SystemProcessSafetyGuard` protects OS-critical processes, security tools (`msmpeng`, `smartscreen`, `securityhealthservice`), and accessibility tools (`narrator`, `magnify`, `osk`, `tabtip`, `atbroker`, `voiceaccess`).
- **Safe Website Blocking & UAC Restart:** Requires explicit user consent (`WebsiteBlockingConsentGranted`) and Administrator privileges before writing `%SystemRoot%\System32\drivers\etc\hosts`, includes a one-click **Restart as Admin (UAC)** action that preserves timer/consent state, creates a baseline backup (`hosts.pre-regain.bak`), restores only Regain-managed entries, and runs `ipconfig /flushdns`.

## Prerequisites & Running

- **.NET 10 SDK** (`10.0.404` or newer, Windows x64)
- *(Optional for local hosts-file website blocking)* Enable explicit consent in the Blocker tab and use **Restart as Admin (UAC)**.

```powershell
dotnet build Regain.slnx --configuration Release
dotnet test Regain.slnx --configuration Release
dotnet run --project src/Regain.Desktop/Regain.Desktop.csproj --configuration Release
```
