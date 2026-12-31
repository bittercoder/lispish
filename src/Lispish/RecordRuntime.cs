using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lispish;

/// <summary>What the classes made for records call. It is public only so that they can.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RecordRuntime
{
    /// <summary>Whether two field values are equal: Lispish collections by value, and anything else as .NET has it.</summary>
    public static bool AreEqual(object? first, object? second)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Records are nested too deeply to compare", default);
        return first is SExprBase one && second is SExprBase other
            ? Sequences.AreEqual(one, other)
            : Equals(first, second);
    }

    /// <summary>A hash code of field values that agrees with <see cref="AreEqual"/>.</summary>
    public static int HashOf(object?[] values)
    {
        var hash = new HashCode();
        foreach (var value in values) hash.Add(value is ISequence ? Sequences.HashCodeOfAny : value?.GetHashCode() ?? 0);
        return hash.ToHashCode();
    }

    /// <summary>A record as C# writes one.</summary>
    public static string Describe(string type, string names, object?[] values)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("A record is nested too deeply to print", default);
        var text = new StringBuilder(type).Append(" {");
        var written = names.Split(' ');
        for (var i = 0; i < values.Length; i++)
            text.Append(i == 0 ? " " : ", ").Append(written[i]).Append(" = ").Append(values[i]);
        return text.Append(" }").ToString();
    }
}
