# Feature Verification & Windows Mapping (`FEATURES.md`)

## 1. Feature Matrix

| Feature | Windows Implementation | Status | Limitations / Security Notes |
| --- | --- | --- | --- |
| **Focus Timer (Countdown / Pomodoro / Stopwatch)** | `FocusTimerEngine` (UTC wall-clock + atomic catch-up) | **Implemented** | Accurate when minimized or hidden to tray; recovers active state on restart. |
| **Pause, Resume & Break Management** | Pause/Resume, Take a Break, End Break & Resume | **Implemented** | Non-strict Pause/Break suspends focus-only blocking; Strict Lock Pause keeps blocking active. |
| **Strict Focus Lock** | Pre-start or mid-session lock (`EnableStrictLock`) | **Implemented** | Blocks Reset, Finish Early, and Pause-bypass of focus blocking until completion. |
| **Starry-Night Dashboard & Rega Mascot** | Twinkling `StarfieldCanvas`, scaled `CircularProgressRing`, mood-reactive Rega | **Implemented** | Responsive scaling from `820x640` upward. |
| **Automatic Application Blocking** | `Win32ForegroundWindowWatcher` (`SetWinEventHook`) + `AppBlockingCoordinator` + `BlockingOverlayWindow` | **Implemented** | Non-destructive overlay (never kills processes). System/security/accessibility apps are protected. Elevated apps cannot have `MainModule` read from a non-elevated Regain instance (process name still works). |
| **Emergency Exit & Allow Once** | `BlockingOverlayWindow` Emergency Exit -> 5m cooldown or until allowed app closes | **Implemented** | Automatically re-arms when the app exits or cooldown expires. |
| **Automatic Website Blocking** | `WebsiteBlockingCoordinator` + `HostsWebsiteBlockerService` + `ipconfig /flushdns` | **Implemented (Consent & Admin Gated)** | Requires explicit user consent AND Administrator privileges to modify `hosts`. Browsers using DNS-over-HTTPS (DoH) may bypass `hosts`-level DNS resolution unless DoH is disabled or a proxy/extension is added later. |
| **Safe Hosts Backup & Restoration** | Baseline backup + `# BEGIN/END REGAIN MANAGED BLOCKS` section | **Implemented** | Preserves all unrelated user hosts entries; automatically restores on session/schedule end or restart recovery when consent + admin are available. |
| **App Usage Time Tracking** | Foreground polling duration aggregator | **Planned (M3)** | — |
| **Focus Sounds & Weekly Charts** | Audio mixer + analytics charts | **Planned (M3)** | — |
| **Live Community Rooms** | Local room selector | **Partial (Local Mode)** | Cloud peer sync planned for M4. |
