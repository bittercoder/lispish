# Channels and .NET

A Lispish [channel](channels.md) can be connected to the .NET types that C# code uses: `ChannelReader<T>`,
`ChannelWriter<T>`, `IAsyncEnumerable<T>` and `CancellationToken`.

```lisp
(define ch (chan 2))
(define writer (->writer ch))
(define reader (->reader ch))

(list (.TryWrite writer 1) (.TryWrite writer 2) (.TryWrite writer 3) (.TryRead reader))
;=> (true true false (true 1))
```

Values are converted as they cross. A .NET value arrives as a Lispish value. A Lispish value leaves as its natural .NET
type, so a number is a `long` and a string is a `string`.

## Reading from .NET

`(from-reader reader [buffer])` creates a channel fed from a `ChannelReader<T>`. `(from-async-seq sequence [buffer])`
does the same for an `IAsyncEnumerable<T>`.

```lisp
(define source (System.Threading.Channels.Channel:CreateUnbounded<System.Int32>))
(.TryWrite (.Writer source) 1)
(.TryWrite (.Writer source) 2)
(.TryComplete (.Writer source) nil)

(define ch (from-reader (.Reader source)))

(list (<! ch) (<! ch) (<! ch))
;=> (1 2 nil)
```

The channel closes when the source ends. If the source fails, the channel is closed with its error. A null item closes
the channel with an error too, because a channel can't hold `nil`.

The source is read only as fast as the channel is taken from. It's read at most `buffer` items ahead (0 by default), plus
the one item waiting to be put. Reading stops when you close the channel or dispose the evaluator.

## Writing to a ChannelWriter

`(to-writer ch writer [:keep-open])` writes each value from the channel to a `ChannelWriter<T>`, waiting while the writer
has no room. It returns a task for that work.

```lisp
(define sink (System.Threading.Channels.Channel:CreateUnbounded<System.Int32>))

(await (to-writer (to-chan '(1 2 3)) (.Writer sink)))

(.Count (.Reader sink))
;=> 3
```

The writer is completed when the channel is closed and empty, with the channel's error if it has one. Pass `:keep-open`
to leave the writer open. If the writer refuses a value, the channel is closed with that error, so producers stop.

`(from-writer writer [buffer])` creates a channel whose values go to the writer.

## Handing a channel to C#

`(->reader ch)` returns a `ChannelReader<object>` over the channel. `(->writer ch)` returns a `ChannelWriter<object>`.
`(->async-seq ch)` returns an `IAsyncEnumerable<object>`, which C# can use with `await foreach`.

Two readers or enumerations of one channel share its values between them.

### The reader

| Member | Behaviour |
|--------|-----------|
| `TryRead` | takes a value if there is one |
| `WaitToReadAsync`, `ReadAsync`, `ReadAllAsync` | wait for values, and end once the channel is closed and empty |
| `Completion` | completes once the channel is closed and empty, or fails with the channel's error |

A [`promise-chan`](channels.md#buffers) has no reader, because it never becomes empty.

### The writer

| Member | Behaviour |
|--------|-----------|
| `TryWrite` | like `offer!`: returns `false` if the put would have to wait, or the channel is closed |
| `WriteAsync` | like `>!`: waits for room, and throws `ChannelClosedException` if the channel is closed |
| `WaitToWriteAsync` | returns `true` when there's room, and `false` once the channel is closed |
| `TryComplete` | like `close!`, with the error if you pass one |

With no buffer, "room" means a take is waiting. As with any bounded .NET channel, another writer can take the room
before your `TryWrite` does.

## Cancellation tokens

`(chan-token ch)` returns a `CancellationToken` for any .NET method that takes one. It's cancelled shortly after the
channel is closed, not during the `close!` call.

```lisp
(define stop (chan))
(define token (chan-token stop))
(define before (.IsCancellationRequested token))

(close! stop)
(await (System.Threading.Tasks.Task:Delay 50))

(list before (.IsCancellationRequested token))
;=> (false true)
```

`(chan-from-token token)` goes the other way. It creates a channel that closes when the token is cancelled, so you can
wait for a cancellation in a [`select`](channel-select.md).

`chan-take` and `chan-put` return the tasks that `<!` and `>!` await. Each takes a token as an optional last argument. If
it's cancelled while the operation is waiting, the operation is withdrawn and its task is cancelled.

```lisp
(define source (new System.Threading.CancellationTokenSource))
(define pending (chan-take (chan) (.Token source)))

(.Cancel source)
(.IsCanceled pending)
;=> true
```
