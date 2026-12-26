namespace Lispish;

/// <summary>
/// A call that was waiting for a result when an error was raised. One with no function stands for calls left out of
/// the middle of a long list, and <see cref="Times"/> says how many.
/// </summary>
public sealed record CalledFrom(string? Function, SourcePosition At, int Times)
{
    public CalledFrom(string? Function, SourcePosition At) : this(Function, At, 1)
    {
    }
}

// The calls an error has passed through on its way out. It keeps both ends of a long list, and counts a call that
// repeats, as in recursion, rather than listing it again, so its size does not grow with the depth.
internal sealed class CallTrace
{
    private const int Innermost = 8;
    private const int Outermost = 2;

    private readonly List<CalledFrom> _inner = [];
    private readonly List<CalledFrom> _outer = [];
    private int _leftOut;

    public CallTrace Copy()
    {
        var copy = new CallTrace { _leftOut = _leftOut };
        copy._inner.AddRange(_inner);
        copy._outer.AddRange(_outer);
        return copy;
    }

    public void Add(string function, SourcePosition at)
    {
        var list = _outer.Count > 0 ? _outer : _inner;
        if (list.Count > 0 && list[^1] is var last && last.At == at && last.Function == function)
        {
            list[^1] = last with { Times = last.Times + 1 };
            return;
        }

        var call = new CalledFrom(function, at);
        if (_inner.Count < Innermost)
        {
            _inner.Add(call);
            return;
        }

        _outer.Add(call);
        if (_outer.Count <= Outermost) return;
        _leftOut += _outer[0].Times;
        _outer.RemoveAt(0);
    }

    // A call the error is shown at already says nothing more.
    public IReadOnlyList<CalledFrom> Calls(SourcePosition shown)
    {
        var skip = _inner.Count > 0 && _inner[0].At == shown && _inner[0].Times == 1 ? 1 : 0;
        CalledFrom[] gap = _leftOut > 0 ? [new CalledFrom(null, default, _leftOut)] : [];
        return [.._inner.Skip(skip), ..gap, .._outer];
    }
}
