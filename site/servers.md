# Servers

Most processes end up being the same shape: keep some state, take a request, answer it, loop. `defserver` writes that
loop for you (it's the same loop as in [Processes and messages](processes.md), minus the bookkeeping).

## Calls and tells

`(init (params) body...)` gives the first state, from the arguments the server is started with. A
`(call pattern state body...)` clause answers a request that a process makes with `(call server request)` and waits
for, and a `(tell pattern state body...)` clause takes a message that `(tell server message)` sends and doesn't wait
for. The patterns are those of [`match`](pattern-matching.md), `state` is the name that the clause gives to the state,
and what a clause gives is `(reply value new-state)`, `(noreply new-state)` or `(stop-server reason new-state)`.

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

The server is the function `counter`, as a process is any function, so it's started with `spawn`, or `spawn-link`.

### Answering on a channel

A request can carry a [channel](channels.md) for its answer. The sender then takes the answer from that channel and
doesn't need `call`. With [`select`](channel-select.md), it can wait for several answers, or for an answer and a
timeout.

```lisp
(sharing-check :strict)
(defserver numbers
  (init () 0)
  (tell (list :next reply) n (do (>! reply (+ n 1)) (noreply (+ n 1)))))

(define server (spawn numbers))
(define reply (chan 2))
(tell server (list :next reply))
(tell server (list :next reply))
(await (go (list (<! reply) (<! reply))))
;=> (1 2)
```

## When it goes wrong

A server that gets a request that no clause fits crashes, as does one with an error in a clause, and the process that
called it gets an error, since it was waiting for the answer. A call that has no answer in 5 seconds is an error too, or
in the number of milliseconds that is its last argument.

A message that is not a call or a tell goes to a `(info pattern state body...)` clause, and is dropped if there is none.
The clauses may `await`.

## Letting go

A `(terminate reason state body...)` clause runs when the server ends, to let go of what it holds. It runs when a clause
gives `stop-server`, when the process that started the server ends or signals it to (as a supervisor does), and when a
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

## Names

Passing a pid around gets awkward, so a process can be given a name. `(register :name pid)` does it, and then
`(send :name message)` sends to it, without the pid. A server is called by its name too, with `(call :name request)`.
The name is free again when the process ends, so a process that is started again can take it. `(whereis :name)` gives
the pid, or nil, `(unregister :name)` frees it, and `(registered)` lists the names. A name can be given to one process
and a process can have one name.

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

A server that crashes still needs somebody to start it again, and that's the job of a [supervisor](supervisors.md).
