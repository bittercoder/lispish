using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>Runs a special form, which is given as it is written, its head included.</summary>
internal delegate Step FormEvaluation(EvalContext context, List form);

/// <summary>Raises the error for how a special form is written, without evaluating anything.</summary>
internal delegate void FormCheck(EvalContext context, List form);

// EvalContext members for built-in forms. Extensions only get the public ones, in Lispish.Abstractions.
internal static partial class CoreEvalContext
{
    extension(EvalContext context)
    {
        // Unsafe.As because only this assembly creates an EvalContext, and every step of a form reads it.
        private Evaluator Evaluator => Unsafe.As<Evaluator>(context.Owner);

        /// <summary>The scope the form is written in.</summary>
        internal Environment WrittenIn => Unsafe.As<Environment>(context.Scope);

        internal SExprBase Check(SExprBase form) => context.Evaluator.CheckForm(form, context.WrittenIn);

        internal SExprBase Expect(SExprBase type, SExprBase value) => context.Evaluator.Expect(type, value, context.WrittenIn);
        internal bool HasOwnConversions => context.Evaluator.HasConversions;
        internal bool TryOwnConversion(Symbol type, SExprBase value, SourcePosition at, out SExprBase made) =>
            context.Evaluator.TryOwnConversion(type, value, context.WrittenIn, at, out made);
        internal bool Matches(SExprBase type, SExprBase value) => context.Evaluator.MatchesType(type, value, context.WrittenIn);
        internal SExprBase Explain(SExprBase type, SExprBase value) => context.Evaluator.Explain(type, value, context.WrittenIn);
        internal bool FitsType(SExprBase type, SExprBase other) => context.Evaluator.FitsType(type, other, context.WrittenIn);

        internal SExprBase Infer(SExprBase expression) => context.Evaluator.Infer(expression, context.WrittenIn);
        internal SExprBase Unknowns(Symbol? module) => context.Evaluator.Unknowns(module, context.WrittenIn);
        internal SExprBase StrictCheck(Symbol? module, SourcePosition at) =>
            context.Evaluator.StrictCheck(module, context.WrittenIn, at);
        internal void RequireLanguagePlace(List form) => context.Evaluator.RequireLanguagePlace(form, context.WrittenIn);

        /// <summary>The value of an expression in this scope.</summary>
        internal SExprBase Eval(SExprBase expression) => context.Evaluator.Eval(expression, context.WrittenIn);

        /// <summary>Has an expression evaluated in this scope, in place of the form.</summary>
        internal Step Tail(SExprBase expression) => new(expression, context.WrittenIn);

        /// <summary>Evaluates a body, the last of it in place of the form. An empty one gives nil.</summary>
        internal Step TailBody(List body) => context.Tail(context.Evaluator.EvalAllButLast(body, context.WrittenIn));

        /// <summary>Evaluates a body and gives the value of the last of it. An empty one gives nil.</summary>
        internal SExprBase EvalBody(List body) => context.Eval(context.Evaluator.EvalAllButLast(body, context.WrittenIn));

        /// <summary>
        /// Binds a name in this scope, as define does. For a name that only the form's own parts see, bind it in a
        /// <see cref="Child"/>.
        /// </summary>
        internal void Bind(Symbol name, SExprBase value) => context.Evaluator.BindIn(name, value, context.Scope);

        internal bool Hides(string name) => context.Evaluator.HidesBuiltIn(name, context.WrittenIn);

        // Whether a name stands for something where it is written, which for one from a macro's template is the macro's
        // scope: a binding, or a form.
        internal bool Means(Symbol name) =>
            (name.Home ?? context.WrittenIn).TryLookup(name, out _) || context.Evaluator.FormOf(name) is not null;

        /// <summary>The error for a form that is not written as it should be. The wrong part, if given, is underlined, and a hint says what to do.</summary>
        internal EvalException Misshapen(
            string message, List form, SExprBase? wrong = null, string? label = null, string? hint = null) =>
            Evaluator.Misshapen(message, form, wrong, label, hint,
                descriptor: form is { IsEmpty: false, First: Symbol head } ? context.Evaluator.FormOf(head) : null);

        /// <summary>
        /// Raises the error for a form with more or fewer parts than the descriptor says, or with a part's word written
        /// where its value goes.
        /// </summary>
        internal void CheckParts(List form, Evaluator.SpecialForm descriptor) =>
            Evaluator.CheckParts(form, descriptor, context.WrittenIn);

        /// <summary>A sequence that is produced when it is first read, counting towards the call depth.</summary>
        internal SExprBase Defer(Func<ISequence> produce, SourcePosition at) => context.Evaluator.Defer(produce, at);
    }
}
