# When a process ends

Processes fail on their own, and the rest keep going. That's the point of them, and this page is about how you hear
about it when you want to (see "Let it crash" in [Actors](actors.md) for the thinking behind it).

## Ending

A process ends when its function returns, or throws. `(exit-reason pid)` is nil while it runs, then `:normal`, or
`(:error message)` for one that threw. A process that crashes doesn't affect any other:

```lisp
(define bad (spawn (async-lambda () (throw (new System.InvalidOperationException "oops")))))

(define reason (await (wait-exit bad)))
(list (first reason) (process-alive? bad))
;=> (:error false)
;error> Process #<pid 1> crashed
```

A host program is told of a crash by `Evaluator.ProcessCrashed`, which writes it to standard error unless it is set.
Sending to a process that has ended does nothing.

## Links and exit signals

A crash doesn't affect another process, unless they're linked. `(link pid)` links the process that runs it to another,
and `(spawn-link function argument...)` starts one that is linked at once. When either ends for any reason but
`:normal`, the other ends too, with the same reason, and so does any process linked to that one. So a group of
processes that depend on each other all end together:

```lisp
(define parent
  (spawn (async-lambda ()
           (spawn-link (async-lambda () (throw (new System.InvalidOperationException "oops"))))
           (receive :never nil))))

(first (await (wait-exit parent)))
;=> :error
;error> Process #<pid 2> crashed
```

A process that doesn't want to end can ask to be told instead. After `(trap-exit true)`, an exit signal that would have
ended it is a message, `(:exit pid reason)`, for `receive`, and that includes a `:normal` end. It's how a process
watches over others and starts them again (which is what a [supervisor](supervisors.md) does):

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

`(exit reason)` ends the process that runs it with that reason, which isn't an error and isn't reported as one.
`(exit pid reason)` sends an exit signal to another process, which ends it, or is a message if it traps exits. A signal
with the reason `:normal` does nothing to another process, and `:kill` ends it even if it traps exits, with the reason
`:killed`.

```lisp
(define sleeper (spawn (async-lambda () (receive :never nil))))

(exit sleeper :shutdown)
(await (wait-exit sleeper))
;=> :shutdown
```

## Monitors

A link is both ways and ends processes. A monitor is one way and only tells, so it's the one to reach for when you just
want to know. `(monitor pid)` gives a ref, and when the process ends, whatever the reason, the process that monitors it
gets `(:down ref pid reason)`. If it has ended already, the reason is `:noproc`. `(spawn-monitor function argument...)`
gives `(pid ref)`, and `(demonitor ref)` stops the message. `ref?` tells whether a value is a ref.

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

## Channel operations

When a process ends, every `chan-take`, `chan-put`, `alts` or `select` it started on a [channel](channels.md) is
withdrawn. That includes `<!` and `>!`. It doesn't matter how the process ends: exit, kill, a crash or a linked exit.

A withdrawn operation leaves the channel's queue, so it can't swallow a later value, and the pending counts in
[`chan-info`](channels.md#looking-inside) go down. If a take had already received a value when the process ended, that
value is lost, as a message sent to the process would be.

A task created in a process is cancelled when the process ends, even if another process holds it. Share the channel,
not the task. The [.NET adapters](channels-dotnet.md) use their own cancellation tokens.

Next up are [servers](servers.md), the usual shape for a process that answers requests.
