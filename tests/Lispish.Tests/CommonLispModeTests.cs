using Lispish;

namespace Lispish.Tests;

/// <summary>Which code keeps the old forms, taking lists where names are bound, as what the Common Lisp reader reads does.</summary>
public class CommonLispModeTests
{
    private const string Require = "(require lispish.common-lisp)\n";

    private static List Run(Evaluator evaluator, string source) =>
        (List)Parser.ParseAll(source).Select(evaluator.Eval).Last();

    [Fact]
    public void OnlyWhatIsReadByTheCommonLispReaderKeepsTheOldForms()
    {
        var forms = Parser.ParseAll("(define a 1)\n" + Require + "(lambda (x) x)");

        Assert.False(forms[0].Position.KeepsOldForms);
        var lambda = (List)forms[^1];
        Assert.True(lambda.Position.KeepsOldForms);
        Assert.True(lambda[1].Position.KeepsOldForms);
        Assert.Equal((3, 1), (lambda.Position.Line, lambda.Position.Column));
    }

    [Fact]
    public void ALaterReplEntryKeepsTheOldForms()
    {
        ILispReader reader = Readers.Lispish;
        SourceStore.Parse(Require, null, ref reader);

        var form = SourceStore.Parse("\n(lambda (x) x)", null, ref reader)[0];

        Assert.True(form.Position.KeepsOldForms);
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
    [InlineData(Require, true)]
    [InlineData("", false)]
    public void CodeInAnInterpolatedStringKeepsTheOldFormsAsTheStringDoes(string before, bool keeps)
    {
        using var evaluator = new Evaluator();

        var read = Run(evaluator, before + "(%read-interpolation \"{(lambda (x) x)}\")");

        var lambda = (List)read[1];
        Assert.True(lambda.Position.HasLocation);
        Assert.True(lambda.First.Position.HasLocation);
        Assert.Equal(keeps, lambda.Position.KeepsOldForms);
        Assert.Equal(keeps, lambda.First.Position.KeepsOldForms);
    }

    [Theory]
    [InlineData("(define-async (f a) a)")]
    [InlineData("(define (f a) a)")]
    public void WhatACommonLispTemplateWritesKeepsTheOldFormsWhereverTheMacroIsCalled(string written)
    {
        using var evaluator = new Evaluator();
        Parser.ParseAll(Require + $"(defmacro m () `{written})").ToList().ForEach(f => evaluator.Eval(f));

        var expansion = Run(evaluator, "(macroexpand-1 '(m))");

        Assert.True(expansion.Position.KeepsOldForms);
        Assert.True(expansion[1].Position.KeepsOldForms);
    }

    [Fact]
    public void WhatALispishTemplateWritesDoesNotKeepTheOldFormsWhenCalledFromCommonLisp()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(defmacro m () `(lambda (x) x))"));

        var expansion = Run(evaluator, Require + "(macroexpand-1 '(m))");

        Assert.False(expansion.Position.KeepsOldForms);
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
