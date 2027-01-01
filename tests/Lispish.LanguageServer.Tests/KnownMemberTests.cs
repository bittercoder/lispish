using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public class KnownMemberTests
{
    private static IReadOnlyList<string> Check(string source, string name = "main.lsp",
        params (string Name, string Source)[] others)
    {
        var folder = Directory.CreateTempSubdirectory("known").FullName;
        try
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            foreach (var (other, text) in others)
            {
                File.WriteAllText(Path.Combine(folder, other), text);
                server.Reach(Path.Combine(folder, other));
            }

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
    [InlineData("(defn f [(s :type String)] s.Lenght)", "named Lenght")]
    [InlineData("(defn f [(s :type (or String nil))] s?.Lenght)", "named Lenght")]
    [InlineData("(defn f [(s :type (or String nil))] ?s.Length.Nope)", "Integer has no public instance member named Nope")]
    [InlineData("(defn f [(s :type String)] (s.ToUpper.Trimm))", "named Trimm")]
    [InlineData("(defn f [(s :type String)] (s.PadLeft))", "String.PadLeft does not take 0 arguments")]
    [InlineData("(defn f [(s :type String)] s.Substring.Length)", "String.Substring does not take 0 arguments")]
    [InlineData("(defn f [(s :type String)] (.Nope s.Length))", "Integer has no public instance member named Nope")]
    [InlineData("(defn f [(s :type String)] (.Nope (s.Trim)))", "String has no public instance member named Nope")]
    [InlineData("(defn f [(s :type System.Collections.Immutable.ImmutableList<System.String>)] (.Nope s))", "named Nope")]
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
    [InlineData("(defn f [(s :type String)] s.Length (s.ToUpper) (s.PadLeft 3) ?s.Length.ToString s?.Length)")]
    [InlineData("(defn f [s] s.Nope)")]
    [InlineData("(def s 1)\n(defn f [] 's.Nope)")]
    [InlineData("(defrecord r [(name :type String)])\n(defn f [(x :type r)] x.name x.name.Length)")]
    [InlineData("(def s \"abc\")\n(-> \"a\" (s.Contains))\n(-> \"a\" s.Contains)")]
    [InlineData("(def s \"x\")\n(def s.size 3)\n(println s.size)")]
    [InlineData("(def config \"c\")\n(println 'config.name)")]
    public void WhatMayRunIsLeft(string code)
    {
        Assert.DoesNotContain(Check(code), m => m.Contains("member") || m.Contains("argument") || m.Contains("method"));
    }

    // The imports of a file that loads another are the other's too, and it may load what imports for both.
    [Theory]
    [InlineData("(import My.Extensions)\n(load \"lib.lsp\")", "(.Shout \"a\")")]
    [InlineData("(load \"imports.lsp\")\n(load \"lib.lsp\")", "(.Shout \"a\")")]
    public void AnExtensionThatALoadingFileImportsIsNotUnknown(string main, string lib)
    {
        Assert.Empty(Check(lib, "lib.lsp", ("main.lsp", main), ("imports.lsp", "(import My.Extensions)")));
    }

    [Fact]
    public void AStrictFileKnowsWhatAMemberGives()
    {
        Assert.Empty(Check("(language :types :strict)\n(defn f [(s :type String)] :returns String (.Trim s))"));
    }

    private const string Shared = "(def cell (atom 0))\n(defn show [] (.Length (deref cell)))";

    [Theory]
    [InlineData("(load \"lib.lsp\")\n(reset! cell \"a\")\n(show)")]
    [InlineData("(module app)\n(load \"lib.lsp\")\n(reset! cell \"a\")")]
    [InlineData("(load \"lib.lsp\")\n(load \"writer.lsp\")")]
    public void AnAtomThatAnotherLoadedFileNamesIsNotTyped(string main)
    {
        Assert.Empty(Check(Shared, "lib.lsp", ("writer.lsp", "(reset! cell \"a\")"), ("main.lsp", main)));
    }

    [Fact]
    public void ALocalAtomIsTypedWhateverOtherFilesName()
    {
        var found = Check("(defn show [] (let [cell (atom 0)] (.Length (deref cell))))", "lib.lsp",
            ("main.lsp", "(load \"lib.lsp\")\n(def cell 1)"));

        Assert.Contains("named Length", Assert.Single(found));
    }

    [Fact]
    public void AnAtomThatNoOtherFileNamesIsStillTyped()
    {
        var found = Check(Shared, "lib.lsp", ("main.lsp", "(load \"lib.lsp\")\n(def cells 1)\n(show)"));

        Assert.Contains("named Length", Assert.Single(found));
    }
}
