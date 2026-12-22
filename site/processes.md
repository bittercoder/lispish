# Processes and messages

A *process* is a function that runs on its own, with a mailbox that other processes put messages in, as in Erlang.
[Actors](actors.md) explains why you'd use one.

```lisp
(define pinger
  (spawn (async-lambda ()
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```

`(spawn function argument...)` starts a process and returns its *pid*, which identifies it. `(send pid message)` puts a
message in its mailbox. `(wait-exit pid)` returns a task for the reason the process ended: `:normal` if its function
returned.

`receive` waits with [`await`](async.md), so a process that receives runs a `define-async` or `async-lambda` function.

## Receive

`receive` takes [`match`](pattern-matching.md) patterns, each followed by what to do with a message that fits. It
returns the value of that. A pattern can bind names, take a `:when` guard, or be `:else`.

```lisp
(defunion message (greet name) (add n))

(define worker
  (spawn (async-lambda ()
           (receive (greet name) (println "hello" name)
                    (add n) :when (> n 100) (println "big" n)
                    (add n) (println "small" n)
                    :else (println "something else")))))

(send worker (add 7))
(await (wait-exit worker))
;out> small 7
;=> :normal
```

A message that no pattern fits stays in the mailbox, in the order it arrived, for a later `receive`. A process can wait
for one message while others queue up:

```lisp
(define picky
  (spawn (async-lambda ()
           (receive :second (println "second"))
           (receive :first (println "first")))))

(send picky :first)
(send picky :second)
(await (wait-exit picky))
;out> second
;out> first
;=> :normal
```

A guard can't use `await`. You can't use `receive` in a `lambda` or a `lazy-seq`, and outside a process it throws
`receive: not in a process`.

## Timeouts

Put `(after milliseconds body...)` last to stop waiting. Its body runs if no message that fits arrives in that time.
With `(after 0 ...)`, `receive` takes a message that's already there and never waits.

```lisp
(define patient
  (spawn (async-lambda ()
           (receive :never (println "never")
                    (after 20 (println "gave up"))))))

(await (wait-exit patient))
;out> gave up
;=> :normal
```

## A process that keeps state

A process keeps state in the arguments of a loop. It calls itself in tail position, which uses no stack however many
messages it handles.

```lisp
(defunion message (add n) (report from) (total n) (stop))

(define-async (counter n)
  (receive (add k) (await (counter (+ n k)))
           (report from) (do (send from (total n)) (await (counter n)))
           (stop) n))

(define server (spawn counter 0))

(define client
  (spawn (async-lambda ()
           (send server (add 5))
           (send server (add 6))
           (send server (report (self)))
           (receive (total n) (println "total" n))
           (send server (stop)))))

(await (wait-exit client))
(await (wait-exit server))
;out> total 11
;=> :normal
```

`(self)` is the pid of the process that runs it. Send it in a message so the receiver can reply. `pid?` returns `true`
for a pid, whether or not its process is still running.

```lisp
(define p (spawn (async-lambda () nil)))
(await (wait-exit p))
(list (pid? p) (pid? :logger))
;=> (true false)
```

For a process that answers requests, [`defserver`](servers.md) writes this loop for you.

## Threads and turns

Processes run on one thread for each core, so several can run at the same time. Something two processes both change
needs care: see [Copying and sharing](process-sharing.md).

Processes on the same thread take turns. A process gives up the thread when it waits, or after 4,000 `await`s, so a
loop that awaits can't starve the others. A long loop with no `await`, or a long .NET call, keeps the thread until it
finishes.

Each process stays on one thread. A program that hosts the evaluator can set `evaluator.ProcessThreads` before the
first process starts, and `evaluator.StopProcesses()` ends every process. The browser has only one thread.
