# Supervisors

A *supervisor* is a process that starts other processes and starts them again when they end. It uses
[links and exit signals](process-failure.md) to hear that a child has ended.

```lisp
(def attempts (atom 0))
(def ready (chan 1))

(defn-async worker [] :returns Any
  (let [n (swap! attempts inc)]
    (println "start" n)
    (if (< n 3) (exit :boom) (>! ready :up)))
  (receive :never nil))

(def sup (spawn supervisor :one-for-one (list (child :w worker))))

(await (go (<! ready)))
(exit sup :shutdown)
(await (wait-exit sup))
;out> start 1
;out> start 2
;out> start 3
;=> :shutdown
```

`(child id function argument...)` says how to start a child. `(supervisor strategy children option...)` is the function
that the supervisor process runs.

## Strategies

- `:one-for-one` restarts only the child that ended.
- `:one-for-all` ends the other children too, and restarts them all.
- `:rest-for-one` restarts the child that ended and those started after it.

Use `:one-for-one` unless the children depend on each other.

## Which children come back

A child is restarted whatever the reason it ended. `(transient (child ...))` is restarted only if it ends for a reason
other than `:normal` or `:shutdown`. `(temporary (child ...))` is never restarted, even when `:one-for-all` or
`:rest-for-one` ends it.

## Giving up and shutting down

A supervisor gives up after too many restarts. The default allows 3 restarts in 5,000 milliseconds, and the next one
makes it end its children and itself with the reason `:shutdown`. Change the limits with `:max-restarts`, a number that's 0 or more,
and `:per`, a positive number of milliseconds. An option or a child that's wrong crashes the supervisor as it starts.

When you end a supervisor, or the process linked above it ends, it ends its children first, newest first. A child that
hasn't ended 5 seconds after being asked is killed.

`(call supervisor :which-children)` returns the id and pid of each running child.

## A pool of workers

Processes that take from the same [channel](channels.md) share the work, and each value goes to only one of them. A
supervisor keeps the pool going by restarting a worker that crashes.

```lisp
(def jobs (chan 4))
(def done (chan 10))

(defn-async pool-worker [(id :type Integer)] :returns Any
  (doseq-chan [job jobs]
    (>! done (* (expect Integer job) (expect Integer job)))))

(def pool
  (spawn supervisor :one-for-one
         (list (transient (child :w1 pool-worker 1))
               (transient (child :w2 pool-worker 2)))))

(await (onto-chan! jobs '(1 2 3 4 5 6)))
(await (go (sort (list (<! done) (<! done) (<! done) (<! done) (<! done) (<! done)))))
;=> (1 4 9 16 25 36)
```

The job a worker was doing when it crashed is lost. If a job matters, keep a record of it until it's done.

## Trees

A supervisor can be the child of another, which makes a tree. Put the processes that fail most often near the bottom.

A supervisor that gives up ends with `:shutdown`. The one above restarts it, unless it's a transient or temporary
child.
