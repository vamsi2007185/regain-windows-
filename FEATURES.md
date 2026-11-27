# Feature Verification & Windows Mapping (`FEATURES.md`)

## 1. Feature Matrix

| Feature | Windows Implementation | Status | Limitations / Security Notes |
| --- | --- | --- | --- |
| **Focus Timer (Countdown / Pomodoro / Stopwatch)** | `FocusTimerEngine` (UTC wall-clock + atomic catch-up) | **Implemented** | Accurate when minimized or hidden to tray; recovers active state on restart. |
| **Pause, Resume & Break Management** | Pause/Resume, Take a Break, End Break & Resume + `WpfConfirmationService` on early finish | **Implemented** | Prevents accidental early termination without blocking automated shutdown. |
| **Strict Focus Lock** | Pre-start or mid-session lock (`EnableStrictLock`) | **Implemented** | Blocks `Pause`, manual `Take a Break`, `Reset`, and `Finish & Save` early exit inside Regain. **Does not disable Task Manager, Windows Security, or Accessibility tools.** |
| **Starry-Night Dashboard & Rega Mascot** | Twinkling `StarfieldCanvas` (auto-pauses when minimized/hidden), scaled `CircularProgressRing`, mood-reactive Rega | **Implemented** | Responsive scaling from `820x640` upward. |
| **Automatic Application Blocking** | `Win32ForegroundWindowWatcher` (`SetWinEventHook`) + `AppBlockingCoordinator` + `BlockingOverlayWindow` | **Implemented** | Non-destructive overlay (never kills processes). Reactivates existing overlay instead of spawning duplicates. Protects OS, security, and accessibility processes. |
| **Emergency Exit & Allow Once** | `BlockingOverlayWindow` Emergency Exit -> 5m cooldown or until allowed app closes | **Implemented** | Automatically re-arms when the allowed process exits or cooldown expires. |
| **Automatic Website Blocking & UAC Restart** | `WebsiteBlockingCoordinator` + `HostsWebsiteBlockerService` + `ipconfig /flushdns` + **Restart as Admin (UAC)** | **Implemented (Consent & Admin Gated)** | Requires explicit user consent AND Administrator privileges to modify `hosts`. Browsers using DNS-over-HTTPS (DoH) may bypass `hosts`-level DNS blocking unless DoH is disabled or a proxy/extension is added. |
| **Safe Hosts Backup & Restoration** | Baseline backup + pre-write recovery copy + staged same-directory temp write/flush/replace + post-restore verification | **Implemented** | Distinguishes clean/empty hosts from `ReadFailed`; never claims cleanup succeeded when read/write/replace/verification fails; preserves unrelated entries and removes all temp files. |
| **App Usage Time Tracking** | Foreground polling duration aggregator | **Planned (M3)** | — |
| **Focus Sounds & Weekly Charts** | Audio mixer + analytics charts | **Planned (M3)** | — |
| **Live Community Rooms** | Local room selector | **Partial (Local Mode)** | Cloud peer sync planned for M4. |
