namespace Lispish;

// =, /=, <, >, <= and >= behave like C#'s ==, !=, <, >, <= and >=. Numbers are converted as C# would convert them,
// and pairs that C# would reject at compile time (such as decimal with double) are errors.
public sealed partial class Evaluator
{
    private void DefineComparisons()
    {
        // The comparison result is null when the values are unordered (NaN), so every test below but /= is false.
        DefineChain("=", c => c == 0);
        DefineChain("<", c => c < 0);
        DefineChain(">", c => c > 0);
        DefineChain("<=", c => c <= 0);
        DefineChain(">=", c => c >= 0);
        DefineBuiltin("/=", AllDifferent);
    }

    private static BooleanValue Boolean(bool value) => value ? BooleanValue.True : BooleanValue.False;

    private static void RequireArguments(IReadOnlyList<SExprBase> args, string name)
    {
        if (args.Count == 0) throw new EvalException($"{name} needs at least one argument", default);
    }

    // True when every adjacent pair passes. All pairs are compared, so a type error is reported wherever it is.
    private void DefineChain(string name, Func<int?, bool> test) => DefineBuiltin(name, args =>
    {
        RequireArguments(args, name);
        RankOf(args[0], name); // a single argument is never compared, but must still be a number
        var result = true;
        for (var i = 1; i < args.Count; i++) result &= test(CompareNumbers(args[i - 1], args[i], name));
        return Boolean(result);
    });

    // (/= a b c) is true when no two arguments are equal, not just neighbouring ones.
    private static SExprBase AllDifferent(IReadOnlyList<SExprBase> args)
    {
        RequireArguments(args, "/=");
        RankOf(args[0], "/=");
        var result = true;
        for (var i = 0; i < args.Count; i++)
            for (var j = i + 1; j < args.Count; j++)
                result &= CompareNumbers(args[i], args[j], "/=") != 0;
        return Boolean(result);
    }

    // Negative, zero or positive as usual; null when either value is NaN.
    private static int? CompareNumbers(SExprBase a, SExprBase b, string name)
    {
        var (x, y) = (RankOf(a, name), RankOf(b, name));
        var (low, high) = x <= y ? (x, y) : (y, x);

        if (high >= Rank.Float)
        {
            // C# has no conversion between big integers or decimals and floating point.
            if (low is Rank.BigInt or Rank.Decimal) throw CannotCompare(a, b, name);
            var (m, n) = (ToDouble(a), ToDouble(b));
            return double.IsNaN(m) || double.IsNaN(n) ? null : m.CompareTo(n);
        }

        // Decimals mix with bytes and ints only.
        if ((x == Rank.Decimal || y == Rank.Decimal) && (high != Rank.Decimal || low == Rank.BigInt))
            throw CannotCompare(a, b, name);

        // Everything left is exact, so cross-multiply (denominators are always positive).
        var (an, ad) = ToExact(a);
        var (bn, bd) = ToExact(b);
        return (an * bd).CompareTo(bn * ad);
    }

    private static EvalException CannotCompare(SExprBase a, SExprBase b, string name) => new(
        $"{name}: cannot compare {a.ToSyntax()} with {b.ToSyntax()}; convert one first, e.g. with (double x) or (decimal x)",
        default);
}
