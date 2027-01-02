namespace Lispish;

// =, /=, <, >, <= and >= behave like C#'s ==, !=, <, >, <= and >=. Numbers are converted as C# would convert them,
// and pairs that C# would reject at compile time (such as decimal with double) are errors. = and /= accept any two
// values of the same kind, and anything may be compared with nil; only numbers and characters can be ordered.
// equals behaves like object.Equals: true only for the same type and value, and never an error.
// The one deliberate difference: an integer is compared with a float or double by exact value. C# would first round
// the integer, making 9007199254740993 equal to 9007199254740992.0.
public sealed partial class Evaluator
{
    private void DefineComparisons()
    {
        // A comparison result is null when the values are unordered (NaN), so every test below but /= is false.
        DefineChain("=", CompareForEquality, c => c == 0,
            "True if each argument equals the next. Any two values of one kind can be compared, and anything can be compared with nil.");
        DefineChain("<", Order, c => c < 0, "True if each argument is less than the next. Only numbers and characters can be ordered.");
        DefineChain(">", Order, c => c > 0, "True if each argument is greater than the next. Only numbers and characters can be ordered.");
        DefineChain("<=", Order, c => c <= 0, "True if each argument is less than or equal to the next. Only numbers and characters can be ordered.");
        DefineChain(">=", Order, c => c >= 0, "True if each argument is greater than or equal to the next. Only numbers and characters can be ordered.");
        DefineBuiltin("/=", AllDifferent, signature: ["x", "& more"], doc: "True if no two arguments are equal, not just neighbouring ones.");
        // Node equality already means "same type and value" (ignoring source position); all sequences are one type.
        DefineBuiltin("not", args => args switch
            {
                [BooleanValue value] => Boolean(!value.Value),
                [var value] => throw EvalException.Blaming($"not: expected a Boolean, got {Blame.Shown(value)}",
                    new Blame(0, "not", "Boolean", value)
                    {
                        Fault = ("Condition is not a Boolean", $"this is {Blame.Describe(value)}"),
                        Hint = "To ask whether there is no value, use nil?."
                    }),
                _ => throw EvalException.Misused("not expects (not x)")
            },
            signature: ["x"], doc: "True if x is false, and false if x is true.");
        DefineBuiltin("equals", args => args.Count == 2
            ? Boolean(Sequences.AreEqual(args[0], args[1]))
            : throw EvalException.Misused("equals takes exactly two arguments"),
            signature: ["a", "b"], doc: "Like .NET's object.Equals: true only for the same type and value, and never an error. Sequences are one type.");
    }

    private delegate int? Comparison(SExprBase a, SExprBase b, string name);

    private static BooleanValue Boolean(bool value) => value ? BooleanValue.True : BooleanValue.False;

    private static void RequireArguments(IReadOnlyList<SExprBase> args, string name)
    {
        if (args.Count == 0) throw EvalException.Misused($"{name} needs at least one argument");
    }

    // True when every adjacent pair passes. All pairs are compared, so a type error is reported wherever it is.
    private void DefineChain(string name, Comparison compare, Func<int?, bool> test, string doc) => DefineBuiltin(name, args =>
    {
        RequireArguments(args, name);
        // A single argument has nothing to be compared with, but ordering still requires it to have an order.
        if (args.Count == 1) compare(args[0], args[0], name);
        var result = true;
        var i = 1;
        try
        {
            for (; i < args.Count; i++) result &= test(compare(args[i - 1], args[i], name));
        }
        catch (EvalException e) when (e.Blame is { } blame)
        {
            throw e.Reblame(i - 1 + blame.Argument, i - 1 + blame.Other?.Argument);
        }
        catch (EvalException e) when (e.Fault is CallFault fault)
        {
            throw e.Refault(fault, i - 1 + fault.At.Argument);
        }

        return Boolean(result);
    }, (a, b) => Boolean(test(compare(a, b, name))), ["x", "& more"], doc);

    // (/= a b c) is true when no two arguments are equal, not just neighbouring ones.
    private static SExprBase AllDifferent(IReadOnlyList<SExprBase> args)
    {
        RequireArguments(args, "/=");
        var result = true;
        for (var i = 0; i < args.Count; i++)
            for (var j = i + 1; j < args.Count; j++)
            {
                try
                {
                    result &= CompareForEquality(args[i], args[j], "/=") != 0;
                }
                catch (EvalException e) when (e.Blame is { } blame)
                {
                    throw e.Reblame(blame.Argument == 0 ? i : j, blame.Other?.Argument == 0 ? i : j);
                }
                catch (EvalException e) when (e.Fault is CallFault fault)
                {
                    throw e.Refault(fault, fault.At.Argument == 0 ? i : j);
                }
            }
        return Boolean(result);
    }

    // Zero means equal. Values other than numbers only report equal (0) or different (1).
    private static int? CompareForEquality(SExprBase a, SExprBase b, string name)
    {
        if (IsNumber(a) && IsNumber(b)) return CompareNumbers(a, b, name);
        // Lists, lazy sequences and record sequences are one kind of value.
        if (Sequences.IsSequence(a) && Sequences.IsSequence(b)) return Sequences.AreEqual(a, b) ? 0 : 1;
        if (a is DotNetObject { Value: Enum x } && b is KeywordValue or SetValue) return IsWrittenAs(x, b, name, Spot.Arg(1)) ? 0 : 1;
        if (b is DotNetObject { Value: Enum y } && a is KeywordValue or SetValue) return IsWrittenAs(y, a, name, Spot.Arg(0)) ? 0 : 1;
        // As with null in C#, nil may be compared with anything.
        if (a is not NilValue && b is not NilValue && KindOf(a) != KindOf(b)) throw CannotCompare(a, b, name);
        return a.Equals(b) ? 0 : 1;
    }

    // All records share one C# class, so each record type is a kind of its own. A generic function is the same kind
    // as a builtin, so that comparing one with the other gives false rather than an error.
    private static object KindOf(SExprBase value) => value switch
    {
        RecordValue record => record.Type,
        GenericFunction => typeof(BuiltinFunction),
        _ => value.GetType()
    };

    private static int? Order(SExprBase a, SExprBase b, string name) => (a, b) switch
    {
        (CharacterValue x, CharacterValue y) => x.Value.CompareTo(y.Value),
        _ when IsNumber(a) && IsNumber(b) => CompareNumbers(a, b, name),
        _ when (a is DotNetObject || b is DotNetObject) && DotNet.TryCompare(a, b, name, out var order) => order,
        _ => throw CannotCompare(a, b, name)
    };

    internal static bool IsNumber(SExprBase x) =>
        x is ByteValue or IntValue or BigIntValue or DecimalValue or RatioValue or FloatValue or DoubleValue;

    // Negative, zero or positive as usual; null when either value is NaN.
    private static int? CompareNumbers(SExprBase a, SExprBase b, string name)
    {
        if (a is IntValue { Value: var i } && b is IntValue { Value: var j }) return i.CompareTo(j);

        var (x, y) = (RankOf(a, name), RankOf(b, name));
        var (low, high) = x <= y ? (x, y) : (y, x);

        if (high >= Rank.Float)
        {
            // C# has no conversion between big integers or decimals and floating point.
            if (low is Rank.BigInt or Rank.Decimal) throw CannotCompare(a, b, name);
            if (low is Rank.Byte or Rank.Int)
                return x <= y ? CompareExactly(ToLong(a), ToDouble(b)) : -CompareExactly(ToLong(b), ToDouble(a));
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

    // Whether = gives true of two numbers. False for a pair that it refuses to compare.
    internal static bool EqualNumbers(SExprBase a, SExprBase b)
    {
        if (!IsNumber(a) || !IsNumber(b)) return false;
        try
        {
            return CompareNumbers(a, b, "=") == 0;
        }
        catch (EvalException)
        {
            return false;
        }
    }

    private static long ToLong(SExprBase x) => x is ByteValue b ? b.Value : ((IntValue)x).Value;

    // Compares without rounding the integer to a double. Returns null for NaN.
    internal static int? CompareExactly(long integer, double floating)
    {
        const double twoToThe63 = 9223372036854775808.0;
        if (double.IsNaN(floating)) return null;
        if (floating >= twoToThe63) return -1;
        if (floating < -twoToThe63) return 1;

        var floor = Math.Floor(floating); // now certainly within long's range
        var order = integer.CompareTo((long)floor);
        if (order != 0) return Math.Sign(order);
        return floating > floor ? -1 : 0;
    }

    internal const string DifferentKindsTitle = "Values of different kinds";

    internal const string DifferentKindsHint = "(equals a b) is false for two kinds, and never an error.";

    private static EvalException CannotCompare(SExprBase a, SExprBase b, string name)
    {
        var equality = name is "=" or "/=";
        var numbers = IsNumber(a) && IsNumber(b);
        var suffix = numbers ? "; convert one first, e.g. with (double x) or (decimal x)" : "";
        var message = $"{name}: cannot compare {a.ToSyntax()} with {b.ToSyntax()}{suffix}";

        // Two values that could each be ordered, or any two for equality, are only wrong together.
        if (equality || Ordered(a) && Ordered(b))
        {
            var hint = numbers ? "Convert one first, e.g. with (double x) or (decimal x)."
                : equality ? DifferentKindsHint
                : "To compare a character by its code, convert it first with (int c).";
            var title = equality ? DifferentKindsTitle : "Values that cannot be compared";
            return EvalException.Blaming(message,
                new Blame(1, name, "", b) { Hint = hint, Other = (0, a, title) });
        }

        // It is the second that is at fault, unless the first is of a kind that cannot be ordered at all.
        return EvalException.Blaming(message, Ordered(a)
            ? new Blame(1, name, IsNumber(a) ? "Number" : "Character", b)
            : new Blame(0, name, "Number or Character", a) { Every = true });

        static bool Ordered(SExprBase x) => IsNumber(x) || x is CharacterValue or DotNetObject;
    }
}
