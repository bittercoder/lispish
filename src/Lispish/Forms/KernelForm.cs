global using KernelForm = Lispish.CoreEvalContext.KernelForm;

namespace Lispish;

internal static partial class CoreEvalContext
{
    /// <summary>
    /// A form that is never anyone's but the language's, which may reach past what a context gives, to the evaluator.
    /// It is nested here so that nothing else can: the way from a context to the evaluator is private to this class.
    /// </summary>
    internal abstract class KernelForm(string name) : BuiltInForm(name)
    {
        /// <summary>The evaluator running the form, and the scope it is written in.</summary>
        protected static (Evaluator, Environment) Reach(EvalContext context) => (context.Evaluator, context.WrittenIn);
    }
}
