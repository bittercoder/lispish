namespace Lispish;

// A special form or a built-in written with a part missing, to spare or of the wrong kind: which part, what it takes and
// an example. All of it is worked out only when the error is shown.
public sealed partial class Evaluator
{
    // How few and how many parts there are of what is not a special form, and the names of the first of them.
    private sealed record Shape(string[] Parts, int Min, int Max, string? Written = null);

    private const int Any = int.MaxValue;

    // A special form is described by its descriptor, so only what is not one is here.
    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["catch"] = new(["type", "name", "body"], 3, Any, "(catch type name body...)"),
        ["load"] = new(["path"], 1, 1, "(load \"path\")"),
        ["package"] = new(["id", "version"], 2, 2, "(package \"id\" \"version\")"),
    };

    // What to write, for those of them and of the built-ins that are easiest to get wrong.
    private static readonly Dictionary<string, string> Examples = new()
    {
        ["send"] = "(send worker :go)",
        ["spawn"] = "(spawn worker 5), where worker is a function",
        ["spawn-link"] = "(spawn-link worker 5), where worker is a function",
        ["spawn-monitor"] = "(spawn-monitor worker 5), where worker is a function",
        ["register"] = "(register :logger (self))",
        ["exit"] = "(exit :normal), or (exit worker :shutdown)",
        ["timeout"] = "(timeout 200)",
        ["map"] = "(map inc (list 1 2 3))",
        ["catch"] = "(catch System.Exception e (.Message e))",
    };

    /// <summary>Calls that show how a name is used, one to a line if there are several; null if none is written.</summary>
    internal string? ExampleOf(string name)
    {
        var own = TakenInSession(name);
        var written = (own ? null : Usages.GetValueOrDefault(name))
            ?? FormOf(name)?.Example
            ?? (TryGlobalValue(name, out var value) && value is MacroValue { Shape: { } shape }
                ? MacroShape.Named(shape, name).Example
                : null)
            ?? (own ? null : Examples.GetValueOrDefault(name));
        return written?.Split(", where ")[0].Replace(", or (", "\n(").Replace(") or (", ")\n(");
    }

    internal static IEnumerable<string> OtherShapeNames => Shapes.Keys.Concat(Examples.Keys);

    private static Shape? ShapeOf(SpecialForm form) =>
        (form.Arity?.Names ?? form.Parts?.Where(p => p.Positional).Select(p => p.Name).ToArray()) is { } names
            ? new(names, form.Fewest, form.Most)
            : null;

    // An error about a special form. The wrong part, if there is one, is underlined.
    // A form that an evaluator has been given is not among those of the language, so is passed in by what knows it.
    private static Diagnostic ExplainShape(
        List form, SourcePosition at, SExprBase? wrong, string? label, SpecialForm? descriptor = null)
    {
        var name = form.First is Symbol head ? head.Name : "this";
        descriptor ??= SpecialFormOf(name);
        var shape = descriptor is null ? Shapes.GetValueOrDefault(name) : ShapeOf(descriptor);
        var written = shape?.Written ?? descriptor?.Signature ?? $"({name} ...)";
        var example = descriptor?.Example ?? Examples.GetValueOrDefault(name);
        return ExplainShape(form, at, name, written, shape, example, "Missing part", "Too many parts", wrong, label);
    }

    // An error about the number of arguments of a built-in, whose signature says how many it takes.
    private static Diagnostic ExplainShape(List? call, SourcePosition at, BuiltinFunction builtin) =>
        ExplainShape(call, at, builtin.Name, builtin.Signature ?? "& args");

    private static Diagnostic ExplainShape(List? call, SourcePosition at, string function, string signature)
    {
        var name = call?.First is Symbol head ? head.Name : function;
        var written = Written(name, signature);
        const string count = "Wrong number of arguments";
        // apply's signature does not say that the last of its arguments, the list, has to be there.
        var shape = function == "apply" ? new Shape(["function", "list"], 2, Any) : ShapeOf(signature);
        // Keys and values come in pairs, so with one over it is the last key that lacks its value.
        var unpaired = call is not null && signature.EndsWith("keys-and-values", StringComparison.Ordinal)
            && call.Count - 1 > shape.Min && (call.Count - 1 - shape.Min) % 2 == 1;
        return ExplainShape(call, at, name, written, shape, Examples.GetValueOrDefault(name), count, count,
            unpaired ? call![call.Count - 1] : null, unpaired ? "this key has no value" : null);
    }

    private static string Written(string name, string signature) =>
        signature.Length == 0 ? $"({name})" : $"({name} {signature})";

    // "(if test then [else])" is "(if test then) or (if test then else)" in a message.
    private static string WaysToWrite(string signature)
    {
        var at = signature.IndexOf(" [", StringComparison.Ordinal);
        return at < 0 || !signature.EndsWith("])", StringComparison.Ordinal) || signature.IndexOf('[', at + 2) >= 0
            ? signature
            : $"{signature[..at]}) or {signature[..at]} {signature[(at + 2)..^2]})";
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
            if (word is "&" || word.TrimEnd(']').EndsWith("...", StringComparison.Ordinal)) rest = true;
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
        string? example, string missing, string toMany, SExprBase? wrong, string? label)
    {
        var given = call is null ? (int?)null : call.Count - 1;
        var title = "Wrong part";
        var mark = at;
        string text;
        string? advice = null;
        if (wrong is not null || label is not null)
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

        // A position of its own is only needed where it is not the whole form's.
        return WrittenAs(title, name, written, new Label(mark == at ? default : mark, text),
            advice ?? (example is null ? null : $"For example: {example}"));

        // "a message", "an event"; a name such as .Method is left as it is.
        static string Article(string part) =>
            part.StartsWith('.') ? part
            // A parameter named by a letter, or for several things, takes no article.
            : part.Length == 1 ? $"its {part} argument"
            : part.EndsWith('s') && !part.Contains(' ') ? $"its {part}"
            : $"{("aeiou".Contains(part[0]) ? "an" : "a")} {part}";
    }

    // What every form that is not written as it should be shows: what is wrong, and how it is written.
    internal static Diagnostic WrittenAs(string title, string name, string written, Label primary, string? hint) =>
        new(title) { Primary = primary, ExpectedIntro = $"{name} is written:", Expected = written, Hint = hint };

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

    // The same for a form whose message is only how it is written.
    private static EvalException Misshapen(List form, SpecialForm descriptor) =>
        Misshapen(Expects(form, descriptor), form, descriptor: descriptor);

    private static string Expects(List form, SpecialForm descriptor) =>
        $"{((Symbol)form.First).Name} expects {WaysToWrite(descriptor.Signature)}";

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
        if (!IsCallable(args[0]))
            throw NotA(0, name, "a function", args[0],
                $"{name} calls the function itself, with the arguments after it: ({name} worker 5), not ({name} (worker 5)).");
    }
}
