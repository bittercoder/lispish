namespace Lispish.Tests;

/// <summary>Whether a loaded version will do for a later request.</summary>
public class PackageVersionTests
{
    [Theory]
    [InlineData("1.0", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("*", "3.1.4", true)]
    [InlineData("*", "3.1.4-rc.1", false)]
    [InlineData("1.*", "1.9.0", true)]
    [InlineData("1.*", "2.0.0", false)]
    [InlineData("1.2.*", "1.2.7", true)]
    [InlineData("1.2.*", "1.20.0", false)]
    [InlineData("1.*-*", "1.3.0-rc.1", true)]
    [InlineData("1.0.0-*", "1.0.0-beta", true)]
    [InlineData("1.0.0-rc*", "1.0.0-beta", false)]
    [InlineData("[1.0.0]", "1.0.0", true)]
    [InlineData("[1.0.0]", "1.0.1", false)]
    [InlineData("[1.0,2.0)", "1.5.0", true)]
    [InlineData("[1.0,2.0)", "2.0.0", false)]
    [InlineData("(1.0,)", "1.0.0", false)]
    [InlineData("(,2.0]", "2.0.0", true)]
    [InlineData("[1.0.0,)", "1.0.0-rc.1", false)]
    [InlineData("[1.0.0-rc.2,)", "1.0.0-rc.10", true)]
    public void Allows(string requested, string version, bool allowed) =>
        Assert.Equal(allowed, PackageVersions.Allows(requested, version));
}
