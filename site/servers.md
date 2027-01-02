# Servers

A *server* is a process that keeps state and answers requests in a loop. `defserver` writes that loop for you.

```lisp
(defserver counter
  (init [start] start)
  (call :get n (reply n n))
  (call (list :add k) n (reply :ok (+ n k)))
  (tell :reset n (noreply 0)))

(def c (spawn counter 10))

(def client
  (spawn (fn-async []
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

`defserver` defines a function, so you start a server with `spawn` or `spawn-link`.

## Calls and tells

`(init (params) body...)` returns the first state, from the arguments you start the server with.

`(call server request)` sends a request and waits for the answer. A `(call pattern state body...)` clause handles it.
You can `call` from a process or from the top level.

```lisp
(defserver counter
  (init [start] start)
  (call :get n (reply n n)))

(await (call (spawn counter 10) :get))
;=> 10
```

`(tell server message)` sends a message and doesn't wait. A `(tell pattern state body...)` clause handles it. Nothing
waits for an answer, so a `tell` or `info` clause that returns `reply` is an error.

The patterns are those of [`match`](pattern-matching.md). `state` names the current state, and the body can use `await`.
It returns one of these:

- `(reply value new-state)` answers a call.
- `(noreply new-state)` carries on without answering.
- `(stop-server reason new-state)` ends the server.
- `(stop-server reason value new-state)` answers a call, then ends the server.

### Guards

A `call`, `tell` or `info` clause can have a *guard*, a test written as `:when test` after the state name. The test sees
the names in the pattern and the state. If it's false, the next clause is tried.

```lisp
(defserver account
  (init [balance] balance)
  (call (list :withdraw n) balance :when (> n balance) (reply :refused balance))
  (call (list :withdraw n) balance (reply :ok (- balance n))))

(def client
  (spawn (fn-async []
           (let [a (spawn account 10)]
             (println (await (call a (list :withdraw 50))))
             (println (await (call a (list :withdraw 4))))))))

(await (wait-exit client))
;out> :refused
;out> :ok
;=> :normal
```

A `call` or `tell` that no clause takes crashes the server, and a message for `info` is ignored. A guard can't use
`await`. `terminate` can't have a guard.

### Answering on a channel

A request can carry a [channel](channels.md) for its answer. The sender takes the answer from the channel, and can use
[`select`](channel-select.md) to wait for several answers or a timeout.

```lisp
(defserver numbers
  (init [] 0)
  (tell (list :next reply) n (do (>! reply (+ n 1)) (noreply (+ n 1)))))

(def server (spawn numbers))
(def reply (chan 2))
(tell server (list :next reply))
(tell server (list :next reply))
(await (go (list (<! reply) (<! reply))))
;=> (1 2)
```

## Typed replies

`call` can return any value, so [strict mode](strict-mode.md) doesn't know what you get back. Write `:returns` and a
type after the state name of a `call` clause:

```lisp
(defserver counter
  (init [start] start)
  (call :get n :returns Integer (reply n n))
  (call (list :add k) n :returns Keyword (reply :ok (+ n k))))

(defn-async next-count [(c :type (Pid counter))] :returns Integer
  (+ 1 (await (call c :get))))

(await (next-count (spawn counter 10)))
;=> 11
```

Lispish compares the request with the patterns of the clauses. The request `:get` can only reach the first clause, so
the reply is an `Integer`. If a request can reach several clauses, such as a request that is a variable, the reply is
one of their types. Each of those clauses needs `:returns`.

`(Pid counter)` is the type of a process that runs `counter`. `(spawn counter 10)` returns one, and so does
`spawn-link`. A plain `Pid`, such as the one `whereis` returns, doesn't say which server it runs. Check it with
`(expect (Pid counter) p)`.

The server checks the value before it sends it. A value of another type is an error in the clause. The server
crashes, and the caller gets an error.

You only need `:returns` where a caller uses the reply. `tell`, `info` and `terminate` clauses don't reply, so they
don't take it. Define a server above the functions that name it in `(Pid counter)`. If you define it again in the
REPL, pids of the old one are not pids of the new one.

## When it goes wrong

A server crashes if a clause throws, or if no clause fits a call or a tell. A caller that's waiting then gets an error
too.

`lispish check` and your editor report a `call` that no `call` clause takes. They also report a `tell` that no `tell`
clause takes. They can only do this when they know which server the pid runs, from `spawn` or from a type such as
`(Pid counter)`.

A call that has no answer in 5 seconds throws `System.TimeoutException`. Pass a number of milliseconds as a last
argument to `call` to change that.

A message sent with plain `send` goes to an `(info pattern state body...)` clause. It's dropped if none fits.

## Cleaning up with terminate

A `(terminate reason state body...)` clause runs as the server ends, to release what it holds. It runs:

- when a clause returns `stop-server`
- when a clause throws, after which the server still crashes
- when the process that started the server ends, or signals it to end, as a supervisor does

`(exit server :kill)` ends a server without running it.

```lisp
(defserver cache
  (init [n] n)
  (tell :quit n (stop-server :normal n))
  (terminate reason n (println (str "closing with " n))))

(def c (spawn cache 3))
(tell c :quit)
(await (wait-exit c))
;out> closing with 3
;=> :normal
```

A server with a `terminate` clause [traps exits](process-failure.md#exit-signals). An exit signal from any process but
the one that started it is an `info` message. This includes `(exit server :shutdown)` from the top level.

To reach a server by name, [register it](process-tools.md#names). To restart one that crashes, use a
[supervisor](supervisors.md).
