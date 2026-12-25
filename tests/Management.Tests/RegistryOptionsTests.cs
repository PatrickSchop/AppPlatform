using PS.Management.Registry;
using Xunit;

namespace PS.Management.Tests;

public class RegistryOptionsTests
{
    private static RegistryOptions Valid() => new()
    {
        TrustedTenantId = "11111111-1111-1111-1111-111111111111",
        TrustedDeployers = ["22222222-2222-2222-2222-222222222222"],
        PublicBaseUrl = "https://example.test",
    };

    [Fact]
    public void ValidSettings_HaveNoProblems() =>
        Assert.Empty(RegistryOptions.Validate(Valid(), isDevelopment: false));

    [Fact]
    public void Development_AcceptsEmptySettings() =>
        Assert.Empty(RegistryOptions.Validate(new RegistryOptions(), isDevelopment: true));

    [Fact]
    public void EmptySettings_ReportEveryProblem() =>
        Assert.Equal(3, RegistryOptions.Validate(new RegistryOptions(), isDevelopment: false).Count());

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("{11111111-1111-1111-1111-111111111111}")]
    public void TrustedTenantId_MustBeAPlainGuid(string value)
    {
        var o = Valid();
        o.TrustedTenantId = value;
        Assert.Contains("trustedTenantId", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Fact]
    public void TrustedDeployers_MustAllBeGuids()
    {
        var o = Valid();
        o.TrustedDeployers = ["22222222-2222-2222-2222-222222222222", ""];
        Assert.Contains("trustedDeployers", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/invite")]
    [InlineData("http://example.test")]
    public void PublicBaseUrl_MustBeAbsoluteHttps(string value)
    {
        var o = Valid();
        o.PublicBaseUrl = value;
        Assert.Contains("publicBaseUrl", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(43_200, true)]
    [InlineData(43_201, false)]
    public void InvitationLifetime_HasLimits(int minutes, bool valid)
    {
        var o = Valid();
        o.InvitationLifetimeMinutes = minutes;
        Assert.Equal(valid, !RegistryOptions.Validate(o, false).Any());
    }
}
