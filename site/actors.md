# Actors

An *actor* is a piece of running code that owns some state and is reached only by sending it messages. Lispish calls its
actors *processes*, as Erlang does.

```lisp
(define pinger
  (spawn (async-lambda ()
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```

`spawn` starts a process, and `receive` waits in it for a message. `send` puts a message in its *mailbox*, the queue of
messages it hasn't taken yet. If you know actors from Erlang, Akka or Orleans, skip to
[Processes and messages](processes.md).

## The problem

Most concurrency bugs come from shared mutable state. When two threads change the same dictionary, you add a lock. With
more locks come deadlocks, and races that only show up under load.

[`async` and `await`](async.md) help with waiting, but they don't help with this. Two tasks that change the same
dictionary still need to agree on who goes first.

## The words

An actor takes one message at a time. While it handles one, it can change its own state, send messages and start more
actors. State that only one actor can reach needs no lock.

| Actor model | In Lispish |
|-------------|------------|
| actor | a process: a function started with `spawn` |
| address | a pid, or a registered name |
| mailbox | the queue that `receive` takes from |
| send a message | `send`, or `call` and `tell` for a server |
| supervisor | `supervisor`, a process that starts others and restarts them |

A Lispish process isn't an operating system process or a thread. It takes about 4 KB while it waits, and many processes
share a few threads.

Carl Hewitt and colleagues described the actor model in 1973. Erlang, built at Ericsson in the 1980s for telephone
switches, made it practical, and Lispish follows Erlang closely.

## Let it crash

Handle the errors you expect. For the rest, let the process crash, and have a [supervisor](supervisors.md) start a new
one with fresh state. A crash doesn't affect other processes unless they're [linked](process-failure.md) to it.

This works only if a process can be restarted from the beginning. Keep that in mind when you decide what state it owns.

## Compared with what you know

- **Locks:** an actor's state is private, so there's nothing to lock. You send a message where you'd have called a
  method, and the answer comes back later.
- **Tasks and `async`:** a task stands for one result that will arrive. A process lives on and keeps state, and it waits
  for its messages with `await`.
- **Channels:** send to a mailbox when you mean one particular process. Use a [channel](channels.md) when it doesn't
  matter who takes each value. A put on a channel can make the sender wait, but `send` never does.

A program can use both mailboxes and channels, and can [connect them](channel-mailboxes.md).

## When to use actors

Use actors for many independent things that each have some state and mostly wait: sessions, connections, jobs. They
also suit work where one failure mustn't stop the rest.

For one heavy calculation over every element of an array, use plain parallel .NET code. It's simpler and faster.
