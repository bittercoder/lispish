# Atoms and agents

An *atom* holds one value that any process can read and change. An *agent* holds one too, and changes it later, one
action at a time. Both work as in Clojure. To change several values together, use
[trefs](transactions.md).

## Atoms

Put an immutable value in it, such as a number or a map.
`swap!` replaces the value with what a function returns for it. `(deref counter)` returns the value, and `@counter`
is short for it.

```lisp
(def counter (atom 0))

(swap! counter inc)
;=> 1
(swap! counter + 10)
;=> 11
(deref counter)
;=> 11
(reset! counter 0)
;=> 0
(compare-and-set! counter 0 5)
;=> true
(compare-and-set! counter 0 6)
;=> false
```

`swap!` never loses another process's change. If the atom changed while your function ran, it runs the function again
on the new value. So the function shouldn't have side effects.

`atom?` tests for an atom. `immutable?` returns `true` if a value is safe to share because nothing in it can be changed.

```lisp
(immutable? {:a [1 2]})
;=> true
(immutable? (list 1 (mutable-set 2)))
;=> false
(immutable? (pair 1 2))
;=> false
```

It returns `false` for .NET objects such as `mutable-dict`, for pairs, for lazy sequences, and for functions made
inside another function or `let`.

## Watches and validators

A *watch* is called after each change. It's added with a key, and gets the key, the atom, the old value and the new one.
A *validator* is asked before each change. If it returns `false` the change throws, and the value stays as it was.

```lisp
(def stock (atom 3 :validator (fn [n] (>= n 0))))

(add-watch stock :log (fn [key ref old new] (println old "to" new)))
(swap! stock dec)
;out> 3 to 2
;=> 2
(reset! stock -1)
;error> the validator refused -1
```

`remove-watch` takes a watch away. `set-validator!` and `get-validator` change and read the validator.

## Agents

`send` queues a function for an agent and returns at once. The agent calls it with its value and any other arguments,
and keeps the result. `await` waits for the actions sent so far.

```lisp
(def total (agent 0))

(send total + 5)
(send total * 2)
(await total)
@total
;=> 10
```

Actions run on the thread pool, one at a time for each agent. `send-off` is the same as `send`. A `send` made inside an
action is held until that action has finished. `await-for` takes a number of milliseconds first, and returns `false` if
the time runs out.

## When an action fails

An agent stops at an action that throws. `agent-error` returns the exception, and `send` and `await` throw until you call
`restart-agent` with a value to go on from. The waiting actions then run.

An agent made with `:error-mode :continue` goes on to the next action instead. `:error-handler` is called with the agent
and the exception. Without a handler, the error is written to standard error.

```lisp
(def total (agent 0 :error-handler (fn [ag e] (println "failed"))))

(send total (fn [(n :type Integer)] (/ n 0)))
(send total inc)
(await total)
;out> failed
@total
;=> 1
```

For work that needs to be restarted when it fails, use
[processes](processes.md) and [supervisors](supervisors.md).
