# Copying and sharing

Processes can run at the same time, so two of them changing one object is a race. Lispish copies what you `send`, but
not what you give a new process.

## What is sent

A message is copied where it could change. `mutable-dict` and `mutable-set` are copied, including ones inside a list,
vector, map, set, record or [frame](data-frames.md).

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

Everything else is passed as it is. Immutable values are safe that way, and an [atom](collections.md) is meant to be
shared. Other .NET objects and functions are shared too, so take care with them.

A message nested more than 200 levels deep, or one that holds itself, throws an error.

## What is shared

What you start a process with isn't copied. The arguments to `spawn`, the variables its function captures and top-level
`define`s are all shared. So two processes can hold the same `mutable-dict`.

Give a process only [immutable values](collections.md), atoms and channels. For state that changes, use an atom with
`swap!`, or a [server](servers.md). Prefer a server once there's more than one value to keep consistent.

A [channel](channels.md) is safe to share, because it only changes through its own operations:

```lisp
(define lines (chan))
(define done (chan 3))

(define worker
  (spawn (async-lambda ()
           (doseq-chan (line lines)
             (>! done (str line "!"))))))

(await (go (doseq (x '("a" "b" "c")) (>! lines x))
           (close! lines)))
(await (wait-exit worker))
(list (poll! done) (poll! done) (poll! done))
;=> ("a!" "b!" "c!")
```

## The sharing check

`spawn`, `spawn-link` and `spawn-monitor` check their arguments, and the captured variables their function uses. A value
that isn't immutable gets a warning on standard error, and the process still starts.

`(sharing-check :strict)` makes it an error, and `(sharing-check :off)` stops the check. `(sharing-check :warn)` is the
default.

```lisp
(sharing-check :strict)
;=> :strict
(spawn (lambda (table) 1) (mutable-dict (:ann 1)))
;error> spawn: argument 1 is not immutable, so the new process shares it: #<System.Collections.Generic.Dictionary<System.Object,System.Int64>>
```

The check doesn't see top-level names, or a variable that `set!` changes. It's a safety net, not a guarantee.
