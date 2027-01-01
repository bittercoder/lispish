# Processes and messages

A server keeps a count, a session or a queue of jobs, and many parts of the program want to change it at once. If they
all change one variable, you need locks. Instead, you can give the data to one function that runs on its own, and have
everyone else send it messages.

That function is a *process*. The messages wait in its *mailbox*, and it takes them one at a time, as in Erlang.
[Actors](actors.md) says more about when to use one.

```lisp
(def pinger
  (spawn (fn-async []
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```

Here the process waits for the message `:ping` and prints `pong`. `(spawn function argument...)` starts a process and returns its *pid*, which identifies it. `(send pid message)` puts a
message in its mailbox. `(wait-exit pid)` returns a task for the reason the process ended: `:normal` if its function
returned.

`spawn` is given `(fn-async [] ...)`, an async function with no parameters. It has to be async because `receive` waits
with [`await`](async.md).

## Receive

`receive` takes pairs of a *pattern* and what to do with a message that fits it. It returns the value of what it did. A
pattern describes what a message looks like and names its parts, as in [`match`](pattern-matching.md).

In this example, `defunion` declares two kinds of message. `(add 7)` makes a message, and the pattern `(add n)` fits it
and names the 7 `n`. `:when` adds a test, so `(add n) :when (> n 100)` fits only a large number. `:else` fits anything.

```lisp
(defunion message (greet name) (add n))

(def worker
  (spawn (fn-async []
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
(def picky
  (spawn (fn-async []
           (receive :second (println "second"))
           (receive :first (println "first")))))

(send picky :first)
(send picky :second)
(await (wait-exit picky))
;out> second
;out> first
;=> :normal
```

The test after `:when` can't use `await`. You can't use `receive` in a `fn` or a `lazy-seq`, and outside a process it throws
`receive: not in a process`.

## Timeouts

Put `(after milliseconds body...)` last to stop waiting. Its body runs if no message that fits arrives in that time.
With `(after 0 ...)`, `receive` takes a message that's already there and never waits.

```lisp
(def patient
  (spawn (fn-async []
           (receive :never (println "never")
                    (after 20 (println "gave up"))))))

(await (wait-exit patient))
;out> gave up
;=> :normal
```

## A process that keeps state

A process keeps state in the arguments of a loop. `counter` takes the total so far as `n`, and `(spawn counter 0)`
starts it at 0. After each message, `counter` calls itself with the new total. The call is the last thing it does, called
*tail position*, so the stack doesn't grow however many messages it handles.

```lisp
(defunion message (add (n :type Integer)) (report (from :type Pid)) (total (n :type Integer)) (stop))

(defn-async counter [(n :type Integer)] :returns Integer
  (receive (add k) (await (counter (+ n k)))
           (report from) (do (send from (total n)) (await (counter n)))
           (stop) n))

(def server (spawn counter 0))

(def client
  (spawn (fn-async []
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
(def p (spawn (fn-async [] nil)))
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
