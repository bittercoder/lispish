using System.Runtime.CompilerServices;

namespace Lispish;

// The errors that name the item or key that does not fit, within a value given where a type is declared.
public sealed partial class Evaluator
{
    // Subject is what the value is called, such as a parameter's name or "the result".
    private static EvalException Inside(string name, string subject, DeclaredParameter declared, Mismatch wrong,
        SourcePosition at, bool pointsAtIt = true)
    {
        var where = Where(wrong, subject);
        if (wrong.Trouble == Trouble.Wrong)
        {
            var leaf = declared with { Name = where, Type = wrong.Type, Written = wrong.Type.ToString() };
            var (shown, kind, expected, must) = Said(leaf, wrong.Value);
            return new EvalException($"{name}: {where} {must}, but is {shown}, {kind}", at)
            {
                Explain = _ => new Diagnostic(TitleFor(wrong.Type, wrong.Value))
                {
                    Headline = ToldApart(kind, wrong.Value, wrong.Type)
                        ? null : Headlines.MustBe(where, wrong.Type, Description(wrong.Type), wrong.Value),
                    Primary = new Label(default, pointsAtIt ? $"this is {kind}" : $"{where} is {kind}"),
                    Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                    ExpectedIntro = $"{name} expects {where} to be:",
                    Expected = WithDefinition(wrong.Type, expected),
                    ActualIntro = "But it was given:",
                    Actual = shown,
                    Hint = declared.BuiltIn
                        ? BuiltInAdvice(leaf)
                        : wrong.Value is NilValue
                        ? $"To let it be nil, declare it as (or {leaf.Written} nil)."
                        : ConvertingNumber(wrong.Type, wrong.Value, pointsAtIt ? at : default)?.Hint
                            ?? "Give a value that fits, or change the declared type.",
                    Fixes = ConvertingNumber(wrong.Type, wrong.Value, pointsAtIt ? at : default)?.Fixes ?? []
                }
            };
        }

        if (wrong.Trouble is Trouble.MissingColumn or Trouble.ExtraColumn or Trouble.ColumnType or Trouble.MissingCell)
            return Column(name, subject, declared, wrong, at);

        var (title, message, label, hint) = wrong.Trouble switch
        {
            Trouble.MissingKey => ("Missing key", $"{name}: {where} {Lacks(wrong)}", $"this has no {wrong.Key!.ToSyntax()} key",
                Remedy(wrong)),
            Trouble.UnknownKey => ("Unknown key",
                $"{name}: the type of {where} does not allow the key {wrong.Key!.ToSyntax()}",
                $"the type of {where} does not allow a {wrong.Key!.ToSyntax()} key", ""),
            _ => ("Wrong number of items", $"{name}: {where} {Lacks(wrong)}",
                $"this has {Counted(TypeRules.Items(wrong.Value)!.Count())}", Remedy(wrong)),
        };

        return new EvalException(message, at)
        {
            Explain = _ =>
            {
                var fixes = new System.Collections.Generic.List<Fix>();
                if (wrong.Trouble == Trouble.UnknownKey)
                {
                    var keys = ShapeOf(wrong.Type).Entries.Select(e => ":" + e.Key).ToList();
                    // A key that the map already has cannot be what was meant.
                    var written = ((MapValue)wrong.Value).Items.Keys.Select(k => k.ToSyntax()).ToHashSet();
                    var near = Suggest.Similar(wrong.Key!.ToSyntax(), keys.Where(k => !written.Contains(k))).ToList();
                    hint = Suggest.DidYouMean(near) ?? $"Its keys are {Suggest.Join(keys)}.";
                    if (at.IsKnown) fixes = [.. FixEdits.Renames(at, wrong.Key!.ToSyntax(), near)];
                }

                return new Diagnostic(title)
                {
                    Headline = wrong.Trouble switch
                    {
                        Trouble.MissingKey => $"{Headlines.Named(where)} has no `{wrong.Key!.ToSyntax()}` key",
                        Trouble.UnknownKey => $"{Headlines.Named(where)} does not take a `{wrong.Key!.ToSyntax()}` key",
                        _ => $"{Headlines.Named(where)} {Lacks(wrong)}"
                    },
                    Primary = new Label(default, label),
                    Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                    Hint = hint,
                    Fixes = fixes
                };
            }
        };
    }

    // A frame whose columns are not those that its type says.
    private static EvalException Column(string name, string subject, DeclaredParameter declared, Mismatch wrong,
        SourcePosition at)
    {
        var column = wrong.Key!.ToSyntax();
        // The last step of what is wrong with a cell is its row, and those before it say which frame it is.
        var cell = wrong.Trouble is Trouble.ColumnType or Trouble.MissingCell;
        if (wrong.Path.Count > (cell ? 1 : 0))
            subject = Where(wrong with { Path = [.. wrong.Path.SkipLast(cell ? 1 : 0)] }, subject);
        var names = wrong.Value is FrameValue frame ? frame.Columns.Select(c => c.Name).ToList() : [];
        var (title, message, label, hint) = wrong.Trouble switch
        {
            Trouble.MissingColumn => ("Missing column",
                $"{name}: {subject} has no column {column}; its columns are {string.Join(' ', names.Select(n => ":" + n))}",
                $"this has no {column} column",
                Suggest.DidYouMeanKeyword(((KeywordValue)wrong.Key).Name, names) ?? $"Add the column, with f/with for one."),
            Trouble.ExtraColumn => ("Unknown column", $"{name}: {subject} has a column {column}, which its type does not",
                $"this has a {column} column",
                "Pick its columns with f/select, or write (open {...}) for a frame that may have more."),
            Trouble.ColumnType => ("Wrong column type",
                $"{name}: column {column} of {subject} must be {wrong.Type}, but is {((KeywordValue)wrong.Value).Name}",
                $"column {column} is of {((KeywordValue)wrong.Value).Name}",
                declared.BuiltIn
                    ? "Make the column that type with f/with."
                    : "Make the column that type with f/with, or change the declared type."),
            _ => ("Missing values",
                $"{name}: column {column} of {subject} must have no missing values, but row {wrong.Path[^1].Index + 1} has none",
                $"column {column} has a missing value",
                "Fill them with f/fill-missing or leave the rows out with f/drop-missing"
                    + (declared.BuiltIn ? "." : $", or declare it as (or {wrong.Type} nil)."))
        };
        return new EvalException(message, at)
        {
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, label),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                Hint = hint
            }
        };
    }

    // What is at fault, from the inside out, as in "key :id of item 2 of orders".
    private static string Where(Mismatch wrong, string subject) =>
        string.Join(" of ", Nearest(wrong.Path.Reverse().Select(s => s.ToString()).ToList()).Append(subject));

    // A way through a deep value is cut short in the middle.
    private static IEnumerable<string> Nearest(IReadOnlyList<string> steps) => steps.Count <= 6
        ? steps
        : [.. steps.Take(3), $"... ({steps.Count - 6} more)", .. steps.TakeLast(3)];

    // What is said of a map without a key, or of a tuple of the wrong length.
    private static string Lacks(Mismatch wrong) => wrong.Trouble == Trouble.MissingKey
        ? $"is missing the key {wrong.Key!.ToSyntax()}"
        : $"must have {Counted(((TupleType)wrong.Type).Items.Count)}, but has {TypeRules.Items(wrong.Value)!.Count()}";

    private static string Remedy(Mismatch wrong) => wrong.Trouble == Trouble.MissingKey
        ? $"Add {wrong.Key!.ToSyntax()} with a value of type {TypeOfKey(wrong)}."
        : $"Give one item for each type of {wrong.Type}.";

    private static string Counted(int items) => items == 1 ? "1 item" : $"{items} items";

    // The shape that a mismatch is of, which may be within (or T nil), a bound or a test.
    private static ShapeType ShapeOf(TypeExpr type) => (ShapeType)Mismatch.Held(type);

    private static TypeExpr TypeOfKey(Mismatch wrong) =>
        ShapeOf(wrong.Type).Entries.First(e => e.Key == ((KeywordValue)wrong.Key!).Name).Type;

    // The test that last refused a value, so that finding what is wrong with it does not run that test again. Neither
    // is kept alive by this.
    private static readonly ConditionalWeakTable<SExprBase, WeakReference<SExprBase>> LastRefusals = new();

    private static bool Refused(SExprBase test, SExprBase value) =>
        LastRefusals.TryGetValue(value, out var by) && by.TryGetTarget(out var refusing) && ReferenceEquals(refusing, test);

    // The items of a .NET collection are made again on each walk, so what the check under way has just refused is also
    // found by an equal value. The thread holds it until that refusal is explained, or its next parameter check starts.
    [ThreadStatic] private static (SExprBase Test, SExprBase Value)? _justRefused;

    private static bool ComparesByValue(SExprBase value) => value is not (List or VectorValue or SetValue or MapValue or LazySeq);

    // Runs a test that was written in a type, as of where.
    private Func<SExprBase, SExprBase, bool> Passes(Environment scope, SourcePosition at) =>
        (test, given) => !Refused(test, given) && Invoke(Eval(test, scope), [given], at).IsTruthy;

    // As Passes, but runs every test, and remembers one that refuses.
    private Func<SExprBase, SExprBase, bool> Asks(Environment scope, SourcePosition at) =>
        (test, given) =>
        {
            var passed = Invoke(Eval(test, scope), [given], at).IsTruthy;
            if (!passed)
            {
                LastRefusals.AddOrUpdate(given, new(test));
                if (ComparesByValue(given)) _justRefused = (test, given);
            }
            else if (Refused(test, given)) LastRefusals.Remove(given);
            return passed;
        };

    // The error of what is inside a value that was refused, or null if the value as a whole is what is wrong.
    private EvalException? WrongInside(string name, string subject, DeclaredParameter declared, SExprBase value,
        Environment scope, SExprBase? written, SourcePosition at)
    {
        var just = _justRefused;
        _justRefused = null;
        var passes = Passes(scope, at);
        var found = Admit.FirstRefusal(value, declared.Type, written: false, (test, given) =>
            !(just is var (refusing, refused) && ReferenceEquals(refusing, test) && refused.Equals(given))
            && passes(test, given));
        if (found is null || found is { Trouble: Trouble.Wrong, Path.Count: 0 }) return null;
        var reached = false;
        var position = written is null ? default : found.PositionIn(written, out reached);
        return Inside(name, subject, declared, found, position.IsKnown ? position : at, reached && position.IsKnown);
    }

    // A key that a map written at the call has and its shape does not, which is most likely a spelling mistake.
    private static EvalException? UnknownKey(string name, DeclaredParameter declared, SExprBase? written, SourcePosition at)
    {
        if (written is not (MapValue or VectorValue) || !Mismatch.HasShape(declared.Type)) return null;
        if (Mismatch.FindUnknownKey(written, declared.Type) is not { } found) return null;
        var position = found.PositionIn(written);
        return Inside(name, declared.Name, declared, found, position.IsKnown ? position : at);
    }
}
