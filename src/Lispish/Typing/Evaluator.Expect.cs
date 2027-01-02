namespace Lispish;

// What (expect type value), (matches? type value), (explain type value) and (fits? type other) answer.
public sealed partial class Evaluator
{
    private const string TheValue = "the value";

    internal SExprBase Expect(SExprBase type, SExprBase written, Environment env)
    {
        // Only a written form can make Declare report a fault, so for a name it waits until a fault needs it.
        var read = type is Symbol ? null : ReadOnce(type, env);
        var asked = read?.Type ?? ReadType(type, env);
        var declared = read is null ? null : read.Declared ??= Declare(TheValue, type, asked, type) with { At = default };
        var value = Eval(written, env);
        // What a lazy sequence holds is checked as it is used, which only TryAdmit sets up.
        if (LazyItemsOf(asked) is null && RunsNoTest(value, asked) && !HoldsCell(asked)
            && !HoldsFunction(asked)
            && Admit.Accepts(value, asked))
            return Converted(value, asked);
        declared ??= Declare(TheValue, type, asked, type) with { At = default };
        if (TryAdmit("expect", declared, value, env, written.Position, out var bound))
        {
            NotePassed(bound, value, written.Position);
            return bound;
        }

        throw WrongInside("expect", TheValue, declared, value, env, written, written.Position)
              ?? WrongValue(declared, value, written.Position);
    }

    private EvalException WrongValue(DeclaredParameter declared, SExprBase given, SourcePosition at)
    {
        if (ChoicesOf(declared.Type) is { } choices) return WrongChoice("expect", declared with { Name = "value" }, choices, given, at, at);

        var (shown, kind, expected, must) = Said(declared, given);
        return new EvalException($"expect: {TheValue} {must}, but is {shown}, {kind}", at)
        {
            Explain = _ => new Diagnostic(TitleFor(declared.Type, given))
            {
                Headline = MustBe(TheValue, declared.Type, given, kind),
                Primary = new Label(default, $"this is {kind}"),
                ExpectedIntro = "expect was told to expect:",
                Expected = expected,
                ActualIntro = "But it was given:",
                Actual = shown,
                Hint = given is NilValue
                    ? $"To let it be nil, expect (or {declared.Written} nil)."
                    : ConvertingNumber(declared.Type, given, default)?.Hint ?? "Give a value that fits, or expect another type."
            }
        };
    }

    internal bool MatchesType(SExprBase type, SExprBase written, Environment env)
    {
        var asked = ReadType(type, env);
        return Fits(Eval(written, env), asked, env, written.Position);
    }

    internal bool FitsType(SExprBase type, SExprBase other, Environment env)
    {
        var (from, to) = (ReadType(type, env), ReadType(other, env));
        return Relations.Fits(from, to);
    }

    internal SExprBase Explain(SExprBase type, SExprBase written, Environment env)
    {
        var asked = ReadType(type, env);
        var value = Eval(written, env);
        if (Fits(value, asked, env, written.Position)) return List.Empty;
        var found = Admit.Refusals(value, asked, written: false, Passes(env, written.Position));
        return new List([.. found.Select(Explained)]);
    }

    private SExprBase Explained(Mismatch wrong)
    {
        var at = new VectorValue([.. wrong.Path.Select(step => step.Key ?? (step.Field is { } field ? new KeywordValue(field) : new IntValue(step.Index)))]);
        var entries = new System.Collections.Generic.List<(string, SExprBase)> { ("at", at) };
        if (wrong.Trouble == Trouble.MissingKey)
        {
            entries.Add(("expected", AsData(TypeOfKey(wrong))));
            entries.Add(("missing", wrong.Key!));
            // A key that the shape does not have, spelled like the missing one, is most likely what was meant.
            var shape = ShapeOf(wrong.Type);
            var others = ((MapValue)wrong.Value).Items.Keys.Select(k => k.ToSyntax())
                .Where(k => shape.Entries.All(e => ":" + e.Key != k));
            if (Suggest.Similar(wrong.Key!.ToSyntax(), others).FirstOrDefault() is { } near)
                entries.Add(("meant", Parser.ParseAll(near)[0]));
        }
        else if (wrong.Trouble is Trouble.MissingColumn or Trouble.ExtraColumn)
        {
            entries.Add((wrong.Trouble == Trouble.MissingColumn ? "missing" : "unknown", wrong.Key!));
        }
        else
        {
            if (wrong.Trouble is Trouble.ColumnType or Trouble.MissingCell) entries.Add(("column", wrong.Key!));
            entries.Add(("expected", AsData(wrong.Type)));
            entries.Add(("got", wrong.Trouble == Trouble.MissingCell ? NilValue.Instance : wrong.Value));
            // What is got of a column of another type is what the column is of, not a value of it.
            if (wrong.Trouble != Trouble.ColumnType)
                entries.Add(("type", TypeOf(wrong.Trouble == Trouble.MissingCell ? NilValue.Instance : wrong.Value)));
            if (ChoicesOf(wrong.Type) is { } choices
                && Suggest.Similar(wrong.Value.ToSyntax(), choices.Select(c => c.Value.ToSyntax())).FirstOrDefault() is { } meant)
                entries.Add(("meant", Parser.ParseAll(meant)[0]));
        }

        return Entries([.. entries]);

        static SExprBase AsData(TypeExpr type) => Parser.ParseAll(type.ToString())[0];
    }

    // A lazy sequence is wrapped so that each item is checked as it is used, and only the once: what is left of a
    // wrapped one is wrapped already.
    private SExprBase Checking(string name, DeclaredParameter declared, SExprBase value, Environment scope, SourcePosition at)
    {
        if (LazyItemsOf(declared.Type) is not { } item
            || value is not ISequence sequence
            // A marked cell is of a sequence that has no lazy end, so it is not walked to look for one.
            // A mark says that an item fits, not that a function among them has been held.
            || !HoldsFunction(item) && value is ConsSequence { Checked: TypeExpr marked } && Remembered.Covers(marked, item)
            || Remembered.LazyEnd(sequence) is not { } lazy || IsCheckedFor(lazy, item))
            return value;

        // Apart, so that a check of what is not lazy allocates nothing for it.
        return CheckedAsUsed(name, declared, item, sequence, value.Position, scope, at);
    }

    // What each item of a lazy sequence is to be, which is checked as the item is used.
    private static TypeExpr? LazyItemsOf(TypeExpr type) =>
        Mismatch.Held(type) is NamedType { Name: "Seq" or "LazySeq", Arguments: [var item] } ? item : null;

    private static bool IsCheckedFor(LazySeq sequence, TypeExpr item) =>
        sequence.Checked is TypeExpr mark && (HoldsFunction(item) ? mark.Equals(item) : Remembered.Covers(mark, item));

    private LazySeq CheckedAsUsed(string name, DeclaredParameter declared, TypeExpr item, ISequence sequence,
        SourcePosition position, Environment scope, SourcePosition at)
    {
        return Wrapped(sequence, 0);

        // What a recursive producer gives may be checked already, and another layer would make walking it quadratic.
        ISequence Next(ISequence rest, int index) => rest is LazySeq lazy && IsCheckedFor(lazy, item) ? lazy : Wrapped(rest, index);

        LazySeq Wrapped(ISequence rest, int index) => new(() =>
        {
            if (!rest.TryUncons(out var first, out var next)) return List.Empty;
            if (Fits(first, item, scope, at) && Claim(first, item, declared, scope, at))
            {
                var sized = Sizes.Apply(first, item);
                return new ConsSequence(
                    declared.FoundBy is null ? HoldItem(name, declared, "an item", sized, item, scope) : sized,
                    Next(next, index + 1));
            }

            var wrong = Admit.FirstRefusal(first, item, written: false, Passes(scope, at))
                        ?? new Mismatch(Trouble.Wrong, [], first, item);
            throw Inside(name, declared.Name, declared, wrong with { Path = [new PathStep(index), .. wrong.Path] }, at,
                pointsAtIt: false);
        }, position) { Checked = item };
    }
}
