global using KernelForm = Lispish.CoreEvalContext.KernelForm;

namespace Lispish;

internal static partial class CoreEvalContext
{
    /// <summary>
    /// Base class for built-in forms that need the evaluator itself. Nested in <see cref="CoreEvalContext"/> so that it
    /// can read the private members.
    /// </summary>
    internal abstract class KernelForm(string name) : BuiltInForm(name)
    {
        /// <summary>The evaluator running the form, and the scope it is written in.</summary>
        protected static (Evaluator, Environment) Reach(EvalContext context) => (context.Evaluator, context.WrittenIn);
    }
}
