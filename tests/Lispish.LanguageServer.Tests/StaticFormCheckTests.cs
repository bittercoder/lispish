namespace Lispish.LanguageServer.Tests;

/// <summary>Where a call may mean something other than the form of that name, nothing is said of how it is written.</summary>
public class StaticFormCheckTests
{
    private static IReadOnlyList<Finding> Of(string text, params (string File, string Text)[] files)
    {
        using var ws = new TempWorkspace(files);
        var server = Server.ForCheck(() => new Evaluator());
        server.Folder(ws.Path);
        return [.. server.CheckText(ws.UriOf("main.lsp"), text).Where(f => f.Code == "bad-form")];
    }

    [Theory]
    // A parameter or a local takes the name.
    [InlineData("(define (f types) (types))")]
    [InlineData("(let (types (lambda () 1)) (types))")]
    // The program defines the name, after the call or before it.
    [InlineData("(define (f) (types))\n(define (types) 1)")]
    [InlineData("(defmacro reflect () 1)\n(reflect)")]
    // Data, and the words of a form that are spelled as forms are.
    [InlineData("'(if)")]
    [InlineData("`(define 1 ,(+ 1 2))")]
    [InlineData("(define (f x) (case x (if define) 1 2))")]
    // A macro that the program defines says what its arguments mean.
    [InlineData("(defmacro m (a) `(quote ,a))\n(m (if))")]
    // The name may come from a file that is not there to be read.
    [InlineData("(require \"missing.lsp\")\n(types)")]
    public void NothingIsSaid(string text) =>
        Assert.DoesNotContain(Of(text), f => !f.Message.Contains("missing.lsp"));

    [Fact]
    public void ANameThatARequiredFileExportsIsNotTakenForTheForm() =>
        Assert.Empty(Of("(require \"lib.lsp\")\n(types)", ("lib.lsp", "(define (types) 1)")));

    [Theory]
    [InlineData("(if)")]
    [InlineData("(require \"missing.lsp\")\n(if)")]
    [InlineData("(define (f xs) (map (lambda (x) (let (y) y)) xs))")]
    [InlineData("(define (f) (lambda () (await 1)))")]
    public void AFormThatIsNotWrittenAsItMustBeIsReported(string text) =>
        Assert.Contains(Of(text), f => !f.Message.Contains("missing.lsp"));
}
