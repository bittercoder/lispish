using P = Lispish.CoreFormParts;

namespace Lispish;

// (raise-error message option...) raises an error with the parts of a diagnostic. One that blames a parameter is shown
// at what the caller wrote for that argument, which the function's scope remembers, so a call that succeeds does
// nothing more for it. check-arg, in lib/core, names the usual requirement.
public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> RaisingForms => new()
    {
        ["raise-error"] = new RaiseErrorForm().Descriptor,
        ["check-on-error"] = new CheckOnErrorForm().Descriptor
    };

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
