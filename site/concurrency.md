# Concurrency

Lispish has four ways to do more than one thing at a time. This example passes a value from a `go` block to the code that started it, over a channel.

```lisp
(def ch (chan))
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

## Sharing state

Code that runs at the same time often needs the same data. Choose by how that data changes:

| You have | Use |
|---|---|
| one value that changes on its own | an [atom](atoms.md) |
| several values that have to change together | [trefs and `dosync`](transactions.md) |
| a value to update in the background, one change at a time | an [agent](atoms.md#agents) |
| state with its own rules, which can fail and restart | a [server](servers.md) |

Trefs work like a database transaction for values in memory. All the changes in a `dosync` happen, or none of them do. Here
`@checking` [reads the value](atoms.md#atoms) of the tref:

```lisp
(def checking (tref 100))
(def savings (tref 0))

(dosync
  (swap! checking - 30)
  (swap! savings + 30))

(list @checking @savings)
;=> (70 30)
```

A transaction can also [wait for a value to change](transaction-waiting.md).
