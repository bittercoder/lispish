namespace Lispish.Tests;

/// <summary>Which runtimes a project that asks for a version can run on.</summary>
public sealed class VersionRequirementTests
{
    [Theory]
    [InlineData("0.1", "0.1.0", true)]
    [InlineData("0.1", "0.1.7", true)]
    [InlineData("0.1", "0.0.9", false)]
    [InlineData("0.1", "0.2.0", false)] // while the major number is 0, a new minor may break
    [InlineData("0.1", "1.1.0", false)]
    [InlineData("0.1.3", "0.1.2", false)]
    [InlineData("0.1.3", "0.1.3", true)]
    [InlineData("1.2", "1.2.0", true)]
    [InlineData("1.2", "1.9.4", true)]
    [InlineData("1.2", "1.1.9", false)]
    [InlineData("1.2", "2.0.0", false)]
    [InlineData("1.9", "1.10.0", true)] // numbers, not text
    // A prerelease comes before the release it leads to.
    [InlineData("0.1", "0.1.0-rc.1", false)]
    [InlineData("0.1.0-rc.1", "0.1.0-rc.1", true)]
    [InlineData("0.1.0-rc.2", "0.1.0-rc.10", true)]
    [InlineData("0.1.0-rc.10", "0.1.0-rc.2", false)]
    [InlineData("0.1.0-rc.1", "0.1.0-beta.3", false)]
    [InlineData("0.1.0-rc", "0.1.0-rc.1", true)]
    [InlineData("0.1.0-1", "0.1.0-alpha", true)]
    [InlineData("0.1.0-rc.1", "0.1.0", true)]
    [InlineData("0.1", "0.1.1-rc.1", true)]
    // And one of the next version that may break is already past the limit.
    [InlineData("0.1", "0.2.0-rc.1", false)]
    [InlineData("1.2", "2.0.0-rc.1", false)]
    public void A_requirement_is_met_from_that_version_up_to_the_next_breaking_one(string asked, string runtime, bool met) =>
        Assert.Equal(met, VersionRequirement.Parse(asked)!.IsMetBy(runtime));

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.x")]
    [InlineData("v1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("1.2-rc.1")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-rc..1")]
    [InlineData("1.2.3+abc")]
    [InlineData(" 1.2")]
    [InlineData("-1.2")]
    [InlineData("1.99999999999")]
    public void What_is_not_a_version_is_not_read(string written) => Assert.Null(VersionRequirement.Parse(written));

    [Theory]
    [InlineData("0.1", "0.2")]
    [InlineData("0.1.3", "0.2")]
    [InlineData("1.2", "2.0")]
    public void The_limit_is_the_next_version_that_may_break(string asked, string limit) =>
        Assert.Equal(limit, VersionRequirement.Parse(asked)!.Limit);
}
