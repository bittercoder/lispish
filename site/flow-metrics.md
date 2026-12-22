# Flow metrics

A running flow reports what it is doing to .NET's `System.Diagnostics.Metrics`, as the meter `Lispish.Flows`. Nothing
needs switching on: a flow is registered when `flow/start` starts it and removed when it ends, and until something
listens to the meter it costs the flow nothing. Anything that reads .NET metrics sees it: `dotnet-counters`,
OpenTelemetry, or a `MeterListener` in your own code.

The meter belongs to the evaluator that runs the flows, and goes when the evaluator is disposed, so a host that makes
and drops evaluators leaves nothing behind. A flow's series stop when the flow ends (completed, stopped or failed), so a
final count is not kept: read it with `flow/inspect` or `flow/%node-stats` before then.

## Tags

Every measurement but `lispish.flow.running` (which counts all flows together) has the tags `flow.name` and `flow.id`. The id tells apart two running flows of one name. A node's
measurements add `node.id` (the id in the flattened graph, so `outer/inner` inside a subflow), `node.kind` and
`node.op`. An edge's add `edge.from`, `edge.to` and `edge.input` (the position of the input of the consumer).

## Instruments

| Name | Kind | Tags | What it is |
| --- | --- | --- | --- |
| `lispish.flow.running` | up-down counter | | flows started and not yet ended |
| `lispish.flow.node.items.in` | counter | node | items taken from its inputs (a source: pulled) |
| `lispish.flow.node.items.out` | counter | node | items put on its outputs |
| `lispish.flow.node.items.dropped` | counter | node | items dropped by a policy or a full dropping or sliding buffer |
| `lispish.flow.node.errors` | counter | node | failed calls, counting each retried attempt |
| `lispish.flow.node.workers.busy` | gauge | node | workers working on an item |
| `lispish.flow.node.workers.total` | gauge | node | workers the node has |
| `lispish.flow.node.state` | gauge | node, `state` | 1 for the state the node is in: `idle`, `running`, `blocked-on-put`, `blocked-on-take`, `done` or `failed` |
| `lispish.flow.node.duration` | histogram, seconds | node | the time of one call of the node's function, for each attempt |
| `lispish.flow.edge.depth` | gauge | edge | items in the buffer of the edge |
| `lispish.flow.edge.capacity` | gauge | edge | the size of that buffer |
| `lispish.flow.edge.pending_puts` | gauge | edge | puts waiting for room: the producer is held back |

The counters and gauges are read when a collector asks, so they add no work to the flow. The duration is the one thing
the nodes record as they go, and only when something listens to it. A node is blocked on its output when its edge has
pending puts and a depth equal to its capacity, which is how a slow consumer shows up: look for the edge that is full
and the node behind it that is `running`.

## Viewing them

With `dotnet-counters` on a process that runs flows:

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

Or in your own code:

```text
using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, l) =>
{
    if (instrument.Meter.Name == "Lispish.Flows") l.EnableMeasurementEvents(instrument);
};
listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Console.WriteLine($"{instrument.Name} {value}"));
listener.Start();
listener.RecordObservableInstruments();
```
