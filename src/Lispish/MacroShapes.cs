using System.Runtime.CompilerServices;

namespace Lispish;

// The shapes that macros declare, as the tools find them: by reading code, without running any of it.
internal static class MacroShapes
{
    // An editor asks of the same text many times over, so what it declares is kept for as long as the text is.
    private static readonly ConditionalWeakTable<string, Dictionary<string, Evaluator.SpecialForm?>> Texts = [];

    private static readonly Lazy<Dictionary<string, Evaluator.SpecialForm?>> OfCore =
        new(() => Declared(Core.Definitions));

    /// <summary>The shape that a macro of the core library declares, or null.</summary>
    public static Evaluator.SpecialForm? OfLibrary(string name) => OfCore.Value.GetValueOrDefault(Evaluator.Unprefixed(name));

    /// <summary>Whether a name is that of a macro of the library that declares a shape, with no string made of it.</summary>
    public static bool IsLibrary(ReadOnlySpan<char> name)
    {
        if (name.StartsWith(Evaluator.OriginalPrefix)) name = name[Evaluator.OriginalPrefix.Length..];
        return OfCore.Value.GetAlternateLookup<ReadOnlySpan<char>>().ContainsKey(name);
    }

    /// <summary>
    /// The macros that a text defines at its top level, each with the shape it declares, or null for one that declares
    /// none or does so wrongly. The text need not parse as a whole.
    /// </summary>
    public static Dictionary<string, Evaluator.SpecialForm?> In(string text, Syntax? syntax = null) =>
        Texts.GetValue(text, t =>
        {
            var forms = new List<SExprBase>();
            if (t.Contains("defmacro", StringComparison.Ordinal))
                foreach (var node in (syntax ?? Syntax.Of(t)).Top)
                {
                    var written = t.AsSpan(node.Start, Math.Min(node.End, t.Length) - node.Start);
                    if (!written.StartsWith("(defmacro", StringComparison.Ordinal)) continue;
                    try
                    {
                        // Not stored: an editor asks of every version of a text, which would push real sources out.
                        forms.AddRange(SourceReading.ReadAll(written.ToString(), start: SourceReading.At(t, node.Start)).Forms);
                    }
                    catch (ParseException)
                    {
                    }
                }

            return Declared(forms);
        });

    /// <summary>The same, of code that has been parsed.</summary>
    public static Dictionary<string, Evaluator.SpecialForm?> Declared(IEnumerable<SExprBase> forms)
    {
        var found = new Dictionary<string, Evaluator.SpecialForm?>(StringComparer.Ordinal);
        foreach (var form in forms)
        {
            if (form is not List { Count: >= 4, First: Symbol { Package: null } head } list
                || !Evaluator.Is(head, "defmacro") || list[1] is not Symbol { Package: null } name)
                continue;
            try
            {
                found[name.Name] = Read(list);
            }
            catch (EvalException)
            {
                found[name.Name] = null;
            }
        }

        return found;
    }

    /// <summary>The shape that a (defmacro ...) form declares, raising what running it would of the declaration.</summary>
    public static Evaluator.SpecialForm? Read(List form, bool declareIsOwn = false)
    {
        if (form.Count < 4 || form[1] is not Symbol { Package: null } name || DefmacroForm.Parameters(form[2]) is not { } parameters) return null;
        var body = form.Rest.Rest.Rest;
        var doc = Evaluator.TakeDoc(ref body);
        return MacroShape.Take(name, parameters, ref body, doc, declareIsOwn, out _)?.Value;
    }
}
