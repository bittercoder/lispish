# Channels and .NET

A Lispish [channel](channels.md) meets the rest of .NET through adapters for `System.Threading.Channels`,
`IAsyncEnumerable<T>` and `CancellationToken`. Values are converted as they cross: a .NET value arrives as its Lispish
value, and a Lispish value leaves as its natural .NET one, so a number is a `long` and a string a `string`. A null is
never carried, as `nil` is what a closed channel gives.

## From a ChannelReader

`(from-reader reader [buffer])` makes a channel fed from a `ChannelReader<T>`. The channel is closed when the reader
completes, and closed with the error if the reader faults. A put waits for room on the channel, so a slow consumer slows
the pump, and the reader is read no further ahead than the `buffer` (default none) and the one item the pump holds.
The pump stops, leaving the reader alone, when the channel is closed or the evaluator is disposed.

```lisp
(define source (System.Threading.Channels.Channel:CreateUnbounded<System.Int32>))
(.TryWrite (.Writer source) 1)
(.TryWrite (.Writer source) 2)
(.TryComplete (.Writer source) nil)

(define ch (from-reader (.Reader source)))

(define-async (drain)
  (list (<! ch) (<! ch) (<! ch)))

(await (drain))
;=> (1 2 nil)
```

## To a ChannelWriter

`(to-writer ch writer [:keep-open])` writes each value taken from the channel to a `ChannelWriter<T>`, waiting while the
writer has no room. When the channel is closed and drained the writer is completed, with the error if the channel was
closed with one, unless `:keep-open` is given. If the writer refuses a value the channel is closed with that error, so
that producers stop. It gives the task of the pump. `(from-writer writer [buffer])` is the other way round: it makes a
channel whose values go to the writer.

```lisp
(define sink (System.Threading.Channels.Channel:CreateUnbounded<System.Int32>))

(await (to-writer (to-chan '(1 2 3)) (.Writer sink)))

(.Count (.Reader sink))
;=> 3
```

## As a ChannelReader or ChannelWriter

`(->reader ch)` is a `ChannelReader<object>` over the channel, and `(->writer ch)` a `ChannelWriter<object>`, so C# code
can take them. They are ordinary subclasses. A C# method that is given a reader sees the items as .NET values.

| Reader | Behaviour |
|--------|-----------|
| `TryRead` | takes a value if there is one |
| `WaitToReadAsync`, `ReadAsync`, `ReadAllAsync` | wait for values, and end when the channel is closed and drained |
| `Completion` | completes when the channel is closed and drained, even if nobody reads, and faults with the error the channel was closed with |

| Writer | Behaviour |
|--------|-----------|
| `TryWrite` | `offer!`: false if the channel is closed, full, or (with no buffer) has no taker waiting |
| `WriteAsync` | `chan-put`: waits for room, and throws `ChannelClosedException` if the channel is closed |
| `WaitToWriteAsync` | true when a write would be accepted at once, false once the channel is closed |
| `TryComplete(error)` | `close!`, with the error if there is one |

`WaitToWriteAsync` cannot promise that the write that follows is accepted, as another writer may take the room first,
which is true of any bounded .NET channel. For a channel with no buffer, room means a taker is waiting: it completes
when a take is parked, so a `TryWrite` straight after succeeds unless someone else got there first. A promise channel
has no reader, as it never drains.

```lisp
(define ch (chan 2))
(define writer (->writer ch))
(define reader (->reader ch))

(list (.TryWrite writer 1) (.TryWrite writer 2) (.TryWrite writer 3) (.TryRead reader))
;=> (true true false (true 1))
```

## IAsyncEnumerable

`(from-async-seq sequence [buffer])` makes a channel fed from an `IAsyncEnumerable<T>`, closed when the sequence ends
or fails (with its error). Closing the channel stops the enumeration. `(->async-seq ch)` is an
`IAsyncEnumerable<object>` of the values of a channel, so C# can `await foreach` it. Each enumeration takes values from
the same channel, so two enumerations share the values between them.

## Cancellation tokens

`(chan-token ch)` gives a `CancellationToken` that is cancelled when the channel is closed, for any .NET API that takes
one; it is cancelled a moment after the close, not inside it. `(chan-from-token token)` makes a channel that closes when the token is cancelled, so a cancellation can be used
as a case of `select` or waited for with `(<! ch)`.

```lisp
(define stop (chan))
(define token (chan-token stop))

(define-async (close-and-look)
  (close! stop)
  (await (System.Threading.Tasks.Task:Delay 50))
  (.IsCancellationRequested token))

(list (.IsCancellationRequested token) (await (close-and-look)))
;=> (false true)
```

`chan-take` and `chan-put` also take a token as their last argument. If it is cancelled while the operation still
waits, the operation is withdrawn, and the task is cancelled.

```lisp
(define source (new System.Threading.CancellationTokenSource))
(define pending (chan-take (chan) (.Token source)))

(.Cancel source)
(.IsCanceled pending)
;=> true
```

## The functions

| Function | What it does |
|----------|--------------|
| `(->reader ch)`, `(->writer ch)` | a `ChannelReader<object>` or `ChannelWriter<object>` over the channel |
| `(from-reader reader [buffer])` | a channel fed from a `ChannelReader<T>` |
| `(to-writer ch writer [:keep-open])` | writes a channel to a `ChannelWriter<T>`, giving the pump's task |
| `(from-writer writer [buffer])` | a channel whose values go to a `ChannelWriter<T>` |
| `(from-async-seq sequence [buffer])` | a channel fed from an `IAsyncEnumerable<T>` |
| `(->async-seq ch)` | an `IAsyncEnumerable<object>` of the channel |
| `(chan-token ch)` | a `CancellationToken` cancelled when the channel closes |
| `(chan-from-token token)` | a channel that closes when the token is cancelled |
| `(chan-take ch [token])`, `(chan-put ch value [token])` | as in [channel functions](channel-functions.md), cancellable |
