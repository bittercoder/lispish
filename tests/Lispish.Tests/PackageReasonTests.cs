namespace Lispish.Tests;

/// <summary>What is said of a restore is read from what dotnet printed, which differs from one SDK to another.</summary>
public class PackageReasonTests
{
    [Theory]
    // The .NET 10 SDK gives this one no code.
    [InlineData("/sdk/NuGet.targets(198,5): error : '1.x' is not a valid version string. [/cache/Packages.csproj]",
        "'1.x' is not a valid version string.")]
    [InlineData("/cache/Packages.csproj : error NU1101: Unable to find package Acme. [/cache/Packages.csproj]",
        "error NU1101: Unable to find package Acme.")]
    public void AReasonDoesNotStartWithAnEmptyErrorCode(string said, string reason) =>
        Assert.Equal([reason], Packages.Reasons(said));

    // What the .NET 11 SDK prints for a version that it cannot read, which names nothing.
    private const string Silent =
        "/sdk/NuGet.targets(198,5): error MSB4181: The \"RestoreTask\" task returned false. [/cache/Packages.csproj]";

    [Theory]
    [InlineData("1.x", "'1.x' is not a valid version string.")]
    [InlineData("[1.0,two)", "'[1.0,two)' is not a valid version string.")]
    public void AVersionThatNuGetCannotReadIsNamedWhereItSaysNothing(string version, string reason) =>
        Assert.Equal([reason], Packages.Reasons(Silent, ["2.0.0", version]));

    [Theory]
    [InlineData("1.2.3.4")]
    [InlineData("1.0.0-beta.2+build.5")]
    [InlineData("1.*")]
    [InlineData("1.0.0-*")]
    [InlineData("*-*")]
    [InlineData("[1.0]")]
    [InlineData("(, 2.0]")]
    [InlineData("[1.*, 2.0)")]
    public void AVersionThatNuGetCanReadIsNotBlamed(string version) =>
        Assert.Equal(["NuGet could not read an id or a version, and did not say which"],
            Packages.Reasons(Silent, [version]));
}
