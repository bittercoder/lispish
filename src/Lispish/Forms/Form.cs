namespace Lispish;

/// <summary>
/// A special form of the language's own, one class to each: what it is, which <see cref="Describe"/> says, how it is run,
/// and what an editor checks of it. One instance serves every evaluation in every evaluator, so it keeps nothing.
///
/// A form that derives from this alone is given no more than an <see cref="EvalContext"/> gives, and is run in an async
/// function as its parts say: what is a value is waited for first. A <see cref="KernelForm"/> can reach the evaluator, and
/// a <see cref="WaitingForm"/> says for itself what it waits for.
/// </summary>
internal abstract class Form(string name)
{
    private Evaluator.SpecialForm? _descriptor;

    public string Name { get; } = name;

    /// <summary>Whether nothing else may be called by its name.</summary>
    public bool Reserved { get; } = Evaluator.ReservedNames.Contains(name);

    private volatile bool _mayBeShadowed;

    /// <summary>
    /// Whether something has been bound to its name, anywhere, so that a list that starts with the name has to be
    /// looked up to know whether it is this form. It is never set for a reserved name.
    /// </summary>
    internal bool MayBeShadowed
    {
        get => _mayBeShadowed;
        set => _mayBeShadowed = value;
    }

    /// <summary>What a <see cref="FormRegistry"/> holds for it.</summary>
    public Evaluator.SpecialForm Descriptor => _descriptor ??= Describe() with { Form = this };

    /// <summary>How it is written and what it does, and what else is said of it apart from how it is run.</summary>
    protected abstract Evaluator.SpecialForm Describe();

    /// <summary>Runs the form where nothing in it is waited for.</summary>
    public abstract Step Evaluate(EvalContext context, List form);
}
