namespace Lispish;

// (mutable-dict [(KeyType ValueType)] (key value)...) makes a .NET Dictionary, and (mutable-set [Type] item...) a HashSet. With
// no types written, they are those all the keys, values or items share, or else object.
public sealed partial class Evaluator
{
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
