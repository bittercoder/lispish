namespace Lispish;

// A special form or a built-in written with a part missing, to spare or of the wrong kind: which part, what it takes and
// an example. All of it is worked out only when the error is shown.
public sealed partial class Evaluator
{
    // The parts a form has, how few and how many of them, and the ways it is written where no table already says.
    private sealed record Shape(string[] Parts, int Min, int Max, string? Written = null);

    private const int Any = int.MaxValue;

    // The special forms. How each is written is in the table of special forms, unless it is given here.
    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["quote"] = new(["form"], 1, 1),
        ["quasiquote"] = new(["template"], 1, 1),
        ["unquote"] = new(["form"], 1, 1),
        ["define"] = new(["name", "value"], 2, 2),
        ["defmacro"] = new(["name", "list of parameters", "body"], 3, Any),
        ["lambda"] = new(["list of parameters", "body"], 2, Any),
        ["async-lambda"] = new(["list of parameters", "body"], 2, Any),
        ["let"] = new(["list of names and values", "body"], 2, Any),
        ["using"] = new(["list of names and values", "body"], 2, Any),
        ["new"] = new(["type"], 1, Any),
        ["set!"] = new(["place", "value"], 2, 2),
        ["add!"] = new(["event", "handler"], 2, 2),
        ["remove!"] = new(["event", "handler"], 2, 2),
        ["cast"] = new(["type", "value"], 2, 2),
        ["as"] = new(["type", "value"], 2, 2),
        ["typeof"] = new(["type"], 1, 1),
        ["throw"] = new(["exception"], 1, 1),
        ["defrecord"] = new(["name", "list of fields"], 2, 2),
        ["await"] = new(["task"], 1, 1),
        ["if"] = new(["test", "value for when it is true", "value for when it is not"], 2, 3),
        ["cond"] = new(["test", "result"], 0, Any),
        ["catch"] = new(["type", "name", "body"], 3, Any, "(catch type name body...)"),
        ["require"] = new(["path"], 1, Any),
        ["load"] = new(["path"], 1, 1, "(load \"path\")"),
        ["package"] = new(["id", "version"], 2, 2, "(package \"id\" \"version\")"),
        ["import"] = new(["type or namespace"], 1, Any),
        ["lazy-seq"] = new(["body"], 1, Any),
        ["modules"] = new([], 0, 0),
        ["defgeneric"] = new(["name", "list of parameters"], 2, 3),
        ["defmethod"] = new(["name", "list of parameters", "body"], 3, Any),
        ["defclass"] = new(["name"], 1, Any),
        ["defexception"] = new(["name", "list of fields"], 2, 4),
        ["definterface"] = new(["name"], 1, Any),
        ["defprotocol"] = new(["name"], 1, Any),
        ["extend"] = new(["type", "protocol"], 2, Any),
        ["reflect"] = new(["type"], 1, Any),
        ["types"] = new(["namespace"], 1, Any),
        ["module"] = new(["name"], 1, Any),
        ["base"] = new([".Method", "object"], 2, Any),
        ["raise-event"] = new(["object", "name of the event"], 2, Any),
        ["check-on-error"] = new(["parameter", "test", "expected text", "expression"], 4, 4),
        ["raise-error"] = new(["message"], 1, Any),
    };

    // What to write, for the forms that are easiest to get wrong.
    private static readonly Dictionary<string, string> Examples = new()
    {
        ["define"] = "(define total 0) or (define (add a b) (+ a b))",
        ["defmacro"] = "(defmacro twice (x) `(do ,x ,x))",
        ["lambda"] = "(lambda (x) (+ x 1))",
        ["async-lambda"] = "(async-lambda (ms) (delay-async ms))",
        ["let"] = "(let (x 1 y 2) (+ x y))",
        ["using"] = "(using (reader (new System.IO.StringReader \"a\")) (.ReadLine reader))",
        ["if"] = "(if (> x 0) \"more\" \"none\")",
        ["cond"] = "(cond (> x 0) :more true :none)",
        ["new"] = "(new System.Text.StringBuilder \"a\")",
        ["defrecord"] = "(defrecord book (title author))",
        ["send"] = "(send worker :go)",
        ["spawn"] = "(spawn worker 5), where worker is a function",
        ["spawn-link"] = "(spawn-link worker 5), where worker is a function",
        ["spawn-monitor"] = "(spawn-monitor worker 5), where worker is a function",
        ["register"] = "(register :logger (self))",
        ["exit"] = "(exit :normal), or (exit worker :shutdown)",
        ["timeout"] = "(timeout 200)",
        ["map"] = "(map inc (list 1 2 3))",
        ["try"] = "(try (risky) (catch System.Exception e (.Message e)))",
        ["catch"] = "(catch System.Exception e (.Message e))",
        ["require"] = "(require \"shapes.lsp\" :as shapes)",
        ["throw"] = "(throw (new System.InvalidOperationException \"no stock\"))",
    };

    // An error about a special form. The wrong part, if there is one, is underlined.
    // A form that an evaluator has been given is not among those of the language, so is passed in by what knows it.
    private static Diagnostic ExplainShape(
        List form, SourcePosition at, SExprBase? wrong, string? label, SpecialForm? descriptor = null)
    {
        var name = form.First is Symbol head ? head.Name : "this";
        var shape = Shapes.GetValueOrDefault(name);
        var written = shape?.Written ?? (descriptor ?? SpecialFormOf(name))?.Signature ?? $"({name} ...)";
        return ExplainShape(form, at, name, written, shape, "Missing part", "Too many parts", wrong, label);
    }

    // An error about the number of arguments of a built-in, whose signature says how many it takes.
    private static Diagnostic ExplainShape(List? call, SourcePosition at, BuiltinFunction builtin)
    {
        var name = call?.First is Symbol head ? head.Name : builtin.Name;
        var signature = builtin.Signature ?? "& args";
        var written = signature.Length == 0 ? $"({name})" : $"({name} {signature})";
        const string count = "Wrong number of arguments";
        // apply's signature does not say that the last of its arguments, the list, has to be there.
        var shape = builtin.Name == "apply" ? new Shape(["function", "list"], 2, Any) : ShapeOf(signature);
        // Keys and values come in pairs, so with one over it is the last key that lacks its value.
        var unpaired = call is not null && signature.EndsWith("keys-and-values", StringComparison.Ordinal)
            && call.Count - 1 > shape.Min && (call.Count - 1 - shape.Min) % 2 == 1;
        return ExplainShape(call, at, name, written, shape, count, count,
            unpaired ? call![call.Count - 1] : null, unpaired ? "this key has no value" : null);
    }

    // "f coll & colls", "[mode]" or "key &optional default" as the parts and how many there are of them.
    private static Shape ShapeOf(string signature)
    {
        var required = new System.Collections.Generic.List<string>();
        var optional = 0;
        var rest = false;
        var optionalFrom = false;
        var depth = 0; // of the square brackets around what may be left out
        var instead = false; // after a |, the word is another way to write the one before it
        foreach (var word in signature.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracketed = depth > 0 || word.StartsWith('[');
            depth += word.Count(c => c == '[') - word.Count(c => c == ']');
            if (word is "&" || word.EndsWith("...", StringComparison.Ordinal)) rest = true;
            else if (word == "&optional") optionalFrom = true;
            else if (word == "|") instead = true;
            else if (rest) continue;
            else if (instead) instead = false;
            else if (optionalFrom || bracketed) optional++;
            else required.Add(word.Trim('"'));
        }

        return new([.. required], required.Count, rest ? Any : required.Count + optional);
    }

    private static Diagnostic ExplainShape(List? call, SourcePosition at, string name, string written, Shape? shape,
        string missing, string toMany, SExprBase? wrong, string? label)
    {
        var given = call is null ? (int?)null : call.Count - 1;
        var title = "Wrong part";
        var mark = at;
        string text;
        string? advice = null;
        if (wrong is Symbol { Name: ['[', ..] })
        {
            // As Clojure writes it, which is read here as a name that starts with a bracket.
            mark = wrong.Position;
            text = "[ ] does not make a list";
            advice = "Write ( ) where other Lisps have [ ].";
        }
        else if (wrong is not null || label is not null)
        {
            if (wrong is { Position.IsKnown: true }) mark = wrong.Position;
            text = label ?? $"this is not what {name} takes";
        }
        else if (shape is not null && given < shape.Min)
        {
            title = missing;
            var next = given < shape.Parts.Length ? shape.Parts[given.Value] : null;
            text = next is null ? $"{name} needs more than this"
                : given == 0 ? $"{name} needs {Article(next)}" : $"{name} needs {Article(next)} too";
        }
        else if (shape is not null && given > shape.Max)
        {
            title = toMany;
            var extra = call![shape.Max + 1];
            if (extra.Position.IsKnown) mark = extra.Position;
            text = $"this is one more than {name} takes";
        }
        else
            text = call is null ? $"{name} was not given what it takes" : $"this is not how {name} is written";

        return new Diagnostic(title)
        {
            // A position of its own is only needed where it is not the whole form's.
            Primary = new Label(mark == at ? default : mark, text),
            ExpectedIntro = $"{name} is written:",
            Expected = written,
            Hint = advice ?? (Examples.TryGetValue(name, out var example) ? $"For example: {example}" : null)
        };

        // "a message", "an event"; a name such as .Method is left as it is.
        static string Article(string part) =>
            part.StartsWith('.') ? part
            // A parameter named by a letter, or for several things, takes no article.
            : part.Length == 1 ? $"its {part} argument"
            : part.EndsWith('s') && !part.Contains(' ') ? $"its {part}"
            : $"{("aeiou".Contains(part[0]) ? "an" : "a")} {part}";
    }

    // An error about the shape of a special form, or of one of its parts, which is underlined with the label.
    internal static EvalException Misshapen(
        string message, List form, SExprBase? wrong = null, string? label = null, string? hint = null,
        SpecialForm? descriptor = null) =>
        new(message, form.Position)
        {
            Explain = at => ExplainShape(form, at, wrong, label, descriptor) is var diagnostic && hint is not null
                ? diagnostic with { Hint = hint }
                : diagnostic
        };

    // A built-in's argument that is not the kind it takes.
    private static EvalException NotA(int argument, string name, string expected, SExprBase value, string? hint = null) =>
        EvalException.Blaming($"{name}: expected {expected}, got {value.ToSyntax()}",
            new Blame(argument, name, expected, value) { Hint = hint });

    private static PidValue ThePid(string name, IReadOnlyList<SExprBase> args, int index) =>
        args[index] as PidValue ?? throw NotA(index, name, "a pid", args[index],
            "spawn gives a pid, and whereis finds one by its registered name.");

    // The one argument of a built-in that takes a pid.
    private static PidValue OnePid(string name, IReadOnlyList<SExprBase> args) => args.Count == 1
        ? ThePid(name, args, 0)
        : throw EvalException.Misused($"{name} expects a pid");

    // The one argument of a built-in that takes a name, which is a keyword.
    private static string TheName(string name, IReadOnlyList<SExprBase> args, string usage) => args.Count == 1
        ? args[0] is KeywordValue keyword ? keyword.Name
            : throw NotA(0, name, "a keyword", args[0], "A name is a keyword, such as :logger.")
        : throw EvalException.Misused(usage);

    // What spawn, spawn-link and spawn-monitor are given to run.
    private static void RequireFunction(string name, IReadOnlyList<SExprBase> args)
    {
        if (args.Count == 0) throw EvalException.Misused($"{name} expects ({name} function argument...)");
        if (!IsFunction(args[0]))
            throw NotA(0, name, "a function", args[0],
                $"{name} calls the function itself, with the arguments after it: ({name} worker 5), not ({name} (worker 5)).");
    }
}
