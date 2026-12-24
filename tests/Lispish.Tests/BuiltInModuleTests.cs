using Lispish;

namespace Lispish.Tests;

/// <summary>The modules that ship with Lispish are required by names that start <c>lispish.</c>, which are theirs alone.</summary>
public sealed class BuiltInModuleTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Log, string Errors) Run(string source)
    {
        _folder.Write("main.lsp", "(define (say x) (.Append log x))\n" + source);
        return _folder.Run("main.lsp");
    }

    private void Fails(string message, string source)
    {
        var (code, _, errors) = Run(source);
        Assert.Equal(1, code);
        Assert.Contains(message, errors);
    }

    [Theory]
    [InlineData("(require lispish.common-lisp :refer (evenp)) (say (evenp 2))", "True")]
    [InlineData("(require lispish.frames :as f) (say (f/frame? 1))", "False")]
    public void ABuiltInModuleIsRequiredByItsName(string source, string said) =>
        Assert.Equal((0, said, ""), Run(source));

    [Fact]
    public void AFileCannotTakeTheNameOfABuiltInModule()
    {
        _folder.Write("lispish/frames.lsp", "(define (frame? x) \"mine\")");
        _folder.Write("lispish.frames.lsp", "(define (frame? x) \"mine\")");
        Assert.Equal((0, "False", ""), Run("(require lispish.frames :as f) (say (f/frame? 1))"));
    }

    [Theory]
    [InlineData("lispish.nope")]
    [InlineData("lispish.frames.nope")]
    public void AnUnknownBuiltInModuleListsTheOnesThereAre(string name) =>
        Fails($"require: there is no built-in module {name}; the built-in modules are lispish.common-lisp, lispish.duck, lispish.frames",
            $"(require {name})");

    [Fact]
    public void AFileForAnUnknownBuiltInModuleIsNotLoaded()
    {
        _folder.Write("lispish/mine.lsp", "(module lispish.mine (export))");
        Fails("there is no built-in module lispish.mine", "(require lispish.mine)");
    }

    [Theory]
    [InlineData("frames", "frames")]
    [InlineData("common-lisp", "common-lisp")]
    [InlineData("\"frames.lsp\"", "frames")]
    [InlineData("\"common-lisp.lsp\"", "common-lisp")]
    [InlineData("\"lispish.frames\"", "frames")]
    public void AnOldNameSuggestsTheNewOne(string written, string module) =>
        Fails($"for the built-in module, write (require lispish.{module})", $"(require {written})");

    [Theory]
    [InlineData("frames")]
    [InlineData("\"frames.lsp\"")]
    public void AFileOfYourOwnWithAnOldNameIsLoaded(string written)
    {
        _folder.Write("frames.lsp", "(module mine.frames (export who)) (define who \"mine\")");
        Assert.Equal((0, "mine", ""), Run($"(require {written} :as f) (say f/who)"));
    }

    [Theory]
    [InlineData("lispish.frames")]
    [InlineData("lispish.mine")]
    public void AFileCannotDeclareAReservedModuleName(string name)
    {
        _folder.Write("mine.lsp", $"(module {name} (export))");
        Fails($"module {name}: names that start lispish. are reserved for the modules that ship with Lispish",
            "(require \"mine.lsp\")");
    }

    [Fact]
    public void AHintNamesABuiltInModuleByItsName() =>
        Fails("(require lispish.frames :refer (columns))", "(require lispish.frames) (columns :a #(1))");

    // A library's own lines are not the program's, so an error raised in one is shown where the program called it.
    [Theory]
    [InlineData("(require lispish.frames :as f)\n(define df (f/columns :a #(1)))\n\n(f/column df :zzz)", 4)]
    [InlineData("(require lispish.frames :as f)\n(f/columns\n  :a 5)", 3)]
    [InlineData("(require lispish.frames :as f)\n\n(f/shape 5)", 3)]
    [InlineData("(require lispish.common-lisp :as cl)\n\n(cl/elt 5 0)", 3)]
    public void AnErrorInALibraryIsShownAtTheCall(string source, int line)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));

        Assert.Equal(line, error.Position.Line);
        Assert.True(error.Position.IsKnown);
        Assert.DoesNotContain("lispish-lib", DiagnosticRenderer.Render(error.Diagnostic));
    }
}
