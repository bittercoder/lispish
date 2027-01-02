using System.Runtime.CompilerServices;
using System.Reflection;

namespace Lispish;

// Working out what was probably meant by code that failed, to show it written correctly. All of this is done only when
// an error is shown.
public sealed partial class Evaluator
{
    private const int MaxCorrection = 80; // characters of a corrected form that is worth showing

    // A value that is written as itself.
    private static bool IsValue(SExprBase code) => ReaderFunction.IsLiteral(code);

    // (5), which was most likely meant as 5.
    private static SExprBase Unwrapped(SExprBase code) =>
        code is List { Count: 1 } list && IsValue(list.First) ? list.First : code;

    // Shows a form written correctly: as a fix, where its text is to be had, and otherwise as code to read. The intro
    // says what leads up to it, and ends with "Did you mean:".
    internal static Diagnostic Corrected(
        Diagnostic diagnostic, SourcePosition at, SExprBase written, SExprBase corrected, Confidence confidence,
        string title, string intro = "Did you mean:")
    {
        if (FixEdits.Rewrite(at, written, corrected, title, confidence) is { } fix)
            return diagnostic with { Hint = intro, Fixes = [fix] };

        var code = FixEdits.Write(corrected, SourceReading.ReaderOf(at));
        if (code.Length > MaxClauses) return diagnostic;
        return diagnostic with { Hint = $"{intro}\n\n    {code}" };
    }

    // A form whose parts are given by position, checked against what its descriptor says of them.
    internal static void CheckParts(List list, SpecialForm form, Environment env)
    {
        if (!form.Takes(list.Count - 1) || form.Words.Length > 0 && WritesAWord(list, form, env))
            throw WronglyPositioned(list, form, env);
    }

    // Whether a part's word is written where a value should be, which is reported even if there are few enough parts.
    private static bool WritesAWord(List list, SpecialForm form, Environment env)
    {
        var rest = list.Rest;
        for (var i = 0; i < form.FirstWord && !rest.IsEmpty; i++) rest = rest.Rest;
        for (; !rest.IsEmpty; rest = rest.Rest)
            if (rest.First is Symbol { Package: null } written && Among(form.Words, written.Name)
                && !env.TryLookup(written, out _))
                return true;
        return false;
    }

    // Array.IndexOf compares through a comparer, which is felt here.
    private static bool Among(string[] words, string name)
    {
        foreach (var word in words)
            if (word == name) return true;
        return false;
    }

    private static EvalException WronglyPositioned(List list, SpecialForm form, Environment env)
    {
        var head = ((Symbol)list.First).Name;
        var words = form.Parts!.Select(p => p.Word ?? p.Name).ToArray();
        var named = list.Rest.OfType<Symbol>()
            .Where(s => s.Package is null && words.Contains(s.Name) && !env.TryLookup(s, out _))
            .ToList();
        // The first part's name alone, such as test, is as likely to be a variable's.
        if (!named.Any(s => form.Parts!.Any(p => p.Word == s.Name)))
            return Misshapen(list, form);

        return new EvalException(Expects(list, form), list.Position)
        {
            Explain = _ =>
            {
                var names = named.Select(s => s.Name).Distinct().ToList();
                var kept = list.Where(item => !named.Any(n => ReferenceEquals(n, item))).ToList();
                var fits = form.Takes(kept.Count - 1);
                var are = names.Count == 1 ? "is the name of a part" : "are the names of parts";
                var diagnostic = new Diagnostic($"The parts of {head} are given by position")
                {
                    Primary = new Label(named[0].Position, $"{named[0].Name} is not a word to write"),
                    Text = $"{Suggest.Join(names)} {are} of {head}, not words to write. The parts are given by position."
                        + (fits && kept.Any(item => Unwrapped(item) != item)
                            ? " Parentheses mean a call, so a value such as 5 is written without them."
                            : "")
                };
                return fits
                    ? Corrected(diagnostic, list.Position, list, new List([.. kept.Select(Unwrapped)]),
                        Confidence.Certain, $"Take out {Suggest.Join(names)}")
                    : diagnostic;
            }
        };
    }

    // A word written in cond as if it said what a part is, or else, as other languages end with.
    private static bool IsCondWord(SExprBase code, Environment env) =>
        code is Symbol { Package: null, Name: "test" or "result" or "then" or "else" } word
        && !env.TryLookup(word, out _);

    internal static EvalException BadCond(List form, Environment env)
    {
        const string message = "cond expects pairs of a test and a result";
        return form.Rest.Any(item => IsCondWord(item, env))
            ? new(message, form.Position) { Explain = _ => ExplainCondWords(form, env, form.Position) }
            : Misshapen(message, form, form[form.Count - 1], "this test has no result");
    }

    private static Diagnostic ExplainCondWords(List form, Environment env, SourcePosition formAt)
    {
        var kept = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in form)
        {
            if (!IsCondWord(item, env)) kept.Add(Unwrapped(item));
            else if (((Symbol)item).Name == "else") kept.Add(new KeywordValue("else"));
        }

        var diagnostic = new Diagnostic("cond expects pairs of a test and a result")
        {
            Text = "cond takes a test and then its result, over and over, with no words to say which is which. "
                + "For a result when no other test is true, write :else as the last test."
        };
        return kept.Count >= 3 && kept.Count % 2 == 1
            ? Corrected(diagnostic, formAt, form, new List([.. kept]), Confidence.Certain,
                "Write the tests and results without the words")
            : diagnostic;
    }

    private const string ByPositionTitle = "Take out the names of the parameters";
    private const string ByPosition =
        "Arguments are given by position, without the names of the parameters. Did you mean:";

    // A macro's arguments are not evaluated, so names written in its call are only found out by there being too many.
    private static EvalException WithNamesHint(EvalException error, MacroValue macro, List call, Environment env)
    {
        var takes = Listed(macro.Parameters.Select(p => p.ToSyntax()));
        if (WithoutNames(call, takes, env) is not { } corrected) return error;

        return error.Placed(error.Position, Corrected(
            error.Diagnostic, call.Position, call, corrected, Confidence.Certain, ByPositionTitle, ByPosition));
    }

    // What a function takes: the names given by position, how few and how many of those it takes, and its &key names.
    private sealed record Parameters(string[] Positional, int Required, int Most, string[] Keys);

    private static Parameters Listed(IEnumerable<string> written, bool allRequired = true)
    {
        var all = written.ToArray();
        var names = all.Where(n => !n.StartsWith('&')).ToArray();
        var rest = Array.IndexOf(all, "&");
        return rest < 0
            ? new(names, allRequired ? names.Length : 0, names.Length, [])
            : new(names, rest, int.MaxValue, []);
    }

    private static Parameters? ParametersOf(Symbol head, Environment env)
    {
        if (!env.TryLookup(head, out var function)) return null;
        return function switch
        {
            ClosureValue closure => new(
                [.. closure.Parameters.Take(closure.Parameters.Length - closure.KeyCount)],
                closure.Required,
                closure.IsVariadic ? int.MaxValue : closure.Parameters.Length - closure.KeyCount,
                [.. closure.Parameters.Skip(closure.Parameters.Length - closure.KeyCount)]),
            MacroValue macro => Listed(macro.Parameters.Select(p => p.ToSyntax())),
            GenericFunction { Parameters: { } written } => Listed(
                written.Select(p => p is List { Count: 2 } typed ? typed[0].ToSyntax() : p.ToSyntax())),
            BuiltinFunction { Signature: { } signature } => Listed([.. signature.Words.SelectMany(w => w.StartsWith("& ", StringComparison.Ordinal) ? new[] { "&", w[2..] } : [w])]),
            BuiltinFunction when env.TryLookupType(head.Name, out var record) => Listed(record.Fields),
            _ => null
        };
    }

    // What may take the arguments of a call, and how many items come before them: one of these, or for a .NET member,
    // each of those with its name.
    private (string Called, int Skip, IEnumerable<Parameters> Takes)? Called(
        List call, Environment env, MethodTarget? target = null)
    {
        if (call.First is not Symbol head) return null;

        if (CallsNew(head, env) && call.Count > 1 && TypeNamedBy(call[1], env) is { } made)
            return ($"new {call[1].ToSyntax()}", 2, made.GetConstructors().Select(Reflected));

        if (head.Package is { } package && DotNet.TryFindType(ExpandTypeName(package, head, env), out var type))
            return (head.ToSyntax(), 1, StaticMethods(type, WithoutTypeArguments(head.Name)));

        if (head.Package is null && head.Name.StartsWith('.') && call.Count > 1)
        {
            // What was found by evaluating is for the call that was being made, which may not be the one in the source.
            var of = target is { } found && head.Equals(found.Method) && call[1].Equals(found.Written)
                ? found.Type
                : TypeOfTarget(call[1], env);
            if (of is not null) return (head.ToSyntax(), 2, DotNet.InstanceMethods(of, WithoutTypeArguments(head.Name[1..])).Select(Reflected));
        }

        return ParametersOf(head, env) is { } takes ? (head.ToSyntax(), 1, [takes]) : null;
    }

    private bool CallsNew(SExprBase head, Environment env) => Meaning(head, env)?.Form?.Name == "new";

    private static Type? TypeNamedBy(SExprBase code, Environment env) =>
        code is Symbol name && DotNet.TryFindType(ExpandTypeName(name.ToSyntax(), name, env), out var type) ? type : null;

    // The type of what a member is called on, where that is known without evaluating anything.
    private Type? TypeOfTarget(SExprBase code, Environment env) => code switch
    {
        StringValue => typeof(string),
        Symbol name when env.TryLookup(name, out var value) => value switch
        {
            StringValue => typeof(string),
            DotNetObject { Value: { } inner } => inner.GetType(),
            _ => null
        },
        List { Count: > 1 } made when CallsNew(made.First, env) => TypeNamedBy(made[1], env),
        _ => null
    };

    // Empty<System.Int32> is the method Empty.
    private static string WithoutTypeArguments(string name) =>
        TypeNames.TrySplitGeneric(name, out var definition, out _) ? definition[..definition.IndexOf('<')] : name;

    private static IEnumerable<Parameters> StaticMethods(Type type, string name) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name).Select(Reflected);

    private static Parameters Reflected(MethodBase method)
    {
        var all = method.GetParameters();
        var names = all.Select(p => p.Name ?? "").ToArray();
        var spread = all.Length > 0 && all[^1].IsDefined(typeof(ParamArrayAttribute));
        return new(names, all.Count(p => !p.IsOptional) - (spread ? 1 : 0), spread ? int.MaxValue : all.Length, []);
    }

    // A name that was written in a call as if to say which parameter a value is for.
    private Diagnostic? ExplainParameterName(
        string name, Environment env, SourcePosition at, MethodTarget? target)
    {
        if (EnclosingForms(at) is not [var call, ..] || Called(call, env, target) is not var (called, skip, all)) return null;

        var takes = all.ToList();
        var named = takes.Where(t => t.Positional.Contains(name) || t.Keys.Contains(name)).ToList();
        if (named.Count == 0) return null;

        var diagnostic = new Diagnostic("Unbound symbol")
        {
            Primary = new Label(default, $"nothing is named {name}"),
            Text = $"{name} is the name of a parameter of {called}, not something to write before its "
                + (named[0].Keys.Contains(name)
                    ? $"value. It is an &key parameter, so write :{name}."
                    : "value. Arguments are given by position.")
        };

        // Of a member with several methods, the first that the values would fit.
        return named.Select(t => WithoutNames(call, t, env, skip)).FirstOrDefault(c => c is not null) is { } corrected
            ? Corrected(diagnostic, at.Moved(call.Position.Line, call.Position.Column), call, corrected,
                takes.Count == 1 ? Confidence.Certain : Confidence.Likely, ByPositionTitle)
            : diagnostic;
    }

    // The call with each parameter's name taken from before its value, or changed to a keyword for &key. It is only
    // given if every name was where its value would then go, and the number of arguments is one the function takes.
    private static List? WithoutNames(List call, Parameters takes, Environment env, int skip = 1)
    {
        var items = call.ToArray();
        var kept = items.Take(skip).ToList();
        var (positional, changed) = (0, false);

        bool Names(SExprBase item, string[] names) =>
            item is Symbol { Package: null } symbol && names.Contains(symbol.Name) && !env.TryLookup(symbol, out _);

        for (var i = skip; i < items.Length; i++)
        {
            var followed = i + 1 < items.Length && !Names(items[i + 1], takes.Positional);
            if (followed && Names(items[i], takes.Keys))
            {
                kept.Add(new KeywordValue(((Symbol)items[i]).Name));
                kept.Add(Unwrapped(items[++i]));
                changed = true;
                continue;
            }

            if (followed && Names(items[i], takes.Positional))
            {
                if (positional >= takes.Positional.Length || takes.Positional[positional] != ((Symbol)items[i]).Name)
                    return null;
                changed = true;
                continue;
            }

            if (Names(items[i], takes.Positional)) return null;
            kept.Add(Unwrapped(items[i]));
            positional++;
        }

        if (!changed || positional < takes.Required || positional > takes.Most) return null;
        return new List([.. kept]);
    }

    // Names that are also variables are evaluated like any argument, so only their number gives them away. Each
    // parameter's name has to be there before a value, in order, for this to be what was meant.
    private static (List Call, List Corrected)? NamedInPairs(string signature, SourcePosition at)
    {
        // With one pair, a variable that is passed first looks just the same, so there have to be two.
        if (EnclosingForms(at, itself: true) is not [var call, ..] || call.Count < 5 || call.Count % 2 == 0)
            return null;

        List taken;
        try
        {
            if (Parser.ParseAll(signature) is not [List read] || call.Count != 2 * read.Count - 1) return null;
            taken = read;
        }
        catch (ParseException)
        {
            return null; // a default, such as a function, may be shown as what cannot be read
        }

        var (names, items) = (taken.ToArray(), call.ToArray());
        var values = new System.Collections.Generic.List<SExprBase> { items[0] };
        for (var i = 1; i < names.Length; i++)
        {
            if (names[i] is not Symbol name || !name.Equals(items[2 * i - 1]) || name.Equals(items[2 * i])) return null;
            values.Add(Unwrapped(items[2 * i]));
        }

        return (call, new List([.. values]));
    }

    // Each error that is explained asks for the forms around it, and a check of a long program may explain many.
    private static readonly ConditionalWeakTable<SourceText, IReadOnlyList<SExprBase>> ReadForFixes = [];

    // The lists, as they are in the source, around what is at a position, the innermost first. The first has it as one
    // of its items. There are none if the source is not kept.
    private static System.Collections.Generic.List<List> EnclosingForms(SourcePosition at, bool itself = false)
    {
        var found = new System.Collections.Generic.List<List>();
        if (!at.IsKnown || at.IsHeldInString || SourceStore.Find(at) is not { } source) return found;

        try
        {
            foreach (var expression in ReadForFixes.GetValue(source, static s => SourceReading.ReadAll(s.Text)))
                if (Holds(expression)) break;
        }
        catch (ParseException)
        {
            // What does not parse has no forms to show.
        }

        return found;

        bool Holds(SExprBase code)
        {
            if (BindingList.Items(code) is not { } list) return false;
            if (itself && list.Position.Line == at.Line && list.Position.Column == at.Column)
            {
                found.Add(list);
                return true;
            }

            foreach (var item in list)
            {
                if ((itself || item.Position.Line != at.Line || item.Position.Column != at.Column) && !Holds(item)) continue;
                found.Add(list);
                return true;
            }

            return false;
        }
    }
}
