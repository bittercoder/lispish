using System.Runtime.CompilerServices;
using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class ReaderTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    public static TheoryData<string> LispFiles()
    {
        var files = new TheoryData<string>();
        foreach (var top in new[] { "src", "tests", "examples", "editors", "benchmarks" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), top), "*.lsp", SearchOption.AllDirectories))
            if (!file.Contains("/bin/") && !file.Contains("/obj/") && !HoldsNewSyntax(file))
                files.Add(Path.GetRelativePath(Root(), file));
        return files;
    }

    // Error cases that have new syntax in them on purpose, which the old parser read as parts of names.
    private static bool HoldsNewSyntax(string file) =>
        Path.GetFileName(file) is "macro-unquote-tilde.lsp" or "foreign-defn-rewritten.lsp" or "parse-square.lsp";

    [Theory]
    [MemberData(nameof(LispFiles))]
    public void ReadsTheSameTreeAsTheParser(string file)
    {
        var text = File.ReadAllText(Path.Combine(Root(), file));
        IReadOnlyList<SExprBase> parsed;
        try { parsed = Parser.ParseAll(text); }
        catch (ParseException) { return; }

        var lines = new LineMap(text);
        Assert.Equal(parsed.Select(Shape), Reader.Read(text).Select(node => Shape(node, lines)));
    }

    [Theory]
    [InlineData("(a #|(|# \"b)\" ; )\n #\\) #\\space)")]
    [InlineData("(f Dictionary<String,Int32> `(a ,b ,@c) #'car #C(1 2) ##Inf)")]
    [InlineData("{:a #(1 {}) :b #{1}}")]
    public void ReadsTrickyText(string text)
    {
        var lines = new LineMap(text);
        Assert.Equal(Parser.ParseAll(text).Select(Shape), Reader.Read(text).Select(node => Shape(node, lines)));
    }

    private static string Shape(SExprBase e)
    {
        var at = $"{e.Position.Line}:{e.Position.Column}";
        return e switch
        {
            List { IsEmpty: false, First: Symbol { Name: "quote" or "quasiquote" or "unquote" or "unquote-splicing" } head } quoted
                when head.Position.Equals(quoted.Position) => $"{at}[{Shape(quoted.Rest.First)}]",
            List list => $"{at}({string.Join(' ', list.Select(Shape))})",
            VectorValue vector => $"{at}#({string.Join(' ', vector.Items.Select(Shape))})",
            MapValue map => $"{at}{{{string.Join(' ', map.Items.SelectMany(p => new[] { Shape(p.Key), Shape(p.Value) }).Order())}}}",
            SetValue set => $"{at}#{{{string.Join(' ', set.Items.Select(Shape).Order())}}}",
            _ => at
        };
    }

    private static string Shape(Node node, LineMap lines)
    {
        var (line, column) = lines.At(node.Start);
        var at = $"{line}:{column}";
        var children = node.Children.Select(c => Shape(c, lines));
        return node.Kind switch
        {
            NodeKind.Prefix when node.Prefix == "#'" => Shape(node.Children[0], lines),
            NodeKind.Prefix => $"{at}[{children.Single()}]",
            NodeKind.List => $"{at}({string.Join(' ', children)})",
            NodeKind.Vector => $"{at}#({string.Join(' ', children)})",
            NodeKind.Map => $"{at}{{{string.Join(' ', children.Order())}}}",
            NodeKind.Set => $"{at}#{{{string.Join(' ', children.Order())}}}",
            _ => at
        };
    }
}
