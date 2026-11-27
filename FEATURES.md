# Feature Verification & Windows Mapping (`FEATURES.md`)

## 1. Note on Supplied APK Inspection

Static analysis was performed on the provided file (`regain-epowerx-labs.apk`, 23,090,177 bytes):
- **Actual Package:** `cm.aptoide.pt` (`versionCode=13005`, `versionName=10.0.3`, `AptoideApplication`)
- **Finding:** The supplied APK is an Aptoide downloader/wrapper stub rather than the genuine Regain binary from EpowerX Labs, and `vamsi2007185/regain-reverse-engineering-` was empty.
- **Resolution:** Regain's feature set below was cross-verified against official public product documentation for **Regain (EpowerX Labs)** rather than invented, and every Android-specific capability is mapped cleanly to its Windows desktop equivalent.

## 2. Feature Matrix & Windows Alternatives

| Feature | Regain (Android) | Windows Desktop Equivalent | Milestone Status | Limitations / Notes |
| --- | --- | --- | --- | --- |
| **Focus Timer (Countdown / Pomodoro / Stopwatch)** | Foreground Service + countdown notification | `FocusTimerEngine` using UTC wall-clock math + `System.Timers.Timer` | **Implemented (M1)** | Accurate even when minimized or hidden to tray; recovers active session from SQLite snapshot. |
| **Pause, Resume & Break Management** | Pause/Resume + Break countdown | Pause/Resume, Take a Break, End Break Early, auto-resume focus | **Implemented (M1)** | Break time is tracked separately from focus seconds in session history. |
| **Strict Focus Lock** | Accessibility / Device Admin lock preventing bypass | Locks Reset & Finish Early controls until timer completes | **Implemented (M1)** | In-app lock in M1; OS-level process blocking arrives in M2. |
| **Activity / Subject Tagging** | Tag sessions by subject (Physics, Math, etc.) | Seeded subjects + custom activity creation saved in SQLite | **Implemented (M1)** | Full CRUD expansion (delete/color picker) planned for M2. |
| **Custom Focus Schedules** | Automated time-window schedules | Create, toggle, delete, and apply schedules in SQLite | **Implemented (M1)** | Auto-triggering background launcher & blocker rules planned for M2. |
| **Focus History & Statistics** | Daily/weekly logs & streaks | Local SQLite session log, daily goal progress, streak counter | **Implemented (M1)** | Detailed weekly charts & per-app breakdown planned for M3. |
| **Rega Mascot Companion** | Interactive screen-time buddy ("Rega") | Reactive Rega vector mascot reacting to phase/lock/completion | **Implemented (M1)** | Static/reactive vector in M1; animated states in M3. |
| **Notifications & Tray** | Android push/foreground notifications | Windows System Tray `NotifyIcon` + balloon alerts + audio chime | **Implemented (M1)** | Works even when minimized to tray. |
| **Persistent User Settings** | DataStore / SharedPreferences | SQLite `UserSettings` table | **Implemented (M1)** | Survives restarts cleanly. |
| **Focus Community Indicator** | Multiplayer focus rooms & leaderboards | Top room selector (`Midnight Scholars Hall`, etc.) — **Local mode** | **Partial (M1)** | Live peer sync requires a backend server (planned M4). |
| **Application Blocking** | `AccessibilityService` + overlay (`SYSTEM_ALERT_WINDOW`) | Windows foreground window hook (`SetWinEventHook`) + blocker overlay / process suspension | **Planned (M2)** | Windows does not have Android Accessibility app-launch interception; requires polling/WinEventHook and optional elevation for admin apps. |
| **Screen Time / App Usage Tracking** | `PACKAGE_USAGE_STATS` | Win32 `GetForegroundWindow` + `GetWindowThreadProcessId` tracker | **Planned (M2)** | Tracks active window titles and executable usage locally. |
| **Website & Reels/Shorts Blocking** | Accessibility URL inspection / VPN service | Windows `hosts` file rules + local proxy / browser extension | **Planned (M2)** | Modifying `%SystemRoot%\System32\drivers\etc\hosts` requires Administrator privileges; Reels/Shorts URL filtering requires browser extension or local proxy. |
| **Focus Sounds (Lo-Fi / White Noise)** | Built-in ambient audio tracks | `MediaPlayer` / `NAudio` ambient mixer | **Planned (M3)** | Requires bundled royalty-free audio loops. |
