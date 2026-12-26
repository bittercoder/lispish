global using KernelForm = Lispish.EvalContext.KernelForm;

namespace Lispish;

public readonly partial struct EvalContext
{
    /// <summary>
    /// A form that is never anyone's but the language's, which may reach past what a context gives, to the evaluator.
    /// It is nested here so that nothing else can: what a context holds is private to it.
    /// </summary>
    internal abstract class KernelForm(string name) : BuiltInForm(name)
    {
        /// <summary>The evaluator running the form, and the scope it is written in.</summary>
        protected static (Evaluator, Environment) Reach(EvalContext context) => (context._evaluator, context._scope);
    }
}
