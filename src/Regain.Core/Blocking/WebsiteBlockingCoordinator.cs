namespace Regain.Core.Blocking;

public sealed record WebsiteReconcileOutcome(
    bool Changed,
    bool IsBlockedActive,
    bool HasWarning,
    string StatusMessage);

public sealed class WebsiteBlockingCoordinator(IWebsiteBlockerDriver driver)
{
    private readonly IWebsiteBlockerDriver _driver = driver ?? throw new ArgumentNullException(nameof(driver));
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _lastAppliedSignature = string.Empty;
    private string _lastOutcomeSignature = string.Empty;

    public async Task<WebsiteReconcileOutcome> ReconcileAsync(
        ActiveBlockingDecision decision,
        bool hasExplicitUserConsent,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var desiredDomains = decision.BlockedWebsites
                .Select(w => HostsBlockFormatter.NormalizeDomain(w.Domain))
                .Where(d => !string.IsNullOrWhiteSpace(d) && d.Contains('.'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var desiredSignature = string.Join(",", desiredDomains);
            var inspection = _driver.InspectHosts();
            bool hasManagedInHosts = inspection.HasManagedEntries;
            bool readFailed = inspection.IsReadFailed;
            string currentManagedSignature = hasManagedInHosts
                ? string.Join(",", inspection.ManagedDomains.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                : string.Empty;

            // Consent revoked or disabled: never apply blocks, and ALWAYS attempt cleanup if managed entries exist or inspection failed.
            if (!hasExplicitUserConsent)
            {
                if (hasManagedInHosts || readFailed || !string.IsNullOrEmpty(_lastAppliedSignature))
                {
                    var restoreResult = await _driver.RestoreNetworkSettingsAsync(ct).ConfigureAwait(false);
                    var postInspection = _driver.InspectHosts();

                    if (restoreResult.Succeeded && !postInspection.HasManagedEntries && !postInspection.IsReadFailed)
                    {
                        _lastAppliedSignature = string.Empty;
                        _lastOutcomeSignature = "consent-revoked-restored";
                        return new WebsiteReconcileOutcome(
                            Changed: true,
                            IsBlockedActive: false,
                            HasWarning: false,
                            StatusMessage: $"Website-blocking consent disabled: {restoreResult.Message}");
                    }

                    var errMsg = restoreResult.RequiresElevation
                        ? "Website-blocking consent is disabled, but Administrator privileges are required to clean up Regain-managed hosts entries. Click 'Restart as Admin (UAC)' to clean up."
                        : $"Failed to clean up Regain-managed hosts entries after consent was disabled: {restoreResult.Message}";
                    var errKey = "consent-restore-err:" + errMsg;
                    bool emitErr = _lastOutcomeSignature != errKey;
                    _lastOutcomeSignature = errKey;
                    return new WebsiteReconcileOutcome(emitErr, postInspection.HasManagedEntries || postInspection.IsReadFailed, true, errMsg);
                }

                if (desiredDomains.Count > 0)
                {
                    var warnKey = "noconsent:" + desiredSignature;
                    bool emit = _lastOutcomeSignature != warnKey;
                    _lastOutcomeSignature = warnKey;
                    return new WebsiteReconcileOutcome(
                        emit,
                        false,
                        true,
                        "Website blocking rules matched, but explicit hosts-file user consent is not enabled.");
                }

                return new WebsiteReconcileOutcome(false, false, false, string.Empty);
            }

            // Explicit consent is granted and rules are active -> apply or keep in sync.
            if (desiredDomains.Count > 0)
            {
                if (!readFailed && hasManagedInHosts && string.Equals(desiredSignature, currentManagedSignature, StringComparison.OrdinalIgnoreCase))
                {
                    _lastAppliedSignature = desiredSignature;
                    return new WebsiteReconcileOutcome(false, true, false, $"Website blocking active ({desiredDomains.Count} domain(s)).");
                }

                var applyResult = await _driver.ApplyBlocklistAsync(desiredDomains, ct).ConfigureAwait(false);
                if (applyResult.Succeeded)
                {
                    _lastAppliedSignature = desiredSignature;
                    _lastOutcomeSignature = "applied:" + desiredSignature;
                    return new WebsiteReconcileOutcome(true, true, false, applyResult.Message);
                }

                var postInspection = _driver.InspectHosts();
                var errKey = "err:" + applyResult.Message;
                bool emitErr = _lastOutcomeSignature != errKey;
                _lastOutcomeSignature = errKey;
                return new WebsiteReconcileOutcome(emitErr, postInspection.HasManagedEntries || postInspection.IsReadFailed, true, applyResult.Message);
            }

            // Desired domains == 0 -> restore if managed blocks remain OR if hosts inspection failed (never assume clean!).
            if (hasManagedInHosts || readFailed || !string.IsNullOrEmpty(_lastAppliedSignature))
            {
                var restoreResult = await _driver.RestoreNetworkSettingsAsync(ct).ConfigureAwait(false);
                var postInspection = _driver.InspectHosts();
                if (restoreResult.Succeeded && !postInspection.HasManagedEntries && !postInspection.IsReadFailed)
                {
                    _lastAppliedSignature = string.Empty;
                    _lastOutcomeSignature = "restored";
                    return new WebsiteReconcileOutcome(true, false, false, restoreResult.Message);
                }

                var errMsg = restoreResult.RequiresElevation
                    ? "Regain could not clean up the hosts file because Administrator privileges are required. Click 'Restart as Admin (UAC)' to restore clean hosts."
                    : restoreResult.Message;
                var rErrKey = "rerr:" + errMsg;
                bool emitRErr = _lastOutcomeSignature != rErrKey;
                _lastOutcomeSignature = rErrKey;
                return new WebsiteReconcileOutcome(emitRErr, postInspection.HasManagedEntries || postInspection.IsReadFailed, true, errMsg);
            }

            return new WebsiteReconcileOutcome(false, false, false, string.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }
}
