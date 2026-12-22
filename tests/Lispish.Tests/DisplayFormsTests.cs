using Lispish;

namespace Lispish.Tests;

/// <summary>The show-* forms and the display of bytes: what bundle each gives, and what the plain text of it is.</summary>
public class DisplayFormsTests
{
    private static readonly string Png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0, 31, 21, 196, 137]);

    private static Display? Show(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.DisplayOf(evaluator.EvalAll(source));
    }

    private static string Bundle(Display d) => string.Join(",", d.Bundle.Select(e => e.Key));

    [Fact]
    public void ShowHtmlIsTextHtmlWithTheMarkupAsPlainText()
    {
        var d = Show("""(show-html "<b>hi</b>")""")!;
        Assert.Equal("text/plain,text/html", Bundle(d));
        Assert.Equal("<b>hi</b>", d.Bundle[1].Value);
        Assert.Equal("<b>hi</b>", d.PlainText);
    }

    [Fact]
    public void ShowSvgIsImageSvg() =>
        Assert.Equal("text/plain,image/svg+xml", Bundle(Show("""(show-svg "<svg/>")""")!));

    [Fact]
    public void ShowJsonTakesTextAsItIsAndEncodesData()
    {
        Assert.Equal("""{"a":1}""", Show("""(show-json "{\"a\":1}")""")!.Bundle.Single(e => e.Key == "application/json").Value);
        Assert.Equal("""{"a":[1,2,null,true,"x\"y"]}""",
            Show("""(show-json {"a" #(1 2 nil true "x\"y")})""")!.Bundle.Single(e => e.Key == "application/json").Value);
    }

    [Fact]
    public void MapKeysAreWrittenInTheOrderOfTheirNames() =>
        Assert.Equal("""{"a":1,"b":2,"c":3}""", Show("""(show-json {"c" 3 "a" 1 :b 2})""")!.Bundle.Single(e => e.Key == "application/json").Value);

    [Fact]
    public void ShowTableIsATableOfTextWithAnAlignedPlainText()
    {
        var d = Show("""(show-table #("name" "n") #(#("ann" 1) #("bob" 22)))""")!;
        Assert.Equal("""{"columns":["name","n"],"rows":[["ann",1],["bob",22]]}""",
            d.Bundle.Single(e => e.Key == "application/x-lispish-table").Value);
        Assert.Equal("name  n\nann   1\nbob   22", d.PlainText);
    }

    [Fact]
    public void LazySequencesAreWrittenAsJsonArraysToo() =>
        Assert.Equal("""{"columns":["n"],"rows":[[1],[2]]}""",
            Show("""(show-table #("n") (map (lambda (i) (map inc (list i))) (range 0 2)))""")!.Bundle.Single(e => e.Key == "application/x-lispish-table").Value);

    [Fact]
    public void ShowImageOfBase64NamesItsTypeAndPlainTextSaysWhatItIs()
    {
        var d = Show($"""(show-image "image/png" "{Png}")""")!;
        Assert.Equal("text/plain,image/png", Bundle(d));
        Assert.Equal(Png, d.Bundle[1].Value);
        Assert.Equal("[image/png, 33 bytes]", d.PlainText);
    }

    [Fact]
    public void ShowImageOfBytesFindsTheTypeFromTheFirstBytes()
    {
        var d = Show($"""(show-image (System.Convert:FromBase64String "{Png}"))""")!;
        Assert.Equal("image/png", d.Bundle[1].Key);
        Assert.Equal(Png, d.Bundle[1].Value);
    }

    [Fact]
    public void ShowImageOfBase64WithoutATypeFindsItToo() =>
        Assert.Equal("image/png", Show($"""(show-image "{Png}")""")!.Bundle[1].Key);

    [Fact]
    public void BytesThatAreAnImageAreDisplayedAsOne()
    {
        var d = Show($"""(System.Convert:FromBase64String "{Png}")""")!;
        Assert.Equal("image/png", d.Bundle[1].Key);
    }

    [Fact]
    public void BytesThatAreNotAnImageAreNotDisplayable() =>
        Assert.Null(Show("""(System.Convert:FromHexString "010203040506070809101112")"""));

    [Fact]
    public void ImageTypeKnowsPngJpegGifAndWebp()
    {
        using var e = new Evaluator();
        string T(string hex) => e.EvalAll($"(image-type (System.Convert:FromHexString \"{hex}\"))").ToSyntax();
        Assert.Equal("\"image/png\"", T("89504E470D0A1A0A00"));
        Assert.Equal("\"image/jpeg\"", T("FFD8FFE000"));
        Assert.Equal("\"image/gif\"", T("474946383961"));
        Assert.Equal("\"image/webp\"", T("52494646000000005745425000"));
        Assert.Equal("nil", T("0102030405"));
    }

    [Fact]
    public void ShowImageOfSomethingElseIsAnError()
    {
        using var e = new Evaluator();
        var ex = Assert.Throws<EvalException>(() => e.EvalAll("""(show-image "hello")"""));
        Assert.Contains("show-image", ex.Message);
    }
}
