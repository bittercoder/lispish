namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The uses of .Member that no value of the target's type can be bound to.
    private sealed class MembersRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            if (Context.Imports is not { } imports) return;
            var steps = Judged.Where(j => j.IsStep).Select(j => j.Form).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach (var form in Lists.Forms) JudgeChains(form, steps);
            foreach (var (form, headIsLocal, isStep, span) in Judged)
            {
                if (headIsLocal || isStep || Skipped.Holds(span) || form.First is not Symbol head) continue;
                if (form is { Count: > 2 } && head.Name is "->" or "->>" && TypeSource.IsLanguage(head))
                    foreach (var (step, call, _) in Steps(form, last: head.Name == "->>"))
                    {
                        if (step is Symbol member) Judge(member, call, imports);
                    }
                else Judge(head, form, imports);
            }
        }

        private void JudgeChains(SExprBase code, HashSet<object?> steps)
        {
            switch (code)
            {
                case Symbol symbol:
                    JudgeChain(symbol, 0);
                    break;
                case List { IsEmpty: false, First: Symbol { Name: "quote" or "quasiquote" } }:
                    break;
                // What is threaded through a step is not written in it, so how many it is given isn't known here.
                case List { IsEmpty: false, First: Symbol { Name: var threading } } list
                    when threading == "doto" || threading.Contains("->", StringComparison.Ordinal):
                    for (var i = 1; i < list.Count; i++)
                        if (i == 1 || list[i] is not (Symbol or List)) JudgeChains(list[i], steps);
                        else if (list[i] is List step)
                            foreach (var item in step.Skip(1)) JudgeChains(item, steps);
                    break;
                case List { IsEmpty: false } list:
                    // A step of -> is given one more argument than is written in it.
                    if (list.First is Symbol head && !steps.Contains(list)) JudgeChain(head, list.Count - 1);
                    else JudgeChains(list.First, steps);
                    foreach (var item in list.Rest) JudgeChains(item, steps);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) JudgeChains(item, steps);
                    break;
                case MapValue map:
                    foreach (var item in map.Items.Values) JudgeChains(item, steps);
                    break;
            }
        }

        private void JudgeChain(Symbol symbol, int arguments)
        {
            if (!symbol.Position.IsKnown || IsPassedOver(Index.Offset(symbol.Position))) return;
            Context.WalkChain(symbol, arguments, (type, types, name, count, refusal) =>
                Refused(symbol, type, types, name, count, refusal));
        }

        private bool IsPassedOver(int at) =>
            Skipped.Holds(new TextRange(at, at)) || Thrown.Holds(new TextRange(at, at));

        private void Judge(Symbol head, List call, string[] imports)
        {
            var written = head.Name;
            if (!head.Position.IsKnown || !DotNet.IsMemberName(written) || written.Contains('<') || call.Count < 2
                || Reassigned.Contains(written) || IsPassedOver(Index.Offset(head.Position))
                || KnownAs(call[1])?.Type is not { } type || DotNet.ExactTypes(type) is not { } types)
                return;
            var name = written[1..];
            var count = call.Count - 2;
            if (DotNet.Refuses(types, name, count, imports) is { } refusal)
                Refused(head, type, types, name, count, refusal);
        }

        // The head is what is written: .Member, or a chain that the member is a link of.
        private void Refused(Symbol head, TypeExpr type, Type[] types, string name, int count,
            DotNet.MemberRefusal refusal)
        {
            var written = head.Name;
            var owner = Unify.Show(TypeSubstitution.WithoutNil(type));
            var message = refusal switch
            {
                DotNet.MemberRefusal.Unknown => $"{owner} has no public instance member named {name}",
                DotNet.MemberRefusal.NotAMethod => $"{owner}.{name} is not a method",
                _ => $"{owner}.{name} does not take {count} argument{(count == 1 ? "" : "s")}"
            };
            var diagnostic = refusal switch
            {
                DotNet.MemberRefusal.Unknown => Unknown(head, types[0], name, message),
                DotNet.MemberRefusal.NotAMethod => new Diagnostic("Not a method")
                {
                    Primary = new Label(head.Position, message),
                    Text = message,
                    Hint = DotNet.IsMemberName(written)
                        ? $"Write ({written} target) with nothing after the target."
                        : $"Write {written} without the parentheses."
                },
                _ => new Diagnostic("No method takes these arguments")
                {
                    Primary = new Label(head.Position, message),
                    Text = message,
                    ExpectedIntro = $"{owner}.{name} can be given:",
                    Expected = string.Join('\n', DotNet.MethodSignatures(types, name))
                }
            };
            var code = refusal == DotNet.MemberRefusal.ArgumentCount ? "wrong-arity" : "unknown-member";
            Emit(diagnostic, head.Position, message, code, Warning);
        }

        private static Diagnostic Unknown(Symbol head, Type type, string name, string message)
        {
            var (hint, near) = DotNet.MemberHint(type, name, isStatic: false);
            return new Diagnostic("Unknown member")
            {
                Primary = new Label(head.Position, message),
                Text = message,
                Hint = hint,
                Fixes = DotNet.IsMemberName(head.Name)
                    ? FixEdits.Renames(head.Position, head.Name, [.. near.Select(n => "." + n)])
                    : []
            };
        }
    }
}
