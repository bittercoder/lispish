using Lispish;

namespace Lispish.Tests;

/// <summary>Reading a frame from a table element in HTML and writing one as it.</summary>
public class FrameHtmlTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    private static string Parse(string text, string options = "") =>
        $"(f/parse-html {new StringValue(text).ToSyntax()} {options})";

    // The frame as CSV, which says what is in it in little space.
    private static string Csv(string html, string options = "") =>
        ((StringValue)Run($"(f/to-csv {Parse(html, options)})")).Value;

    [Fact]
    public void TheHeadAndBodyOfATableAreRead() =>
        Assert.Equal("name,n\na,1\nb,\n", Csv("""
            <!DOCTYPE html><html><body><p>before</p>
            <TABLE class="x" data-y='a > b'>
              <thead><tr><th>name</th><th>n</th></tr></thead>
              <tbody>
                <tr><td>a</td><td>1</td></tr>
                <tr><td>b</td><td></td></tr>
              </tbody>
              <tfoot><tr><td>total</td><td>1</td></tr></tfoot>
            </table>
            """));

    [Fact]
    public void TagsNeedNotBeClosedAndTheFirstRowIsTheHeader() =>
        Assert.Equal("a,b\n1,2\n3,\n", Csv("<table><tr><td>a<td>b<tr><td>1<td>2<tr><td>3</table>"));

    [Fact]
    public void EntitiesSpaceAndMarkupInCellsAreRead() =>
        Assert.Equal("a & b,c\n<x> — é,\"one two\nthree\"\n,\n", Csv(
            "<table><tr><th>a &amp; b</th><th>c</th></tr><tr><td> &lt;x&gt; &#8212; &#xE9; </td>"
            + "<td><p><b>one</b>\n   two</p><br/>three</td></tr><tr><td>&nbsp;</td></tr></table>"));

    [Fact]
    public void ScriptsStylesAndCommentsAreSkipped() =>
        Assert.Equal("a\n1\n", Csv("""
            <script>var s = "<table><tr><th>no</th></tr></table>";</script>
            <style>table::after { content: "<table>"; }</style>
            <!-- <table><tr><td>no</td></tr></table> -->
            <table><tr><th>a</th></tr><!-- <tr><td>2</td></tr> --><tr><td><script>no</SCRIPT>1</td></tr></table>
            """));

    [Fact]
    public void ASpanRepeatsItsValueInEveryCellItCovers() =>
        Assert.Equal("k,x,x_2\na,1,1\na,2,3\nb,4,4\n", Csv(
            "<table><tr><th>k<th colspan=2>x<tr><td rowspan=2>a<td colspan=\"2\">1<tr><td>2<td>3<tr><td>b<td colspan=2 rowspan=9>4</table>"));

    [Fact]
    public void HeaderRowsAreJoinedByName() =>
        Assert.Equal("name,sales 2025,sales 2026\nann,1,2\n", Csv(
            "<table><thead><tr><th rowspan=2>name<th colspan=2>sales<tr><th>2025<th>2026</thead><tr><td>ann<td>1<td>2</table>"));

    private const string Three = """
        <table id="one"><tr><th>a</th></tr><tr><td>1
          <table><caption> The <i>inner</i> one </caption><tr><th>b</th></tr><tr><td>2</td></tr></table>
        </td></tr></table>
        <table id="last"><tr><th>c</th></tr><tr><td>3</td></tr></table>
        """;

    [Theory]
    [InlineData("", "a\n1\n")]
    [InlineData(":table 1", "b\n2\n")]
    [InlineData(":table \"The inner one\"", "b\n2\n")]
    [InlineData(":table \"last\"", "c\n3\n")]
    public void ATableIsChosenByNumberIdOrCaption(string options, string expected) =>
        Assert.Equal(expected, Csv(Three, options));

    [Theory]
    [InlineData("<p>none</p>", "", "f/parse-html: there is no <table>")]
    [InlineData("<table></table>", ":table 3", "f/parse-html: there is 1 table, so there is no table 3")]
    [InlineData("<table></table>", ":table \"x\"", "f/parse-html: no table has the id or caption \"x\"")]
    [InlineData("<table>\n<tr><th>a\n<tr><td>x</table>", ":types {:a :int}", "f/parse-html: line 3, column :a: \"x\" is not of type :int")]
    public void WhatIsWrongIsSaid(string html, string options, string expected) =>
        Assert.Contains(expected, Fails(Parse(html, options)));

    [Fact]
    public void ToHtmlEscapes() =>
        Assert.Equal(
            "<table>\n<thead>\n<tr><th>a &lt;b&gt;</th><th>n</th></tr>\n</thead>\n<tbody>\n"
            + "<tr><td>&lt;script&gt; &amp; &quot;é&#39;<br>x</td><td>1</td></tr>\n<tr><td></td><td></td></tr>\n</tbody>\n</table>\n",
            ((StringValue)Run("""(f/to-html (f/columns "a <b>" #("<script> & \"é'\nx" nil) :n #(1 nil)))""")).Value);

    [Theory]
    [InlineData("(f/columns :i #(1 nil -3) :d #(1.0 0.1 nil) :s #(\"007\" \"<a>&amp;\\nb\" nil) :b #(true false nil))")]
    [InlineData("(f/columns :only #(nil \"a\" nil) \"two words\" #(1 2 3))")]
    public void AFrameComesBackFromItsHtml(string frame)
    {
        var source = $"(define one {frame})\n(define two (f/parse-html (f/to-html one)))\n";
        Assert.Equal(Eval(source + "(map identity (f/schema one))"), Eval(source + "(map identity (f/schema two))"));
        Assert.Equal(Eval(source + "(map identity one)"), Eval(source + "(map identity two)"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("<table><tr><td a=\"", "x", 1_000_000)]
    [InlineData("<table><tr><td><!--", "-", 1_000_000)]
    [InlineData("<table><tr><td><script>", "<", 1_000_000)]
    [InlineData("<table><tr><td>", "&", 1_000_000)]
    [InlineData("<table><tr><td>", "<a ", 300_000)]
    [InlineData("", "<table><tr><td>", 100_000)]
    [InlineData("<table>", "</p", 300_000)]
    public async Task HostileTextDoesNotHang(string start, string repeated, int times) => await Task.Run(() =>
    {
        var html = start + string.Concat(Enumerable.Repeat(repeated, times));
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        evaluator.EvalAll($"(f/parse-html {new StringValue(html).ToSyntax()})");
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("<table><tr>", "<td colspan=1000>x", 20_000)]
    [InlineData("<table><tr><td colspan=1000 rowspan=65534>", "<tr>", 100_000)]
    public void SpansThatWouldFillMemoryAreRefused(string start, string repeated, int times)
    {
        var html = start + string.Concat(Enumerable.Repeat(repeated, times));
        Assert.Contains("f/parse-html: the table is too large", Fails(Parse(html)));
    }
}
