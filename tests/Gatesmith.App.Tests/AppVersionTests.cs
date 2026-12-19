namespace Gatesmith.App.Tests;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("0.1.1-dev.3+e80f0289b7bbc8f0f691e367cb7894543cc6b2f8", "0.1.1-dev.3 (e80f028)")]
    [InlineData("0.1.0+e80f0289b7bbc8f0f691e367cb7894543cc6b2f8", "0.1.0 (e80f028)")]
    [InlineData("0.1.0+abc", "0.1.0 (abc)")]
    [InlineData("0.1.0-dev", "0.1.0-dev")]
    [InlineData("0.1.0+", "0.1.0+")]
    public void A_version_is_shown_with_the_first_7_digits_of_its_commit(string version, string shown) =>
        AppVersion.Show(version).ShouldBe(shown);

    [Fact]
    public void The_build_has_a_version_with_its_commit()
    {
        // MinVer's version (Directory.Build.props), with the commit the SDK adds when the build has git.
        AppVersion.Full.ShouldMatch(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\+[0-9a-f]{40}$");
        AppVersion.Shown.ShouldBe(AppVersion.Show(AppVersion.Full));
    }
}
