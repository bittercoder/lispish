using Lispish;

namespace Lispish.Tests;

/// <summary>Counts, from any thread, how often code ran.</summary>
public static class Counter
{
    private static int _count;
    public static void Reset() => _count = 0;
    public static int Next() => Interlocked.Increment(ref _count);
    public static int Count => _count;
}

// A function given to .NET can be called from any thread, so what is shared between calls has to cope with that.
// Each test repeats itself, as a race doesn't show every time.
public class ThreadSafetyTests
{
    private const int Threads = 8;

    private static SExprBase Eval(Evaluator evaluator, string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    // Real threads, started together, so that they overlap.
    private static void Together(Action<int> work)
    {
        using var start = new Barrier(Threads);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                work(t);
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.Empty(failures.Select(e => e.Message).Distinct());
    }

    [Fact]
    public void Global_names_can_be_defined_and_read_at_once()
    {
        for (var round = 0; round < 20; round++)
        {
            using var evaluator = new Evaluator();
            Together(t =>
            {
                for (var i = 0; i < 200; i++)
                    Assert.Equal($"{i}", Eval(evaluator, $"(define x{t}-{i} {i}) x{t}-{i}").ToSyntax());
            });
            for (var t = 0; t < Threads; t++) Assert.Equal("199", Eval(evaluator, $"x{t}-199").ToSyntax());
        }
    }

    // A small scope keeps its names another way, and changes over as it grows.
    [Fact]
    public void A_scope_can_grow_while_it_is_read()
    {
        for (var round = 0; round < 3000; round++)
        {
            var scope = new Environment(new Environment());
            scope.Define("first", BooleanValue.True);
            var (done, lost) = (false, false);
            using var reading = new ManualResetEventSlim();
            var reader = new Thread(() =>
            {
                try
                {
                    while (!Volatile.Read(ref done))
                    {
                        lost |= !scope.TryLookup("first", out var value) || value != BooleanValue.True;
                        reading.Set();
                    }
                }
                catch (Exception) // such as from arrays that have gone
                {
                    lost = true;
                    reading.Set();
                }
            });
            reader.Start();
            reading.Wait(TestContext.Current.CancellationToken);
            for (var i = 0; i < 20; i++) scope.Define($"n{i}", NilValue.Instance);
            Volatile.Write(ref done, true);
            reader.Join();
            Assert.False(lost, $"A name was lost in round {round}");
        }
    }

    [Fact]
    public void Names_given_to_types_can_be_added_at_once()
    {
        for (var round = 0; round < 20; round++)
        {
            using var evaluator = new Evaluator();
            Together(t =>
            {
                for (var i = 0; i < 100; i++)
                    Eval(evaluator, $"(import System.Int32 :as I{t}-{i}) (defrecord R{t}-{i} (a)) "
                        + $"(cast I{t}-{i} 1) (R{t}-{i} 1)");
            });
        }
    }

    [Fact]
    public void Methods_can_be_added_while_others_are_called()
    {
        for (var round = 0; round < 20; round++)
        {
            using var evaluator = new Evaluator();
            Eval(evaluator, "(defgeneric f (a)) (defmethod f (a) 0)");
            Together(t =>
            {
                for (var i = 0; i < 200; i++)
                {
                    if (t == 0) Eval(evaluator, $"(defrecord R{i} ()) (defmethod f ((a R{i})) {i})");
                    else Assert.Equal("0", Eval(evaluator, "(f 1)").ToSyntax());
                }
            });
        }
    }

    [Fact]
    public void A_lazy_sequence_read_by_several_threads_is_produced_once()
    {
        for (var round = 0; round < 30; round++)
        {
            using var evaluator = new Evaluator();
            Counter.Reset();
            Eval(evaluator,
                "(define (from n) (lazy-seq (if (< n 200) (do (Lispish.Tests.Counter:Next) (cons n (from (+ n 1))))))) "
                + "(define s (map (lambda (x) x) (from 0)))");
            Together(_ => Assert.Equal("19900", Eval(evaluator, "(apply + s)").ToSyntax()));
            Assert.Equal(200, Counter.Count);
        }
    }

    [Fact]
    public void Fresh_names_are_all_different()
    {
        using var evaluator = new Evaluator();
        var names = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        Together(_ =>
        {
            for (var i = 0; i < 2000; i++) Assert.True(names.TryAdd(Eval(evaluator, "(gensym)").ToSyntax(), true));
        });
    }

    // An error says where the macro call that made the code is, whatever other threads are expanding.
    [Fact]
    public void Macros_can_be_expanded_at_once()
    {
        using var evaluator = new Evaluator();
        Eval(evaluator, "(defmacro fail () `(/ 1 0))");
        Together(t =>
        {
            var source = new string('\n', t) + "(fail)";
            for (var i = 0; i < 500; i++)
            {
                var error = Assert.Throws<EvalException>(() => Eval(evaluator, source));
                Assert.Equal(t + 1, error.Position.Line);
            }
        });
    }
}
