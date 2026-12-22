# Processes and messages

A process is a function that runs on its own, with a mailbox that other processes put messages in, as in Erlang. If the
idea is new to you, [Actors](actors.md) is the background. Processes share nothing, they only send each other messages,
so there are no locks to take. They're cheap too, about 4 KB each while waiting, so a program can have hundreds of
thousands.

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

`(wait-exit pid)` gives a task for the reason the process ended, which is `:normal` when its function returned (and it
gives it at once if the process has ended already).

Processes run on a thread for each core, so several can run at the same time. Processes on the same thread take turns
where they wait, or when they've used up a turn. There is more on threads in [Inspecting and grouping](process-tools.md).

A process can also use [channels](channels.md). See [channels and mailboxes](actors.md#compared-with-what-you-know) for
when to use which.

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

A message that no pattern fits isn't lost. It stays in the mailbox, in the order it arrived, for a later `receive` to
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
takes a message if one is there, and doesn't wait if none is.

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
`pid?` tells whether a value is a pid, whether or not its process is still running.

```lisp
(define p (spawn (async-lambda () nil)))
(await (wait-exit p))
(list (pid? p) (pid? :logger))
;=> (true false)
```

Writing that loop by hand gets repetitive, so for a process that answers requests there's [`defserver`](servers.md). What
happens when a process ends or crashes is in [When a process ends](process-failure.md).
