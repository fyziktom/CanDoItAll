using CanDoItAll.Installer.Core;
using Xunit;

namespace CanDoItAll.Installer.Tests;

public class ReleaseVersionTests {
    private static ReleaseManifest Candidate(string version) => new(2, version, []);

    [Fact]
    public void ReinstallRequiresTheOriginalDistribution() {
        const string installed = "0.3.0-beta.1";
        ReleaseVersion.ValidateTransition(InstallerAction.Repair, installed, "original", Candidate(installed), "original");
        Assert.Throws<InvalidDataException>(() => ReleaseVersion.ValidateTransition(InstallerAction.Repair, installed, "original", Candidate(installed), "rebuilt"));
        Assert.Throws<InvalidOperationException>(() => ReleaseVersion.ValidateTransition(InstallerAction.Repair, installed, "original", Candidate("0.3.0"), "new"));
    }

    [Theory]
    [InlineData("0.3.0-beta.2", "0.3.0-beta.10")]
    [InlineData("0.3.0-beta.10", "0.3.0")]
    [InlineData("1234567890abcdef1234567890abcdef12345678", "0.3.0-beta.1")]
    public void UpdatesUseSemanticPrecedenceAndAdoptCommitBasedBinaries(string installed, string next) {
        Assert.True(ReleaseVersion.IsNewer(installed, next));
        ReleaseVersion.ValidateTransition(InstallerAction.Update, installed, "before", Candidate(next), "after");
    }

    [Theory]
    [InlineData("0.3.0-beta.10", "0.3.0-beta.2")]
    [InlineData("0.3.0", "0.3.0-beta.5")]
    [InlineData("1.0.0", "0.3.99")]
    public void OlderPackagesCannotReplaceANewerInstallation(string installed, string older) {
        Assert.False(ReleaseVersion.IsNewer(installed, older));
        Assert.Throws<InvalidOperationException>(() => ReleaseVersion.ValidateTransition(InstallerAction.Update, installed, "before", Candidate(older), "after"));
    }

    [Theory]
    [InlineData(null, "0.3.0")]
    [InlineData("0.3.0", null)]
    [InlineData("unknown", "0.3.0")]
    [InlineData("0.3.0", "invalid")]
    [InlineData("0.3.0-beta.1", "0.3.0-beta.1")]
    public void UnknownOrMatchingVersionsDoNotOfferUpdates(string? installed, string? candidate) {
        Assert.False(ReleaseVersion.IsNewer(installed, candidate));
    }

    [Fact]
    public void LocalIpfsRequiresTwoDistinctAvailableListenerNumbers() {
        new LocalIpfsOptions().Validate(5082, 55432, 5083);
        Assert.Throws<InvalidDataException>(() => new LocalIpfsOptions(5001, 5001).Validate(5082, 55432, null));
        Assert.Throws<InvalidDataException>(() => new LocalIpfsOptions(5001, 5083).Validate(5082, 55432, 5083));
    }
}
