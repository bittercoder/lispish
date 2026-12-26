namespace Lispish;

/// <summary>
/// A special form: what receives the code that was written rather than the values it comes to. The language's own forms
/// and those that .NET code gives an evaluator, as a <see cref="NativeForm"/>, are all forms, so an evaluator, an editor
/// and an error treat them alike.
/// </summary>
public abstract class Form
{
    // Only Lispish says what kinds of form there are, so that what a form is can grow without breaking one.
    private protected Form()
    {
    }

    /// <summary>The name it is called by.</summary>
    public abstract string Name { get; }
}
