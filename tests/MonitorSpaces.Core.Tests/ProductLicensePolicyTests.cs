using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class ProductLicensePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ActiveNonTrialStoreLicenseIsPurchased()
    {
        var state = ProductLicensePolicy.FromStoreLicense(true, false, default, Now);

        Assert.Equal(ProductLicenseState.Purchased, state.State);
        Assert.True(state.HasFullFeatureAccess);
        Assert.True(state.IsStoreManaged);
    }

    [Fact]
    public void ActiveStoreTrialUsesStoreExpiration()
    {
        var state = ProductLicensePolicy.FromStoreLicense(true, true, Now.AddDays(14.2), Now);

        Assert.Equal(ProductLicenseState.FullTrial, state.State);
        Assert.Equal(15, state.DaysRemaining);
        Assert.True(state.HasFullFeatureAccess);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void InactiveOrElapsedStoreLicenseIsExpired(bool isActive, bool isTrial)
    {
        var expiration = Now.AddMinutes(-1);
        var state = ProductLicensePolicy.FromStoreLicense(isActive, isTrial, expiration, Now);

        Assert.Equal(ProductLicenseState.ExpiredTrial, state.State);
        Assert.False(state.HasFullFeatureAccess);
    }

    [Fact]
    public void DevelopmentPreviewModelsExactlyFifteenDaysWithoutEnforcement()
    {
        var active = ProductLicensePolicy.ForDevelopmentBuild(Now, Now, simulatePurchased: false);
        var expired = ProductLicensePolicy.ForDevelopmentBuild(Now, Now.AddDays(15), simulatePurchased: false);

        Assert.Equal(ProductLicenseState.FullTrial, active.State);
        Assert.Equal(15, active.DaysRemaining);
        Assert.Equal(ProductLicenseState.ExpiredTrial, expired.State);
        Assert.True(expired.HasFullFeatureAccess);
        Assert.False(expired.IsStoreManaged);
    }
}
