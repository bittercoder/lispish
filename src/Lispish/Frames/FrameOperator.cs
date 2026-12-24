namespace Lispish;

/// <summary>What a core function does with a missing value.</summary>
internal enum FrameNilRule { Given, Nil, False }

/// <summary>
/// A core function as a column expression knows it, which is all that any way of working an expression out goes by: what
/// it does with a missing value, the type of column it gives, whether it can fail, and the loop over whole columns that
/// does it, where there is one. The function itself is called value by value where there is none.
/// </summary>
internal sealed record FrameOperator(string Name, FrameNilRule Nil,
    FrameArithmetic? Arithmetic = null, FrameComparison? Comparison = null, FrameFunction? Function = null)
{
    private static readonly string[] Plain = ["float", "decimal"];

    private static readonly string[] Tests = ["zero?", "pos?", "neg?", "even?", "odd?"];

    public static readonly IReadOnlyDictionary<string, FrameOperator> All = ((FrameOperator[])
    [
        new("+", FrameNilRule.Nil, FrameArithmetic.Add),
        new("-", FrameNilRule.Nil, FrameArithmetic.Subtract),
        new("*", FrameNilRule.Nil, FrameArithmetic.Multiply),
        new("/", FrameNilRule.Nil, FrameArithmetic.Divide),
        new("=", FrameNilRule.False, Comparison: FrameComparison.Equal),
        new("/=", FrameNilRule.False, Comparison: FrameComparison.NotEqual),
        new("not=", FrameNilRule.False, Comparison: FrameComparison.NotEqual),
        new("!=", FrameNilRule.False, Comparison: FrameComparison.NotEqual),
        new("<", FrameNilRule.False, Comparison: FrameComparison.Less),
        new(">", FrameNilRule.False, Comparison: FrameComparison.Greater),
        new("<=", FrameNilRule.False, Comparison: FrameComparison.AtMost),
        new(">=", FrameNilRule.False, Comparison: FrameComparison.AtLeast),
        new("not", FrameNilRule.Given),
        new("inc", FrameNilRule.Nil, Function: FrameFunction.Inc),
        new("dec", FrameNilRule.Nil, Function: FrameFunction.Dec),
        new("abs", FrameNilRule.Nil, Function: FrameFunction.Abs),
        new("quot", FrameNilRule.Nil, Function: FrameFunction.Quot),
        new("min", FrameNilRule.Nil, Function: FrameFunction.Min),
        new("max", FrameNilRule.Nil, Function: FrameFunction.Max),
        new("rem", FrameNilRule.Nil, Function: FrameFunction.Rem),
        new("mod", FrameNilRule.Nil, Function: FrameFunction.Mod),
        new("double", FrameNilRule.Nil, Function: FrameFunction.Double),
        new("int", FrameNilRule.Nil, Function: FrameFunction.Int),
        new("zero?", FrameNilRule.False, Function: FrameFunction.IsZero),
        new("pos?", FrameNilRule.False, Function: FrameFunction.IsPositive),
        new("neg?", FrameNilRule.False, Function: FrameFunction.IsNegative),
        new("even?", FrameNilRule.False, Function: FrameFunction.IsEven),
        new("odd?", FrameNilRule.False, Function: FrameFunction.IsOdd),
        .. Plain.Select(n => new FrameOperator(n, FrameNilRule.Nil))
    ]).ToDictionary(o => o.Name, StringComparer.Ordinal);

    private bool IsEquality => Comparison is FrameComparison.Equal or FrameComparison.NotEqual;

    /// <summary>The result over whole columns, or null where it has to be worked out a row at a time.</summary>
    public FrameColumn? Kernel(FrameColumn[] args)
    {
        if (Arithmetic is { } arithmetic)
        {
            if (args.Length == 0) return null;
            if (args.Length == 1)
            {
                if (arithmetic is FrameArithmetic.Add or FrameArithmetic.Multiply) return null;
                var constant = new long[args[0].Length];
                if (arithmetic == FrameArithmetic.Divide) Array.Fill(constant, 1);
                return FrameKernels.Arithmetic(arithmetic, FrameColumn.Ints("", constant, null), args[0]);
            }

            var total = args[0];
            for (var i = 1; i < args.Length && total is not null; i++)
                total = FrameKernels.Arithmetic(arithmetic, total, args[i]);
            return total;
        }

        if (Comparison is { } comparison)
        {
            // More than two values are compared each with the next, and /= each with every other, which is left to =.
            if (args.Length < 2 || args.Length > 2 && comparison == FrameComparison.NotEqual) return null;
            FrameColumn? all = null;
            for (var i = 1; i < args.Length; i++)
            {
                if (FrameKernels.Compare(comparison, args[i - 1], args[i]) is not { } pair) return null;
                all = all is null ? pair : FrameKernels.Both(all, pair);
            }

            return all;
        }

        if (Function is { } function) return FrameKernels.Function(function, args);

        return Name == "not" && args.Length == 1 ? FrameKernels.Not(args[0]) : null;
    }

    /// <summary>The type of the column it gives for arguments of these types, which is any where that cannot be told.</summary>
    public FrameType ResultType(IReadOnlyList<FrameType> args)
    {
        if (Comparison is not null || Name == "not" || Tests.Contains(Name)) return FrameType.Bool;
        if (Arithmetic is not { } arithmetic || args.Count == 0 || !args.All(t => t.IsNumeric())) return FrameType.Any;
        var doubles = args.Contains(FrameType.Double);
        var decimals = args.Contains(FrameType.Decimal);
        if (doubles) return decimals ? FrameType.Any : FrameType.Double;
        if (decimals) return FrameType.Decimal;
        // A sum or a product of ints that does not fit one is a larger number, in a column of any.
        return arithmetic == FrameArithmetic.Divide ? FrameType.Double : FrameType.Any;
    }

    /// <summary>Whether it gives a result for every value of columns of these types, and so can be given any rows.</summary>
    public bool CannotFail(IReadOnlyList<FrameType> args)
    {
        if (args.Count == 0) return false;
        if (Name == "not") return args.Count == 1;
        // A double and a decimal cannot be compared, or put together, without saying which is meant.
        var numbers = args.All(t => t.IsNumeric())
            && !(args.Contains(FrameType.Double) && args.Contains(FrameType.Decimal));
        // Text and true or false can only be asked whether they are the same.
        if (Comparison is not null)
            return args.Count > 1
                && (numbers || IsEquality && args.All(t => t == args[0]) && args[0] is FrameType.String or FrameType.Bool);
        // Only arithmetic on doubles has no overflow and no division by zero.
        return Arithmetic is not null && numbers && args.Contains(FrameType.Double);
    }

    /// <summary>Whether it is always worked out over whole columns, so that the column it gives is of its result type.</summary>
    public bool KeepsItsType(IReadOnlyList<FrameType> args) =>
        // There is no loop over a column for a decimal with a double, which CannotFail leaves out already.
        args.Count == 2 ? CannotFail(args) && Name != "not" : Arithmetic is not null && args.Count > 2 && CannotFail(args);
}
