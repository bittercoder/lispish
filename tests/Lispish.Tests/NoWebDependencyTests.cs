namespace Lispish.Tests;

/// <summary>Plain Lispish runs on the .NET runtime alone: the web support is in Lispish.Web.</summary>
public class NoWebDependencyTests
{
    [Fact]
    public void LispishDoesNotReferenceAspNetCoreOrWolverine() =>
        Assert.DoesNotContain(typeof(Evaluator).Assembly.GetReferencedAssemblies(),
            a => a.Name!.StartsWith("Microsoft.AspNetCore") || a.Name.StartsWith("Wolverine"));

    [Fact]
    public void WebFormsAreNotDefined() =>
        Interop.Fails("Unbound symbol: defendpoints", "(defendpoints Things)");
}
