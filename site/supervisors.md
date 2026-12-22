# Supervisors

A supervisor starts processes, linked to itself, and starts one again when it ends, so that a program keeps going
through the crashes that it doesn't expect. It's the other half of "let it crash" (see [Actors](actors.md)): the
processes are allowed to fail because something is watching them. It's built on the [links and exit
signals](process-failure.md) of the last page, so that one is worth a read first.

`(child id function argument...)` says how to start one, and `(supervisor strategy children option...)` is the function
of the process that does.

## Strategies

- `:one-for-one` starts again only the child that ended.
- `:one-for-all` ends the others as well and starts them all again, for children that can't do without each other.
- `:rest-for-one` starts again the child that ended and those that were started after it.

My rule of thumb is `:one-for-one` unless the children really do depend on each other, as the others cost more.

## Which children come back

A child is started again whatever the reason it ended for. `(transient child)` is one that is started again only if it
crashed, and `(temporary child)` is one that is never started again.

## Giving up

If a supervisor has had to start children again more than `:max-restarts` times, 3 unless the options say, in `:per`
milliseconds, 5000, it gives up, as what it restarts isn't going to work, and ends its children and itself with the
reason `:shutdown`. That's deliberate, as a restart loop that never stops hides the problem. The failure moves up to
whatever supervises the supervisor.

A supervisor that is told to end, as by `(exit supervisor :shutdown)`, or whose own parent ends, ends its children
first. `(call supervisor :which-children)` gives the id and pid of each that is running.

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

## Trees

A supervisor can be the child of another, which is how a program is made into a tree, with what can fail often at the
bottom of it. [Servers](servers.md) and plain processes sit at the leaves.
