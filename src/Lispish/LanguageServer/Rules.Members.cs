namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The uses of .Member that no value of the target's type can be bound to.
    private sealed class MembersRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            if (Context.Imports is not { } imports) return;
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

        private void Judge(Symbol head, List call, string[] imports)
        {
            var written = head.Name;
            if (!head.Position.IsKnown || !DotNet.IsMemberName(written) || written.Contains('<') || call.Count < 2
                || Reassigned.Contains(written) || Thrown.Holds(new TextRange(Index.Offset(head.Position), Index.Offset(head.Position)))
                || KnownAs(call[1])?.Type is not { } type || DotNet.ExactTypes(type) is not { } types)
                return;
            var name = written[1..];
            var count = call.Count - 2;
            if (DotNet.Refuses(types, name, count, imports) is not { } refusal) return;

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
                    Hint = $"Write ({written} target) with nothing after the target."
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
                Fixes = FixEdits.Renames(head.Position, head.Name, [.. near.Select(n => "." + n)])
            };
        }
    }
}
