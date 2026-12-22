# Actors

Before the details of processes, it's worth a page on why they exist, because the model is a bit of a change from
threads and locks. If you already know actors from Erlang, Akka, Orleans or similar, skim the table further down and
move on to [Processes and messages](processes.md).

## The problem

Shared mutable state is where most concurrency bugs live. Two threads touch the same thing, so you add a lock, then
another lock, and sooner or later you have a deadlock, or a race that only shows up under load. The code also stops being
something you can read one function at a time, as what's safe in one place depends on what every other place does with
the lock.

`async` and `await` help with waiting (see [Async](async.md)), but they don't help with this. Two tasks that change the
same dictionary still need to agree on who goes first.

## The idea

An actor owns some state, and nobody else touches it. The only way in is to send it a message, which lands in its
mailbox. It takes one message at a time, and while it handles one it can do three things: change its own state, send
messages to other actors, and start new ones.

Since an actor handles one message at a time, nothing inside it needs a lock. The concurrency is between actors, and
they only talk by sending messages.

```lisp
(define pinger
  (spawn (async-lambda ()
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```

That's about the whole model. Everything else in this chapter is what you build on top of it (servers, supervisors,
links and so on).

## Where it came from

Carl Hewitt and colleagues described the actor model in 1973, as a way to think about many independent things computing
at once. It stayed mostly theory until Erlang, which Ericsson built in the 1980s for telephone switches that were not
allowed to go down. Erlang (and its OTP libraries) turned actors into something you could run a business on, and later
systems such as Akka, Orleans, Elixir and Proto.Actor took the idea into other places. If you're a .NET developer,
Orleans or Akka.NET are the likeliest places you've met it.

Lispish's version is closest to Erlang's, which is why a lot of the names (`spawn`, `receive`, `link`, `monitor`,
supervisors) will look familiar if you've used it.

## The words

| Actor model | In Lispish |
|-------------|------------|
| actor | a process, which is any function started with `spawn` |
| address | a pid (or a registered name) |
| mailbox | the queue that `receive` takes from |
| send a message | `send`, or `call` and `tell` for a server |
| supervisor | `supervisor`, a process that starts others and restarts them |

A process here is not an operating system process, and it isn't a thread either. It's a function with a mailbox, and it
costs about 4 KB while it waits, so a program can have a very large number of them. Lispish runs them on a few threads
and takes care of the turn taking for you.

## Let it crash

The other big change in thinking is about errors. In a lot of code you try to catch everything that could go wrong,
close to where it goes wrong. With actors you handle the failures you expect, and for the rest you let the process
crash. Processes don't affect each other when one crashes, and something else (a supervisor) notices and starts it
again in a clean state.

That sounds a bit reckless, but it tends to be more robust than trying to repair a process that's in a state nobody
planned for. The bar for it working is that the process can be restarted from scratch and be fine, which is worth
keeping in mind when you decide what a process should own.

## Compared with what you know

- **Locks:** an actor's state is private, so there is nothing to lock. You pay for that by sending a message instead of
  calling a function, and by getting the answer later.
- **Tasks and `async`:** a task is a value for a result that will arrive. An actor is a long lived thing with state that
  you talk to. They work together, as a process waits for its messages with `await`.
- **Channels:** use a mailbox to send to a particular process. Use a [channel](channels.md) when it doesn't matter who
  takes each value. A channel can also make the sender wait, while `send` never does. A program can use both, and can
  [connect them](channel-mailboxes.md).

## When to reach for it

Actors suit a lot of independent things that each have some state and are mostly waiting: sessions, connections, jobs,
workers, anything where one failing shouldn't take the rest down. They suit less well a big calculation that is the same
on every element of an array, where plain parallel code is simpler and faster.

## The pages that follow

1. [Processes and messages](processes.md) is the tour: `spawn`, `send`, `receive` and a process that keeps state.
2. [When a process ends](process-failure.md) covers crashes, links and monitors.
3. [Servers](servers.md) is the usual shape for a process that answers requests.
4. [Supervisors](supervisors.md) keep a program going through crashes.
5. [Copying and sharing](process-sharing.md) says what is safe to send and share.
6. [Inspecting and grouping](process-tools.md) has the tools for looking at processes, and the limits.
