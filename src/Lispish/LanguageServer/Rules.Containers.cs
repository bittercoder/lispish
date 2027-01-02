namespace Lispish.LanguageServer;

// An atom, a tref or a mutable dictionary keeps the type that it is first declared with (ADR 0013). What the check of an
// argument against a parameter's type does not see of that is asked here.
internal sealed partial class Server
{
    private abstract partial class CheckRule
    {
        // What is given where a type that says what a container holds is declared, or one with such a type inside it.
        protected void JudgeContainers(string name, DeclaredParameter declared, SExprBase argument)
        {
            // Each item of a vector that is written out is what is given for the item's type.
            if (argument is VectorValue written
                && TypeSubstitution.WithoutNil(declared.Type) is NamedType { Name: "Vector" or "Seq", Arguments: [var item] })
            {
                var index = 0;
                foreach (var each in written.Items)
                {
                    index++;
                    if (each is Symbol or List or VectorValue)
                        JudgeContainers(name, declared with { Name = $"item {index} of {declared.Name}", Type = item }, each);
                }
                return;
            }

            if (argument is not (Symbol or List)) return;
            if (Kept(declared.Type) is { } wanted) JudgeContainer(name, declared, wanted, argument);
            else if (declared.Type is NamedType { Arguments.Count: > 0 }
                     && KnownAs(argument) is { Why: null, FoundBy: null } known
                     && MayKeepAnother(declared.Type, known.Type)
                     && Context.Judgements.Policy.Asks(Question.UnkeptContainer))
                Refuse(argument,
                    $"{name}: {declared.Name} must be {declared.Type}, but {argument.ToSyntax()} is declared {known.Type}, which may hold a container that keeps another type",
                    $"this is declared {known.Type}", default, $"Declare it as {declared.Type}.");
        }

        // Reports what is given if it is refused, and otherwise asks what containers it holds.
        protected void Judge(string name, DeclaredParameter declared, SExprBase argument, List call, bool converts = false)
        {
            if (Unfit(name, declared, argument, call, converts) is { } wrong) Report(wrong);
            else JudgeContainers(name, declared, argument);
        }

        // Whether a container inside what is held has no declared type, where what is wanted says one.
        private static bool MayKeepAnother(TypeExpr wanted, TypeExpr held)
        {
            if (TypeSubstitution.WithoutNil(wanted) is not NamedType asked
                || TypeSubstitution.WithoutNil(held) is not NamedType have
                || asked.Name != have.Name && asked.Name != "Seq")
                return false;
            if (Kept(asked) is not null) return have.Arguments.Count == 0;
            return asked.Arguments.Count == have.Arguments.Count
                   && asked.Arguments.Zip(have.Arguments).Any(p => MayKeepAnother(p.First, p.Second));
        }

        // The type of a container whose contents the type says.
        private static NamedType? Kept(TypeExpr type) =>
            TypeSubstitution.WithoutNil(type) is NamedType { Name: "Atom" or "TRef" or DictionaryTypes.Name } named
            && named.Arguments.Count > 0 && named.Arguments.Any(KeptType.Asks) && !named.Arguments.Any(Unify.HasVariables)
                ? named
                : null;

        // Only a name is asked what else it is passed as. A call is asked what it is declared to return.
        private void JudgeContainer(string name, DeclaredParameter declared, NamedType wanted, SExprBase argument)
        {
            var given = argument as Symbol;
            var shown = argument.ToSyntax();
            var known = KnownAs(argument);
            var held = known is null ? null : TypeSubstitution.WithoutNil(known.Type) as NamedType;
            if (held is not null && held.Name != wanted.Name) return;
            var isDeclared = known is { Why: null, FoundBy: null };
            if (held is { Arguments.Count: > 0 })
            {
                // An atom or a tref of another type is refused where the types are compared. What mutable-dict writes is
                // not kept until it is declared, so only a declared dictionary is asked here.
                if (isDeclared)
                {
                    if (wanted.Name == DictionaryTypes.Name && Differs(held, wanted))
                        Refuse(argument, $"{name}: {declared.Name} must be {wanted}, but {shown} is declared {held}",
                            $"this is declared {held}", default,
                            $"A dictionary keeps its types, so they have to match exactly. Declare {declared.Name} as {held}, or pass another dictionary.");
                    // A dictionary that .NET made takes a long or an int for Integer, so the run may accept it.
                    else if (wanted.Name == DictionaryTypes.Name && SizeDiffers(held, wanted)
                             && Context.Judgements.Policy.Asks(Question.UnkeptContainer))
                        Refuse(argument,
                            $"{name}: {declared.Name} must be {wanted}, but {shown} is declared {held}, which may keep another type",
                            $"this is declared {held}", default,
                            "A dictionary keeps its types, so they have to match exactly. Declare both with the same type.");
                    return;
                }
            }
            else if (given is not null && isDeclared && held is not null)
            {
                if (Context.Judgements.Policy.Asks(Question.UnkeptContainer))
                    Refuse(given,
                        $"{name}: {declared.Name} must be {wanted}, but {given.Name} is declared {held}, which may already keep another type",
                        $"this is a plain {held}", default, $"Declare {given.Name} as {wanted}.");
                return;
            }

            if (given is null || !Context.Judgements.Policy.Asks(Question.UnkeptContainer)
                || Context.DeclarationOf(given) is not { } at)
                return;
            var use = new PassedUse(name, declared.Name, wanted, given);
            if (!Context.PassedAs.TryGetValue(at, out var first))
            {
                Context.PassedAs[at] = use;
                return;
            }

            if (first.Type.Name != wanted.Name || !Differs(first.Type, wanted)) return;
            // The rules do not run in the order of the source, and the later of the two places is the one refused.
            var (earlier, later) = Index.Offset(first.Given.Position) <= Index.Offset(given.Position)
                ? (first, use)
                : (use, first);
            Refuse(later.Given,
                $"{later.Function}: {later.Subject} must be {later.Type}, but {given.Name} is also passed as {earlier.Type}",
                $"this is also passed as {earlier.Type}", earlier.Given.Position,
                $"{given.Name} keeps the first type that it is declared with. Declare the same type in both places, or pass another one here.");
        }

        private static bool Differs(NamedType held, NamedType wanted) =>
            held.Arguments.Count == wanted.Arguments.Count && held.Arguments.Zip(wanted.Arguments).Any(p =>
                KeptType.Asks(p.First) && KeptType.Asks(p.Second) && !QueueValue.Holds(p.First, p.Second)
                && !MayBeSame(p.First, p.Second));

        private static bool SizeDiffers(NamedType held, NamedType wanted) =>
            held.Arguments.Count == wanted.Arguments.Count && held.Arguments.Zip(wanted.Arguments)
                .Any(p => !p.First.Equals(p.Second) && MayBeSame(p.First, p.Second));

        private static bool MayBeSame(TypeExpr held, TypeExpr wanted) =>
            IsWhole(held) && IsWhole(wanted) && (IsInteger(held) || IsInteger(wanted));

        private static bool IsInteger(TypeExpr type) => type is NamedType { Name: "Integer" };

        private static bool IsWhole(TypeExpr type) => type is NamedType { Name: "Integer" or "Int32" or "Int64" };

        private void Refuse(SExprBase given, string message, string label, SourcePosition first, string hint) =>
            Emit(new Diagnostic("Wrong type")
            {
                Primary = new Label(given.Position, label),
                Secondary = first.IsKnown ? [new Label(first, "it is passed here first")] : [],
                Text = message,
                Hint = hint
            }, given.Position, message, "wrong-type");
    }
}
