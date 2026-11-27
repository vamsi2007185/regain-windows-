# Changelog

## [0.4.2] - 2026-11-27 — Hardened Hosts Inspection, Staged Writes & Post-Restore Verification
### Fixed
- **False Cleanup Success Fix:** Replaced ambiguous `bool HasManagedEntries()` inspection with `HostsInspectionResult` (`Missing`, `Clean`, `HasManagedEntries`, `ReadFailed`) across `IWebsiteBlockerDriver`, `HostsWebsiteBlockerService`, `WebsiteBlockingCoordinator`, and `MainViewModel` so locked or unreadable hosts files never masquerade as clean.
- **Staged Atomic File Replacement:** Updated `ApplyBlocklistAsync` and `RestoreNetworkSettingsAsync` to write and flush UTF-8 content to a unique temporary file in the same directory, save a pre-write recovery copy (`hosts.pre-write-recovery.bak`), atomically replace the target via `File.Replace`, recover missing hosts from recovery copy if interrupted, and always clean up `.tmp` files in `finally`.
- **Post-Restoration Verification:** After restoring `hosts`, `RestoreNetworkSettingsAsync` re-reads the file to confirm Regain markers are absent and all pre-existing unrelated hosts entries remain intact, failing loudly if verification fails.

### Added
- Added `FaultInjectingHostsFileOperations` and automated tests covering hosts read locks, temp-write failures, atomic replace failures, interrupted write recovery, post-restore verification failures (lingering markers, dropped unrelated lines, post-write read failure), and temp-file cleanup.

## [0.4.1] - 2026-11-27 — Consent Revocation Cleanup & Hosts Recovery Fixes
### Fixed
- **Critical Consent Revocation Fix:** `WebsiteBlockingCoordinator` and `HostsWebsiteBlockerService.RestoreNetworkSettingsAsync` now allow removing existing `# BEGIN/END REGAIN MANAGED BLOCKS` entries unconditionally when website-blocking consent is revoked, while still blocking any future `ApplyBlocklistAsync` calls without explicit consent.
- **Loud Elevation Reporting:** If consent is revoked or a session/schedule expires while running without Administrator privileges and managed hosts entries remain, Regain refuses to claim cleanup succeeded, marks stale entries in the Blocker summary, and prompts the user to restart with UAC elevation.
- **Hosts Safety Guards:** Added an unclosed-marker safety check in `HostsBlockFormatter.StripManagedSection` so trailing user hosts entries are never deleted if `# END REGAIN MANAGED BLOCKS` is missing, skipped redundant file writes when content is unchanged, and reported failed DNS cache flushes explicitly.

### Added
- Added automated tests covering consent revocation with and without Admin privileges, restart recovery after expired sessions/schedules and revoked consent, repeated apply/restore idempotency, baseline backup preservation, and unclosed-marker safety.

## [0.4.0] - 2026-11-27 — Reliability, Strict Lock, UAC & Performance Hardening
### Fixed
- Hardened Strict Lock in `FocusTimerEngine` and `MainViewModel` so `Pause` and manual `Take a Break` cannot be used to bypass an active locked focus session.
- Fixed `BlockingOverlayWindow` resource loading (`DynamicResource`) so the overlay can instantiate standalone outside `App.xaml`.
- Fixed `AppBlockingCoordinator` + `MainViewModel` so switching back onto a blocked app while the shield is open reactivates the existing single overlay instead of letting it sit behind the target app or creating duplicates.
- Fixed `RefreshDisplayState` so switching timer modes/presets from `Completed` refreshes properly while active session ticks only rebind UI when formatted seconds or phase state changes.

### Added
- Added `WpfConfirmationService` (`IConfirmationService`) to guard against accidental early session termination when Strict Lock is off.
- Added **Restart as Admin (UAC)** (`HostsWebsiteBlockerService.TryLaunchElevatedRestart`) preserving active timer snapshot and website consent across UAC elevation, plus clear Admin/DoH guidance in the Blocker tab.
- Added `WindowsImplementationTests` testing real `HostsWebsiteBlockerService` file backup/restoration/read-only/DNS-failure handling, live `Win32ProcessPresenceChecker` process lifecycle, `Win32ForegroundAppDetector`, and STA `BlockingOverlayWindow`.

### Improved
- Paused `StarfieldCanvas` twinkle timer whenever the window is minimized or hidden to tray and throttled idle `MainViewModel` ticks to minimize background CPU.

## [0.3.0] - 2026-11-27 — Milestone 2 Functional App & Website Blocking
### Added
- Implemented `Win32ForegroundWindowWatcher` (`SetWinEventHook`), `AppBlockingCoordinator`, `WebsiteBlockingCoordinator`, and DNS cache flushing.

## [0.2.0] - 2026-11-27 — Review Fixes, Dashboard Polish & Blocker Preparation
### Fixed & Improved
- Synchronous exit flush, atomic Pomodoro catch-up, twinkling starfield, orbital progress ring, mood-reactive Rega, and Blocker UI tab.

## [0.1.0] - 2026-11-27 — Milestone 1
### Added
- Created `.NET 10` WPF MVVM solution (`Regain.Core`, `Regain.Data`, `Regain.Desktop`, `Regain.Tests`) with `FocusTimerEngine` and SQLite persistence.
