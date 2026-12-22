using System.Diagnostics;

namespace Lispish.Tests;

/// <summary>What a process's mailbox holds, and what it costs when there is a lot of it.</summary>
public class MailboxTests
{
    private static Mailbox Filled(Evaluator evaluator, int messages)
    {
        var mailbox = new Mailbox(evaluator, new ProcessScheduler(() => false));
        for (var i = 0; i < messages; i++) mailbox.Post(new IntValue(i));
        return mailbox;
    }

    private static long Take(Mailbox mailbox, SExprBase wanted) => ((IntValue)mailbox.Receive(wanted, 0).Result).Value;

    // Taking the first of many held messages must not move all the others, which made this take minutes.
    [Fact]
    public void ALargeBacklogIsTakenInTimeThatGrowsWithItsSize()
    {
        using var evaluator = new Evaluator();
        var any = evaluator.EvalAll("(lambda (m) m)");
        var mailbox = Filled(evaluator, 600_000);

        var time = Stopwatch.StartNew();
        for (var i = 0; i < 600_000; i++) Assert.Equal(i, Take(mailbox, any));

        Assert.True(time.Elapsed < TimeSpan.FromSeconds(30), $"took {time.Elapsed}");
    }

    [Fact]
    public void MessagesTakenFromAnywhereLeaveTheOthersInOrder()
    {
        using var evaluator = new Evaluator();
        var mailbox = Filled(evaluator, 100);
        var expected = Enumerable.Range(0, 100).Select(i => (long)i).ToList();
        var random = new Random(1);

        while (expected.Count > 50)
        {
            var next = expected[random.Next(expected.Count)];
            Assert.Equal(next, Take(mailbox, evaluator.EvalAll($"(lambda (m) (if (= m {next}) m false))")));
            expected.Remove(next);
            Assert.Equal(expected, mailbox.Snapshot().Select(m => ((IntValue)m).Value));
            Assert.Equal(expected.Count, mailbox.Count);
        }
    }
}
