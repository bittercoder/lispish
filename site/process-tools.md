# Inspecting and grouping

The odds and ends: how to look at what's running, how to send to a set of processes at once, and the limits that are
worth knowing before you build something big on top of them.

## Looking at processes

`(processes)` is the pids of the processes that are alive. `(process-info pid)` is a task that gives a dictionary of what
is known of one: `:pid`, `:status` (`:running`, `:waiting` or `:exited`), `:reason`, `:name`, `:parent`, `:links`,
`:monitoring`, `:monitored-by`, `:trap-exit`, `:mailbox-length` and `:reductions`. It's a task, as it is answered on the
thread of the process, where it isn't changing. For one that has ended it still gives its status and reason.
`(process-mailbox pid)` is a task for the messages that wait in a mailbox, and `(parent)` is the pid of the process that
started the one that runs it.

```lisp
(define p (spawn (async-lambda () (receive :never nil))))
(send p :hello)
(await (System.Threading.Tasks.Task:Delay 30))
(define info (await (process-info p)))
(list (get info :status) (get info :mailbox-length) (await (process-mailbox p)))
;=> (:waiting 1 (:hello))
```

## Process groups

A group is a name for a set of processes, to send one message to all of them. `(group-join name)` adds the process that
runs it, or `(group-join name pid)` another, and `(group-leave name pid)` removes one. `(group-members name)` is the
pids, `(groups)` is the names of the groups that have any, and `(group-send name message)` sends the message to each and
says how many that was. A process is in a group once, however often it joins, and leaves every group when it ends.

```lisp
(define seen (atom {}))

(define-async (listener name)
  (receive message (swap! seen assoc name message)))

(define a (spawn listener :a))
(define b (spawn listener :b))
(group-join :all a)
(group-join :all b)
(println (group-send :all :hello))
(await (wait-exit a))
(await (wait-exit b))
(println (get (deref seen) :a))
(println (get (deref seen) :b))
;out> 2
;out> :hello
;out> :hello
```

## Limits

- A guard in `receive` can't `await`, as it is run for each message that comes in.
- `receive` waits with `await`, so it can be used where `await` can: in `define-async` and `async-lambda`, and in what
  they hold, but not in a `lambda` or a `lazy-seq`. Anywhere else it's an error that says so, and `receive` outside a
  process says `receive: not in a process`.
- Processes take turns. Each `await` a process makes, such as each call of itself in a loop, is a reduction, and after
  4,000 of them it lets the others run, as an Erlang process does. So one that loops without ever waiting for a message
  doesn't stop the rest.
- A turn is only ever ended at an `await`. A process that runs a long loop in a plain `lambda`, or a long call into .NET
  code, keeps the thread until it is done, and the other processes wait.
- A signal ends a process at once, wherever it waits. What it was waiting for goes on without it, such as a .NET task,
  and the code it was running stops where it next awaits.
- A `try` doesn't catch the end of its process, as it isn't an error, but its `finally` runs.

## Threads

Processes run on a thread for each core unless the host says otherwise, with `evaluator.ProcessThreads = n` before the
first process starts. Each process stays on the thread it was started on, and is given one in turn, so processes on
different threads do run at the same time, and one that blocks its thread doesn't stop those on the others. They share
what they define, so a program that changes shared state should do it in a server (see [Copying and
sharing](process-sharing.md)). The browser has one thread, and so always runs the one.

A program that hosts the evaluator ends every process, and the thread that runs them, with `evaluator.StopProcesses()`.
The thread also ends by itself when no process is alive.
