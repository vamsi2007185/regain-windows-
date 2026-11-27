# Regain for Windows (`regain-windows`)

A native Windows desktop productivity, focus timer, and digital wellbeing application built with **C#**, **.NET 10**, **WPF (MVVM)**, and **SQLite**, inspired by the Android app **Regain** (EpowerX Labs).

## Current Status — Milestone 1 Complete

### Implemented in Milestone 1
- **Dark Starry-Night Dashboard:** Custom starfield background, glowing circular progress ring, bottom navigation (`Focus`, `Schedules`, `History & Stats`, `Settings`), and reactive **Rega** mascot companion.
- **Wall-Clock Resilient Focus Timer Engine (`Regain.Core`):**
  - Supports **Countdown**, **Pomodoro** (automatic focus -> break transition), and **Stopwatch** modes.
  - Uses UTC wall-clock deadline math (`ITimeProvider`) so elapsed and remaining time stay accurate even when minimized, hidden to the system tray, or restored after closing.
  - **Pause & Resume** preserving exact remaining duration.
  - **Take a Break & End Break Early** with automatic return to remaining focus time when the break ends.
  - **Strict Lock Mode** blocking `Reset` and `Finish & Save` early exit until completion.
- **Activity / Subject Tagging:** Seeded default subjects (`Deep Focus`, `Coding & Build`, `Mathematics`, `Physics`, `Reading & Notes`, `Exam Prep`) plus custom activity creation persisted in SQLite.
- **Study Schedules:** Create, toggle, delete, and apply scheduled study blocks with optional automatic Strict Lock.
- **Local SQLite Persistence (`Regain.Data`):** Stores activities, session history, daily streaks, schedules, persistent settings, and active-timer recovery snapshots at `%LocalAppData%\RegainWindows\regain.db`.
- **Windows System Tray & Completion Alerts:** Optional minimize-to-tray behavior and balloon + sound notifications when focus or break phases complete.

## Solution Structure

- `src/Regain.Core` — Domain models, `FocusTimerEngine`, `MascotGuidanceService`, repository/notification interfaces.
- `src/Regain.Data` — `SqliteDatabase` schema/seeding and `Microsoft.Data.Sqlite` repositories.
- `src/Regain.Desktop` — `.NET 10` WPF MVVM desktop app (`Views`, `ViewModels`, `Controls`, `Converters`, `Services`).
- `tests/Regain.Tests` — xUnit tests for `FocusTimerEngine` and `Regain.Data` SQLite repositories.

## Prerequisites & Running

- **.NET 10 SDK** (`10.0.404` or newer, Windows x64)

```powershell
dotnet build Regain.slnx --configuration Release
dotnet test Regain.slnx --configuration Release
dotnet run --project src/Regain.Desktop/Regain.Desktop.csproj --configuration Release
```
