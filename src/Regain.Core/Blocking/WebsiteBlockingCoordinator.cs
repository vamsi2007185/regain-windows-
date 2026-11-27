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
            bool hasManagedInHosts = _driver.HasManagedEntries();
            string currentManagedSignature = hasManagedInHosts
                ? string.Join(",", _driver.GetManagedDomains().OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                : string.Empty;

            // Consent revoked or disabled: never apply blocks, and ALWAYS clean up any existing Regain-managed entries.
            if (!hasExplicitUserConsent)
            {
                if (hasManagedInHosts || !string.IsNullOrEmpty(_lastAppliedSignature))
                {
                    var restoreResult = await _driver.RestoreNetworkSettingsAsync(ct).ConfigureAwait(false);
                    bool stillHasManaged = _driver.HasManagedEntries();

                    if (restoreResult.Succeeded && !stillHasManaged)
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
                        ? "Website-blocking consent is disabled, but Administrator privileges are required to remove existing Regain-managed hosts entries. Click 'Restart as Admin (UAC)' to clean up."
                        : $"Failed to clean up Regain-managed hosts entries after consent was disabled: {restoreResult.Message}";
                    var errKey = "consent-restore-err:" + errMsg;
                    bool emitErr = _lastOutcomeSignature != errKey;
                    _lastOutcomeSignature = errKey;
                    return new WebsiteReconcileOutcome(emitErr, stillHasManaged, true, errMsg);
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
                if (hasManagedInHosts && string.Equals(desiredSignature, currentManagedSignature, StringComparison.OrdinalIgnoreCase))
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

                var errKey = "err:" + applyResult.Message;
                bool emitErr = _lastOutcomeSignature != errKey;
                _lastOutcomeSignature = errKey;
                return new WebsiteReconcileOutcome(emitErr, _driver.HasManagedEntries(), true, applyResult.Message);
            }

            // Desired domains == 0 -> restore if managed blocks remain in hosts.
            if (hasManagedInHosts || !string.IsNullOrEmpty(_lastAppliedSignature))
            {
                var restoreResult = await _driver.RestoreNetworkSettingsAsync(ct).ConfigureAwait(false);
                bool stillHasManaged = _driver.HasManagedEntries();
                if (restoreResult.Succeeded && !stillHasManaged)
                {
                    _lastAppliedSignature = string.Empty;
                    _lastOutcomeSignature = "restored";
                    return new WebsiteReconcileOutcome(true, false, false, restoreResult.Message);
                }

                var errMsg = restoreResult.RequiresElevation
                    ? "Stale Regain-managed entries remain in hosts, and Administrator privileges are required to remove them. Click 'Restart as Admin (UAC)' to restore clean hosts."
                    : restoreResult.Message;
                var rErrKey = "rerr:" + errMsg;
                bool emitRErr = _lastOutcomeSignature != rErrKey;
                _lastOutcomeSignature = rErrKey;
                return new WebsiteReconcileOutcome(emitRErr, stillHasManaged, true, errMsg);
            }

            return new WebsiteReconcileOutcome(false, false, false, string.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }
}
