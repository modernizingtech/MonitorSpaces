namespace MonitorSpaces.Core;

public enum ProductLicenseState
{
    Development,
    FullTrial,
    Purchased,
    ExpiredTrial,
}

public sealed record ProductLicenseSnapshot(
    ProductLicenseState State,
    DateTimeOffset? ExpirationUtc,
    int DaysRemaining,
    bool HasFullFeatureAccess,
    bool IsStoreManaged);

/// <summary>
/// Converts Store entitlement facts into product states. The Microsoft Store is
/// the authority in packaged builds; this policy does not create a parallel
/// portable license or persist entitlement secrets.
/// </summary>
public static class ProductLicensePolicy
{
    public const int FullTrialDays = 15;

    public static ProductLicenseSnapshot FromStoreLicense(
        bool isActive,
        bool isTrial,
        DateTimeOffset expirationUtc,
        DateTimeOffset nowUtc)
    {
        if (isActive && !isTrial)
        {
            return new(ProductLicenseState.Purchased, null, 0, true, true);
        }

        if (isTrial && isActive && expirationUtc > nowUtc)
        {
            return new(
                ProductLicenseState.FullTrial,
                expirationUtc,
                DaysUntil(expirationUtc, nowUtc),
                true,
                true);
        }

        return new(ProductLicenseState.ExpiredTrial, expirationUtc, 0, false, true);
    }

    public static ProductLicenseSnapshot ForDevelopmentBuild(
        DateTimeOffset trialStartedUtc,
        DateTimeOffset nowUtc,
        bool simulatePurchased)
    {
        if (simulatePurchased)
        {
            return new(ProductLicenseState.Purchased, null, 0, true, false);
        }

        var start = trialStartedUtc == default ? nowUtc : trialStartedUtc;
        var expiration = start.AddDays(FullTrialDays);
        if (expiration > nowUtc)
        {
            return new(
                ProductLicenseState.FullTrial,
                expiration,
                DaysUntil(expiration, nowUtc),
                true,
                false);
        }

        // Development/portable builds display the commercial state but do not
        // enforce it. Partner Center remains the only production entitlement.
        return new(ProductLicenseState.ExpiredTrial, expiration, 0, true, false);
    }

    private static int DaysUntil(DateTimeOffset expirationUtc, DateTimeOffset nowUtc) =>
        Math.Max(1, unchecked((int)Math.Ceiling((expirationUtc - nowUtc).TotalDays)));
}
