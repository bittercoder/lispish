# Concurrency

Lispish has four ways to do more than one thing at a time. This example passes a value from a `go` block to the code that started it, over a channel.

```lisp
(define ch (chan))
(go (>! ch "tea"))

(<! ch)
;=> "tea"
```

## Async

[`await`](async.md) waits for a .NET task without blocking the thread. Use it for files, HTTP and other .NET APIs that
return tasks.

## Processes and actors

A [process](processes.md) runs on its own and receives messages in a mailbox, as in Erlang. Use one to own state, and a
[supervisor](supervisors.md) to restart it when it fails. [Actors](actors.md) explains the idea.

## Channels

A [channel](channels.md) passes values from one side to the other. Use channels to connect steps that produce and consume
values at different speeds.

## Flows

A [flow](flows-overview.md) is a pipeline written down as data. You can check it, draw it, test it and watch it run.
