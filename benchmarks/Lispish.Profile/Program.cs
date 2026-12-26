using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

// Lispish.Profile trace.nettrace [rows]: what a trace taken with --profile gc-verbose allocated, by type and by the
// method of Lispish's that asked for it. The runtime reports one allocation in each 100 KB, so these are proportions of
// a sample. CPU time is left to sample.py, as the sampler of EventPipe puts the time of one method on another.
var rows = args.Length > 1 ? int.Parse(args[1]) : 12;
var etlx = TraceLog.CreateFromEventPipeDataFile(args[0]);
using (var log = TraceLog.OpenOrConvert(etlx))
{
    var types = new Tally();
    var methods = new Tally();
    var both = new Tally();
    foreach (var data in log.Events)
    {
        if (data is not GCAllocationTickTraceData tick) continue;
        var method = Owner(tick.CallStack());
        types.Add(tick.TypeName, tick.AllocationAmount64);
        methods.Add(method, tick.AllocationAmount64);
        both.Add($"{tick.TypeName}  in  {method}", tick.AllocationAmount64);
    }

    types.Print("Allocation by type", rows);
    methods.Print("Allocation by the nearest Lispish method", rows);
    both.Print("Allocation by type and method", rows);
}

File.Delete(etlx);

static string Owner(TraceCallStack? stack)
{
    for (; stack is not null; stack = stack.Caller)
    {
        var name = stack.CodeAddress.FullMethodName;
        if (!name.StartsWith("Lispish") || name.StartsWith("Lispish.Benchmarks")) continue;
        var parameters = name.IndexOf('(');
        return parameters < 0 ? name : name[..parameters];
    }

    return "(no Lispish method)";
}

internal sealed class Tally
{
    private readonly Dictionary<string, long> _counts = [];
    private long _total;

    public void Add(string key, long amount)
    {
        _counts[key] = _counts.GetValueOrDefault(key) + amount;
        _total += amount;
    }

    public void Print(string title, int rows)
    {
        Console.WriteLine($"\n{title}");
        foreach (var (key, amount) in _counts.OrderByDescending(c => c.Value).Take(rows))
            Console.WriteLine($"  {(double)amount / _total,6:P1}  {key}");
    }
}
