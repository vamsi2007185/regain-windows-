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

            if (desiredDomains.Count > 0)
            {
                if (hasManagedInHosts && string.Equals(desiredSignature, currentManagedSignature, StringComparison.OrdinalIgnoreCase))
                {
                    _lastAppliedSignature = desiredSignature;
                    return new WebsiteReconcileOutcome(false, true, false, $"Website blocking active ({desiredDomains.Count} domain(s)).");
                }

                if (!hasExplicitUserConsent)
                {
                    var warnKey = "noconsent:" + desiredSignature;
                    bool emit = _lastOutcomeSignature != warnKey;
                    _lastOutcomeSignature = warnKey;
                    return new WebsiteReconcileOutcome(
                        emit,
                        hasManagedInHosts,
                        true,
                        "Website blocking rules matched, but explicit hosts-file user consent is not enabled.");
                }

                var applyResult = await _driver.ApplyBlocklistAsync(desiredDomains, hasExplicitUserConsent: true, ct).ConfigureAwait(false);
                if (applyResult.Succeeded)
                {
                    _lastAppliedSignature = desiredSignature;
                    _lastOutcomeSignature = "applied:" + desiredSignature;
                    return new WebsiteReconcileOutcome(true, true, false, applyResult.Message);
                }

                var errKey = "err:" + applyResult.Message;
                bool emitErr = _lastOutcomeSignature != errKey;
                _lastOutcomeSignature = errKey;
                return new WebsiteReconcileOutcome(emitErr, hasManagedInHosts, true, applyResult.Message);
            }

            // Desired domains == 0 -> restore if managed blocks remain in hosts.
            if (hasManagedInHosts || !string.IsNullOrEmpty(_lastAppliedSignature))
            {
                if (!hasExplicitUserConsent)
                {
                    if (hasManagedInHosts)
                    {
                        const string key = "restore-noconsent";
                        bool emit = _lastOutcomeSignature != key;
                        _lastOutcomeSignature = key;
                        return new WebsiteReconcileOutcome(
                            emit,
                            true,
                            true,
                            "Regain-managed entries remain in hosts file, but hosts modification consent is unchecked.");
                    }

                    _lastAppliedSignature = string.Empty;
                    return new WebsiteReconcileOutcome(false, false, false, string.Empty);
                }

                var restoreResult = await _driver.RestoreNetworkSettingsAsync(hasExplicitUserConsent: true, ct).ConfigureAwait(false);
                if (restoreResult.Succeeded)
                {
                    _lastAppliedSignature = string.Empty;
                    _lastOutcomeSignature = "restored";
                    return new WebsiteReconcileOutcome(true, false, false, restoreResult.Message);
                }

                var rErrKey = "rerr:" + restoreResult.Message;
                bool emitRErr = _lastOutcomeSignature != rErrKey;
                _lastOutcomeSignature = rErrKey;
                return new WebsiteReconcileOutcome(emitRErr, hasManagedInHosts, true, restoreResult.Message);
            }

            return new WebsiteReconcileOutcome(false, false, false, string.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }
}
