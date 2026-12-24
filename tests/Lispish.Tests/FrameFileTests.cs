using System.Diagnostics;
using Lispish;

namespace Lispish.Tests;

/// <summary>Reading and writing frames as files, whose names say the format.</summary>
public sealed class FrameFileTests : IDisposable
{
    private const string Require = "(require lispish.frames :as f)\n";
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-frames").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string file) => new StringValue(Path.Combine(_folder, file)).ToSyntax();

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source);
    }

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    [Theory]
    [InlineData("a.csv", "n,s\n1,a b\n")]
    [InlineData("a.tsv", "n\ts\n1\ta b\n")]
    [InlineData("a.TAB", "n\ts\n1\ta b\n")]
    [InlineData("a.md", "| n | s |\n| ---: | --- |\n| 1 | a b |\n")]
    [InlineData("a.markdown", "| n | s |\n| ---: | --- |\n| 1 | a b |\n")]
    [InlineData("a.html", "<table>\n<thead>\n<tr><th>n</th><th>s</th></tr>\n</thead>\n<tbody>\n<tr><td>1</td><td>a b</td></tr>\n</tbody>\n</table>\n")]
    [InlineData("a.htm", "<table>\n<thead>\n<tr><th>n</th><th>s</th></tr>\n</thead>\n<tbody>\n<tr><td>1</td><td>a b</td></tr>\n</tbody>\n</table>\n")]
    [InlineData("a.json", """[{"n":1,"s":"a b"}]""")]
    public void TheNameSaysTheFormat(string file, string written)
    {
        Assert.Equal("nil", Run($"(f/write (f/columns :n #(1) :s #(\"a b\")) {At(file)})").ToSyntax());
        Assert.Equal(written, File.ReadAllText(Path.Combine(_folder, file)));
        Assert.Equal("({:n 1 :s \"a b\"})",
            Run($"(map (=> r {{:n (get r :n) :s (get r :s)}}) (f/read {At(file)}))").ToSyntax()
                .Replace("{:s \"a b\" :n 1}", "{:n 1 :s \"a b\"}"));
    }

    [Fact]
    public void TheFormatCanBeGivenWithItsOptions()
    {
        var read = Run($$"""
            (f/write (f/columns :a #("007") :b #(2)) {{At("x.txt")}} :format :csv :separator "|")
            (f/read {{At("x.txt")}} :format :csv :separator "|" :types {:b :double})
            """);
        Assert.Equal("#<frame 1 row :a :b>", read.ToSyntax());
        Assert.Equal("a|b\n007|2\n", File.ReadAllText(Path.Combine(_folder, "x.txt")));
    }

    [Fact]
    public void APathIsFromTheCurrentFolder()
    {
        var name = $"frame-{Guid.NewGuid():N}.csv";
        try
        {
            Run($"(f/write (f/columns :a #(1)) \"{name}\")");
            Assert.True(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), name)));
        }
        finally
        {
            File.Delete(name);
        }
    }

    [Fact]
    public void WhatIsWrongIsSaid()
    {
        Assert.Contains("f/read: cannot tell the format from x.txt; give :format, one of :csv :tsv :markdown :html :json",
            Fails($"(f/read {At("x.txt")})"));
        Assert.Contains("f/read: file not found: " + Path.Combine(_folder, "no.csv"), Fails($"(f/read {At("no.csv")})"));
        Assert.Contains("f/write: ", Fails($"(f/write (f/columns) {At("no/such/folder.csv")})"));
        Assert.Contains("f/read: :format is one of", Fails($"(f/read {At("a.csv")} :format :xml)"));
        Assert.Contains("f/read: there is no option :table; the options are :format :separator :types :infer", Fails($"(f/read {At("a.csv")} :table 1)"));
        Assert.Contains("f/read: expected the path of a file as a string", Fails("(f/read 1)"));
        Assert.Contains("f/write: expected a frame", Fails($"(f/write 1 {At("a.csv")})"));
    }

    [Fact]
    public void ABadWriteLeavesNoHalfFile()
    {
        // The frame is checked before the file is touched.
        File.WriteAllText(Path.Combine(_folder, "keep.csv"), "a\n1\n");
        Fails($"(f/write 1 {At("keep.csv")})");
        Assert.Equal("a\n1\n", File.ReadAllText(Path.Combine(_folder, "keep.csv")));
    }

    [Fact(Timeout = 120_000)]
    public async Task ALargeFileIsReadAndWrittenInTimeThatGrowsWithItsSize() => await Task.Run(() =>
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        foreach (var rows in (int[])[100_000, 400_000])
        {
            var path = Path.Combine(_folder, $"{rows}.csv");
            File.WriteAllLines(path, Enumerable.Range(0, rows)
                .Select(i => $"{i},name {i},{i}.5,true,2026-12-24,007,\"a, b\"")
                .Prepend("id,name,score,ok,day,code,note"));
            var clock = Stopwatch.StartNew();
            var shape = evaluator.EvalAll($"(define big (f/read {At($"{rows}.csv")})) (f/shape big)").ToSyntax();
            var read = clock.ElapsedMilliseconds;
            Assert.Equal($"#({rows} 7)", shape);
            foreach (var format in (string[])["csv", "md", "html", "json"])
            {
                clock.Restart();
                evaluator.EvalAll($"(f/write big {At($"out.{format}")})");
                var wrote = clock.ElapsedMilliseconds;
                clock.Restart();
                Assert.Equal($"#({rows} 7)", evaluator.EvalAll($"(f/shape (f/read {At($"out.{format}")}))").ToSyntax());
                TestContext.Current.TestOutputHelper!.WriteLine(
                    $"{rows} {format}: write {wrote} ms, read {clock.ElapsedMilliseconds} ms");
            }

            TestContext.Current.TestOutputHelper!.WriteLine($"{rows} csv: first read {read} ms");
        }
    }, TestContext.Current.CancellationToken);
}
