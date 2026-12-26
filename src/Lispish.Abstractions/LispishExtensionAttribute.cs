namespace Lispish;

/// <summary>
/// Says that a package's assembly has an extension for the projects that reference the package. An evaluator that runs
/// such a project makes one with its public constructor, which takes nothing, and is given it as by
/// <c>Evaluator.Use</c>.
/// </summary>
/// <param name="extension">A class that implements <see cref="ILispishExtension"/>.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LispishExtensionAttribute(Type extension) : Attribute
{
    /// <summary>The class of the extension.</summary>
    public Type Extension => extension;
}
