namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// Told of each raise-error, check-on-error and throw as it raises, with the form and the error. The tests of error
    /// messages use it to see which raises in the libraries they reach.
    /// </summary>
    internal Action<List, EvalException>? Raising { get; set; }

    internal EvalException Observed(List form, EvalException error)
    {
        Raising?.Invoke(form, error);
        return error;
    }
}
