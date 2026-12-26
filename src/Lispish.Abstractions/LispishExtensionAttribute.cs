namespace Lispish;

/// <summary>
/// Says that a package's assembly has an extension for the projects that reference the package. An evaluator that runs
/// such a project makes one with its public constructor, which takes nothing, and is given it as by
/// <c>Evaluator.Use</c>.
/// </summary>
/// <param name="extension">A class that implements <see cref="ILispishExtension"/>.</param>
/// <param name="adds">
/// The names that the extension adds, for an editor, which does not run it. With none listed, an editor cannot tell
/// which names are not defined.
/// </param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LispishExtensionAttribute(Type extension, params string[] adds) : Attribute
{
    /// <summary>The class of the extension.</summary>
    public Type Extension => extension;

    /// <summary>The names that the extension adds, if they are listed.</summary>
    public string[] Adds => adds;
}
