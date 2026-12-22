# Copying and sharing

The promise of processes is that they share nothing. That's mostly true, with two places where it isn't quite, so it's
worth knowing which is which.

## What is sent

A message is copied where it could be changed, so that two processes never hold the same thing. A `mutable-dict` or a
`mutable-set` is copied, with any that are inside it, and so is a list, vector, map, set or record that holds one.
Anything that can't be changed, such as a number, a string, a keyword or a list, vector, map or set of them, is passed
on as it is, which costs nothing. So is an `atom`, which is shared on purpose, as it's how processes share a value that
changes. Any other .NET object is passed on as it is, so what happens to it is up to the program.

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

A message is copied, but what a process is started with isn't. The arguments to `spawn` are passed as they are, and the
function takes along the variables it uses, as any function does. Top-level names made with `define` are shared too. So
two processes can hold the same `mutable-dict`, and change it at once.

To keep to what is safe, give a process only values that can't be changed (see `immutable?` in the
[collections](collections.md) page): numbers, strings, keywords, lists, vectors, maps and sets of them, and atoms. A
process that has to change something shared can hold an `atom`, changed with `swap!`, or ask a [server](servers.md) to
do it. Gut feel is the server is the better of the two once there's more than one value involved.

A [channel](channels.md) is safe to share, because it only changes through its own operations. You can pass one to
`spawn`, capture it or send it:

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

`spawn` looks at its arguments, and at the variables its function uses that were made inside another function, and says
when one isn't immutable. By default it writes a warning to standard error and starts the process. `(sharing-check
:strict)` makes it an error, in which case the process is not started, and `(sharing-check :off)` stops the warnings.

```lisp
(sharing-check :strict)
;=> :strict
(spawn (lambda (table) 1) (mutable-dict (:ann 1)))
;error> spawn: argument 1 is not immutable, so the new process shares it: #<System.Collections.Generic.Dictionary<System.Object,System.Int64>>
```

`(sharing-check :warn)` goes back to the default.

The check doesn't see a top-level name that the function uses, or a variable that `set!` changes, so it's a safety net
and not a proof.

## Threads

Processes run on a thread for each core unless the host says otherwise, so two of them can really run at the same time.
That's why sharing something that changes needs care: one process changing a shared `mutable-dict` while another reads
it is a race, as it would be with plain threads. Keep it in an atom or a server and it goes away. The details of the
thread settings are on [Inspecting and grouping](process-tools.md).
