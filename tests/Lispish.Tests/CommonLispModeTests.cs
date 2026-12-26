using Lispish;

namespace Lispish.Tests;

/// <summary>Which code is Common Lisp, and so goes on taking lists where names are bound.</summary>
public class CommonLispModeTests
{
    private const string Require = "(require lispish.common-lisp)\n";

    private static List Run(Evaluator evaluator, string source) =>
        (List)Parser.ParseAll(source).Select(evaluator.Eval).Last();

    [Fact]
    public void OnlyWhatIsReadByTheCommonLispReaderIsCommonLisp()
    {
        var forms = Parser.ParseAll("(define a 1)\n" + Require + "(lambda (x) x)");

        Assert.False(forms[0].Position.IsCommonLisp);
        var lambda = (List)forms[^1];
        Assert.True(lambda.Position.IsCommonLisp);
        Assert.True(lambda[1].Position.IsCommonLisp);
        Assert.Equal((3, 1), (lambda.Position.Line, lambda.Position.Column));
    }

    [Fact]
    public void ALaterReplEntryIsCommonLisp()
    {
        ILispReader reader = Readers.Lispish;
        SourceStore.Parse(Require, null, ref reader);

        var form = SourceStore.Parse("\n(lambda (x) x)", null, ref reader)[0];

        Assert.True(form.Position.IsCommonLisp);
        Assert.Equal((2, 1), (form.Position.Line, form.Position.Column));
        Assert.Equal("\n(lambda (x) x)", SourceStore.Find(form.Position)!.Text);
    }

    [Fact]
    public void APlaceIsTheSameWhicheverReaderReadIt()
    {
        var common = Parser.ParseAll(Require + "x")[^1].Position;
        var lispish = Parser.ParseAll("\nx")[0].Position;

        Assert.Equal(lispish, common);
        Assert.Equal(lispish.GetHashCode(), common.GetHashCode());
    }

    [Theory]
    [InlineData("(define-async (f a) a)")]
    [InlineData("(define (f a) a)")]
    public void WhatATemplateWritesStaysCommonLispWhereverTheMacroIsCalled(string written)
    {
        using var evaluator = new Evaluator();
        Parser.ParseAll(Require + $"(defmacro m () `{written})").ToList().ForEach(f => evaluator.Eval(f));

        var expansion = Run(evaluator, "(macroexpand-1 '(m))");

        Assert.True(expansion.Position.IsCommonLisp);
        Assert.True(expansion[1].Position.IsCommonLisp);
    }

    [Fact]
    public void WhatALispishTemplateWritesIsNotCommonLispWhenCalledFromCommonLisp()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(defmacro m () `(lambda (x) x))"));

        var expansion = Run(evaluator, Require + "(macroexpand-1 '(m))");

        Assert.False(expansion.Position.IsCommonLisp);
    }

    // Code in the module that does not take the new forms would stop working when they are all there is. Its templates
    // are looked at too, as they are what its macros expand to.
    [Fact]
    public void TheModuleIsWrittenInTheNewForms()
    {
        var module = Parser.ParseAll(Libraries.Read(Libraries.PathOf("lispish.common-lisp")!));

        Assert.Empty(module.SelectMany(OldForms));
    }

    // Each define and lambda in some code, and each list where the new forms take a vector.
    private static IEnumerable<string> OldForms(SExprBase code)
    {
        if (code is VectorValue vector) return vector.Items.SelectMany(OldForms);
        if (code is not List { IsEmpty: false } list) return [];

        var inner = list.SelectMany(OldForms);
        if (list.First is not Symbol head) return inner;
        var name = Evaluator.Unprefixed(head.Name);
        var binds = name switch
        {
            "fn" or "let" or "doseq" => 1,
            "defn" or "defmacro" or "defrecord" or "defmethod" => 2,
            _ => 0
        };
        var old = name is "define" or "define-async" or "lambda" or "async-lambda" or "=>"
                  || binds > 0 && list.Count > binds && list[binds] is List;
        return old ? inner.Prepend(list.ToSyntax()) : inner;
    }
}
