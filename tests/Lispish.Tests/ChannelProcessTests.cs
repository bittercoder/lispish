using Lispish;

namespace Lispish.Tests;

/// <summary>The bridge between channels and processes: forward, mailbox->chan, reply channels and shared work queues.</summary>
[Collection(RunsAloneCollection.Name)]
public class ChannelProcessTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private const string Collector = """
        (define-async (collect n)
          (if (zero? n) '()
              (receive m (cons m (await (collect (- n 1)))))))
        """;

    [Fact]
    public async Task Forward_delivers_in_order() =>
        Assert.Equal("(1 2 3 :normal)", await Run(Collector + """
            (define ch (chan 3))
            (define result (chan 1))
            (define target (spawn (async-lambda () (>! result (await (collect 3))))))
            (define pump (forward ch target))
            (await (onto-chan! ch '(1 2 3)))
            (define got (await (chan-take result)))
            (concat got (list (await (wait-exit pump))))
            """));

    [Fact]
    public async Task Forward_can_tell_so_that_a_server_gets_the_values() =>
        Assert.Equal("(:got 1 2)", await Run("""
            (defserver sink
              (init () '())
              (call :all xs (reply (reverse xs) xs))
              (tell x xs (noreply (cons x xs))))
            (define s (spawn sink))
            (define ch (chan 2))
            (define pump (forward ch s :tell true))
            (await (onto-chan! ch '(1 2)))
            (await (wait-exit pump))
            (define answer (chan 1))
            (define asker (spawn (async-lambda () (>! answer (cons :got (await (call s :all)))))))
            (await (chan-take answer))
            """));

    [Fact]
    public async Task Forward_stops_when_the_target_dies() =>
        Assert.Equal(":normal", await Run("""
            (define ch (chan))
            (define target (spawn (async-lambda () (receive :never nil))))
            (define pump (forward ch target))
            (exit target :boom)
            (await (wait-exit pump))
            """));

    [Fact]
    public async Task Forward_stops_when_told_to_and_takes_nothing_more() =>
        Assert.Equal("(:normal 7)", await Run("""
            (define ch (chan 1))
            (define target (spawn (async-lambda () (receive :never nil))))
            (define pump (forward ch target))
            (await (System.Threading.Tasks.Task:Delay 30))
            (stop-forward pump)
            (define reason (await (wait-exit pump)))
            (offer! ch 7)
            (await (System.Threading.Tasks.Task:Delay 30))
            (list reason (poll! ch))
            """));

    [Fact]
    public async Task Forward_of_a_channel_closed_with_an_error_tells_the_error() =>
        Assert.Equal("(:channel-error \"boom\")", await Run("""
            (define ch (chan 1))
            (define result (chan 1))
            (define target (spawn (async-lambda ()
                                    (receive (list :channel-error c e) (>! result (list :channel-error e))))))
            (define pump (forward ch target))
            (close! ch "boom")
            (await (chan-take result))
            """));

    [Fact]
    public async Task Forward_can_exit_with_the_error_instead() =>
        Assert.Equal(":channel-error", await Run("""
            (define ch (chan 1))
            (define target (spawn (async-lambda () (receive :never nil))))
            (define pump (forward ch target :on-error :exit))
            (close! ch "boom")
            (first (await (wait-exit pump)))
            """));

    [Fact]
    public async Task Forward_can_tell_when_the_channel_closes() =>
        Assert.Equal(":closed", await Run("""
            (define ch (chan 1))
            (define result (chan 1))
            (define target (spawn (async-lambda ()
                                    (receive (list :channel-closed c) (>! result :closed)))))
            (define pump (forward ch target :on-close true))
            (close! ch)
            (await (chan-take result))
            """));

    [Fact]
    public async Task A_pump_ends_when_its_owner_ends()
    {
        Assert.Equal("(:normal :normal)", await Run("""
            (define ch (chan))
            (define target (spawn (async-lambda () (receive :never nil))))
            (define pumps (chan 1))
            (define owner (spawn (async-lambda () (>! pumps (forward ch target)))))
            (define pump (await (chan-take pumps)))
            (list (await (wait-exit owner)) (await (wait-exit pump)))
            """));
    }

    [Fact]
    public async Task A_pump_ends_when_its_owner_crashes() =>
        Assert.Equal("(:error true)", await Run("""
            (define ch (chan))
            (define target (spawn (async-lambda () (receive :never nil))))
            (define pumps (chan 1))
            (define owner (spawn (async-lambda ()
                                   (>! pumps (forward ch target))
                                   (throw (new System.InvalidOperationException "oops")))))
            (define pump (await (chan-take pumps)))
            (list (first (await (wait-exit owner)))
                  (do (await (wait-exit pump)) (not (process-alive? pump))))
            """));

    // ---- mailbox->chan

    [Fact]
    public async Task A_process_can_select_over_a_channel_and_its_mailbox() =>
        Assert.Equal("((:chan 1) (:mail (:job 2)))", await Run("""
            (define ch (chan))
            (define out (chan 4))
            (define ready (chan 1))
            (define p (spawn (async-lambda ()
                               (let (inbox (mailbox->chan :job))
                                 (>! ready :ready)
                                 (doseq (i (range 2))
                                   (>! out (select ((<! ch) v (list :chan v))
                                                   ((<! inbox) m (list :mail m)))))))))
            (await (chan-take ready))
            (await (go (>! ch 1)))
            (send p (list :job 2))
            (list (await (chan-take out)) (await (chan-take out)))
            """));

    [Fact]
    public async Task Mailbox_chan_takes_only_the_messages_with_its_tag_and_leaves_the_rest() =>
        Assert.Equal("((:job 1) :other)", await Run("""
            (define out (chan 2))
            (define ready (chan 1))
            (define p (spawn (async-lambda ()
                               (let (inbox (mailbox->chan :job 4))
                                 (>! ready :ready)
                                 (receive :go nil)
                                 (>! out (<! inbox))
                                 (>! out (receive m m))))))
            (await (chan-take ready))
            (send p :other)
            (send p (list :job 1))
            (send p :go)
            (list (await (chan-take out)) (await (chan-take out)))
            """));

    [Fact]
    public async Task Mailbox_chan_closes_when_the_process_ends() =>
        Assert.Equal("(nil)", await Run("""
            (define chans (chan 1))
            (define p (spawn (async-lambda () (>! chans (mailbox->chan :x)))))
            (define c (await (chan-take chans)))
            (await (wait-exit p))
            (list (await (chan-take c)))
            """));

    [Fact]
    public async Task Mailbox_chan_outside_a_process_is_an_error() =>
        await Assert.ThrowsAsync<EvalException>(() => Run("(mailbox->chan :x)"));

    [Fact]
    public async Task Forward_with_tell_tells_the_closing_too() =>
        Assert.Equal("((:channel-closed true) (:channel-error \"boom\"))", await Run("""
            (defserver watcher
              (init (out) out)
              (tell (list :channel-closed c) out (do (offer! out (list :channel-closed (chan? c))) (noreply out)))
              (tell (list :channel-error c e) out (do (offer! out (list :channel-error e)) (noreply out)))
              (tell _ out (noreply out)))
            (define out (chan 4))
            (define w (spawn watcher out))
            (define a (chan 1))
            (define b (chan 1))
            (define pa (forward a w :tell true :on-close true))
            (define pb (forward b w :tell true))
            (close! a)
            (await (wait-exit pa))
            (close! b "boom")
            (await (wait-exit pb))
            (await (go (list (<! out) (<! out))))
            """));

    [Fact]
    public async Task Forward_to_a_target_that_ended_is_not_a_channel_error() =>
        Assert.Equal(":normal", await Run("""
            (define ch (chan 1))
            (define target (spawn (async-lambda () nil)))
            (await (wait-exit target))
            (define pump (forward ch target :on-error :exit))
            (offer! ch 1)
            (await (wait-exit pump))
            """));

    [Fact]
    public async Task Mailbox_chan_takes_the_matching_messages_that_are_already_in_the_mailbox() =>
        Assert.Equal("((:tick 1) (:tick 2) :other)", await Run("""
            (define out (chan 3))
            (define p (spawn (async-lambda ()
                               (receive :arm nil)
                               (let (inbox (mailbox->chan :tick))
                                 (>! out (<! inbox))
                                 (>! out (<! inbox))
                                 (>! out (receive m m))))))
            (send p (list :tick 1))
            (send p :other)
            (send p (list :tick 2))
            (send p :arm)
            (await (go (list (<! out) (<! out) (<! out))))
            """));

    [Fact]
    public async Task Mailbox_chan_with_no_tags_in_a_collection_takes_everything() =>
        Assert.Equal(":a", await Run("""
            (define out (chan 1))
            (define ready (chan 1))
            (define p (spawn (async-lambda ()
                               (let (inbox (mailbox->chan '()))
                                 (>! ready :ready)
                                 (>! out (<! inbox))))))
            (await (chan-take ready))
            (send p :a)
            (await (chan-take out))
            """));

    // ---- reply channels

    [Fact]
    public async Task A_reply_channel_in_a_request_gets_the_answer() =>
        Assert.Equal("(42 :ok)", await Run("""
            (sharing-check :strict)
            (define-async (store n)
              (receive (list :get reply) (do (>! reply n) (await (store n)))
                       (list :set v) (await (store v))
                       :stop :ok))
            (define server (spawn store 42))
            (define reply (chan 1))
            (send server (list :get reply))
            (list (await (chan-take reply)) (do (send server :stop) (await (wait-exit server)) :ok))
            """));

    [Fact]
    public async Task A_defserver_tell_clause_can_reply_on_a_channel_from_its_message() =>
        Assert.Equal("(1 2)", await Run("""
            (sharing-check :strict)
            (defserver numbers
              (init () 0)
              (tell (list :next reply) n (do (>! reply (+ n 1)) (noreply (+ n 1)))))
            (define s (spawn numbers))
            (define reply (chan 2))
            (tell s (list :next reply))
            (tell s (list :next reply))
            (list (await (chan-take reply)) (await (chan-take reply)))
            """));

    // ---- work queue

    [Fact]
    public async Task Many_processes_sharing_a_channel_do_each_job_once()
    {
        var result = await Run("""
            (sharing-check :strict)
            (define jobs (chan 8))
            (define results (chan 200))
            (define workers
              (apply vector (map (lambda (i)
                     (spawn (async-lambda ()
                              (doseq-chan (j jobs) (>! results j)))))
                   (range 8))))
            (await (onto-chan! jobs (range 100)))
            (doseq (w workers) (await (wait-exit w)))
            (define got (sort (map (lambda (_) (poll! results)) (range 100))))
            (equals got (range 100))
            """);
        Assert.Equal("true", result);
    }
}
