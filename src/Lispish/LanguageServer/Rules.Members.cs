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
                if (form is { Count: > 2 } && head.Name is "->" or "->>" or "doto" && TypeSource.IsLanguage(head))
                    foreach (var call in ThreadedCalls(form))
                    {
                        if (call.First is Symbol member)
                        {
                            Judge(member, call, imports);
                            JudgeArgumentTypes(member, call, imports);
                        }
                    }
                else
                {
                    Judge(head, form, imports);
                    JudgeArgumentTypes(head, form, imports);
                }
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

        // The arguments of a call of a .NET member, where no method of the name takes what they are known to be.
        private void JudgeArgumentTypes(Symbol head, List call, string[] imports)
        {
            if (!head.Position.IsKnown || head.Name.Contains('<') || Reassigned.Contains(head.Name)
                || IsPassedOver(Index.Offset(head.Position))
                || Context.MemberOf(head, call) is not { } of || call.Count <= of.Taken || of.Item is not null
                // What a member declares of itself is judged as a signature is.
                || Context.DotNetSignature(call) is not null)
                return;
            Type[]? types = of.Receiver is { } receiver ? DotNet.ExactTypes(receiver) : [of.Type];
            SExprBase[] arguments = [.. call.Skip(1 + of.Taken)];
            var given = arguments.Select(Given).ToList();
            var written = arguments.Select((a, i) => ReferenceEquals(a, given[i])).ToList();
            if (types is null || given.All(g => g is null)
                || !DotNet.NoneTakesGiven(types, of.Name, of.Instance, given, written, out var at)
                || of.Instance && DotNet.Extensions(of.Name, imports).Length > 0)
                return;

            var name = of.Receiver is { } held ? $"{Unify.Show(TypeSubstitution.WithoutNil(held))}.{of.Name}"
                : of.Name == "new" && !of.Instance ? $"new {DotNet.NameOf(of.Type)}"
                : head.ToSyntax();
            var message = $"{name} cannot be given ({string.Join(' ', arguments.Select(a => a.ToSyntax()))})";
            var position = at >= 0 && arguments[at].Position.IsKnown ? arguments[at].Position : head.Position;
            var kind = at >= 0 ? Blame.Describe(given[at]!) : null;
            Emit(new Diagnostic("No method takes these arguments")
            {
                Primary = new Label(position, kind is null ? $"no {name} takes these together" : $"this is {kind}"),
                Text = message,
                ExpectedIntro = $"{name} can be given:",
                Expected = string.Join('\n', DotNet.MethodSignatures(types, of.Name, of.Instance)),
                Hint = "Give it arguments of one of these types."
            }, position, message, "wrong-type", Severity);
        }

        private SExprBase? Given(SExprBase argument) =>
            argument is IntValue or DoubleValue or StringValue or CharacterValue or BooleanValue
                ? argument
                : argument is Symbol or List && KnownAs(argument)?.Type is { } type ? DotNet.Specimen(type) : null;

        // Each of these fails when it runs, so strict mode counts it as an error.
        private int Severity => Policy.Asks(Question.UnknownValue) ? Error : Warning;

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
            Emit(diagnostic, head.Position, message, code, Severity);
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
