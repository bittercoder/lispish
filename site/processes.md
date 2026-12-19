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
`pid?` tells whether a value is a pid, whether or not its process is still running.

```lisp
(define p (spawn (async-lambda () nil)))
(await (wait-exit p))
(list (pid? p) (pid? :logger))
;=> (true false)
```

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

## Links and exit signals

A process that crashes does not affect another, unless they are linked. `(link pid)` links the process that runs it to
another, and `(spawn-link function argument...)` starts one that is linked at once. When either ends for any reason but
`:normal`, the other ends too, with the same reason, and so does any process linked to that one. So a group of
processes that depend on each other all end together:

```lisp
(define parent
  (spawn (async-lambda ()
           (spawn-link (async-lambda () (throw (new System.InvalidOperationException "oops"))))
           (receive :never nil))))

(first (await (wait-exit parent)))
;=> :error
```

A process that does not want to end can ask to be told instead. After `(trap-exit true)`, an exit signal that would
have ended it is a message, `(:exit pid reason)`, for `receive`, and that includes a `:normal` end. It is how a process
watches over others and starts them again:

```lisp
(define supervisor
  (spawn (async-lambda ()
           (trap-exit true)
           (let (child (spawn-link (async-lambda () (exit :tired))))
             (receive (list :exit from reason)
                      (println "the child ended:" reason))))))

(await (wait-exit supervisor))
;out> the child ended: :tired
;=> :normal
```

`(trap-exit flag)` gives what it was before. `(unlink pid)` undoes a link.

`(exit reason)` ends the process that runs it with that reason, which is not an error and is not reported as one. `(exit pid
reason)` sends an exit signal to another process, which ends it, or is a message if it traps exits. A signal with the
reason `:normal` does nothing to another process, and `:kill` ends it even if it traps exits, with the reason `:killed`.

```lisp
(define sleeper (spawn (async-lambda () (receive :never nil))))

(exit sleeper :shutdown)
(await (wait-exit sleeper))
;=> :shutdown
```

## Monitors

A link is both ways and ends processes. A monitor is one way and only tells. `(monitor pid)` gives a ref, and when the
process ends, whatever the reason, the process that monitors it gets `(:down ref pid reason)`. If it has ended
already, the reason is `:noproc`. `(spawn-monitor function argument...)` gives `(pid ref)`, and `(demonitor ref)` stops
the message.
`ref?` tells whether a value is a ref.

```lisp
(define watcher
  (spawn (async-lambda ()
           (let (started (spawn-monitor (async-lambda () (exit :done)))
                 ref (second started))
             (println "a ref" (ref? ref))
             (receive (list :down r pid reason)
                      (println "down" (equals r ref) reason))))))

(await (wait-exit watcher))
;out> a ref true
;out> down true :done
;=> :normal
```

## Names

`(register :name pid)` gives a process a name, and then `(send :name message)` sends to it, without the pid. The name
is free again when the process ends, so a process that is started again can take it. `(whereis :name)` gives the pid,
or nil, `(unregister :name)` frees it, and `(registered)` lists the names. A name can be given to one process and a
process can have one name.

```lisp
(define logger
  (spawn (async-lambda ()
           (receive m (println "log:" m)))))

(register :logger logger)
(send :logger :hello)
(await (wait-exit logger))
;out> log: :hello
;=> :normal
```

## Servers

A process that keeps some state and answers requests is a server, and `defserver` writes the loop for it. `(init
(params) body...)` gives the first state, from the arguments the server is started with. A `(call pattern state
body...)` clause answers a request that a process makes with `(call server request)` and waits for, and a `(tell pattern
state body...)` clause takes a message that `(tell server message)` sends and does not wait for. The patterns are those
of [`match`](pattern-matching.md), `state` is the name that the clause gives to the state, and what a clause gives is
`(reply value new-state)`, `(noreply new-state)` or `(stop-server reason new-state)`.

```lisp
(defserver counter
  (init (start) start)
  (call :get n (reply n n))
  (call (list :add k) n (reply :ok (+ n k)))
  (tell :reset n (noreply 0)))

(define c (spawn counter 10))

(define client
  (spawn (async-lambda ()
           (println (await (call c (list :add 5))))
           (println (await (call c :get)))
           (tell c :reset)
           (println (await (call c :get))))))

(await (wait-exit client))
;out> :ok
;out> 15
;out> 0
;=> :normal
```

The server is the function `counter`, as a process is any function, so it is started with `spawn`, or `spawn-link`. A
server that gets a request that no clause fits crashes, as does one with an error in a clause, and the process that
called it gets an error, since it was waiting for the answer. A call that has no answer in 5 seconds is an error too, or
in the number of milliseconds that is its last argument. A server is called by its name if it has one, and a message
that is not a call or a tell goes to a `(info pattern state body...)` clause, and is dropped if there is none. The
clauses may `await`.

A `(terminate reason state body...)` clause runs when the server ends, to let go of what it holds. It runs when a clause
gives `stop-server`, when the process that started the server ends or signals it to, as a supervisor does, and when a
clause throws, after which the server ends with the error as before. A server with a `terminate` clause traps exit
signals, so the one from the process that started it is how it hears that it should end, and an exit signal from any
other is an `info` message. The clause may `await`.

```lisp
(defserver cache
  (init (n) n)
  (tell :quit n (stop-server :normal n))
  (terminate reason n (println (str "closing with " n))))

(define c (spawn cache 3))
(tell c :quit)
(await (wait-exit c))
;out> closing with 3
;=> :normal
```

## Supervisors

A supervisor starts processes, linked to itself, and starts one again when it ends, so that a program keeps going
through the crashes that it does not expect. `(child id function argument...)` says how to start one, and
`(supervisor strategy children option...)` is the function of the process that does:

- `:one-for-one` starts again only the child that ended.
- `:one-for-all` ends the others as well and starts them all again, for children that cannot do without each other.
- `:rest-for-one` starts again the child that ended and those that were started after it.

A child is started again whatever the reason it ended for. `(transient child)` is one that is started again only if
it crashed, and `(temporary child)` is one that is never started again. If a supervisor has had to start children again
more than `:max-restarts` times, 3 unless the options say, in `:per` milliseconds, 5000, it gives up, as what it
restarts is not going to work, and ends its children and itself with the reason `:shutdown`. A supervisor that is
told to end, as by `(exit supervisor :shutdown)`, or whose own parent ends, ends its children first.
`(call supervisor :which-children)` gives the id and pid of each that is running.

```lisp
(define-async (worker name)
  (println "started" name)
  (receive :never nil))

(define manager
  (spawn (async-lambda ()
           (let (sup (spawn supervisor :one-for-one (list (child :a worker :a))))
             (await (System.Threading.Tasks.Task:Delay 100))
             (let (a (second (first (await (call sup :which-children)))))
               (exit a :boom)
               (await (System.Threading.Tasks.Task:Delay 100))
               (exit sup :shutdown))))))

(await (wait-exit manager))
;out> started :a
;out> started :a
;=> :normal
```

A supervisor can be the child of another, which is how a program is made into a tree, with what can fail often at the
bottom of it.

## Looking at processes

`(processes)` is the pids of the processes that are alive. `(process-info pid)` is a task that gives a dictionary of what
is known of one: `:pid`, `:status` (`:running`, `:waiting` or `:exited`), `:reason`, `:name`, `:parent`, `:links`,
`:monitoring`, `:monitored-by`, `:trap-exit`, `:mailbox-length` and `:reductions`. It is a task, as it is answered on the
thread of the process, where it is not changing. For one that has ended it still gives its status and reason.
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

## What is sent

A message is copied where it could be changed, so that two processes never hold the same thing. A `mutable-dict` or a
`mutable-set` is copied, with any that are inside it, and so is a list, vector, map, set or record that holds one. Anything
that cannot be changed, such as a number, a string, a keyword or a list, vector, map or set of them, is passed on as it
is, which costs nothing. So is an `atom`, which is shared on purpose, as it is how processes share a value that changes.
Any other .NET object is passed on as it is, so what happens to it is up to the program.

```lisp
(define scores (mutable-dict (:ann 1)))

(define reader
  (spawn (async-lambda ()
           (receive table (println "scores" (.Count table))))))

(send reader scores)
(.Add scores :bob 2)
(await (wait-exit reader))
;out> scores 1
;=> :normal
```

## What is shared

A message is copied, but what a process is started with is not. The arguments to `spawn` are passed as they are, and the
function takes along the variables it uses, as any function does. Top-level names made with `define` are shared too. So
two processes can hold the same `mutable-dict`, and change it at once.

To keep to what is safe, give a process only values that cannot be changed (see `immutable?` in the collections page): numbers,
strings, keywords, lists, vectors, maps and sets of them, and atoms. A process that has to change something shared can hold
an `atom`, changed with `swap!`, or ask a server process to do it.

`spawn` looks at its arguments, and at the variables its function uses that were made inside another function, and says
when one is not immutable. By default it writes a warning to standard error and starts the process. `(sharing-check :strict)`
makes it an error, in which case the process is not started, and `(sharing-check :off)` stops the warnings.

```lisp
(sharing-check :strict)
;=> :strict
(spawn (lambda (table) 1) (mutable-dict (:ann 1)))
;error> spawn: argument 1 is not immutable, so the new process shares it: #<System.Collections.Generic.Dictionary<System.Object,System.Int64>>
```

`(sharing-check :warn)` goes back to the default.

The check does not see a top-level name that the function uses, or a variable that `set!` changes.

## Limits

- A guard in `receive` cannot `await`, as it is run for each message that comes in.
- `receive` waits with `await`, so it can be used where `await` can: in `define-async` and `async-lambda`, and in what
  they hold, but not in a `lambda` or a `lazy-seq`. Anywhere else it is an error that says so, and `receive` outside a
  process says `receive: not in a process`.
- Processes take turns. Each `await` a process makes, such as each call of itself in a loop, is a reduction, and after
  4,000 of them it lets the others run, as an Erlang process does. So one that loops without ever waiting for a message
  does not stop the rest.
- A turn is only ever ended at an `await`. A process that runs a long loop in a plain `lambda`, or a long call into .NET
  code, keeps the thread until it is done, and the other processes wait.
- A signal ends a process at once, wherever it waits. What it was waiting for goes on without it, such as a .NET task,
  and the code it was running stops where it next awaits.
- A `try` does not catch the end of its process, as it is not an error, but its `finally` runs.
- Processes run on a thread for each core unless the host says otherwise, with `evaluator.ProcessThreads = n` before the
  first process starts. Each process stays on the thread it was started on, and is given one in turn, so processes on different
  threads do run at the same time, and one that blocks its thread does not stop those on the others. They share what
  they define, so a program that changes shared state should do it in a server. The browser has one thread, and so
  always runs the one.

A program that hosts the evaluator ends every process, and the thread that runs them, with `evaluator.StopProcesses()`.
The thread also ends by itself when no process is alive.
