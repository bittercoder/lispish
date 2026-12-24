using System.Globalization;

namespace Lispish;

// f/sink, which writes what a lazy plan gives a batch at a time (see Evaluator.FrameStreaming.cs), and the batches of a
// plan that f/batch puts on a channel.
public sealed partial class Evaluator
{
    private void DefineFrameSinks()
    {
        DefineBuiltin("%frame-sink", args => Sink(args[0], PathOf("f/sink", args[1], 1), args[2]),
            signature: "plan path options", doc: "Writes what a lazy plan gives to a file, a batch at a time.");
        DefineBuiltin("%frame-plan?", args => Boolean(args[0] is LazyFrameValue),
            signature: "x", doc: "True if x is a lazy plan.");
        DefineBuiltin("%frame-plan-batches",
            args => new DotNetObject(Sized(((LazyFrameValue)args[1]).Plan, (int)((IntValue)args[0]).Value)),
            signature: "size plan", doc: "The rows that a lazy plan gives, as frames of a number of rows.");
    }

    // A plan of a group-by gives groups, which are not rows.
    private static void RequireRows(string function, FramePlan plan, int argument)
    {
        if (plan is FrameStep { Verb.Short: "group-by", Groups: var groups })
            AsFrame(function, groups ?? new GroupedFrameValue(new FrameValue([], 0), [], [], 0), argument);
    }

    private IntValue Sink(SExprBase source, string path, SExprBase written)
    {
        const string function = "f/sink";
        var format = FrameFormat(function, path, written, 1);
        if (format is not ("csv" or "tsv"))
            throw About($"{function} writes CSV and TSV a batch at a time, but was asked for {format}", Spot.Arg(1),
                "Format that cannot be streamed", $"this is {format}",
                "Write a .csv or .tsv file, or give f/write the frame that f/collect returns.");
        var given = ItemsOf(written);
        for (var i = 0; i < given.Count; i += 2)
            if (given[i] is KeywordValue { Name: "short-rows" or "long-rows" } option)
                throw About($"{function}: :{option.Name} is for reading a file, and {function} writes one", Spot.Arg(2 + i),
                    "Reading option on a writer", $"the :{option.Name} here has nothing to read",
                    $"Give :{option.Name} to the f/scan that reads the file.");
        var options = FrameOptions.Read(function, written, 2, "format", "separator", "batch");
        var separator = options.Separator(format == "tsv" ? '\t' : ',');
        var run = new Run(options.Count("batch", DefaultBatch), true, function);
        var plan = source switch
        {
            LazyFrameValue lazy => lazy.Plan,
            _ => SourceOf(AsFrame(function, source))
        };
        RequireRows(function, plan, 0);
        return Numbers.Int(WriteBatches(path, separator, () => Open(Optimize(plan), null, _ => false, run), run));
    }

    // Written beside the file and then moved over it, so that the file is never left with only some of the rows, and so
    // that a plan can write over the file it reads.
    private long WriteBatches(string path, char separator, Func<Batches> open, Run run)
    {
        const string function = "f/sink";
        var written = new List<string>();
        string full = null!;
        StreamWriter? output = null;

        // What the file system refuses is said as f/write says it.
        void Writing(Action write)
        {
            Exception failure;
            try
            {
                write();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                failure = e;
            }

            throw CannotUse(function, "write", path, 1, failure);
        }

        string Temporary()
        {
            var name = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
            written.Add(name);
            return name;
        }

        try
        {
            var seen = new Dictionary<string, HashSet<(FrameType Type, bool Days)>>(StringComparer.Ordinal);
            IReadOnlyList<string> names = [];
            long rows = 0;
            Writing(() =>
            {
                // A link is written through, as f/write does.
                full = (File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName : null)
                       ?? Path.GetFullPath(path);
                // A folder, or a file that may not be written, is refused here, as it would be to f/write.
                if (File.Exists(full) || Directory.Exists(full)) new FileStream(full, FileMode.Open, FileAccess.Write).Dispose();
                output = new StreamWriter(new FileStream(Temporary(), FileMode.CreateNew, FileAccess.Write));
            });

            var writer = new CsvWriter(output!, separator);
            var first = true;
            var batches = open();
            foreach (var batch in batches.Rows)
            {
                Writing(() =>
                {
                    if (first)
                    {
                        names = [.. batch.Columns.Select(c => c.Name)];
                        if (batch.Width > 0) writer.Record(names);
                    }

                    FrameCsv.WriteRows(batch, writer);
                });
                first = false;
                rows += batch.Height;
                foreach (var column in batch.Columns)
                    if (KindOf(column) is { } kind)
                    {
                        if (!seen.TryGetValue(column.Name, out var kinds)) seen[column.Name] = kinds = [];
                        kinds.Add(kind);
                    }
            }

            Writing(output!.Dispose);
            var result = written[0];
            var changes = names
                .Select(n => Change(n, Widened(seen.GetValueOrDefault(n), batches.Made.GetValueOrDefault(n)), run.Verb))
                .ToArray();
            if (changes.Any(c => c is not null))
                Writing(() =>
                {
                    using var input = new StreamReader(written[0]);
                    using var again = new StreamWriter(result = Temporary());
                    Rewrite(input, new CsvWriter(again, separator), separator, changes);
                });

            Writing(() =>
            {
                if (!OperatingSystem.IsWindows() && !OperatingSystem.IsBrowser() && File.Exists(full))
                    File.SetUnixFileMode(result, File.GetUnixFileMode(full));
                File.Move(result, full, overwrite: true);
            });
            return rows;
        }
        finally
        {
            // Closed already unless something failed, when what failed is what is said.
            try
            {
                output?.Dispose();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

            foreach (var file in written)
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // What stopped the writing is what is said.
                }
        }
    }

    // What has to be done to the text of a column of which some rows were written as a narrower type than the column of
    // the whole frame is, or null where nothing has.
    private static Func<string, string>? Change(string name, HashSet<(FrameType Type, bool Days)>? kinds, string verb)
    {
        if (kinds is not { Count: > 1 }) return null;
        RequireExactMixture(verb, name, kinds.Select(k => ((FrameType, bool)?)k));
        // Ints among doubles are written as doubles are, and days among times with the time.
        if (kinds.All(k => k.Type is FrameType.Int or FrameType.Double) && kinds.Any(k => k.Type == FrameType.Int))
            return text => FrameText.IsInteger(text)
                ? FrameText.Write(new DoubleValue(long.Parse(text, CultureInfo.InvariantCulture)))!
                : text;
        if (kinds.All(k => k.Type == FrameType.Date))
            return text => text.Length == 10 ? text + " 00:00:00" : text;
        return null;
    }

    private static void Rewrite(TextReader input, CsvWriter output, char separator, Func<string, string>?[] changes)
    {
        var reader = new CsvReader(input, separator, "f/sink", int.MaxValue);
        var fields = new System.Collections.Generic.List<string?>();
        for (var header = true; reader.Read(fields); header = false)
        {
            for (var i = 0; i < fields.Count; i++)
                output.Field(i, !header && fields[i] is { } text && changes[i] is { } change ? change(text) : fields[i]);
            output.End();
        }
    }

    // ---- batches for a channel

    // Frames of a number of rows, and one of the rows left over. A plan is run only as they are asked for.
    private IEnumerable<FrameValue> Sized(FramePlan plan, int size)
    {
        var run = new Run(Math.Max(size, DefaultBatch), true, "f/batch");
        var waiting = new System.Collections.Generic.List<FrameValue>();
        var rows = 0;
        // The program sees the types of the frames, so what is made has to be of the type it has in the whole.
        foreach (var batch in Open(Optimize(plan), null, _ => true, run).Rows)
        {
            if (batch.Height == 0) continue;
            waiting.Add(batch);
            rows += batch.Height;
            if (rows < size) continue;
            var together = Together(waiting, run.Verb);
            var start = 0;
            for (; rows - start >= size; start += size) yield return together.Slice(start, size);
            waiting.Clear();
            rows -= start;
            if (rows > 0) waiting.Add(together.Slice(start, rows));
        }

        if (rows > 0) yield return Together(waiting, run.Verb);
    }
}
