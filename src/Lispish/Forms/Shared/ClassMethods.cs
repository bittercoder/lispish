namespace Lispish;

/// <summary>What the forms that are written in the methods of a class ask of it.</summary>
internal static class ClassMethods
{
    internal static Type Enclosing(List form, Environment env, string what) =>
        env.Class?.Type ?? throw new EvalException($"{what} can only be used in the methods of a class", form.Position);
}
