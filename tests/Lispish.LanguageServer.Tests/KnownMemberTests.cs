using Lispish.LanguageServer;

namespace Lispish.Tests;

public class KnownMemberTests
{
    private static IReadOnlyList<string> Check(string source)
    {
        var folder = Directory.CreateTempSubdirectory("known").FullName;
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
    [InlineData("(defn f [(s :type String)] (.ToUper2 s))", "String has no public instance member named ToUper2")]
    [InlineData("(defn f [(n :type Integer)] (.ToUpper n))", "Integer has no public instance member named ToUpper")]
    [InlineData("(.Lenght \"abc\")", "String has no public instance member named Lenght")]
    [InlineData("(defn f [(s :type (or String nil))] (.Lenght s))", "named Lenght")]
    [InlineData("(defn f [(s :type String)] (-> s (.Trimm)))", "named Trimm")]
    [InlineData("(defn f [(s :type String)] (.PadLeft s))", "String.PadLeft does not take 0 arguments")]
    [InlineData("(defn f [(s :type String)] (.ToUpper s 1 2))", "String.ToUpper does not take 2 arguments")]
    [InlineData("(defn f [(s :type String)] (.Length s 1))", "String.Length is not a method")]
    [InlineData("(defn f [(s :type String)] :returns Integer (.ToUpper s))", "String")]
    [InlineData("(defn f [(s :type String)] :returns String (.Length s))", "Integer")]
    public void WhatTheRunRefusesIsReported(string code, string part)
    {
        Assert.Contains(part, Assert.Single(Check(code)));
    }

    [Theory]
    [InlineData("(import (System.Text StringBuilder))")]
    [InlineData("(import System.Text.StringBuilder)")]
    [InlineData("(import System.Text)")]
    public void AnImportOfTheRuntimesLeavesTheCheckOn(string import)
    {
        Assert.Contains("named Trimm", Assert.Single(Check($"{import}\n(.Trimm \"a\")")));
    }

    [Theory]
    [InlineData("(when true (import My.Extensions))\n(.Shout \"a\")")]
    [InlineData("(import SystemTools.Extensions)\n(.Shout \"a\")")]
    [InlineData("(defn f [(s :type String)] :returns String (.ToUpper s))")]
    [InlineData("(defn f [(s :type String)] :returns Integer (.Length s))")]
    [InlineData("(defn f [(s :type String)] (.Where s char?))")]
    [InlineData("(defn f [(s :type String)] (.Contains s \\a))")]
    [InlineData("(defn f [(s :type String)] (.PadLeft s 3) (.Split s \\a) (.Chars s 0) (.GetType s))")]
    [InlineData("(defn f [(n :type Integer)] (.ToString n \"x\") (.CompareTo n 1) (.IsZero n))")]
    [InlineData("(defn f [(s :type System.IO.Stream)] (.Missing s))")]
    [InlineData("(defn f [(s :type System.Object)] (.Missing s))")]
    [InlineData("(defn f [s] (.Missing s))")]
    [InlineData("(defn f [(s :type (or String Integer))] (.Missing s))")]
    [InlineData("(import My.Extensions)\n(defn f [(s :type String)] (.Shout s))")]
    [InlineData("(def x 1)\n(set! x \"a\")\n(.Length x)")]
    public void WhatMayRunIsLeft(string code)
    {
        Assert.DoesNotContain(Check(code), m => m.Contains("member") || m.Contains("argument") || m.Contains("method"));
    }

    [Fact]
    public void AStrictFileKnowsWhatAMemberGives()
    {
        Assert.Empty(Check("(language :types :strict)\n(defn f [(s :type String)] :returns String (.Trim s))"));
    }
}
