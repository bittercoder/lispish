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
}
