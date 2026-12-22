// The channel is the thing under test, so calls take no test token, and a task already completed is read at once.
#pragma warning disable xUnit1051, xUnit1031
using Lispish;

namespace Lispish.Tests;

/// <summary>The channel core: buffers, closing, the commit protocol that lets one operation win across many channels, and counters.</summary>
public class ChanTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static async Task<T> Within<T>(Task<T> task) => await task.WaitAsync(Wait);

    private static async Task<object?> Take(Chan ch) => await ch.TakeAsync().AsTask().WaitAsync(Wait);

    private static bool Parked(Task task) => !task.IsCompleted;

    /// <summary>A put handler that records its result, and is its own commit.</summary>
    private sealed class PutProbe(object value, ChanCommit? commit = null) : ChanPutHandler(commit ?? new ChanCommit(), value)
    {
        public readonly TaskCompletionSource<bool> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Complete(bool accepted) => Result.TrySetResult(accepted);
    }

    private sealed class TakeProbe(ChanCommit? commit = null) : ChanTakeHandler(commit ?? new ChanCommit())
    {
        public readonly TaskCompletionSource<ChanTakeResult> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Complete(ChanTakeResult result) => Result.TrySetResult(result);
    }

    // ---- buffers ----

    [Fact]
    public async Task Fixed_buffer_keeps_order_and_makes_puts_wait_when_full()
    {
        var ch = Chan.Fixed(2);
        Assert.True(await ch.PutAsync("a"));
        Assert.True(await ch.PutAsync("b"));
        var third = ch.PutAsync("c").AsTask();
        Assert.True(Parked(third));
        Assert.Equal(1, ch.PendingPuts);
        Assert.Equal("a", await Take(ch));
        Assert.True(await Within(third));
        Assert.Equal("b", await Take(ch));
        Assert.Equal("c", await Take(ch));
        Assert.Equal(0, ch.Count);
    }

    [Fact]
    public async Task Rendezvous_put_waits_for_a_taker()
    {
        var ch = Chan.Rendezvous();
        var put = ch.PutAsync("x").AsTask();
        Assert.True(Parked(put));
        Assert.Equal(0, ch.Count);
        Assert.Equal("x", await Take(ch));
        Assert.True(await Within(put));
    }

    [Fact]
    public async Task Rendezvous_take_waits_for_a_putter()
    {
        var ch = Chan.Rendezvous();
        var take = ch.TakeAsync().AsTask();
        Assert.True(Parked(take));
        Assert.Equal(1, ch.PendingTakes);
        Assert.True(await ch.PutAsync(7));
        Assert.Equal(7, await Within(take));
    }

    [Fact]
    public void Rendezvous_has_no_room_for_an_offer_without_a_taker()
    {
        var ch = Chan.Rendezvous();
        Assert.False(ch.TryPut("x"));
        var take = ch.TakeAsync().AsTask();
        Assert.True(ch.TryPut("x"));
        Assert.Equal("x", take.Result);
    }

    [Fact]
    public async Task Dropping_buffer_drops_the_new_value_when_full()
    {
        var ch = Chan.Dropping(2);
        foreach (var v in new[] { 1, 2, 3, 4 }) Assert.True(await ch.PutAsync(v));
        Assert.Equal(1, await Take(ch));
        Assert.Equal(2, await Take(ch));
        Assert.Equal(ChanTakeStatus.Empty, ch.TryTake(out _));
        Assert.Equal(2, ch.Snapshot().TotalDropped);
    }

    [Fact]
    public async Task Sliding_buffer_drops_the_oldest_value_when_full()
    {
        var ch = Chan.Sliding(2);
        foreach (var v in new[] { 1, 2, 3, 4 }) Assert.True(await ch.PutAsync(v));
        Assert.Equal(3, await Take(ch));
        Assert.Equal(4, await Take(ch));
        Assert.Equal(2, ch.Snapshot().TotalDropped);
    }

    [Fact]
    public void A_put_to_a_dropping_buffer_with_a_waiting_taker_hands_over_the_value()
    {
        var ch = Chan.Dropping(1);
        var take = ch.TakeAsync().AsTask();
        Assert.True(ch.TryPut("v"));
        Assert.Equal("v", take.Result);
        Assert.Equal(0, ch.Count);
    }

    [Fact]
    public void Putting_null_is_refused()
    {
        var ch = Chan.Fixed(1);
        Assert.Throws<ArgumentNullException>(() => ch.PutAsync(null!));
        Assert.Throws<ArgumentNullException>(() => ch.TryPut(null!));
    }

    [Fact]
    public void Buffers_must_have_room_for_at_least_one_value()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Chan.Fixed(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chan.Dropping(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chan.Sliding(-1));
    }

    // ---- non-blocking ----

    [Fact]
    public void TryPut_and_TryTake_never_wait()
    {
        var ch = Chan.Fixed(1);
        Assert.Equal(ChanTakeStatus.Empty, ch.TryTake(out var none));
        Assert.Null(none);
        Assert.True(ch.TryPut("a"));
        Assert.False(ch.TryPut("b"));
        Assert.Equal(ChanTakeStatus.Taken, ch.TryTake(out var got));
        Assert.Equal("a", got);
        Assert.Equal(0, ch.PendingPuts + ch.PendingTakes);
    }

    [Fact]
    public async Task TryTake_frees_room_for_a_parked_put()
    {
        var ch = Chan.Fixed(1);
        await ch.PutAsync("a");
        var parked = ch.PutAsync("b").AsTask();
        Assert.Equal(ChanTakeStatus.Taken, ch.TryTake(out var a));
        Assert.Equal("a", a);
        Assert.True(await Within(parked));
        Assert.Equal(1, ch.Count);
    }

    [Fact]
    public async Task TryTake_takes_straight_from_a_parked_rendezvous_put()
    {
        var ch = Chan.Rendezvous();
        var put = ch.PutAsync("z").AsTask();
        Assert.Equal(ChanTakeStatus.Taken, ch.TryTake(out var z));
        Assert.Equal("z", z);
        Assert.True(await Within(put));
    }

    // ---- close ----

    [Fact]
    public async Task Puts_after_close_are_refused_but_buffered_values_stay_takeable()
    {
        var ch = Chan.Fixed(3);
        await ch.PutAsync(1);
        await ch.PutAsync(2);
        Assert.True(ch.Close());
        Assert.False(await ch.PutAsync(3));
        Assert.False(ch.TryPut(4));
        Assert.Equal(1, await Take(ch));
        Assert.Equal(2, await Take(ch));
        Assert.Null(await Take(ch));
        Assert.Equal(ChanTakeStatus.Closed, ch.TryTake(out _));
        Assert.True(ch.IsClosed);
    }

    [Fact]
    public async Task Close_completes_pending_takes_with_nil_and_pending_puts_with_false()
    {
        var empty = Chan.Rendezvous();
        var take = empty.TakeAsync().AsTask();
        empty.Close();
        Assert.Null(await Within(take));

        var full = Chan.Rendezvous();
        var put = full.PutAsync("x").AsTask();
        full.Close();
        Assert.False(await Within(put));
        Assert.Equal(0, full.PendingPuts);
    }

    [Fact]
    public void Closing_twice_changes_nothing()
    {
        var ch = Chan.Fixed(1);
        var boom = new InvalidOperationException("boom");
        Assert.True(ch.Close(boom));
        Assert.False(ch.Close());
        Assert.False(ch.Close(new Exception("later")));
        Assert.Same(boom, ch.Error);
    }

    [Fact]
    public async Task A_close_with_an_error_throws_it_at_takers_that_find_the_channel_drained()
    {
        var ch = Chan.Fixed(2);
        await ch.PutAsync("kept");
        var boom = new InvalidOperationException("boom");
        ch.Close(boom);
        Assert.Equal("kept", await Take(ch));
        Assert.Same(boom, await Assert.ThrowsAsync<InvalidOperationException>(async () => await ch.TakeAsync()));
        Assert.Equal(ChanTakeStatus.Faulted, ch.TryTake(out _));
        Assert.Same(boom, ch.Error);
    }

    [Fact]
    public async Task A_close_with_an_error_faults_the_takes_already_waiting()
    {
        var ch = Chan.Rendezvous();
        var t1 = ch.TakeAsync().AsTask();
        var t2 = ch.TakeAsync().AsTask();
        var boom = new InvalidOperationException("boom");
        ch.Close(boom);
        Assert.Same(boom, await Assert.ThrowsAsync<InvalidOperationException>(() => t1));
        Assert.Same(boom, await Assert.ThrowsAsync<InvalidOperationException>(() => t2));
    }

    // ---- fairness and limits ----

    [Fact]
    public async Task Pending_takes_are_served_in_the_order_they_arrived()
    {
        var ch = Chan.Rendezvous();
        var takes = Enumerable.Range(0, 5).Select(_ => ch.TakeAsync().AsTask()).ToArray();
        for (var i = 0; i < 5; i++) await ch.PutAsync(i);
        Assert.Equal(new object?[] { 0, 1, 2, 3, 4 }, await Task.WhenAll(takes));
    }

    [Fact]
    public async Task Pending_puts_are_served_in_the_order_they_arrived()
    {
        var ch = Chan.Rendezvous();
        var puts = Enumerable.Range(0, 5).Select(i => ch.PutAsync(i).AsTask()).ToArray();
        for (var i = 0; i < 5; i++) Assert.Equal(i, await Take(ch));
        await Task.WhenAll(puts);
    }

    [Fact]
    public void Too_many_pending_operations_is_an_error_that_says_so()
    {
        var ch = Chan.Rendezvous(maxPending: 3);
        for (var i = 0; i < 3; i++) _ = ch.TakeAsync();
        var ex = Assert.Throws<ChanPendingLimitException>(() => ch.TakeAsync());
        Assert.Contains("3", ex.Message);
        Assert.Contains("pending", ex.Message);
        var puts = Chan.Rendezvous(maxPending: 1);
        _ = puts.PutAsync(1);
        Assert.Throws<ChanPendingLimitException>(() => puts.PutAsync(2));
    }

    [Fact]
    public void The_default_limit_on_pending_operations_is_1024()
    {
        Assert.Equal(1024, Chan.DefaultMaxPending);
        Assert.Equal(1024, Chan.Rendezvous().MaxPending);
    }

    [Fact]
    public async Task A_cancelled_wait_leaves_no_pending_operation()
    {
        var ch = Chan.Rendezvous();
        using var cts = new CancellationTokenSource();
        var take = ch.TakeAsync(cts.Token).AsTask();
        Assert.Equal(1, ch.PendingTakes);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => take);
        Assert.Equal(0, ch.PendingTakes);
        var put = ch.PutAsync("x", cts.Token).AsTask();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => put);
        Assert.Equal(0, ch.PendingPuts);
        Assert.False(ch.TryPut("y"));
    }

    // ---- counters ----

    [Fact]
    public async Task Counters_and_snapshot_describe_the_channel()
    {
        var ch = Chan.Fixed(2);
        await ch.PutAsync("a");
        await ch.PutAsync("b");
        _ = ch.PutAsync("c");
        var snap = ch.Snapshot();
        Assert.Equal(ChanBufferKind.Fixed, snap.Kind);
        Assert.Equal(2, snap.Capacity);
        Assert.Equal(2, snap.Count);
        Assert.Equal(1, snap.PendingPuts);
        Assert.Equal(0, snap.PendingTakes);
        Assert.False(snap.IsClosed);
        Assert.Null(snap.Error);
        Assert.Equal(2, snap.TotalIn);
        Assert.Equal(0, snap.TotalOut);
        await Take(ch);
        Assert.Equal(3, ch.TotalIn); // the parked put moved into the buffer
        Assert.Equal(1, ch.TotalOut);
        Assert.Equal(2, ch.Capacity);
        Assert.Equal(ChanBufferKind.Rendezvous, Chan.Rendezvous().Kind);
        Assert.Equal(0, Chan.Rendezvous().Capacity);
    }

    [Fact]
    public async Task Counters_balance_for_dropping_and_sliding_buffers()
    {
        foreach (var ch in new[] { Chan.Dropping(1), Chan.Sliding(1) })
        {
            for (var i = 0; i < 3; i++) Assert.True(ch.TryPut(i));
            var snap = ch.Snapshot();
            Assert.Equal(3, snap.TotalIn);
            Assert.Equal(2, ch.TotalDropped);
            Assert.Equal(snap.Count, snap.TotalIn - snap.TotalOut - snap.TotalDropped);
            await Take(ch);
            Assert.Equal(0, ch.Count);
        }
    }

    [Fact]
    public void A_refused_wait_still_leaves_the_counters_true_after_dead_entries_are_purged()
    {
        var ch = Chan.Rendezvous(maxPending: 2);
        var commit = new ChanCommit();
        var dead = new TakeProbe(commit);
        ch.RegisterTake(dead);
        _ = ch.TakeAsync();
        commit.TryClaim(); // the select was won elsewhere: its entry is dead but still queued
        Assert.Equal(2, ch.PendingTakes);
        _ = ch.TakeAsync(); // purges the dead entry and parks
        Assert.Equal(2, ch.PendingTakes);
        Assert.Throws<ChanPendingLimitException>(() => ch.TakeAsync());
        Assert.Equal(2, ch.PendingTakes);
    }

    [Fact]
    public async Task A_long_lived_token_is_not_kept_registered_after_the_wait_ends()
    {
        var ch = Chan.Rendezvous();
        using var cts = new CancellationTokenSource();
        var take = ch.TakeAsync(cts.Token).AsTask();
        await ch.PutAsync("x");
        await Within(take);
        // cancelling now must not touch the finished take (it would throw if it tried to cancel a completed task wrongly)
        cts.Cancel();
        Assert.Equal("x", take.Result);
    }

    // ---- commit protocol ----

    [Fact]
    public void A_take_registered_on_two_channels_is_satisfied_by_only_one()
    {
        var a = Chan.Fixed(1);
        var b = Chan.Fixed(1);
        var commit = new ChanCommit();
        var fromA = new TakeProbe(commit);
        var fromB = new TakeProbe(commit);
        Assert.True(a.RegisterTake(fromA));
        Assert.True(b.RegisterTake(fromB));
        Assert.True(a.TryPut("one"));
        Assert.True(b.TryPut("two")); // buffered: the select already won on a
        Assert.Equal("one", fromA.Result.Task.Result.Value);
        Assert.False(fromB.Result.Task.IsCompleted);
        Assert.Equal(1, b.Count);
        b.Unregister(fromB);
        Assert.Equal(0, b.PendingTakes);
    }

    [Fact]
    public void A_dead_registration_is_skipped_so_the_next_taker_gets_the_value()
    {
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        var commit = new ChanCommit();
        var selectA = new TakeProbe(commit);
        var selectB = new TakeProbe(commit);
        a.RegisterTake(selectA);
        b.RegisterTake(selectB);
        var plain = a.TakeAsync().AsTask();
        Assert.True(b.TryPut("b-value")); // the select wins on b
        Assert.Equal("b-value", selectB.Result.Task.Result.Value);
        Assert.True(a.TryPut("a-value")); // a's select entry is dead; the plain take gets it
        Assert.Equal("a-value", plain.Result);
        Assert.False(selectA.Result.Task.IsCompleted);
    }

    [Fact]
    public void A_put_registered_on_two_channels_lands_on_only_one()
    {
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        var commit = new ChanCommit();
        var toA = new PutProbe("v", commit);
        var toB = new PutProbe("v", commit);
        Assert.True(a.RegisterPut(toA));
        Assert.True(b.RegisterPut(toB));
        Assert.Equal(ChanTakeStatus.Taken, b.TryTake(out var v));
        Assert.Equal("v", v);
        Assert.True(toB.Result.Task.Result);
        Assert.False(toA.Result.Task.IsCompleted);
        Assert.Equal(ChanTakeStatus.Empty, a.TryTake(out _)); // the put to a never happens
        a.Unregister(toA);
        Assert.Equal(0, a.PendingPuts);
    }

    [Fact]
    public void A_put_with_a_won_commit_does_nothing_at_all()
    {
        var a = Chan.Fixed(1);
        var commit = new ChanCommit();
        Assert.True(commit.TryClaim());
        var put = new PutProbe("late", commit);
        Assert.False(a.RegisterPut(put));
        Assert.Equal(0, a.Count);
        Assert.False(put.Result.Task.IsCompleted);
    }

    [Fact]
    public void A_registration_that_can_complete_at_once_does_so_and_does_not_park()
    {
        var ch = Chan.Fixed(1);
        var put = new PutProbe("v");
        Assert.False(ch.RegisterPut(put));
        Assert.True(put.Result.Task.Result);
        var take = new TakeProbe();
        Assert.False(ch.RegisterTake(take));
        Assert.Equal("v", take.Result.Task.Result.Value);
        Assert.Equal(ChanTakeStatus.Taken, take.Result.Task.Result.Status);
    }

    [Fact]
    public void A_rendezvous_put_meets_a_select_take_on_the_other_side()
    {
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        var commit = new ChanCommit();
        var fromA = new TakeProbe(commit);
        var fromB = new TakeProbe(commit);
        a.RegisterTake(fromA);
        b.RegisterTake(fromB);
        var put = b.PutAsync("p").AsTask();
        Assert.True(put.IsCompletedSuccessfully);
        Assert.Equal("p", fromB.Result.Task.Result.Value);
        Assert.False(fromA.Result.Task.IsCompleted);
        // the select is spent, so a later put to a waits for a real taker
        var later = a.PutAsync("q").AsTask();
        Assert.False(later.IsCompleted);
        Assert.Equal(1, a.PendingPuts);
    }

    [Fact]
    public void Two_selects_meeting_on_one_channel_complete_together_and_only_once()
    {
        var shared = Chan.Rendezvous();
        var other1 = Chan.Rendezvous();
        var other2 = Chan.Rendezvous();
        var c1 = new ChanCommit();
        var c2 = new ChanCommit();
        var take1 = new TakeProbe(c1);
        var otherTake1 = new TakeProbe(c1);
        var put2 = new PutProbe("hello", c2);
        var otherPut2 = new PutProbe("nope", c2);
        other1.RegisterTake(otherTake1);
        shared.RegisterTake(take1);
        other2.RegisterPut(otherPut2);
        shared.RegisterPut(put2);
        Assert.Equal("hello", take1.Result.Task.Result.Value);
        Assert.True(put2.Result.Task.Result);
        Assert.False(otherTake1.Result.Task.IsCompleted);
        Assert.False(otherPut2.Result.Task.IsCompleted);
        Assert.Equal(ChanTakeStatus.Empty, other2.TryTake(out _));
        Assert.False(other1.TryPut("x"));
    }

    [Fact]
    public void One_select_putting_and_taking_on_the_same_channel_never_meets_itself()
    {
        var ch = Chan.Rendezvous();
        var commit = new ChanCommit();
        var take = new TakeProbe(commit);
        var put = new PutProbe("self", commit);
        Assert.True(ch.RegisterTake(take));
        Assert.True(ch.RegisterPut(put));
        Assert.False(take.Result.Task.IsCompleted);
        Assert.False(put.Result.Task.IsCompleted);
        Assert.Equal(1, ch.PendingPuts);
        Assert.Equal(1, ch.PendingTakes);
    }

    [Fact]
    public void Closing_completes_the_registrations_of_a_select_once()
    {
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        var commit = new ChanCommit();
        var ta = new TakeProbe(commit);
        var tb = new TakeProbe(commit);
        a.RegisterTake(ta);
        b.RegisterTake(tb);
        a.Close();
        b.Close();
        Assert.Equal(ChanTakeStatus.Closed, ta.Result.Task.Result.Status);
        Assert.False(tb.Result.Task.IsCompleted);
    }

    [Fact]
    public async Task Racing_selects_across_two_channels_lose_and_duplicate_nothing()
    {
        const int items = 2000;
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        var seen = new System.Collections.Concurrent.ConcurrentBag<int>();

        async Task Producer(Chan ch, int from)
        {
            for (var i = 0; i < items; i++) await ch.PutAsync(from + i);
        }

        // a taker that takes from either channel, as a select would
        async Task Consumer(int count)
        {
            for (var n = 0; n < count; n++)
            {
                var commit = new ChanCommit();
                var ta = new TakeProbe(commit);
                var tb = new TakeProbe(commit);
                a.RegisterTake(ta);
                b.RegisterTake(tb);
                var winner = await Task.WhenAny(ta.Result.Task, tb.Result.Task).WaitAsync(Wait);
                a.Unregister(ta);
                b.Unregister(tb);
                seen.Add((int)(await winner).Value!);
            }
        }

        await Task.WhenAll(Producer(a, 0), Producer(b, 100000), Consumer(items), Consumer(items));
        Assert.Equal(items * 2, seen.Count);
        Assert.Equal(items * 2, seen.Distinct().Count());
        Assert.Equal(0, a.PendingTakes + b.PendingTakes);
    }

    // ---- concurrency ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    public async Task Many_producers_and_consumers_lose_and_duplicate_nothing_and_keep_each_producers_order(int capacity)
    {
        const int producers = 8, consumers = 8, perProducer = 2000;
        var ch = capacity == 0 ? Chan.Rendezvous() : Chan.Fixed(capacity);
        var received = new List<(int Producer, int Seq)>[consumers];

        var producing = Enumerable.Range(0, producers).Select(p => Task.Run(async () =>
        {
            for (var i = 0; i < perProducer; i++) Assert.True(await ch.PutAsync((p, i)));
        })).ToArray();

        var consuming = Enumerable.Range(0, consumers).Select(c => Task.Run(async () =>
        {
            var mine = received[c] = [];
            while (await ch.TakeAsync() is (int p, int i)) mine.Add((p, i));
        })).ToArray();

        await Task.WhenAll(producing).WaitAsync(Wait);
        ch.Close();
        await Task.WhenAll(consuming).WaitAsync(Wait);

        var all = received.SelectMany(r => r).ToList();
        Assert.Equal(producers * perProducer, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
        // what any one consumer sees from one producer is in the order it was put
        foreach (var mine in received)
            foreach (var group in mine.GroupBy(x => x.Producer))
                Assert.Equal(group.Select(x => x.Seq).OrderBy(x => x), group.Select(x => x.Seq));
        Assert.Equal(producers * perProducer, ch.TotalIn);
        Assert.Equal(producers * perProducer, ch.TotalOut);
    }

    [Fact]
    public async Task A_continuation_that_blocks_cannot_deadlock_the_channel()
    {
        var ch = Chan.Rendezvous();
        var gate = new ManualResetEventSlim();
        var take = ch.TakeAsync().AsTask().ContinueWith(_ => gate.Wait(Wait), TaskContinuationOptions.None);
        var put = ch.PutAsync("x"); // completes the take; its continuation must not run inline holding the lock
        Assert.True(await put);
        Assert.Equal(0, ch.PendingTakes);
        Assert.True(ch.TryPut("y") is false); // the channel is usable while the continuation is still blocked
        gate.Set();
        await take;
    }

    // ---- promise channel ----

    [Fact]
    public async Task Promise_gives_its_first_value_to_every_taker_waiting_and_later()
    {
        var ch = Chan.Promise();
        var waiting = ch.TakeAsync().AsTask();
        var alsoWaiting = ch.TakeAsync().AsTask();
        Assert.True(Parked(waiting));
        Assert.True(await ch.PutAsync("first").AsTask().WaitAsync(Wait));
        Assert.Equal("first", await Within(waiting.ContinueWith(t => t.Result)));
        Assert.Equal("first", await alsoWaiting.WaitAsync(Wait));
        Assert.Equal("first", await Take(ch));
        Assert.Equal("first", await Take(ch));
        Assert.Equal(1, ch.Count);
    }

    [Fact]
    public async Task Promise_accepts_later_puts_and_forgets_them()
    {
        var ch = Chan.Promise();
        Assert.True(ch.TryPut("first"));
        Assert.True(ch.TryPut("second"));
        Assert.Equal("first", await Take(ch));
        Assert.Equal(1, ch.Snapshot().TotalDropped);
    }

    [Fact]
    public async Task Promise_keeps_its_value_when_closed_and_gives_nil_when_it_had_none()
    {
        var kept = Chan.Promise();
        kept.TryPut("v");
        kept.Close();
        Assert.Equal("v", await Take(kept));
        var empty = Chan.Promise();
        empty.Close();
        Assert.Null(await Take(empty));
        Assert.False(empty.TryPut("late"));
    }
}
