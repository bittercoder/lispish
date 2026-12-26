using Lispish;

namespace Lispish.Tests;

/// <summary>
/// fn, def and their kin are not reserved, so code that Lispish writes for a program must not mean what the program has
/// bound to one of them.
/// </summary>
public class ShadowedFormNamesTests
{
    private const string Cl = "(require lispish.common-lisp :refer (defvar defparameter defun defstruct defclass make-instance))\n";

    private const string Frames = """
        (require lispish.frames :as f)
        (def sales (f/columns :units [3 0]))

        """;

    // What comes before the name is bound, the code that runs with it bound, and its value. NAME stands for the name, which
    // is bound to inc.
    private static readonly (string Setup, string Code, string Expected)[] Cases =
    [
        ("", "(match 1 x (NAME x))", "2"),
        ("", "(match 1 x :when (> (NAME x) 1) (NAME x))", "2"),
        ("", "(match 2 (or 1 2) (NAME 1) :else 0)", "2"),
        ("", "(map (lisp/fn [x] (NAME x)) [1])", "(2)"),
        ("", "(defunion shape (circle r) (square s)) (shape? (circle (NAME 1)))", "true"),
        ("", "(lisp/defn-async g [] (NAME 1)) (await (g))", "2"),
        ("", "(defserver s (init [] 1) (call :get state (reply (NAME state) state))) (await (call (spawn s) :get))", "2"),
        ("(def got (atom nil)) (defn-async r [NAME] (send (self) 1) (receive x :when (> (NAME x) 1) (reset! got (NAME x))))",
            "(await (wait-exit (spawn r inc))) @got", "2"),
        ("(defn-async f [NAME] (match 1 x (await (System.Threading.Tasks.Task:FromResult (NAME x)))))", "(await (f inc))", "2"),
        ("(defn-async f [NAME] (match 1 x (NAME (await (System.Threading.Tasks.Task:FromResult x)))))", "(await (f inc))", "2"),
        (Frames, "(f/column (f/with sales :x (let [k 1] [k :units])) :x)", "[[1 :units] [1 :units]]"),
        (Frames, "(f/column (f/with sales :x (.Day (new System.DateOnly 2026 1 (NAME 1)))) :x)", "[2 2]"),
        (Cl, "(defvar v (NAME 1)) v", "2"),
        (Cl, "(defparameter p (NAME 1)) p", "2"),
        (Cl, "(defun g (x) (NAME x)) (g 1)", "2"),
        (Cl, "(defstruct pt x) (pt-x (make-pt :x (NAME 1)))", "2"),
        (Cl, "(defclass c () ((a :initarg :a :initform (NAME 1) :reader c-a))) (c-a (make-instance 'c))", "2"),
    ];

    private static readonly string[] Names = ["fn", "def", "defn", "defn-async", "fn-async"];

    public static TheoryData<string, string, string> Shadowed()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var name in Names)
            foreach (var (setup, code, expected) in Cases)
            {
                var (before, written) = (setup.Replace("NAME", name), code.Replace("NAME", name));
                data.Add(name, $"{before}\n(def {name} inc)\n{written}", expected);
                data.Add(name, $"{before}\n(let [{name} inc]\n{written})", expected);
            }

        return data;
    }

    [Theory]
    [MemberData(nameof(Shadowed))]
    public async Task TheCodeWrittenForAProgramKeepsItsMeaning(string name, string source, string expected)
    {
        _ = name;
        using var evaluator = new Evaluator();
        var value = await evaluator.EvalAllAsync(source);
        Assert.Equal(expected, value.ToSyntax());
    }
}
