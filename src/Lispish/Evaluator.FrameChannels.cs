namespace Lispish;

// f/batch and f/from-chan, which take frames to and from channels. lib/frames.lsp runs them on the ch/ stages.
public sealed partial class Evaluator
{
    private void DefineFrameChannels()
    {
        DefineBuiltin("%frame-batch-arguments", args => BatchArguments(args[0], args[1]),
            signature: ["size", "arguments"], doc: "The source, timeout and buffer that f/batch was given.");
        DefineBuiltin("%frame-slices", args => Slices((FrameValue)args[1], (int)((IntValue)args[0]).Value),
            signature: ["size", "frame"], doc: "A frame cut into frames of a number of rows.");
        DefineBuiltin("%frame-of-batch", args => FrameOfBatch(args[0]),
            signature: ["rows"], doc: "A frame of the rows that f/batch took from a channel.");
        DefineBuiltin("%frame-need-channel", args => args[0] is ChanValue ? args[0] : throw NotAChannel(args[0]),
            signature: ["x"], doc: "The channel given to f/from-chan.");
        DefineBuiltin("%frame-gather", args => Gathered(args[0]),
            signature: ["values"], doc: "A frame of the rows and frames that came from a channel.");
        DefineBuiltin("%frame-taken", args =>
        {
            if (args[1] is FrameValue) return args[1];
            try
            {
                RequireRow("f/from-chan", args[1]);
            }
            catch (EvalException)
            {
                // Nothing more is wanted, so a producer that is waiting stops.
                ((ChanValue)args[0]).Chan.Close();
                throw;
            }

            return args[1];
        },
            signature: ["channel", "value"], doc: "A value that f/from-chan took, which is a row or a frame.");
    }

    private const int MostRowsInABatch = int.MaxValue;

    // The arguments of (f/batch size option... source), as a vector of the source, the timeout or nil, and the buffer.
    private static VectorValue BatchArguments(SExprBase size, SExprBase written)
    {
        const string function = "f/batch";
        const string Shape = "Give the number of rows, then a frame or a channel, such as (f/batch 100 ch).";
        var args = ItemsOf(written);

        if (size is FrameValue or ChanValue or LazyFrameValue)
            throw EvalException.About($"{function}: the number of rows comes first, but was given {Blame.Shown(size)}",
                new CallFault(Spot.Arg(0), "Expected a number of rows", $"this is {Blame.Describe(size)}")
                {
                    Hint = Shape,
                    Corrected = call => call.Count == 3 && call[2] is IntValue
                        ? $"Did you mean:\n\n    (f/batch {Blame.Shown(call[2])} {Blame.Shown(call[1])})"
                        : null
                });
        if (size is not IntValue { Value: > 0 and <= MostRowsInABatch })
            throw About($"{function}: the number of rows is an integer of 1 or more, but was given {Blame.Shown(size)}",
                Spot.Arg(0), "Bad number of rows",
                size is IntValue ? "this is less than 1" : $"this is {Blame.Describe(size)}", Shape);
        if (args.Count == 0)
            throw About($"{function} needs a frame or a channel after the number of rows", Spot.Call,
                "Missing source", "nothing to take rows from", Shape);

        var source = args[^1];
        if (source is LazyFrameValue { Plan: var plan }) RequireRows(function, plan, args.Count);
        if (source is not (FrameValue or ChanValue or LazyFrameValue))
        {
            var elsewhere = args.FindIndex(a => a is FrameValue or ChanValue or LazyFrameValue);
            if (elsewhere >= 0)
                throw About($"{function}: the frame or channel comes last, after the options", Spot.Arg(elsewhere + 1),
                    "Source out of place", "this comes last",
                    "Put the options before it, such as (f/batch 100 :timeout 50 ch).");
            if (source is GroupedFrameValue) AsFrame(function, source, args.Count);
            throw EvalException.About(
                $"{function}: expected a frame or a channel, but was given {Blame.Shown(source)}",
                new CallFault(Spot.Arg(args.Count), "Expected a frame or a channel", $"this is {Blame.Describe(source)}")
                {
                    Hint = source is VectorValue or List
                        ? "For a channel of the values of a sequence, use to-chan."
                        : Shape,
                    Corrected = source is VectorValue or List
                        ? call => CallFault.Rewrite("Put the rows on a channel with to-chan:", call, args.Count,
                            $"(to-chan {Blame.Shown(call[args.Count + 1])})")
                        : null
                });
        }

        var options = Options(function, new List([.. args.Take(args.Count - 1)]), 1, "timeout", "buffer");
        SExprBase Number(string name, long least, string what, SExprBase otherwise)
        {
            if (!options.TryGetValue(name, out var given)) return otherwise;
            if (given.Value is IntValue number && number.Value >= least && number.Value <= int.MaxValue) return number;
            throw About($"{function}: :{name} is {what}, but was given {Blame.Shown(given.Value)}",
                Spot.Arg(given.Argument), $"Bad {name}",
                given.Value is IntValue ? $"this is less than {least}" : $"this is {Blame.Describe(given.Value)}",
                $"Give {what}, such as :{name} {(name == "timeout" ? 50 : 4)}.");
        }

        var timeout = Number("timeout", 1, "a number of milliseconds above 0", NilValue.Instance);
        var buffer = Number("buffer", 0, "a number of frames, 0 or more", Numbers.Int(0));
        return VectorValue.Of([source, timeout, buffer]);
    }

    private static VectorValue Slices(FrameValue frame, int size)
    {
        var slices = new System.Collections.Generic.List<SExprBase>();
        for (var start = 0; start < frame.Height; start += size)
            slices.Add(frame.Slice(start, Math.Min(size, frame.Height - start)));
        return VectorValue.Of(slices);
    }

    private static FrameValue FrameOfBatch(SExprBase batch)
    {
        const string function = "f/batch";
        var rows = ItemsOf(batch);
        foreach (var row in rows)
            if (row is FrameValue)
                throw new EvalException(
                    $"{function}: the channel gives rows one at a time, but it gave a frame", default)
                {
                    InExpansion = true,
                    Explain = _ => new Diagnostic("Frame where a row was expected")
                    {
                        Primary = new Label(default, "this channel gave a frame"),
                        Hint = "To join frames into one, use f/from-chan. To cut them again, take their rows "
                            + "first: (f/batch 100 (ch/mapcat (fn [frame] frame) ch))."
                    }
                };
            else
                RequireRow(function, row);
        return FrameFrom(VectorValue.Of(rows));
    }

    private static FrameValue Gathered(SExprBase values)
    {
        var frames = new System.Collections.Generic.List<SExprBase>();
        var rows = new System.Collections.Generic.List<SExprBase>();
        void Flush()
        {
            if (rows.Count == 0) return;
            frames.Add(FrameFrom(VectorValue.Of(rows)));
            rows.Clear();
        }

        foreach (var value in ItemsOf(values))
            if (value is FrameValue)
            {
                Flush();
                frames.Add(value);
            }
            else
                rows.Add(value);

        Flush();
        return frames.Count == 0 ? new FrameValue([], 0) : Appended(frames);
    }

    // A value from a channel that is to be a row of a frame.
    private static void RequireRow(string function, SExprBase value)
    {
        var keyed = value is not MapValue map || map.Items.Keys.All(k => k is KeywordValue or StringValue);
        if (keyed && FieldsOf(function, value, Spot.Arg(0)) is not null) return;
        var what = keyed ? Blame.Describe(value) : "a map with a key that is not a keyword or a string";
        throw new EvalException(
            $"{function}: each value of the channel is a row, but it gave {Blame.Shown(value)}", default)
        {
            InExpansion = true,
            Explain = _ => new Diagnostic("Value that is not a row")
            {
                Primary = new Label(default, $"this channel gave {what}"),
                Hint = "Put maps or records on the channel, such as {:units 1}."
            }
        };
    }

    private static EvalException NotAChannel(SExprBase value) =>
        EvalException.About($"f/from-chan: expected a channel, but was given {Blame.Shown(value)}",
            new CallFault(Spot.Arg(0), "Expected a channel", $"this is {Blame.Describe(value)}")
            {
                Hint = value switch
                {
                    FrameValue => "It is a frame already, so use it as it is.",
                    _ => "For a frame of the items of a sequence, use f/from."
                }
            });
}
