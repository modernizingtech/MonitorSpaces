using MonitorSpaces.Core;
using Windows.Services.Store;

namespace MonitorSpaces.Settings;

internal static class StoreLicenseService
{
    public static async Task<ProductLicenseSnapshot> GetCurrentAsync(MonitorSpacesSettings settings)
    {
        if (!StartupRegistration.IsPackaged)
        {
            return ProductLicensePolicy.ForDevelopmentBuild(
                settings.TrialStartedUtc,
                DateTimeOffset.UtcNow,
                settings.IsPurchased);
        }

        try
        {
            var context = StoreContext.GetDefault();
            var license = await context.GetAppLicenseAsync();
            return ProductLicensePolicy.FromStoreLicense(
                license.IsActive,
                license.IsTrial,
                license.ExpirationDate,
                DateTimeOffset.UtcNow);
        }
        catch
        {
            // A locally signed package has no retail Store entitlement. Keep the
            // UI usable and never mistake an unavailable response for purchase.
            return new(ProductLicenseState.Development, null, 0, true, false);
        }
    }
}
