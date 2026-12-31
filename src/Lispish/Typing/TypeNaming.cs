namespace Lispish;

// The names that types are given: two that are one, one that hides a built-in type, and C#'s spellings.
internal static class TypeNaming
{
    /// <summary>
    /// Whether two names of types are of different .NET types. A class that the program made is not one here, as making
    /// it again gives another.
    /// </summary>
    public static bool Clash(string first, string second) =>
        DotNet.TryFindType(first, out var one) && DotNet.TryFindType(second, out var other)
        // One name serves the generic types of different arities, as Task does Task<T>.
        && one != other && Bare(one) != Bare(other) && !DotNet.IsProgramMade(one) && !DotNet.IsProgramMade(other);

    /// <summary>The error of importing a type by a name that another has been given.</summary>
    /// <param name="name">The name both are given.</param>
    /// <param name="written">The type of the second import, where it is written by itself, so that <c>:as</c> can follow it.</param>
    public static EvalException Clashing(string name, string taken, string full, Symbol written, bool alone)
    {
        var message = $"import: {name} is already the name of {Shown(taken)}";
        var parts = full.Split('<')[0].Split('.', '+');
        var other = (parts.Length > 1 ? parts[^2] : "Other") + name;
        return new EvalException(message, written.Position)
        {
            Explain = _ => new Diagnostic("Two types with one name")
            {
                Primary = new Label(default, $"this is {name} too"),
                Hint = $"Give one of them another name, as in (import {Shown(full)} :as {other}).",
                Fixes = alone && written.Position is { IsKnown: true } at
                        && FixEdits.Insert(at.Moved(at.Line, at.Column + written.Name.Length), $" :as {other}",
                            $"Import it as {other}", Confidence.Likely) is { } fix
                    ? [fix] : []
            }
        };
    }

    /// <summary>Whether a name given to a type hides a built-in type that is not that type.</summary>
    public static bool Hides(string name, string? full) =>
        BuiltInType.All.ContainsKey(name) && full != name && full != "System." + name;

    public static string HidingMessage(string name) =>
        $"'{name}' hides the built-in type {name} here; lispish/{name} is still the built-in one";

    private static string? Bare(Type type) => type.FullName?.Split('`', '[')[0];

    private static string Shown(string full) => full.Split('`')[0];
}
