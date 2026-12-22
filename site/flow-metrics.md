# Flow metrics

A running flow reports counts and timings to .NET's `System.Diagnostics.Metrics`, as the meter `Lispish.Flows`.
`dotnet-counters`, OpenTelemetry or your own `MeterListener` can read it.

You don't switch anything on. A flow is registered when `flow/start` starts it and removed when it ends. The function
timings are recorded only while something listens.

Each evaluator has its own meter, which is disposed with it. A flow's series stop when the flow ends, so a collector may
miss its last counts. [`flow/inspect`](flows-watching.md) still returns them after the flow has ended.

## Tags

Every measurement has the tags `flow.name` and `flow.id`, except `lispish.flow.running`, which counts all flows. The id
tells apart two runs of one name.

A node's measurements add `node.id`, `node.kind` and `node.op`. Inside a subflow the id is `outer/inner`. An edge's
measurements add `edge.from`, `edge.to` and `edge.input`, the position of the edge among the reader's inputs.

## Instruments

| Name | Kind | Tags | What it is |
| --- | --- | --- | --- |
| `lispish.flow.running` | up-down counter | | flows started and not yet ended |
| `lispish.flow.node.items.in` | counter | node | items taken from its inputs (a source: pulled) |
| `lispish.flow.node.items.out` | counter | node | items put on its outputs |
| `lispish.flow.node.items.dropped` | counter | node | items dropped by a policy, a full dropping or sliding buffer, or a closed `split` port |
| `lispish.flow.node.errors` | counter | node | failed calls, counting each retried attempt |
| `lispish.flow.node.workers.busy` | gauge | node | workers working on an item |
| `lispish.flow.node.workers.total` | gauge | node | workers the node has |
| `lispish.flow.node.state` | gauge | node, `state` | 1 for the state the node is in: `idle`, `running`, `blocked-on-put`, `blocked-on-take`, `done` or `failed` |
| `lispish.flow.node.duration` | histogram, seconds | node | the time of one call of the node's function, for each attempt |
| `lispish.flow.edge.depth` | gauge | edge | items in the buffer of the edge |
| `lispish.flow.edge.capacity` | gauge | edge | the size of that buffer |
| `lispish.flow.edge.pending_puts` | gauge | edge | puts waiting for room: the producer is held back |

The counters and gauges are read when a collector asks, so they add no work to the flow.

To find a slow node, look for a full edge with pending puts. The node reading that edge is the one to look at.

## Viewing them

To watch a process that runs flows, use `dotnet-counters`:

```text
dotnet-counters monitor --counters Lispish.Flows --process-id <pid>
```

With OpenTelemetry, add the meter by name and export wherever you already send metrics:

```text
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics
        .AddMeter("Lispish.Flows")
        .AddOtlpExporter());
```

In your own code, set a callback for each number type. Counters are `long`, gauges of edges and the count of running
flows are `int`, and durations are `double`.

```csharp
using System.Diagnostics.Metrics;

using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, l) =>
{
    if (instrument.Meter.Name == "Lispish.Flows") l.EnableMeasurementEvents(instrument);
};
listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Console.WriteLine($"{instrument.Name} {value}"));
listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Console.WriteLine($"{instrument.Name} {value}"));
listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Console.WriteLine($"{instrument.Name} {value}"));
listener.Start();

// Call this whenever you want to read the counters and gauges
listener.RecordObservableInstruments();
```
