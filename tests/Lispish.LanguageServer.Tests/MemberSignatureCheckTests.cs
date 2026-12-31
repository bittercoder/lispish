using Lispish.LanguageServer;

namespace Lispish.Tests;

public class Declaring
{
    public static long Twice([LispishType(1, "(Integer :min 1)")] long n) => n * 2;

    [return: LispishType(1, "(Integer :min 1)")]
    public static long One() => 1;

    public long Plus([LispishType(1, "(Integer :min 1)")] long n) => n;

    [return: LispishType(1, "(Integer :min 1)")]
    public long Mine() => 1;

    public Declaring() { }

    public Declaring([LispishType(1, "(Integer :min 1)")] long size) { }
}

public class MemberSignatureCheckTests
{
    private static IEnumerable<string> Check(string source)
    {
        var folder = Directory.CreateTempSubdirectory("members").FullName;
        try
        {
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            server.Reach(path);
            return [.. server.Check(path).Findings.Where(f => f.Severity <= 2).Select(f => f.Message)];
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("(Lispish.Tests.Declaring:Twice 0)", "this is an Integer")]
    [InlineData("(new Lispish.Tests.Declaring 0)", "this is an Integer")]
    [InlineData("(.Plus (new Lispish.Tests.Declaring) 0)", "this is an Integer")]
    [InlineData("(defn f [] :returns String (Lispish.Tests.Declaring:One))", "Integer")]
    [InlineData("(defn f [] :returns String (.Mine (new Lispish.Tests.Declaring)))", "Integer")]
    public void WhatDoesNotFitIsSaid(string code, string part)
    {
        Assert.Contains(part, Assert.Single(Check(code)));
    }

    [Fact]
    public void WhatFitsIsNot()
    {
        Assert.Empty(Check("(defn f [] :returns Integer (.Plus (new Lispish.Tests.Declaring 2) (Lispish.Tests.Declaring:Twice 1)))"));
    }
}
