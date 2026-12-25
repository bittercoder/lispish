namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>(if test then [else]) evaluates the test and carries on with the branch it takes.</summary>
    internal sealed class IfForm : KernelForm
    {
        public override Step Evaluate(EvalContext context, List form) =>
            context.Tail(ControlForms.Branch(form, context.Eval(form[1])));

        public override Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress) =>
            Wait.For(form[1], env);

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
            Wait.Tail(ControlForms.Branch(form, value), env);
    }

    /// <summary>
    /// (and expr...) and (or expr...) stop at the first value that decides the answer, which is false for "and" and
    /// true for "or", and give it. If none before the last does, the last expression is carried on with. While it
    /// waits, the state is what is left, starting with the expression waited for.
    /// </summary>
    internal sealed class AndOrForm(bool stopWhen) : KernelForm
    {
        public override Step Evaluate(EvalContext context, List form)
        {
            var rest = form.Rest;
            if (rest.IsEmpty) return Step.Value(Empty);

            for (; !rest.Rest.IsEmpty; rest = rest.Rest)
            {
                var value = context.Eval(rest.First);
                if (IsTruthy(value) == stopWhen) return Step.Value(value);
            }

            return context.Tail(rest.First);
        }

        public override Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress) =>
            form.Rest.IsEmpty ? Wait.Value(Empty) : From(form.Rest, env, ref progress);

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
            IsTruthy(value) == stopWhen
                ? Wait.Value(value)
                : From(((List)progress.State!).Rest, env, ref progress);

        private SExprBase Empty => stopWhen ? NilValue.Instance : BooleanValue.True;

        private static Wait From(List rest, Environment env, ref Progress progress)
        {
            if (rest.Rest.IsEmpty) return Wait.Tail(rest.First, env);
            progress.State = rest;
            return Wait.For(rest.First, env);
        }
    }

    /// <summary>
    /// (let (name value...) body...) binds the names one after another, then evaluates the body, the last of it in
    /// place of the form. While it waits for a value, the state is the bindings from that name on and the scope is the
    /// name's; while it waits in the body, there is no scope and the state is what is left of the body.
    /// </summary>
    internal sealed class LetForm : KernelForm
    {
        public override Step Evaluate(EvalContext context, List form)
        {
            var (evaluator, env) = Reach(context);
            var bindings = LetBindings(form, env);
            var scope = env;
            for (var rest = bindings; !rest.IsEmpty; rest = rest.Rest.Rest)
            {
                var name = LetName(rest, form);
                // Each name has a scope of its own, so that a function made earlier doesn't see a later binding. The
                // value is evaluated inside it, so that a function can call itself.
                scope = new Environment(scope);
                scope.Bind(name.Name, evaluator.Named(evaluator.Eval(rest.Rest.First, scope), name.Name));
            }

            if (bindings.IsEmpty) scope = new Environment(env); // the body's definitions stay inside the let
            return new Step(evaluator.EvalAllButLast(form.Rest.Rest, scope), scope);
        }

        public override Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress)
        {
            var bindings = LetBindings(form, env);
            if (!bindings.IsEmpty) return Value(bindings, env, ref progress);

            env = new Environment(env);
            return Body(form.Rest.Rest, env, ref progress);
        }

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
        {
            var left = (List)progress.State!;
            if (progress.Scope is not { } scope) return Body(left.Rest, env, ref progress);

            var name = ((Symbol)left.First).Name;
            scope.Bind(name, evaluator.Named(value, name));
            if (!left.Rest.Rest.IsEmpty) return Value(left.Rest.Rest, scope, ref progress);

            (env, progress.Scope) = (scope, null);
            return Body(form.Rest.Rest, env, ref progress);
        }

        private static Wait Value(List bindings, Environment outer, ref Progress progress)
        {
            LetName(bindings);
            (progress.State, progress.Scope) = (bindings, new Environment(outer));
            return Wait.For(bindings.Rest.First, progress.Scope);
        }

        private static Wait Body(List body, Environment env, ref Progress progress)
        {
            if (body.IsEmpty) return Wait.Tail(NilValue.Instance, env);
            if (body.Rest.IsEmpty) return Wait.Tail(body.First, env);
            progress.State = body;
            return Wait.For(body.First, env);
        }
    }
}
