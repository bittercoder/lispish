namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The uses of .Member that no value of the target's type can be bound to.
    private sealed class MembersRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            JudgeInheritedParameters();
            if (Context.Imports is not { } imports) return;
            foreach (var form in Lists.Forms) JudgeChains(form);
            foreach (var (form, headIsLocal, isStep, span) in Judged)
            {
                if (headIsLocal || isStep || Skipped.Holds(span) || form.First is not Symbol head) continue;
                if (form is { Count: > 2 } && head.Name is "->" or "->>" && TypeSource.IsLanguage(head))
                    foreach (var (step, call, _) in Steps(form, last: head.Name == "->>"))
                    {
                        if (step is Symbol member) Judge(member, call, imports);
                    }
                else if (form is { Count: > 2 } && head.Name == "doto" && TypeSource.IsLanguage(head))
                    foreach (var call in DotoSteps(form))
                    {
                        if (call.First is Symbol member) Judge(member, call, imports);
                    }
                else Judge(head, form, imports);
            }
        }

        // A method of a clause has to take what one of the members it stands for takes.
        private void JudgeInheritedParameters()
        {
            var named = Context.Named(File, Lists, quiet: true);
            Type? Resolve(SExprBase written) =>
                written is Symbol symbol && DotNet.TryFindArgument(
                    named(symbol) is NamedType { Arguments.Count: 0, Name: var full } ? full : symbol.Name, out var type)
                    ? type
                    : null;

            foreach (var member in Context.Bodies)
            {
                if (member is not { Base: { } based, Property: null, HasSelf: true }
                    || !member.Written.Position.IsKnown || IsPassedOver(Index.Offset(member.Written.Position)))
                    continue;
                var from = member.Clause ?? based;
                var written = member.Parameters.Skip(1).ToList();
                if (written.All(p => p.Type is null)) continue;
                if (Context.Server.InheritedParameters(File, Lists, from, member.Name, written.Count, Resolve)
                    is not { Count: > 0 } inherited)
                    continue;
                var types = written.Select(p => p.Type is null ? null : Resolve(p.Type)).ToList();
                bool Fits(Type[] taken) => types.Select((t, i) => t is null || t == taken[i]).All(fits => fits);
                if (inherited.Any(Fits)) continue;
                var at = Enumerable.Range(0, types.Count).First(i => types[i] is not null && types[i] != inherited[0][i]);
                var position = written[at].Type!.Position;
                if (!position.IsKnown) continue;
                var owner = from.ToSyntax();
                var taken = inherited.Select(t => DotNet.NameOf(t[at])).Distinct();
                var message = $"{owner}.{member.Name} takes {string.Join(" or ", taken)} here";
                Emit(new Diagnostic("Wrong parameter type")
                {
                    Primary = new Label(position, message),
                    Hint = $"Write the type that {owner} gives the parameter, or leave it out."
                }, position, message, "wrong-type");
            }
        }

        private void JudgeChains(SExprBase code)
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
                        if (i == 1 || list[i] is not (Symbol or List)) JudgeChains(list[i]);
                        else if (list[i] is List step)
                            foreach (var item in step.Skip(1)) JudgeChains(item);
                    break;
                case List { IsEmpty: false } list:
                    if (list.First is Symbol head) JudgeChain(head, list.Count - 1);
                    else JudgeChains(list.First);
                    foreach (var item in list.Rest) JudgeChains(item);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) JudgeChains(item);
                    break;
                case MapValue map:
                    foreach (var item in map.Items.Values) JudgeChains(item);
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
