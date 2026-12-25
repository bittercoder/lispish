using System.Runtime.ExceptionServices;

namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// A special form of the language's own, with both its halves: how it is run, and how it is run where there is
    /// something in it to wait for. The second is not async. It says what it needs, and the one async method that
    /// evaluates does the waiting and calls it back, so a form adds no state machine of its own to a waiting process.
    /// An instance serves every evaluation, so it keeps nothing: what one is up to is in its <see cref="Progress"/>.
    /// </summary>
    internal abstract class KernelForm
    {
        /// <summary>Runs the form where nothing in it is waited for.</summary>
        public abstract Step Evaluate(EvalContext context, List form);

        /// <summary>
        /// Whether this is a way of writing the form that it runs itself. One that is not is run as most forms are:
        /// what its parts say is a value is waited for first.
        /// </summary>
        public virtual bool Waits(List form) => true;

        /// <summary>
        /// The first thing the form needs where there is something to wait for. It may change the scope that the form
        /// counts as being in, which errors are placed by.
        /// </summary>
        public abstract Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress);

        /// <summary>The next, given the value of what was asked for.</summary>
        public abstract Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress);

        /// <summary>Whether an error in what was asked for is to be given to <see cref="Caught"/>.</summary>
        public virtual bool Handles(in Progress progress) => false;

        /// <summary>The next, given the error that what was asked for raised.</summary>
        public virtual Wait Caught(
            Evaluator evaluator, List form, Exception error, ref Environment env, ref Progress progress)
        {
            ExceptionDispatchInfo.Throw(error);
            return default; // not reached
        }

        /// <summary>What a form's class is run with, which is more than an <see cref="EvalContext"/> gives.</summary>
        protected static (Evaluator, Environment) Reach(EvalContext context) => (context.KernelEvaluator, context.KernelScope);
    }

    /// <summary>What one evaluation of a form keeps while it waits.</summary>
    internal struct Progress
    {
        public object? State;
        public Environment? Scope;
    }

    /// <summary>
    /// What a form run in an async function comes to: its value, an expression to be evaluated in its place, or an
    /// expression whose value it is to be given.
    /// </summary>
    internal readonly struct Wait
    {
        private Wait(SExprBase expression, Environment? scope, bool resumes) =>
            (Expression, Scope, Resumes) = (expression, scope, resumes);

        public SExprBase Expression { get; }

        /// <summary>Where to evaluate the expression; null if it is the value.</summary>
        public Environment? Scope { get; }

        /// <summary>Whether the form is to be given the value of the expression.</summary>
        public bool Resumes { get; }

        public static Wait Value(SExprBase value) => new(value, null, false);

        public static Wait Tail(SExprBase expression, Environment scope) => new(expression, scope, false);

        public static Wait For(SExprBase expression, Environment scope) => new(expression, scope, true);
    }
}
