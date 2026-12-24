using System.Collections.Concurrent;

namespace Lispish.Tests;

// What a monitor or a link asked of a process that is busy, on another thread, is told of it. The message sent next can
// be taken, and end the process, before that thread has heard of the monitor.
public class MonitorOrderTests
{
    // A process that is still starting when it is watched, so that the message is waiting when it first asks for one.
    private const string Slow = """
        (define (slow) (spawn (async-lambda ()
                                (System.Threading.Thread:Sleep 50)
                                (receive m (throw (new System.InvalidOperationException "boom"))))))
        """;

    private static async Task<string> Run(string source)
    {
        using var evaluator = new Evaluator { ProcessThreads = 4 };
        evaluator.ProcessCrashed = (_, _) => { };
        var result = await evaluator.EvalAllAsync(Slow + source).WaitAsync(TimeSpan.FromSeconds(30));
        evaluator.StopProcesses();
        return result.ToSyntax();
    }

    [Fact]
    public async Task A_monitor_made_before_the_message_that_ends_a_process_gives_the_reason_it_ended()
    {
        var reason = await Run("""
            (define out (promise-chan))
            (define p (slow))
            (spawn (async-lambda ()
                     (let (ref (monitor p))
                       (send p :go)
                       (receive (list :down r from reason) (>! out reason)))))
            (<! out)
            """);
        Assert.StartsWith("(:error \"boom", reason);
    }

    [Fact]
    public async Task A_link_made_before_the_message_that_ends_a_process_gives_the_reason_it_ended()
    {
        var reason = await Run("""
            (define out (promise-chan))
            (define p (slow))
            (spawn (async-lambda ()
                     (trap-exit true)
                     (link p)
                     (send p :go)
                     (receive (list :exit from reason) (>! out reason))))
            (<! out)
            """);
        Assert.StartsWith("(:error \"boom", reason);
    }

    [Fact]
    public async Task A_call_to_a_server_that_crashes_on_it_says_why()
    {
        var said = await Run("""
            (defserver s (init () (System.Threading.Thread:Sleep 50) 0) (call :get n n))
            (define p (spawn s))
            (try (await (call p :get)) (catch System.InvalidOperationException e (.Message e)))
            """);
        Assert.StartsWith("\"call: the server ended before it answered: (:error \\\"defserver: a clause must give", said);
    }
}
