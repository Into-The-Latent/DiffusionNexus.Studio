using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Accounts;

/// <summary>The keys' protection (#42): Windows DPAPI for this user, in the old app's exact format.</summary>
[SupportedOSPlatform("windows")]
public class DpapiKeyProtectorTests
{
    private readonly DpapiKeyProtector _protector = new();

    [Fact]
    public void RoundTrips()
    {
        var protectedText = _protector.Protect("fixture-key-äöü");

        protectedText.Should().NotContain("fixture-key");
        _protector.Unprotect(protectedText).Should().Be("fixture-key-äöü");
    }

    // The old app's SecureStorageService (Windows branch): Base64(Protect(UTF8(plain), null, CurrentUser)).
    [Fact]
    public void ReadsWhatTheOldAppWrote()
    {
        var oldApp = Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes("fixture-old-key"), null, DataProtectionScope.CurrentUser));

        _protector.Unprotect(oldApp).Should().Be("fixture-old-key");
    }

    [Fact]
    public void TheOldAppReadsWhatStudioWrote()
    {
        var studio = _protector.Protect("fixture-new-key");

        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(studio), null, DataProtectionScope.CurrentUser))
            .Should().Be("fixture-new-key");
    }

    [Theory]
    [InlineData("not base64")]
    [InlineData("AAECAwQFBgcICQ==")]
    [InlineData("")]
    public void Unprotect_Garbage_IsNull(string protectedText) => _protector.Unprotect(protectedText).Should().BeNull();
}
