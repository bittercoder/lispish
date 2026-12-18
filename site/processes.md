# Processes

A process is a function that runs on its own, with a mailbox that other processes put messages in, as in Erlang.
Processes share nothing: they only send each other messages, so there are no locks to take. They are cheap, about 4 KB
each while waiting, so a program can have hundreds of thousands.

`(spawn function argument...)` starts one and gives its pid at once. `(send pid message)` puts a message in its mailbox.
`receive` waits for one. A process waits for a message with `await`, so what it runs is an
[async function](async.md):

```lisp
(define pinger
  (spawn (async-lambda ()
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```

`(wait-exit pid)` gives a task for the reason the process ended, which is `:normal` when its function returned. It
gives it at once if the process has ended already.

All processes run on one thread, one at a time, and take turns where they wait, or when they have used up a turn. So a process can read and change what
it has without another changing it at the same moment, and tests of them are repeatable.

## Receive

`receive` takes patterns like [`match`](pattern-matching.md), each followed by what to do for a message that it fits,
and gives the value of that. A pattern can bind names, take a `:when` guard, and be `:else`.

```lisp
(defunion message (greet name) (add n) (stop))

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

A message that no pattern fits is not lost. It stays in the mailbox, in the order it arrived, for a later `receive` to
take. So a process can wait for the one message it needs while others queue up:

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

## Timeouts

`(after milliseconds body...)`, as the last clause, runs when no message that fits came in that time. `(after 0 ...)`
takes a message if one is there, and does not wait if none is.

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

A process loops by calling itself in tail position, which uses no stack however many messages it handles. What it
remembers is the arguments of the loop:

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

`(self)` is the pid of the process that runs it. A pid can be sent in a message, so that the one who gets it can reply.

## Ending

A process ends when its function returns, or throws. `(exit-reason pid)` is nil while it runs, then `:normal`, or
`(:error message)` for one that threw. A process that crashes does not affect any other:

```lisp
(define bad (spawn (async-lambda () (throw (new System.InvalidOperationException "oops")))))

(define reason (await (wait-exit bad)))
(list (first reason) (process-alive? bad))
;=> (:error false)
```

A host program is told of a crash by `Evaluator.ProcessCrashed`, which writes it to standard error unless it is set.
Sending to a process that has ended does nothing.

## What is sent

A message is copied where it could be changed, so that two processes never hold the same thing. A `dict` or a
`hash-set` is copied, with any that are inside it, and so is a list, a vector or a record that holds one. Anything that
cannot be changed, such as a number, a string, a keyword or a list of them, is passed on as it is. Any other .NET
object is passed on as it is, so what happens to it is up to the program.

```lisp
(define scores (dict (:ann 1)))

(define reader
  (spawn (async-lambda ()
           (receive table (println "scores" (.Count table))))))

(send reader scores)
(.Add scores :bob 2)
(await (wait-exit reader))
;out> scores 1
;=> :normal
```

## Limits

- `receive` waits with `await`, so it can be used where `await` can: in `define-async` and `async-lambda`, and in what
  they hold, but not in a `lambda` or a `lazy-seq`. Anywhere else it is an error that says so, and `receive` outside a
  process says `receive: not in a process`.
- Processes take turns. Each `await` a process makes, such as each call of itself in a loop, is a reduction, and after
  4,000 of them it lets the others run, as an Erlang process does. So one that loops without ever waiting for a message
  does not stop the rest.
- A turn is only ever ended at an `await`. A process that runs a long loop in a plain `lambda`, or a long call into .NET
  code, keeps the thread until it is done, and the other processes wait.
- There are no links, monitors or supervisors yet: a process cannot be told that another has ended, except by waiting
  for it with `wait-exit`.

A program that hosts the evaluator ends every process, and the thread that runs them, with `evaluator.StopProcesses()`.
The thread also ends by itself when no process is alive.
