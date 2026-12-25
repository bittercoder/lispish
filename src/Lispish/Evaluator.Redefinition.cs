using System.Runtime.CompilerServices;

namespace Lispish;

public sealed partial class Evaluator
{
    // The special form that the head of a list calls where it is written: null if it names none, or if a program's own
    // definition is called in place of it. "named" is the form of that name, whichever is called.
    //
    // Not every question about a head is this one, and those that differ still do:
    //  - IsSpecialForm takes a redefined mutable-dict, mutable-set, let, cond, defclass or defmethod for the form, and
    //    only a redefinition of a form that any program may make for not.
    //  - ShapeError also leaves alone a name that the program being checked defines anywhere.
    //  - ExpandAll also takes a form that any program may redefine for a call, where a name bound around it hides it.
    //  - AwaitIn, which looks names up in no scope, takes such a form, and one any binding redefines, for a call.
    //  - defmacro and the editing tools ask only what the name is.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal SpecialForm? ResolveForm(SExprBase head, Environment env, out SpecialForm? named)
    {
        var symbol = head as Symbol;
        named = symbol is { Package: null } ? _forms.Find(symbol) : null;
        return named is not null && (named.Redefinable == Redefinition.Never || !IsRedefined(named, symbol!, env))
            ? named
            : null;
    }

    internal SpecialForm? ResolveForm(SExprBase head, Environment env) => ResolveForm(head, env, out _);

    // Whether a program's own definition is what the head of a list calls, in place of the form of that name. mutable-dict
    // and mutable-set are not reserved, so a program that has its own function of either name calls that. Nor are let,
    // cond, defclass and defmethod, for a module that defines a macro of the name.
    private static bool IsRedefined(SpecialForm form, Symbol head, Environment env) => form.Redefinable switch
    {
        Redefinition.ByAnyBinding => (head.Home ?? env).TryLookup(head.Name, out _),
        Redefinition.ByProgram => head.Position.InLibrary || (head.Home ?? env).TryLookup(head.Name, out _),
        Redefinition.ByModuleMacro => SpecialFormsRedefined && head.Home is null
            && (head.Position.IsKnown || head.Position.InLibrary)
            && env.TryLookup(head.Name, out var bound) && bound is MacroValue,
        _ => false
    };

    // Set once a module has defined a macro of a form's name, so that until then no name is looked up for it.
    internal static volatile bool SpecialFormsRedefined;
}
