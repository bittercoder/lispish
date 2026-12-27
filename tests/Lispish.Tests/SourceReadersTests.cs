using Lispish;

namespace Lispish.Tests;

public class SourceReadersTests : IClassFixture<SourceReadersTests.Registered>
{
    private static int _reads;

    public sealed class Registered : IDisposable
    {
        private readonly IDisposable _registration = Readers.Register("toy.counted", new CountingReader());

        public void Dispose() => _registration.Dispose();
    }

    private sealed class CountingReader : ILispReader
    {
        public ReaderCapabilities Capabilities => ReaderCapabilities.None;

        public SExprBase? Read(string text, ref TextPoint at, int file, int entry)
        {
            Interlocked.Increment(ref _reads);
            return Readers.Lispish.Read(text, ref at, file, entry);
        }

        public SExprBase ReadOne(string text) => Readers.Lispish.ReadOne(text);

        public int? EndOfExpression(string text, int start) => Readers.Lispish.EndOfExpression(text, start);

        public bool IsBlank(char c) => Readers.Lispish.IsBlank(c);
    }

    [Fact]
    public void WhereTheReaderChangesIsWorkedOutOnceForAText()
    {
        const string text = "(require toy.counted)\n(a) (b) (c)\n";
        var before = _reads;

        for (var i = 0; i < text.Length; i++) SourceReading.At(text, i);
        SourceReading.CapabilitiesOf(text);
        for (var i = 0; i < text.Length; i++) Parser.EndOfExpression(text, i);

        Assert.Equal(before + 4, _reads); // three forms and the end
    }

    [Fact]
    public void PartOfASourceIsReadWithTheReaderInForceThere()
    {
        var source = new SourceText(null, "(require lispish.common-lisp)\n(f ~a)\n");
        var start = source.Text.IndexOf("(f", StringComparison.Ordinal);

        var form = Assert.Single(SourceReading.ReadSlice(source, start, start + "(f ~a)".Length));

        Assert.Equal("(f ~a)", form.ToSyntax());
    }

    [Theory]
    [InlineData("~@x", "~@")]
    [InlineData(",@x", null)]
    [InlineData("~x", "~")]
    [InlineData(",x", null)]
    [InlineData("[x]", "[")]
    [InlineData("#(x)", "#(")]
    [InlineData("x", null)]
    public void TheReaderSaysHowAFormWasWritten(string text, string? spelling) =>
        Assert.Equal(spelling, ((ILispReader)Readers.Lispish).Spelling(text, 0));

    [Fact]
    public void AnotherReaderNeedNotSayHowAFormWasWritten()
    {
        Assert.Null(((ILispReader)new CountingReader()).Spelling("[x]", 0));
        Assert.Null(Readers.CommonLisp.Spelling("~x", 0));
    }

    [Fact]
    public void AnEntryKeepsTheReaderItWasReadWith()
    {
        var reader = Readers.CommonLisp;
        var form = Assert.Single(SourceStore.Parse("(f ~a)", null, ref reader));
        var source = SourceStore.Find(form.Position)!;

        Assert.Same(Readers.CommonLisp, SourceReading.At(source, 0));
        Assert.Same(Readers.CommonLisp, SourceReading.At(source with { Text = "(g ~b)" }, 0));
    }
}
