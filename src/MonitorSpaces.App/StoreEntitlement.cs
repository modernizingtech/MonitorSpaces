using System.Runtime.InteropServices;
using MonitorSpaces.Core;
using MonitorSpaces.Windows;
using Windows.Services.Store;

namespace MonitorSpaces.App;

/// <summary>
/// Reads the Microsoft Store entitlement only for packaged builds. Portable
/// builds intentionally have no parallel licensing or activation mechanism.
/// </summary>
internal static partial class StoreEntitlement
{
    private const int AppModelErrorNoPackage = 15700;

    public static async Task<ProductLicenseSnapshot?> TryGetCurrentAsync(IDesktopLogger logger)
    {
        if (!IsPackaged)
        {
            return null;
        }

        try
        {
            var license = await StoreContext.GetDefault().GetAppLicenseAsync();
            return ProductLicensePolicy.FromStoreLicense(
                license.IsActive,
                license.IsTrial,
                license.ExpirationDate,
                DateTimeOffset.UtcNow);
        }
        catch (Exception exception)
        {
            // Cached Store state can be temporarily unavailable. Failing open
            // prevents a service outage from locking a legitimate user out.
            logger.Warning($"Microsoft Store entitlement could not be read; allowing this launch: {exception.Message}");
            return null;
        }
    }

    private static unsafe bool IsPackaged
    {
        get
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetCurrentPackageFullName")]
    private static unsafe partial int GetCurrentPackageFullName(ref uint packageFullNameLength, char* packageFullName);
}
