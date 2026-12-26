using System.Collections.Frozen;
using System.Runtime.CompilerServices;

namespace Lispish;

// Which names are the language's for good, and what the head of a list calls where it is written. But for the reserved
// names, a special form is bound like any other name: a definition, a local or a parameter hides it in its scope, and
// lisp/name still reaches it.
public sealed partial class Evaluator
{
    /// <summary>The names that nothing else may be called.</summary>
    // Made when first asked for, as the forms ask while they are made, which may be before this file's statics are.
    internal static FrozenSet<string> ReservedNames => field ??= FrozenSet.Create(StringComparer.Ordinal,
        "quote", "quasiquote", "unquote", "unquote-splicing", "module", "needs", "if", "do", "define", "set!", "lambda",
        "defmacro", "try", "throw", "await", "require", "import");

    /// <summary>Written before a name, the one the language gives it, whatever a program calls by it.</summary>
    internal const string OriginalPrefix = "lisp/";

    internal static bool IsOriginal(ReadOnlySpan<char> name) =>
        name.Length > 5 && name[4] == '/' && name.StartsWith(OriginalPrefix, StringComparison.Ordinal);

    /// <summary>Whether nothing else may be called by a name: one of the reserved ones, or any that starts lisp/.</summary>
    internal static bool IsReserved(string name) =>
        name.StartsWith(OriginalPrefix, StringComparison.Ordinal) || ReservedNames.Contains(name);

    /// <summary>What is said of binding such a name, in a line.</summary>
    internal static string ReservedMessage(string name) => name.StartsWith(OriginalPrefix, StringComparison.Ordinal)
        ? $"{name} is a reserved name: names that start {OriginalPrefix} are the language's own"
        : $"{name} is a reserved name, so nothing else can be called it";

    /// <summary>A name without the lisp/ before it, if it has that.</summary>
    internal static string Unprefixed(string name) => IsOriginal(name) ? name[OriginalPrefix.Length..] : name;

    /// <summary>Whether a symbol is a reserved name, written as it is or with lisp/ before it.</summary>
    internal static bool Is(SExprBase code, string reserved) =>
        code is Symbol { Package: null } symbol
        && (symbol.Name == reserved || IsOriginal(symbol.Name) && symbol.Name.AsSpan(5).SequenceEqual(reserved));

    /// <summary>
    /// What the head of a list calls where it is written: the special form, or null if it names none, or if something
    /// else that is bound to the name is called in place of it.
    /// </summary>
    /// <param name="locals">
    /// The names that whoever is reading the code knows to be bound around it, which are in no scope yet.
    /// </param>
    /// <param name="named">The form of that name, whichever is called.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal SpecialForm? Meaning(SExprBase head, Environment env, IReadOnlySet<string>? locals, out SpecialForm? named)
    {
        var symbol = head as Symbol;
        named = symbol is { Package: null } ? _forms.Find(symbol) : null;
        // A call of a function, and one of the language's forms whose name nothing has been bound to and around which
        // nothing is known to be, which are nearly every list, need nothing looked up.
        return named is null
               || named.Form is { } own && (own.Reserved || locals is null && !_boundForms.Has(symbol!.FormId))
            ? named
            : MeaningOfBound(named, symbol!, env, locals);
    }

    // The same where something else may be called by the form's name.
    private SpecialForm? MeaningOfBound(SpecialForm form, Symbol head, Environment env, IReadOnlySet<string>? locals)
    {
        if (form.Form is not { Reserved: true } && locals is not null && IsHiddenBy(head, locals)) return null;
        if (form.Form is not null && !_boundForms.Has(head.FormId)) return form;
        return IsShadowed(form, head, env) ? null : form;
    }

    internal SpecialForm? Meaning(SExprBase head, Environment env, IReadOnlySet<string>? locals = null) =>
        Meaning(head, env, locals, out _);

    // A name written in a template means what it did there, whatever is bound around it now.
    private static bool IsHiddenBy(Symbol head, IReadOnlySet<string> locals) =>
        head.Home is null && locals.Contains(head.Name);

    // A name written in a template means what it did where the macro was written. The code of the libraries was not
    // written with a host's forms in view, so never calls one.
    private static bool IsShadowed(SpecialForm form, Symbol head, Environment env)
    {
        if (form.FromHost) return head.Position.InLibrary || (head.Home ?? env).TryLookup(head.Name, out _);
        return !IsOriginal(head.Name) && (head.Home ?? env).TryLookup(head, out _);
    }

    /// <summary>Raises the error for binding a name that is the language's.</summary>
    internal static void RequireUnreserved(string name, SourcePosition at)
    {
        if (IsReserved(name)) throw ReservedName(name, at);
    }

    // The same for set!, which may run many times over, so is answered from what the symbol remembers.
    internal static void RequireAssignable(Symbol name)
    {
        if (IsOriginal(name.Name) || CoreForms.Find(name) is { Form.Reserved: true }) throw ReservedName(name.Name, name.Position);
    }

    // Apart, so that nothing is allocated for a name that is not reserved.
    private static EvalException ReservedName(string name, SourcePosition at)
    {
        var original = IsOriginal(name);
        var bare = Unprefixed(name);
        return new EvalException(ReservedMessage(name), at)
        {
            Explain = _ => new Diagnostic("Reserved name")
            {
                Primary = new Label(default, original
                    ? $"names that start {OriginalPrefix} are the language's own"
                    : $"{name} cannot be defined or bound"),
                Text = original
                    ? $"{name} means the {bare} that the language gives, so nothing else can be called it."
                    : $"{name} always means what the language says it does, unlike most built-in names.",
                Hint = $"Call it something else, such as my-{bare}."
            }
        };
    }
}
