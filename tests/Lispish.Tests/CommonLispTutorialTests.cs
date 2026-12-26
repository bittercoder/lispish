using System.Text.Json;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// The forms of a Common Lisp tutorial page, run in order in one evaluator after requiring the lispish.common-lisp module.
/// The indexes that still fail are listed, so progress is ratcheted: a form that was expected to pass must keep
/// passing, and a form that now passes must be taken off the list.
/// </summary>
[TestClass(DisableParallelization = true)]
public class CommonLispTutorialTests
{
    // Indexes into common-lisp-tutorial-forms.json of the forms that error today.
    private static readonly int[] ExpectedFailures =
    [
        ];

    // Every name the module exports, as a reader of the tutorial would refer them.
    private const string Names =
        "t let let* cond defun defparameter defvar setf mapcar funcall equal eql 1+ 1- evenp oddp remove-if " +
        "remove-if-not every butlast member union intersection set-difference adjoin concatenate null length expt pi log "
        + "make-hash-table gethash values multiple-value-bind typecase typep type-of intern dolist defstruct loop return elt aref make-array vector-push-extend cons car cdr defclass make-instance defmethod describe";

    private static List<int> Failures(out int total, out Dictionary<int, string> reasons)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "common-lisp-tutorial-forms.json");
        var forms = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path))!;
        total = forms.Length;
        using var evaluator = new Evaluator();
        // Each form is read as a REPL entry after the require, and so by the Common Lisp reader.
        ILispReader reader = Readers.Lispish;
        foreach (var expression in SourceStore.Parse($"(require lispish.common-lisp :refer ({Names}))", null, ref reader))
            evaluator.Eval(expression);
        var failed = new List<int>();
        reasons = new Dictionary<int, string>();
        var saved = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            for (var i = 0; i < forms.Length; i++)
            {
                try
                {
                    foreach (var expression in SourceStore.Parse(forms[i], null, ref reader)) evaluator.Eval(expression);
                }
                catch (Exception e)
                {
                    failed.Add(i);
                    reasons[i] = e.Message.Split('\n')[0];
                }
            }
        }
        finally { Console.SetOut(saved); }
        return failed;
    }

    [Fact]
    public void A_dotted_pair_is_made_by_cons_and_read_by_car_and_cdr()
    {
        using var evaluator = new Evaluator();
        foreach (var e in Parser.ParseAll($"(require lispish.common-lisp :refer ({Names}))")) evaluator.Eval(e);
        SExprBase Run(string source) => Parser.ParseAll(source).Select(evaluator.Eval).Last();
        Assert.Equal("b", Run("(cdr (cons 'a 'b))").ToSyntax());
        Assert.Equal("a", Run("(car (cons 'a 'b))").ToSyntax());
        Assert.Equal("(1 2 3)", Run("(cons 1 '(2 3))").ToSyntax());
        Assert.Equal("(1)", Run("(cons 1 nil)").ToSyntax());
        Assert.Equal("2", Run("(car (cdr (cons 1 (cons 2 nil))))").ToSyntax());
    }

    [Fact]
    public void TheFormsThatPassArePinned()
    {
        var failed = Failures(out var total, out var reasons);
        Console.Error.WriteLine($"common-lisp tutorial: {total - failed.Count}/{total} pass");
        var detail = string.Join("\n", failed.Select(i => $"  {i}: {reasons[i]}"));
        Assert.True(ExpectedFailures.SequenceEqual(failed),
            $"{total - failed.Count}/{total} pass. Failing indexes: [{string.Join(", ", failed)}]\n{detail}");
    }
}
